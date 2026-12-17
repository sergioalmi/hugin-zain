package com.huginzain.pruebadespegue

/**
 * Detecta un enlace con el dron que se corta una y otra vez. Es lo que pasa cuando DJI Fly está
 * abierto en segundo plano (medido el 19/11 y el 03/12/2026); Android 10 no deja ver si otra app
 * está abierta, así que se detecta por el síntoma.
 */
class LinkFlapDetector(private val windowMs: Long = 30_000, private val threshold: Int = 3) {
    private val losses = ArrayDeque<Long>()

    /** El enlace con el controlador de vuelo acaba de pasar de SÍ a NO. */
    fun onLinkLost(nowMs: Long) {
        losses.addLast(nowMs)
    }

    /** Cortes en los últimos [windowMs]. */
    fun recentLosses(nowMs: Long): Int {
        while (losses.isNotEmpty() && nowMs - losses.first() > windowMs) losses.removeFirst()
        return losses.size
    }

    fun isFlapping(nowMs: Long) = recentLosses(nowMs) >= threshold
}
