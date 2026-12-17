package com.huginzain.pruebadespegue

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.util.Log
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import kotlin.concurrent.thread

/**
 * Última persona reconocida por GestorCamaras (PC), para el recuadro del mando: nombre y foto de su ficha.
 * El PC escucha en su 127.0.0.1:8095; el mando llega por USB con `adb reverse tcp:8095 tcp:8095`
 * (lo lanza GestorCamaras al conectar la cámara del dron). Sin PC, simplemente no hay datos.
 */
class FaceFeed(private val link: MuninLink) {
    data class Face(val name: String, val photo: Bitmap?, val ageS: Double, val fromDrone: Boolean)

    @Volatile var face: Face? = null
        private set
    @Volatile private var running = false

    fun start() {
        if (running) return
        running = true
        thread(isDaemon = true, name = "FaceFeed") {
            var photoFor: String? = null
            var photo: Bitmap? = null
            var failed = false
            while (running) {
                // Sin enrolar en Munin no se le pide nada al PC.
                if (!link.enrolled) { face = null; Thread.sleep(POLL_MS); continue }
                try {
                    val j = JSONObject(get("/dron/cara?id=${link.id}").toString(Charsets.UTF_8))
                    val name = if (j.isNull("nombre")) null else j.getString("nombre")
                    if (name == null) face = null else {
                        if (name != photoFor) {
                            photo = runCatching { get("/dron/cara.jpg?id=${link.id}").let { BitmapFactory.decodeByteArray(it, 0, it.size) } }.getOrNull()
                            photoFor = name
                        }
                        face = Face(name, photo, j.optDouble("hace_s", 99.0), j.optBoolean("dron"))
                    }
                    if (failed) Log.i(PruebaApp.TAG, "Caras del PC: conectado")
                    failed = false
                } catch (e: Exception) {
                    face = null
                    if (!failed) Log.i(PruebaApp.TAG, "Caras del PC: sin conexión (${e.message})")
                    failed = true
                }
                Thread.sleep(POLL_MS)
            }
        }
    }

    fun stop() { running = false }

    private fun get(path: String): ByteArray {
        val c = URL("http://127.0.0.1:$PORT$path").openConnection() as HttpURLConnection
        c.connectTimeout = 800
        c.readTimeout = 800
        try {
            if (c.responseCode != 200) error("HTTP ${c.responseCode}")
            return c.inputStream.use { it.readBytes() }
        } finally {
            c.disconnect()
        }
    }

    companion object {
        const val PORT = 8095
        const val POLL_MS = 1_000L
        /** Más viejo que esto, el nombre ya no se enseña: puede ser otra persona. */
        const val FRESH_S = 5.0

        /** Lo que enseña el recuadro, o null si no hay que enseñarlo. Lógica pura, para los tests. */
        fun label(face: Face?, seesPerson: Boolean, distance: String?): String? {
            if (face == null || !seesPerson || face.ageS > FRESH_S) return null
            return face.name + (distance?.let { "\n$it" } ?: "")
        }
    }
}
