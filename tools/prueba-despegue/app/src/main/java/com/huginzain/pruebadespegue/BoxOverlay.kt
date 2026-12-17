package com.huginzain.pruebadespegue

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Typeface
import android.view.View
import kotlin.math.max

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
 * Recuadros sobre el vídeo: rojo «Siguiendo» la persona a la que va el dron, verde «Persona» las
 * que ve sin ir a por ellas. Lleva texto para no depender solo del color.
 */
class BoxOverlay(context: Context) : View(context) {
    private var boxes: List<PersonDetector.Box> = emptyList()
    private var following = false
    private var aspect = 16f / 9f
    private val density = resources.displayMetrics.density
    // El borde oscuro hace que el color se vea sobre suelo claro y al sol.
    private val halo = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = 7 * density
        color = Color.argb(170, 0, 0, 0)
    }
    private val line = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeWidth = 3 * density }
    private val tag = Paint(Paint.ANTI_ALIAS_FLAG)
    private val text = Paint(Paint.ANTI_ALIAS_FLAG).apply { textSize = 18 * density; typeface = Typeface.DEFAULT_BOLD }

    fun update(boxes: List<PersonDetector.Box>, following: Boolean, aspect: Float) {
        if (boxes == this.boxes && following == this.following && aspect == this.aspect) return
        this.boxes = boxes
        this.following = following
        this.aspect = aspect
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        val area = videoArea(width.toFloat(), height.toFloat(), aspect)
        for (b in boxes) {
            val target = b.chosen && following
            val l = area.left + b.left * area.width
            val t = area.top + b.top * area.height
            val r = area.left + b.right * area.width
            val bottom = area.top + b.bottom * area.height
            line.color = if (target) RED else GREEN
            canvas.drawRect(l, t, r, bottom, halo)
            canvas.drawRect(l, t, r, bottom, line)
            val label = if (target) "Siguiendo" else "Persona"
            val pad = 6 * density
            val tagH = text.textSize + 2 * pad
            val tagTop = max(t - tagH, area.top) // pegado por fuera arriba; si no cabe, por dentro
            tag.color = line.color
            canvas.drawRect(l, tagTop, l + text.measureText(label) + 2 * pad, tagTop + tagH, tag)
            text.color = if (target) Color.WHITE else Color.BLACK // contraste: blanco sobre rojo, negro sobre verde
            canvas.drawText(label, l + pad, tagTop + pad - text.ascent(), text)
        }
    }

    private companion object {
        val RED = Color.rgb(230, 20, 20)
        val GREEN = Color.rgb(40, 220, 90)
    }
}
