package com.huginzain.pruebadespegue

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class FaceFeedTest {
    private fun face(ageS: Double) = FaceFeed.Face("Joaquín", null, ageS, fromDrone = true)

    @Test
    fun `nombre y distancia si el dron ve a alguien y el dato es reciente`() {
        assertEquals("Joaquín\n1.2 m", FaceFeed.label(face(1.0), seesPerson = true, distance = "1.2 m"))
        assertEquals("Joaquín", FaceFeed.label(face(1.0), seesPerson = true, distance = null))
    }

    @Test
    fun `nada si el dron no ve a nadie, si no hay cara o si es vieja`() {
        assertNull(FaceFeed.label(face(1.0), seesPerson = false, distance = "1.2 m"))
        assertNull(FaceFeed.label(null, seesPerson = true, distance = "1.2 m"))
        assertNull(FaceFeed.label(face(6.0), seesPerson = true, distance = "1.2 m"))
    }
}
