package com.huginzain.pruebadespegue

import android.graphics.Canvas
import android.graphics.ColorFilter
import android.graphics.Paint
import android.graphics.PixelFormat
import android.graphics.drawable.Drawable

/**
 * Escuadras de visor en dos esquinas opuestas (arriba-izquierda y abajo-derecha), la marca de la guía de estilo
 * de Zentinel. Se pone como `foreground` de paneles y tarjetas.
 */
class Brackets(color: Int, private val lengthPx: Float, strokePx: Float) : Drawable() {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = strokePx
        strokeCap = Paint.Cap.SQUARE
        this.color = color
    }

    override fun draw(canvas: Canvas) {
        val b = bounds
        val h = paint.strokeWidth / 2
        val l = b.left + h; val t = b.top + h; val r = b.right - h; val btm = b.bottom - h
        val k = lengthPx
        canvas.drawLines(floatArrayOf(
            l, t + k, l, t, l, t, l + k, t,
            r - k, btm, r, btm, r, btm, r, btm - k,
        ), paint)
    }

    override fun setAlpha(alpha: Int) { paint.alpha = alpha }
    override fun setColorFilter(colorFilter: ColorFilter?) { paint.colorFilter = colorFilter }
    @Deprecated("Deprecated in Java") override fun getOpacity() = PixelFormat.TRANSLUCENT
}
