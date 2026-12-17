package com.huginzain.pruebadespegue

import org.junit.Assert.assertEquals
import org.junit.Test

class BoxOverlayTest {
    @Test
    fun `vista mas ancha que el video deja bandas a los lados`() {
        // Pantalla del RC Pro sin barra de estado: el vídeo se vio de x = 89 a 1831 (captura del 10/12/2026).
        val a = videoArea(1920f, 980f, 16f / 9f)
        assertEquals(88.9f, a.left, 0.1f)
        assertEquals(0f, a.top, 0f)
        assertEquals(1742.2f, a.width, 0.1f)
        assertEquals(980f, a.height, 0f)
    }

    @Test
    fun `vista mas alta que el video deja bandas arriba y abajo`() {
        val a = videoArea(1000f, 1000f, 2f)
        assertEquals(VideoArea(0f, 250f, 1000f, 500f), a)
    }

    @Test
    fun `misma proporcion ocupa toda la vista`() {
        assertEquals(VideoArea(0f, 0f, 1600f, 900f), videoArea(1600f, 900f, 16f / 9f))
    }
}
