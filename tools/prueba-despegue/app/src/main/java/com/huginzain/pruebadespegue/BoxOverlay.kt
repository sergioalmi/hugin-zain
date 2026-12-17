package com.huginzain.pruebadespegue

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Typeface
import android.view.View
import androidx.core.content.res.ResourcesCompat
import kotlin.math.max
import kotlin.math.min

/** Zona en píxeles donde se ve el vídeo dentro de la vista. */
data class VideoArea(val left: Float, val top: Float, val width: Float, val height: Float)

/** El vídeo se pinta con CENTER_INSIDE: entero, centrado y con bandas negras donde sobra vista. */
fun videoArea(viewW: Float, viewH: Float, aspect: Float): VideoArea =
    if (viewW / viewH > aspect) {
        VideoArea((viewW - viewH * aspect) / 2, 0f, viewH * aspect, viewH)
    } else {
        VideoArea(0f, (viewH - viewW / aspect) / 2, viewW, viewW / aspect)
    }

/**
 * Objetivos sobre el vídeo, estilo «sala de control» (igual que Zentinel Cámara): línea fina con halo, escuadras
 * en las esquinas y una placa oscura con su número y su etiqueta en la tipografía de marca. Cian «PERSONA» las
 * que ve; rojo «OBJETIVO» la persona a la que va el dron. Siempre con texto, no solo color.
 */
class BoxOverlay(context: Context) : View(context) {
    private var boxes: List<PersonDetector.Box> = emptyList()
    private var following = false
    private var aspect = 16f / 9f
    private val density = resources.displayMetrics.density
    private val display: Typeface = runCatching { ResourcesCompat.getFont(context, R.font.michroma) }.getOrNull() ?: Typeface.DEFAULT_BOLD
    // El halo oscuro hace que la línea fina se vea sobre suelo claro y al sol.
    private val halo = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 4 * density
        color = Color.argb(140, 0, 0, 0)
    }
    private val line = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeWidth = 1.25f * density }
    private val bracket = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 3 * density
        strokeCap = Paint.Cap.SQUARE
    }
    private val plate = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.argb(200, 7, 9, 11) }
    private val bar = Paint(Paint.ANTI_ALIAS_FLAG)
    private val label = Paint(Paint.ANTI_ALIAS_FLAG).apply { textSize = 12 * density; typeface = display; color = Color.WHITE }
    private val index = Paint(Paint.ANTI_ALIAS_FLAG).apply { textSize = 12 * density; typeface = Typeface.create("sans-serif-condensed", Typeface.BOLD) }

    fun update(boxes: List<PersonDetector.Box>, following: Boolean, aspect: Float) {
        if (boxes == this.boxes && following == this.following && aspect == this.aspect) return
        this.boxes = boxes
        this.following = following
        this.aspect = aspect
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        val area = videoArea(width.toFloat(), height.toFloat(), aspect)
        boxes.forEachIndexed { i, b ->
            val target = b.chosen && following
            val color = if (target) RED else ACCENT
            val l = area.left + b.left * area.width
            val t = area.top + b.top * area.height
            val r = area.left + b.right * area.width
            val bottom = area.top + b.bottom * area.height
            // recuadro fino (con halo) y escuadras gruesas en las cuatro esquinas
            line.color = Color.argb(if (target) 230 else 150, Color.red(color), Color.green(color), Color.blue(color))
            canvas.drawRect(l, t, r, bottom, halo)
            canvas.drawRect(l, t, r, bottom, line)
            bracket.color = color
            val k = max(10 * density, min(r - l, bottom - t) * 0.18f)
            canvas.drawLines(floatArrayOf(
                l, t + k, l, t, l, t, l + k, t,
                r - k, t, r, t, r, t, r, t + k,
                r, bottom - k, r, bottom, r, bottom, r - k, bottom,
                l + k, bottom, l, bottom, l, bottom, l, bottom - k,
            ), bracket)
            // placa: raya de color, número del objetivo y etiqueta (como las tarjetas de la guía de estilo)
            val num = "%02d".format(i + 1)
            val word = if (target) "OBJETIVO" else "PERSONA"
            val pad = 6 * density
            val gap = 8 * density
            val barW = 2 * density
            index.color = if (target) Color.WHITE else ACCENT_HI
            val w = barW + pad + index.measureText(num) + gap + label.measureText(word) + pad
            val h = label.textSize + 2 * pad
            val top = max(t - h - 3 * density, area.top) // encima del recuadro; si no cabe, por dentro
            plate.color = if (target) Color.argb(230, 200, 36, 44) else Color.argb(200, 7, 9, 11)
            canvas.drawRect(l, top, l + w, top + h, plate)
            bar.color = color
            if (!target) canvas.drawRect(l, top, l + barW, top + h, bar)
            val base = top + pad - label.ascent()
            canvas.drawText(num, l + barW + pad, base, index)
            canvas.drawText(word, l + barW + pad + index.measureText(num) + gap, base, label)
        }
    }

    private companion object {
        val ACCENT = Color.rgb(34, 184, 207)    // #22B8CF
        val ACCENT_HI = Color.rgb(103, 216, 232) // #67D8E8
        val RED = Color.rgb(255, 110, 110)       // #FF6E6E alarma sobre oscuro (la placa va en #C8242C)
    }
}
