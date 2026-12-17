package com.huginzain.pruebadespegue

import android.content.Context
import android.graphics.BitmapFactory
import android.graphics.Color
import android.os.Handler
import android.os.Looper
import android.util.Log
import android.util.TypedValue
import android.view.GestureDetector
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.TextView
import org.json.JSONArray
import java.net.HttpURLConnection
import java.net.URL
import kotlin.concurrent.thread
import kotlin.math.ceil
import kotlin.math.sqrt

/**
 * Pestaña «Cámaras»: las cámaras de vigilancia de GestorCamaras (PC) en mosaico, a pantalla partida.
 * Doble toque en una: la amplía; otro doble toque: vuelve al mosaico. Solo pide imágenes mientras se ve.
 * Llega al PC por USB (`adb reverse tcp:8095 tcp:8095`, lo lanza GestorCamaras).
 */
class CamerasPanel(
    context: Context,
    private val link: MuninLink,
    private val tileBackground: () -> android.graphics.drawable.Drawable,
) : FrameLayout(context) {
    private class Tile(val view: FrameLayout, val image: ImageView, val label: TextView)

    private val main = Handler(Looper.getMainLooper())
    private val tiles = mutableListOf<Tile>()
    private var names = emptyList<String>()
    private var zoomed = -1
    /** Ampliada: la actividad le da toda la pantalla al panel; sin ampliar, vuelve a su hueco. */
    var onZoom: (Boolean) -> Unit = {}
    @Volatile private var running = false
    private val brand = androidx.core.content.res.ResourcesCompat.getFont(context, R.font.michroma)
    private val message = TextView(context).apply {
        setTextColor(Color.WHITE)
        setTextSize(TypedValue.COMPLEX_UNIT_SP, 14f)
        typeface = brand
        gravity = Gravity.CENTER
        text = "Conectando con las cámaras del PC…"
    }

    init {
        visibility = View.GONE
        setBackgroundColor(Color.argb(240, 8, 10, 12)) // tapa el vídeo del dron: es otra pantalla
        addView(message, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT))
    }

    fun show(on: Boolean) {
        visibility = if (on) View.VISIBLE else View.GONE
        if (on && !running) start() else if (!on) running = false
    }

    val isOpen get() = visibility == View.VISIBLE

    private fun start() {
        running = true
        thread(isDaemon = true, name = "CamerasPanel") {
            var lastList = 0L
            while (running) {
                if (!link.enrolled) {
                    main.post {
                        if (names.isNotEmpty()) rebuild(emptyList())
                        message.text = "Este mando no está enrolado en Zentinel Cámara.\nMenú → Zentinel Cámara → Enrolar"
                    }
                    Thread.sleep(1_000)
                    continue
                }
                try {
                    val now = System.currentTimeMillis()
                    if (now - lastList > LIST_MS || names.isEmpty()) {
                        val arr = JSONArray(get("/camaras?id=${link.id}").toString(Charsets.UTF_8))
                        val list = (0 until arr.length()).map { arr.getJSONObject(it).getString("nombre") }
                        lastList = now
                        if (list != names) main.post { rebuild(list) }
                    }
                    for (i in names.indices) {
                        if (!running) break
                        if (zoomed >= 0 && i != zoomed) continue
                        val bytes = runCatching { get("/camara/$i.jpg?id=${link.id}" + if (zoomed == i) "&grande" else "") }.getOrNull() ?: continue
                        val bmp = BitmapFactory.decodeByteArray(bytes, 0, bytes.size) ?: continue
                        main.post { tiles.getOrNull(i)?.image?.setImageBitmap(bmp) }
                    }
                } catch (e: Exception) {
                    main.post { if (names.isEmpty()) message.text = "Sin conexión con Zentinel Cámara (PC).\n¿Está abierto y el mando conectado por USB?" }
                    Log.i(PruebaApp.TAG, "Cámaras del PC: ${e.message}")
                    Thread.sleep(1_000)
                }
                Thread.sleep(FRAME_MS)
            }
        }
    }

    private fun rebuild(list: List<String>) {
        names = list
        if (zoomed >= 0) onZoom(false)
        zoomed = -1
        tiles.forEach { removeView(it.view) }
        tiles.clear()
        message.visibility = if (list.isEmpty()) View.VISIBLE else View.GONE
        if (list.isEmpty()) message.text = "Zentinel Cámara no tiene cámaras de vigilancia"
        list.forEachIndexed { i, name ->
            val image = ImageView(context).apply { scaleType = ImageView.ScaleType.FIT_CENTER }
            val label = TextView(context).apply {
                text = name.uppercase()
                setTextColor(Color.WHITE)
                setTextSize(TypedValue.COMPLEX_UNIT_SP, 11f); typeface = brand
                letterSpacing = 0.08f
                setPadding(dp(10), dp(4), dp(10), dp(4))
                setBackgroundColor(Color.argb(170, 0, 0, 0))
            }
            val tile = FrameLayout(context).apply {
                background = tileBackground()
                foreground = Brackets(Color.rgb(34, 184, 207), 14 * resources.displayMetrics.density, 2 * resources.displayMetrics.density)
                setPadding(dp(2), dp(2), dp(2), dp(2))
                addView(image, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT))
                addView(label, LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT, Gravity.TOP or Gravity.START))
                val gestures = GestureDetector(context, object : GestureDetector.SimpleOnGestureListener() {
                    override fun onDown(e: MotionEvent) = true
                    override fun onDoubleTap(e: MotionEvent): Boolean {
                        zoomed = if (zoomed == i) -1 else i
                        onZoom(zoomed >= 0)
                        layoutTiles()
                        return true
                    }
                })
                setOnTouchListener { _, ev -> gestures.onTouchEvent(ev) }
            }
            tiles += Tile(tile, image, label)
            addView(tile)
        }
        layoutTiles()
    }

    /** Mosaico de columnas × filas que llena el panel; con una ampliada, solo esa y a todo el panel. */
    private fun layoutTiles() {
        val w = width
        val h = height
        if (w == 0 || h == 0) { post { layoutTiles() }; return }
        val gap = dp(6)
        val shown = if (zoomed >= 0) listOf(zoomed) else tiles.indices.toList()
        val (cols, rows) = grid(shown.size)
        val tw = (w - gap * (cols - 1)) / cols
        val th = (h - gap * (rows - 1)) / rows
        tiles.forEachIndexed { i, t ->
            val k = shown.indexOf(i)
            t.view.visibility = if (k < 0) View.GONE else View.VISIBLE
            if (k >= 0) {
                t.view.layoutParams = LayoutParams(tw, th).apply {
                    leftMargin = (k % cols) * (tw + gap)
                    topMargin = (k / cols) * (th + gap)
                }
            }
        }
        requestLayout()
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        if (tiles.isNotEmpty()) post { layoutTiles() }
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

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    companion object {
        const val FRAME_MS = 200L   // ~4 imágenes/s por cámara: basta para vigilar y no carga el USB
        const val LIST_MS = 5_000L

        /** Columnas y filas para n cámaras en pantalla apaisada: 1→1×1, 2→2×1, 3-4→2×2, 5-6→3×2… */
        fun grid(n: Int): Pair<Int, Int> {
            if (n <= 1) return 1 to 1
            if (n == 2) return 2 to 1
            val cols = ceil(sqrt(n.toDouble())).toInt()
            val rows = ceil(n / cols.toDouble()).toInt()
            return cols to rows
        }
    }
}
