package com.huginzain.pruebadespegue

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class LinkFlapDetectorTest {
    @Test
    fun `sin cortes no avisa`() {
        assertFalse(LinkFlapDetector().isFlapping(0))
    }

    @Test
    fun `dos cortes no avisan y tres si`() {
        val d = LinkFlapDetector()
        d.onLinkLost(0)
        d.onLinkLost(5_000)
        assertFalse(d.isFlapping(6_000))
        d.onLinkLost(10_000)
        assertTrue(d.isFlapping(10_000))
        assertEquals(3, d.recentLosses(10_000))
    }

    @Test
    fun `los cortes de hace mas de 30 s no cuentan`() {
        val d = LinkFlapDetector()
        d.onLinkLost(0)
        d.onLinkLost(1_000)
        d.onLinkLost(2_000)
        assertTrue(d.isFlapping(30_000)) // el de t = 0 aún entra justo en la ventana
        assertFalse(d.isFlapping(30_001))
        assertEquals(0, d.recentLosses(32_001))
    }

    @Test
    fun `el aviso se apaga solo cuando el enlace se estabiliza`() {
        val d = LinkFlapDetector()
        listOf(0L, 6_000, 12_000, 18_000).forEach(d::onLinkLost) // un corte cada 6 s, como el 19/11
        assertTrue(d.isFlapping(20_000))
        assertFalse(d.isFlapping(48_001)) // 30 s sin cortes nuevos tras el de 18 s quedan 0
    }
}
