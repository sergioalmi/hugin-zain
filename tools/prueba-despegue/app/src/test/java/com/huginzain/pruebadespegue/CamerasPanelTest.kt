package com.huginzain.pruebadespegue

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class CamerasPanelTest {
    @Test
    fun `mosaico para pocas camaras`() {
        assertEquals(1 to 1, CamerasPanel.grid(1))
        assertEquals(2 to 1, CamerasPanel.grid(2))
        assertEquals(2 to 2, CamerasPanel.grid(3))
        assertEquals(2 to 2, CamerasPanel.grid(4))
        assertEquals(3 to 2, CamerasPanel.grid(5))
    }

    @Test
    fun `siempre caben todas`() {
        for (n in 1..16) {
            val (c, r) = CamerasPanel.grid(n)
            assertTrue("n=$n", c * r >= n)
        }
    }
}
