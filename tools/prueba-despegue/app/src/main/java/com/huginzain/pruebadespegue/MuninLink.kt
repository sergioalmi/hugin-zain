package com.huginzain.pruebadespegue

import android.content.Context
import android.util.Log
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.util.UUID
import kotlin.concurrent.thread

/**
 * Enrolado de este mando en Munin (GestorCamaras, PC). Solo si el piloto lo pide (menú → Munin → Enrolar):
 * el mando se presenta con su id, Munin lo acepta o rechaza, y hasta entonces no hay vídeo, datos, caras ni
 * cámaras entre los dos. El enlace va por USB (`adb reverse tcp:8095`, lo pone Munin con cualquier mando).
 * Mientras está enrolado, cada 2 s le manda los datos del dron (batería, altura, estado).
 */
class MuninLink(context: Context) {
    enum class State { OFF, NO_PC, PENDING, REJECTED, ENROLLED }

    private val prefs = context.getSharedPreferences("munin", Context.MODE_PRIVATE)
    val id: String = prefs.getString("id", null) ?: UUID.randomUUID().toString().take(8).also { prefs.edit().putString("id", it).apply() }
    val name = "Mando ${id.take(4).uppercase()}"

    @Volatile var state = State.OFF
        private set
    @Volatile var wanted = prefs.getBoolean("wanted", false)
        private set
    /** Datos del dron ya en forma de query (`bat=80&alt=1.2…`); los pone la actividad en cada render. */
    @Volatile var telemetry = ""
    @Volatile private var running = false

    val enrolled get() = state == State.ENROLLED

    fun enroll() = setWanted(true)

    fun unenroll() {
        setWanted(false)
        thread(isDaemon = true) { runCatching { get("/desenrolar?id=$id") } }
    }

    private fun setWanted(on: Boolean) {
        wanted = on
        prefs.edit().putBoolean("wanted", on).apply()
        if (!on) state = State.OFF
    }

    fun start() {
        if (running) return
        running = true
        thread(isDaemon = true, name = "MuninLink") {
            while (running) {
                if (wanted) {
                    val before = state
                    state = try {
                        val nombre = java.net.URLEncoder.encode(name, "UTF-8")
                        val j = JSONObject(get("/enlace?id=$id&nombre=$nombre&$telemetry").toString(Charsets.UTF_8))
                        when (j.optString("estado")) {
                            "enrolado" -> State.ENROLLED
                            "rechazado" -> State.REJECTED.also { setWanted(false); state = State.REJECTED }
                            else -> State.PENDING
                        }
                    } catch (e: Exception) {
                        State.NO_PC
                    }
                    if (state != before) Log.i(PruebaApp.TAG, "Munin: $before → $state")
                }
                Thread.sleep(POLL_MS)
            }
        }
    }

    fun stop() { running = false }

    /** Texto para el menú. */
    fun describe() = when (state) {
        State.OFF -> "No enrolado: Zentinel Cámara no recibe nada de este mando"
        State.NO_PC -> "Esperando a Zentinel Cámara: ¿está abierto y el mando conectado por USB?"
        State.PENDING -> "Pendiente: acéptalo en Zentinel Cámara (Dron → Drones enrolados)"
        State.REJECTED -> "Zentinel Cámara ha rechazado este mando"
        State.ENROLLED -> "Enrolado en Zentinel Cámara como «$name»"
    }

    private fun get(path: String): ByteArray {
        val c = URL("http://127.0.0.1:${FaceFeed.PORT}$path").openConnection() as HttpURLConnection
        c.connectTimeout = 800
        c.readTimeout = 1_500
        try {
            if (c.responseCode != 200) error("HTTP ${c.responseCode}")
            return c.inputStream.use { it.readBytes() }
        } finally {
            c.disconnect()
        }
    }

    companion object {
        const val POLL_MS = 2_000L
    }
}
