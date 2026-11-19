package com.huginzain.pruebadespegue

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class TakeoffControllerTest {
    private val ground = Telemetry(isFlying = false, isAutoTakeoff = false, altitudeM = 0.0)
    private val autoTakeoff = Telemetry(isFlying = true, isAutoTakeoff = true, altitudeM = 0.3)
    private val noLink = Telemetry(isFlying = null, isAutoTakeoff = false, altitudeM = null)
    private fun flying(alt: Double?) = Telemetry(isFlying = true, isAutoTakeoff = false, altitudeM = alt)

    /** Lleva el controlador hasta HOLDING en t = 200 ms. */
    private fun holding(): TakeoffController {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        c.tick(autoTakeoff, 100)
        c.tick(flying(0.8), 200)
        assertEquals(Phase.HOLDING, c.phase)
        return c
    }

    /** Lleva el controlador hasta LANDING en t = 300 ms. */
    private fun landing(): TakeoffController {
        val c = holding()
        c.requestLanding()
        assertTrue(c.tick(flying(0.8), 300) is Command.Land)
        return c
    }

    @Test
    fun `sin pulsar nada no hace nada`() {
        val c = TakeoffController()
        assertEquals(Command.None, c.tick(ground, 0))
        assertEquals(Phase.ON_GROUND, c.phase)
    }

    @Test
    fun `flujo normal despega y se queda quieto`() {
        val c = TakeoffController()
        c.requestTakeoff()
        assertEquals(Command.TakeOff, c.tick(ground, 0))
        assertEquals(Command.None, c.tick(ground, 100)) // motores arrancando
        assertEquals(Command.None, c.tick(autoTakeoff, 2_000)) // despegue automático en curso
        assertEquals(Command.Hover, c.tick(flying(0.8), 4_000))
        assertEquals(Phase.HOLDING, c.phase)
        assertEquals(Command.Hover, c.tick(flying(0.9), 60_000)) // mantener no caduca ni exige altura
        assertEquals(Phase.HOLDING, c.phase)
    }

    @Test
    fun `corta el despegue automatico al llegar a 0,5 m`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertEquals(Command.None, c.tick(autoTakeoff.copy(altitudeM = 0.49), 100))
        assertEquals(Phase.TAKING_OFF, c.phase)
        assertEquals(Command.Hover, c.tick(autoTakeoff.copy(altitudeM = 0.5), 200))
        assertEquals(Phase.HOLDING, c.phase)
    }

    @Test
    fun `no corta el despegue si aun no vuela o no hay altura`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertEquals(Command.None, c.tick(Telemetry(false, true, 0.6), 100))
        assertEquals(Command.None, c.tick(autoTakeoff.copy(altitudeM = null), 200))
        assertEquals(Phase.TAKING_OFF, c.phase)
    }

    @Test
    fun `la unica orden de vuelo tras despegar es quedarse quieto`() {
        val c = holding()
        for (alt in listOf(0.0, 0.3, 0.8, 1.0)) assertEquals(Command.Hover, c.tick(flying(alt), 300))
    }

    @Test
    fun `despegar solo vale en tierra`() {
        val c = holding()
        c.requestTakeoff()
        assertEquals(Command.Hover, c.tick(flying(0.8), 300))
    }

    @Test
    fun `aterrizar a peticion y volver a tierra`() {
        val c = landing()
        assertEquals(Phase.LANDING, c.phase)
        assertEquals(Command.None, c.tick(flying(0.5), 400)) // no repite la orden enseguida
        c.tick(ground, 500)
        assertEquals(Phase.ON_GROUND, c.phase)
    }

    @Test
    fun `si el aterrizaje falla se puede pedir otra vez`() {
        val c = landing()
        assertEquals(Command.None, c.tick(flying(0.8), 400)) // la orden falló: sigue volando
        c.requestLanding()
        assertTrue(c.tick(flying(0.8), 500) is Command.Land)
    }

    @Test
    fun `si sigue volando repite el aterrizaje cada 2 s`() {
        val c = landing() // orden en t = 300
        assertEquals(Command.None, c.tick(flying(0.8), 2_300))
        val retry = c.tick(flying(0.8), 2_301)
        assertTrue(retry is Command.Land && retry.reason == "reintento")
        assertEquals(Command.None, c.tick(flying(0.8), 4_301))
        assertTrue(c.tick(flying(0.8), 4_302) is Command.Land)
    }

    private fun landingMode(alt: Double) = flying(alt).copy(isLanding = true)

    @Test
    fun `orden aceptada sin efecto se repite hasta ver el modo de aterrizaje`() {
        val c = landing() // orden en t = 300; el dron sigue en estacionario (visto el 19/11/2026)
        assertTrue(c.tick(flying(0.9), 2_301) is Command.Land)
        assertTrue(c.tick(flying(0.9), 4_302) is Command.Land)
        assertEquals(Command.None, c.tick(landingMode(0.8), 4_400))
        assertEquals(Command.None, c.tick(landingMode(0.5), 60_000)) // aterrizando: no se repite
        c.requestLanding()
        assertEquals(Command.None, c.tick(landingMode(0.4), 60_100)) // ni con el botón
        c.tick(ground, 60_200)
        assertEquals(Phase.ON_GROUND, c.phase)
        assertEquals(Command.None, c.tick(ground, 60_300)) // la petición no queda pendiente
    }

    @Test
    fun `si el piloto cancela el aterrizaje la app pasa a manual y no insiste`() {
        val c = landing()
        c.tick(landingMode(1.0), 400)
        assertEquals(Command.None, c.tick(flying(1.0), 500))
        assertEquals(Phase.MANUAL, c.phase)
        assertEquals(Command.None, c.tick(flying(1.0), 60_000))
        c.requestLanding() // el botón sigue valiendo
        assertTrue(c.tick(flying(1.0), 60_100) is Command.Land)
    }

    @Test
    fun `aterrizaje visto y luego sin enlace sigue en LANDING`() {
        val c = landing()
        c.tick(landingMode(1.0), 400)
        assertEquals(Command.None, c.tick(noLink, 500))
        assertEquals(Phase.LANDING, c.phase)
    }

    @Test
    fun `no despega sin enlace ni si ya vuela y la peticion se descarta`() {
        for (t in listOf(noLink, flying(1.0))) {
            val c = TakeoffController()
            c.requestTakeoff()
            assertEquals(Command.None, c.tick(t, 0))
            assertEquals(Phase.ON_GROUND, c.phase)
            assertEquals(Command.None, c.tick(ground, 100))
        }
    }

    @Test
    fun `despegue sin enlace mas de 1 s aterriza y espera en LANDING hasta ver el suelo`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertEquals(Command.None, c.tick(noLink, 1_000))
        assertTrue(c.tick(noLink, 1_001) is Command.Land)
        assertEquals(Phase.LANDING, c.phase)
        c.tick(ground, 1_100)
        assertEquals(Phase.ON_GROUND, c.phase)
    }

    @Test
    fun `tomar el control aterrizando no cambia la fase y despegando pasa a manual`() {
        val l = landing()
        l.pilotTookControl()
        assertEquals(Phase.LANDING, l.phase)
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        c.pilotTookControl()
        assertEquals(Phase.MANUAL, c.phase)
    }

    @Test
    fun `sin enlace aterrizando no se da por aterrizado y sigue reintentando`() {
        val c = landing()
        assertEquals(Command.None, c.tick(noLink, 400))
        assertEquals(Phase.LANDING, c.phase)
        assertTrue(c.tick(noLink, 2_301) is Command.Land)
        assertEquals(Phase.LANDING, c.phase)
        c.tick(ground, 2_400)
        assertEquals(Phase.ON_GROUND, c.phase)
    }

    @Test
    fun `tras aterrizar pulsar aterrizar no repite la orden`() {
        val c = landing()
        c.requestLanding()
        assertEquals(Command.None, c.tick(ground, 400))
        assertEquals(Phase.ON_GROUND, c.phase)
        assertEquals(Command.None, c.tick(ground, 500)) // la petición no queda pendiente
    }

    @Test
    fun `app reiniciada en vuelo puede aterrizar`() {
        val c = TakeoffController() // empieza en ON_GROUND aunque el dron vuela
        c.requestLanding()
        assertTrue(c.tick(flying(2.0), 0) is Command.Land)
        assertEquals(Phase.LANDING, c.phase)
    }

    @Test
    fun `aterrizar pedido sin enlace queda pendiente hasta saber si vuela`() {
        val c = TakeoffController()
        c.requestLanding()
        assertEquals(Command.None, c.tick(noLink, 0))
        assertTrue(c.tick(flying(2.0), 100) is Command.Land)
    }

    @Test
    fun `aterrizar en tierra no hace nada`() {
        val c = TakeoffController()
        c.requestLanding()
        assertEquals(Command.None, c.tick(ground, 0))
        assertEquals(Phase.ON_GROUND, c.phase)
        assertEquals(Command.None, c.tick(flying(1.0), 100)) // la petición no queda pendiente
    }

    @Test
    fun `aterrizar durante el despegue automatico`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        c.requestLanding()
        assertTrue(c.tick(autoTakeoff, 100) is Command.Land)
    }

    @Test
    fun `manteniendo 1,00 m no aborta y 1,01 m aborta`() {
        val c = holding()
        assertEquals(Command.Hover, c.tick(flying(1.00), 400))
        assertEquals(Phase.HOLDING, c.phase)
        val cmd = c.tick(flying(1.01), 500)
        assertTrue(cmd is Command.Land && cmd.reason.contains("altura"))
        assertEquals(Phase.LANDING, c.phase)
    }

    @Test
    fun `aborta si el despegue automatico pasa del techo`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        val c2 = TakeoffController(takeoverAltitudeM = 9.0) // sin corte, para aislar el techo
        c2.requestTakeoff()
        c2.tick(ground, 0)
        assertEquals(Command.None, c2.tick(autoTakeoff.copy(altitudeM = 1.00), 100))
        val cmd = c2.tick(autoTakeoff.copy(altitudeM = 1.01), 200)
        assertTrue(cmd is Command.Land && cmd.reason.contains("altura"))
    }

    @Test
    fun `si termina el despegue por encima del techo aterriza sin pasar por mantener`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertTrue(c.tick(flying(1.6), 100) is Command.Land)
    }

    @Test
    fun `una altura NaN o infinita cuenta como sin dato`() {
        for (bad in listOf(Double.NaN, Double.POSITIVE_INFINITY, Double.NEGATIVE_INFINITY)) {
            val c = holding()
            assertEquals(Command.Hover, c.tick(flying(bad), 1_200))
            val cmd = c.tick(flying(bad), 1_201)
            assertTrue(cmd is Command.Land && cmd.reason.contains("sin dato"))
        }
    }

    @Test
    fun `tolera huecos de telemetria de hasta 1 s`() {
        val c = holding()
        assertEquals(Command.Hover, c.tick(noLink, 1_200)) // 1000 ms sin dato: sigue quieto
        val cmd = c.tick(noLink, 1_201)
        assertTrue(cmd is Command.Land && cmd.reason.contains("sin dato"))
    }

    @Test
    fun `aborta si el despegue no termina en 15 s`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertEquals(Command.None, c.tick(autoTakeoff, 15_000))
        assertTrue(c.tick(autoTakeoff, 15_001) is Command.Land)
    }

    @Test
    fun `si deja de volar mientras mantiene pasa por aterrizaje a tierra`() {
        val c = holding()
        val cmd = c.tick(ground, 300)
        assertTrue(cmd is Command.Land && cmd.reason.contains("ya no vuela"))
        c.tick(ground, 400)
        assertEquals(Phase.ON_GROUND, c.phase)
    }

    @Test
    fun `si el mando toma el control la app deja de mandar`() {
        val c = holding()
        c.pilotTookControl()
        assertEquals(Phase.MANUAL, c.phase)
        assertEquals(Command.None, c.tick(flying(5.0), 60_000)) // sin abortos: manda el piloto
        assertEquals(Command.None, c.tick(noLink, 60_050))
        assertEquals(Phase.MANUAL, c.phase) // sin enlace no se da por aterrizado
        c.tick(ground, 60_100)
        assertEquals(Phase.ON_GROUND, c.phase)
    }

    @Test
    fun `en manual el boton aterrizar sigue funcionando`() {
        val c = holding()
        c.pilotTookControl()
        c.requestLanding()
        assertTrue(c.tick(flying(0.9), 300) is Command.Land)
    }

    @Test
    fun `tomar el control en tierra no cambia nada`() {
        val c = TakeoffController()
        c.pilotTookControl()
        assertEquals(Phase.ON_GROUND, c.phase)
    }

    @Test
    fun `se puede repetir la prueba tras aterrizar`() {
        val c = landing()
        c.tick(ground, 400)
        c.requestTakeoff()
        assertEquals(Command.TakeOff, c.tick(ground, 500))
        assertEquals(Command.None, c.tick(ground, 1_400)) // el reloj de telemetría se reinicia
    }
}
