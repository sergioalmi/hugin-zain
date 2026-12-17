package com.huginzain.pruebadespegue

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import kotlin.math.abs

class TakeoffControllerTest {
    private val ground = Telemetry(isFlying = false, isAutoTakeoff = false, altitudeM = 0.0)
    private val autoTakeoff = Telemetry(isFlying = true, isAutoTakeoff = true, altitudeM = 0.3)
    private val noLink = Telemetry(isFlying = null, isAutoTakeoff = false, altitudeM = null)
    private fun flying(alt: Double?) = Telemetry(isFlying = true, isAutoTakeoff = false, altitudeM = alt)
    private fun person(x: Double) = flying(1.3).copy(personOffsetX = x) // x: -1 izquierda, +1 derecha
    private val still = Command.Hover(0.0)
    private fun climbing(alt: Double) = autoTakeoff.copy(altitudeM = alt)

    /** Sin suavizado ni límites de aceleración ni mediana: para comprobar a qué velocidad quiere ir. */
    private fun instant() = TakeoffController(
        offsetSmoothing = 1.0,
        yawAccelDps2 = 1e9,
        forwardAccelMps2 = 1e9,
        frontWindowMs = 0,
    )

    /** Lleva el controlador hasta HOLDING en t = 200 ms. */
    private fun holding(c: TakeoffController = TakeoffController()): TakeoffController {
        c.requestTakeoff()
        c.tick(ground, 0)
        c.tick(autoTakeoff, 100)
        c.tick(flying(1.3), 200)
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
        assertEquals(still, c.tick(flying(0.8), 4_000))
        assertEquals(Phase.HOLDING, c.phase)
        assertEquals(still, c.tick(flying(0.8), 600_000)) // sin persona, esperar no caduca
        assertEquals(Phase.HOLDING, c.phase)
    }

    @Test
    fun `a 1,1 m corta la subida aterrizando, cancela ese aterrizaje y toma los joysticks`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertEquals(Command.None, c.tick(climbing(1.09), 100))
        assertEquals(Command.CutTakeoff, c.tick(climbing(1.1), 200))
        assertEquals(Command.None, c.tick(climbing(1.2), 300)) // aún no obedece: no se repite a 10 Hz
        assertEquals(Command.None, c.tick(climbing(1.3), 699))
        assertEquals(Command.CutTakeoff, c.tick(climbing(1.3), 700)) // sí cada 0,5 s
        assertEquals(Command.CancelLanding, c.tick(landingMode(1.3), 800)) // en cuanto empieza a bajar
        assertEquals(Command.None, c.tick(landingMode(1.2), 900))
        assertEquals(Command.CancelLanding, c.tick(landingMode(1.2), 1_300))
        assertEquals(Phase.TAKING_OFF, c.phase) // el corte no es el aterrizaje final
        assertEquals(still, c.tick(flying(1.2), 1_400)) // se queda donde lo deja el corte
        assertEquals(Phase.HOLDING, c.phase)
    }

    @Test
    fun `si no se puede cancelar el corte y el dron llega al suelo vuelve a tierra`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertEquals(Command.CutTakeoff, c.tick(climbing(1.1), 100))
        assertEquals(Command.CancelLanding, c.tick(landingMode(1.2), 200))
        assertEquals(Command.None, c.tick(ground, 300))
        assertEquals(Phase.ON_GROUND, c.phase)
        c.requestTakeoff() // y el siguiente despegue empieza de cero
        assertEquals(Command.TakeOff, c.tick(ground, 400))
        assertEquals(Command.None, c.tick(ground, 450)) // motores arrancando: no se da por aterrizado
        assertEquals(Phase.TAKING_OFF, c.phase)
        assertEquals(Command.CutTakeoff, c.tick(climbing(1.1), 500)) // sin esperar los 0,5 s del anterior
        assertEquals(Command.CancelLanding, c.tick(landingMode(1.2), 550))
    }

    @Test
    fun `un aterrizaje que no es el corte no se cancela`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertEquals(Command.None, c.tick(landingMode(0.4), 100)) // p. ej. el piloto con el mando
        assertEquals(Phase.TAKING_OFF, c.phase)
        val l = landing() // ni el aterrizaje de verdad
        assertEquals(Command.None, l.tick(landingMode(0.8), 400))
        assertEquals(Phase.LANDING, l.phase)
    }

    @Test
    fun `si tras cortar pasa del techo aterriza del todo y ya no cancela`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertEquals(Command.CutTakeoff, c.tick(climbing(1.1), 100))
        assertTrue(c.tick(climbing(1.81), 200) is Command.Land)
        assertEquals(Command.None, c.tick(landingMode(1.9), 300))
        assertEquals(Phase.LANDING, c.phase)
    }

    @Test
    fun `si el despegue acaba solo por debajo del corte no ordena nada mas`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertEquals(Command.None, c.tick(climbing(1.0), 100))
        assertEquals(still, c.tick(flying(1.0), 200))
        assertEquals(Phase.HOLDING, c.phase)
    }

    @Test
    fun `se mantiene en la altura del despegue, a 0,2 m s como mucho`() {
        val c = holding() // entra a 1,3 m: objetivo 1,3 m
        assertEquals(1.3, c.targetAltitudeM!!, 1e-9)
        for (alt in listOf(1.3, 1.26, 1.34)) assertEquals(still, c.tick(flying(alt), 300)) // margen de 5 cm
        assertEquals(0.1, (c.tick(flying(1.2), 400) as Command.Hover).verticalMps, 1e-9) // sube lo que falta
        assertEquals(0.2, (c.tick(flying(0.6), 500) as Command.Hover).verticalMps, 1e-9) // nunca más de 0,2 m/s
        assertEquals(-0.1, (c.tick(flying(1.4), 600) as Command.Hover).verticalMps, 1e-9)
        assertEquals(-0.2, (c.tick(flying(1.5), 700) as Command.Hover).verticalMps, 1e-9)
        assertEquals(still, c.tick(flying(null), 800)) // sin dato de altura no se mueve
    }

    @Test
    fun `sin persona espera quieto y sin girar todo el tiempo que haga falta`() {
        val c = holding()
        assertEquals(still, c.tick(flying(1.3), 600_000))
        assertEquals(Phase.HOLDING, c.phase)
    }

    private fun yaw(c: TakeoffController, t: Telemetry, ms: Long = 300) = (c.tick(t, ms) as Command.Hover).yawDps
    private fun gimbalDps(c: TakeoffController, t: Telemetry, ms: Long = 300) =
        (c.tick(t, ms) as Command.Hover).gimbalYawDps

    @Test
    fun `gira hacia la persona, mas rapido cuanto mas lejos, y no aterriza`() {
        val c = holding(instant())
        // Desvío 0,5 = 17,5° (medio campo de 35°); fuera de los 3° centrales, 1 °/s por grado.
        assertEquals(14.5, yaw(c, person(0.5), 300), 1e-9) // a la derecha: gira a la derecha
        assertEquals(-14.5, yaw(c, person(-0.5), 400), 1e-9)
        assertEquals(32.0, yaw(c, person(1.0), 500), 1e-9)
        assertEquals(14.5, yaw(c, person(0.5), 600_000), 1e-9) // la sigue sin límite de tiempo
        assertEquals(Phase.HOLDING, c.phase)
    }

    @Test
    fun `el giro del dron cuenta lo que ya ha girado el gimbal y tiene tope de 60 grados s`() {
        val c = holding(instant())
        assertEquals(17.0, yaw(c, person(0.0).copy(gimbalYawDeg = 20.0), 300), 1e-9) // centrada, gimbal a 20°
        assertEquals(50.0, yaw(c, person(1.0).copy(gimbalYawDeg = 18.0), 400), 1e-9) // 53°
        val fast = holding(TakeoffController(offsetSmoothing = 1.0, yawAccelDps2 = 1e9, bodyYawGain = 2.0))
        assertEquals(60.0, yaw(fast, person(1.0).copy(gimbalYawDeg = 18.0), 300), 1e-9) // tope
        assertEquals(0.0, yaw(c, person(0.2).copy(gimbalYawDeg = -7.0), 500), 1e-9) // 7 - 7 = 0
    }

    @Test
    fun `con la persona centrada no gira`() {
        val c = holding(instant())
        for (x in listOf(0.0, 0.08, -0.08)) assertEquals(still, c.tick(person(x), 300)) // ±2,8°
        assertEquals(0.5, yaw(c, person(0.1), 400), 1e-9) // 3,5° → 0,5 °/s: sin escalón al salir
    }

    @Test
    fun `si deja de ver a la persona deja de girar`() {
        val c = holding(instant())
        assertEquals(25.0, yaw(c, person(0.8), 300), 1e-9)
        assertEquals(still, c.tick(flying(1.3), 400))
    }

    @Test
    fun `un desvio fuera de rango se recorta y uno no finito se ignora`() {
        val c = holding(instant())
        assertEquals(32.0, yaw(c, person(7.0), 300), 1e-9)
        assertEquals(-32.0, yaw(c, person(-7.0), 400), 1e-9)
        for (bad in listOf(Double.NaN, Double.POSITIVE_INFINITY, Double.NEGATIVE_INFINITY)) {
            assertEquals(still, c.tick(person(bad), 500))
        }
    }

    @Test
    fun `gira y baja a la vez si hace falta`() {
        val c = holding(instant())
        val cmd = c.tick(person(0.5).copy(altitudeM = 1.5), 300) as Command.Hover
        assertEquals(-0.2, cmd.verticalMps, 1e-9)
        assertEquals(14.5, cmd.yawDps, 1e-9)
    }

    @Test
    fun `el giro acelera poco a poco y frena el doble de rapido`() {
        val c = holding() // 150 °/s²: 15 °/s por ciclo de 0,1 s; quiere 32 °/s
        assertEquals(15.0, yaw(c, person(1.0), 300), 1e-9)
        assertEquals(30.0, yaw(c, person(1.0), 400), 1e-9)
        assertEquals(0.0, yaw(c, flying(1.3), 500), 1e-9) // sin persona: 30 → 0 (frena 30 por ciclo)
    }

    @Test
    fun `el desvio se suaviza a medias en cada imagen`() {
        val c = TakeoffController(yawAccelDps2 = 1e9)
        holding(c)
        c.tick(person(1.0), 300) // suavizado empieza en 1,0
        assertEquals(14.5, yaw(c, person(0.0), 400), 1e-9) // 0,5 → 17,5° → 14,5 °/s, no 0
    }

    @Test
    fun `el gimbal centra a la persona en la imagen y vuelve al centro sin ella`() {
        val c = holding(instant())
        assertEquals(22.5, gimbalDps(c, person(0.5).copy(gimbalYawDeg = 0.0), 300), 1e-9) // 17,5° → tope +15° × 1,5
        assertEquals(-15.0, gimbalDps(c, person(-1.0).copy(gimbalYawDeg = 0.0), 400), 1e-9) // hacia -10°, su tope
        assertEquals(0.0, gimbalDps(c, flying(1.3).copy(gimbalYawDeg = 10.0), 500), 1e-9) // la acaba de perder: espera
        assertEquals(-15.0, gimbalDps(c, flying(1.3).copy(gimbalYawDeg = 10.0), 1_401), 1e-9) // 1 s sin ella: vuelve
        assertEquals(0.0, gimbalDps(c, person(0.5), 1_500), 1e-9) // sin dato del gimbal no lo mueve
    }

    @Test
    fun `el gimbal no pasa de 15 grados y entonces gira el dron`() {
        val c = holding(instant())
        val atRight = person(0.5).copy(gimbalYawDeg = 15.0)
        assertEquals(0.0, gimbalDps(c, atRight, 300), 1e-9)
        assertEquals(29.5, yaw(c, atRight, 400), 1e-9) // 32,5° → 29,5 °/s
        assertTrue(gimbalDps(c, person(-0.5).copy(gimbalYawDeg = 15.0), 500) < 0) // hacia dentro sí
    }

    @Test
    fun `fuera de HOLDING el gimbal no se mueve`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertEquals(Command.None, c.tick(climbing(0.6).copy(personOffsetX = 0.8, gimbalYawDeg = 5.0), 100))
    }

    @Test
    fun `cada deteccion se usa una vez aunque el desvio se repita`() {
        val c = holding(instant())
        val first = person(0.5).copy(gimbalYawDeg = 0.0, personSampleId = 1)
        assertEquals(22.5, gimbalDps(c, first, 300), 1e-9) // va hacia 17,5°, recortado a +15°
        // Misma imagen, el gimbal ya ha girado 10°: le quedan 5°, no vuelve a sumar 17,5°.
        assertEquals(7.5, gimbalDps(c, first.copy(gimbalYawDeg = 10.0), 400), 1e-9)
        assertEquals(14.5, yaw(c, first.copy(gimbalYawDeg = 10.0), 500), 1e-9) // el dron tampoco
        // Imagen nueva con la persona ya centrada: el objetivo pasa a ser donde mira el gimbal.
        assertEquals(0.0, gimbalDps(c, person(0.0).copy(gimbalYawDeg = 10.0, personSampleId = 2), 600), 1e-9)
    }

    @Test
    fun `el gimbal tampoco pasa de -10 grados`() {
        val c = holding(instant())
        assertEquals(0.0, gimbalDps(c, person(-0.5).copy(gimbalYawDeg = -10.0), 300), 1e-9)
    }

    @Test
    fun `al cambiar de sentido frena el doble y luego acelera`() {
        val c = holding(TakeoffController(frontWindowMs = 0, maxApproachMps = 0.2)) // 0,08 m/s por ciclo; frenar 0,16
        for (ms in 300L..700L step 100) c.tick(at(3.0), ms) // ya va a 0,2 m/s hacia la persona
        assertEquals(0.2, (c.tick(at(3.0), 800) as Command.Hover).forwardMps, 1e-9)
        // De golpe la tiene a 0,4 m: frena 0,16 por ciclo hasta 0 y solo entonces retrocede.
        assertEquals(0.04, (c.tick(at(0.4), 900) as Command.Hover).forwardMps, 1e-9)
        assertEquals(-0.06, (c.tick(at(0.4), 1_000) as Command.Hover).forwardMps, 1e-9) // 0,04 a 0 y 3/4 de ciclo de 0,08
        assertEquals(-0.14, (c.tick(at(0.4), 1_100) as Command.Hover).forwardMps, 1e-9)
    }

    @Test
    fun `en ATTI no avanza ni retrocede`() {
        val c = holding(instant())
        assertEquals(0.0, forward(c, at(0.4).copy(isAtti = true)), 0.0)
        assertEquals(0.0, forward(c, at(3.0).copy(isAtti = true)), 0.0)
        assertEquals(-0.4, forward(c, at(0.4)), 1e-9) // al recuperar el posicionamiento, sí
    }

    @Test
    fun `medio segundo en ATTI siguiendo aterriza`() {
        // 10/12/2026 (16:31:34): retrocediendo perdió el posicionamiento y derivó 2,5 m hacia atrás.
        val c = holding(instant())
        val atti = at(1.0).copy(isAtti = true)
        assertTrue(c.tick(atti, 300) is Command.Hover)
        assertTrue(c.tick(atti, 700) is Command.Hover) // 0,4 s: aún no
        assertTrue(c.tick(atti, 800) is Command.Land) // justo 0,5 s
        assertEquals(Phase.LANDING, c.phase)
    }

    @Test
    fun `un ATTI breve que se recupera no aterriza y vuelve a contar desde cero`() {
        val c = holding(instant())
        val atti = at(1.0).copy(isAtti = true)
        c.tick(atti, 300)
        c.tick(atti, 700)
        assertTrue(c.tick(at(1.0), 750) is Command.Hover) // recuperado
        assertTrue(c.tick(atti, 800) is Command.Hover)
        assertTrue(c.tick(atti, 1_200) is Command.Hover) // 0,4 s desde 800
        assertTrue(c.tick(atti, 1_300) is Command.Land)
    }

    @Test
    fun `ATTI durante el despegue automatico no aterriza`() {
        // Pasó en los vuelos del 03/12/2026 (17:04:36) y se recuperó solo.
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        for (ms in 100L..2_000L step 100) assertEquals(Command.None, c.tick(climbing(0.6).copy(isAtti = true), ms))
        assertEquals(Phase.TAKING_OFF, c.phase)
    }

    @Test
    fun `nada a la vista tras algo cerca vale como cerca solo 2 s`() {
        val c = holding(instant())
        assertEquals(-0.4, (c.tick(at(0.3), 300) as Command.Hover).forwardMps, 1e-9)
        assertEquals(-0.4, (c.tick(at(60.0), 2_300) as Command.Hover).forwardMps, 1e-9) // justo 2 s
        assertEquals(0.0, (c.tick(at(60.0), 2_400) as Command.Hover).forwardMps, 0.0) // ya no
    }

    @Test
    fun `pickPerson sigue a la misma persona y si no a la de mayor puntuacion`() {
        val people = listOf(-0.7 to 0.9f, 0.75 to 0.6f)
        assertEquals(0.75 to 0.6f, pickPerson(people, 0.7, 100)) // seguía a la de la derecha
        assertEquals(-0.7 to 0.9f, pickPerson(people, 0.7, 2_000)) // hace mucho: la más clara
        assertEquals(-0.7 to 0.9f, pickPerson(people, 0.0, -1)) // nunca vista
        assertEquals(null, pickPerson(listOf(0.1 to 0.4f), 0.0, 2_000)) // 40 %: no aparece
        assertEquals(0.1 to 0.4f, pickPerson(listOf(0.1 to 0.4f), 0.0, 500)) // pero se sigue
        assertEquals(null, pickPerson(emptyList(), 0.0, 100))
        // Si la seguida desaparece, no se engancha a otra al otro lado aunque pase del 30 %.
        assertEquals(null, pickPerson(listOf(0.6 to 0.35f), -0.9, 100))
        assertEquals(null, pickPerson(listOf(0.6 to 0.95f), -0.9, 100))
        assertEquals(0.6 to 0.95f, pickPerson(listOf(0.6 to 0.95f), -0.9, 1_000)) // pasado 1 s, sí
    }

    @Test
    fun `la persona no hace nada en tierra, despegando, aterrizando ni en manual`() {
        val g = TakeoffController()
        assertEquals(Command.None, g.tick(ground.copy(personOffsetX = 0.9), 0))
        g.requestTakeoff()
        g.tick(ground, 100)
        assertEquals(Command.None, g.tick(climbing(0.6).copy(personOffsetX = 0.9), 200))
        val l = landing()
        assertEquals(Command.None, l.tick(person(0.9), 400))
        val m = holding()
        m.pilotTookControl()
        assertEquals(Command.None, m.tick(person(0.9), 1_000))
        assertEquals(Phase.MANUAL, m.phase)
    }

    @Test
    fun `los abortos siguen valiendo mientras sigue a la persona`() {
        val high = holding()
        assertTrue(high.tick(person(0.5).copy(altitudeM = 1.81), 300) is Command.Land)
        val noData = holding()
        noData.tick(person(0.5), 300)
        assertTrue(noData.tick(person(0.5).copy(altitudeM = null), 1_301) is Command.Land)
        val button = holding()
        button.requestLanding()
        assertTrue(button.tick(person(0.5), 300) is Command.Land)
    }

    @Test
    fun `despegue rechazado en el suelo vuelve a tierra y deja despegar otra vez`() {
        val c = TakeoffController()
        c.requestTakeoff()
        assertEquals(Command.TakeOff, c.tick(ground, 0))
        c.takeoffRejected()
        assertEquals(Command.None, c.tick(ground, 100)) // sin esperar 15 s ni ordenar aterrizar
        assertEquals(Phase.ON_GROUND, c.phase)
        c.requestTakeoff()
        assertEquals(Command.TakeOff, c.tick(ground, 200))
        assertEquals(Command.None, c.tick(ground, 300)) // el rechazo anterior no se arrastra
        assertEquals(Phase.TAKING_OFF, c.phase)
    }

    @Test
    fun `despegue rechazado sin enlace espera a saber si vuela`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        c.takeoffRejected()
        assertEquals(Command.None, c.tick(noLink, 100))
        assertEquals(Phase.TAKING_OFF, c.phase)
        c.tick(ground, 200)
        assertEquals(Phase.ON_GROUND, c.phase)
    }

    @Test
    fun `si pese al rechazo el dron vuela sigue el flujo normal con sus abortos`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        c.takeoffRejected()
        assertEquals(Command.None, c.tick(autoTakeoff, 100))
        assertEquals(Phase.TAKING_OFF, c.phase)
        assertEquals(still, c.tick(flying(1.3), 200))
        assertTrue(c.tick(flying(2.1), 300) is Command.Land)
    }

    @Test
    fun `un rechazo fuera del despegue se ignora`() {
        val g = TakeoffController()
        g.takeoffRejected()
        g.requestTakeoff()
        assertEquals(Command.TakeOff, g.tick(ground, 0))
        assertEquals(Command.None, g.tick(ground, 100))
        assertEquals(Phase.TAKING_OFF, g.phase)
        val h = holding()
        h.takeoffRejected()
        assertEquals(still, h.tick(flying(1.3), 300))
        assertEquals(Phase.HOLDING, h.phase)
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
    fun `en vertical nunca pasa de 0,2 m s y nunca sube por encima del objetivo`() {
        val c = holding()
        for (alt in listOf(0.0, 0.5, 0.8, 1.2, 1.3, 1.4, 1.5)) {
            val v = (c.tick(flying(alt), 300) as Command.Hover).verticalMps
            assertTrue("a $alt m ordena $v", abs(v) <= 0.2 + 1e-9 && (alt < 1.3 || v <= 0.0))
        }
    }

    @Test
    fun `despegar solo vale en tierra`() {
        val c = holding()
        c.requestTakeoff()
        assertEquals(still, c.tick(flying(1.3), 300))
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
    fun `manteniendo 1,50 m no aborta y 1,51 m aborta`() {
        val c = holding()
        assertEquals(-0.2, (c.tick(flying(1.50), 400) as Command.Hover).verticalMps, 1e-9)
        assertEquals(Phase.HOLDING, c.phase)
        val cmd = c.tick(flying(1.51), 500)
        assertTrue(cmd is Command.Land && cmd.reason.contains("altura"))
        assertEquals(Phase.LANDING, c.phase)
    }

    @Test
    fun `aborta si el despegue automatico pasa de 1,5 m aunque se haya cortado`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertEquals(Command.CutTakeoff, c.tick(autoTakeoff.copy(altitudeM = 1.50), 100))
        val cmd = c.tick(autoTakeoff.copy(altitudeM = 1.51), 200)
        assertTrue(cmd is Command.Land && cmd.reason.contains("altura"))
    }

    @Test
    fun `si termina el despegue por encima del techo aterriza sin pasar por mantener`() {
        val c = TakeoffController()
        c.requestTakeoff()
        c.tick(ground, 0)
        assertTrue(c.tick(flying(2.1), 100) is Command.Land)
    }

    @Test
    fun `una altura NaN o infinita cuenta como sin dato`() {
        for (bad in listOf(Double.NaN, Double.POSITIVE_INFINITY, Double.NEGATIVE_INFINITY)) {
            val c = holding()
            assertEquals(still, c.tick(flying(bad), 1_200))
            val cmd = c.tick(flying(bad), 1_201)
            assertTrue(cmd is Command.Land && cmd.reason.contains("sin dato"))
        }
    }

    @Test
    fun `tolera huecos de telemetria de hasta 1 s`() {
        val c = holding()
        assertEquals(still, c.tick(noLink, 1_200)) // 1000 ms sin dato: sigue quieto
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

    /** Persona centrada con el sensor delantero a [front] m y [rear] m libres detrás. */
    private fun at(front: Double?, rear: Double? = 5.0, x: Double = 0.0) =
        person(x).copy(frontM = front, rearM = rear, gimbalYawDeg = 0.0)

    private var clock = 300L
    /** Cada llamada es un ciclo nuevo (0,1 s después), para que la mediana no mezcle lecturas viejas. */
    private fun forward(c: TakeoffController, t: Telemetry) = (c.tick(t, clock++ * 100) as Command.Hover).forwardMps

    @Test
    fun `a 1 m de la persona no se mueve, con 10 cm de margen`() {
        val c = holding(instant())
        for (d in listOf(1.0, 0.91, 1.09)) assertEquals(0.0, forward(c, at(d)), 0.0)
    }

    @Test
    fun `si la persona se aleja se acerca, como mucho a 0,5 m s`() {
        val c = holding(instant())
        assertEquals(0.12, forward(c, at(1.2)), 1e-9) // 1,2 m/s por metro fuera del margen
        assertEquals(0.24, forward(c, at(1.3)), 1e-9)
        assertEquals(0.5, forward(c, at(1.6)), 1e-9) // 0,6 m
        assertEquals(0.5, forward(c, at(5.0)), 1e-9)
    }

    @Test
    fun `si la persona se acerca retrocede, como mucho a 0,6 m s`() {
        val c = holding(instant())
        assertEquals(-0.12, forward(c, at(0.8)), 1e-9)
        assertEquals(-0.4, forward(c, at(0.5)), 1e-9) // el 03/12/2026 a 0,48 m solo retrocedía a 0,26
        assertEquals(-0.4, forward(c, at(0.1)), 1e-9)
    }

    @Test
    fun `no retrocede sin sitio detras ni sin dato del sensor trasero`() {
        val c = holding(instant())
        assertEquals(0.0, forward(c, at(0.5, rear = 0.99)), 0.0)
        assertEquals(0.0, forward(c, at(0.5, rear = null)), 0.0)
        assertEquals(0.0, forward(c, at(0.5, rear = Double.NaN)), 0.0)
        assertEquals(-0.4, forward(c, at(0.5, rear = 1.0)), 1e-9)
        assertEquals(0.5, forward(c, at(3.0, rear = null)), 1e-9) // acercarse no depende de lo de detrás
    }

    @Test
    fun `sin persona o sin distancia no se desplaza`() {
        val c = holding(instant())
        assertEquals(0.0, forward(c, flying(1.3).copy(frontM = 3.0, rearM = 5.0)), 0.0) // obstáculo, no persona
        // Sin persona pero algo muy cerca delante: se aparta igual (de cerca el detector deja de verla).
        assertEquals(-0.4, forward(c, flying(1.3).copy(frontM = 0.3, rearM = 5.0)), 1e-9)
        assertEquals(0.0, forward(c, flying(1.3).copy(frontM = 0.3, rearM = 0.5)), 0.0) // sin sitio detrás, no
        for (bad in listOf(null, Double.NaN, Double.POSITIVE_INFINITY, 0.0, -1.0)) {
            assertEquals(0.0, forward(c, at(bad)), 0.0)
        }
    }

    @Test
    fun `descentrada y sin tamano del recuadro no se acerca, mientras tanto gira`() {
        val c = holding(instant())
        val near = c.tick(at(3.0, x = 0.34), 300) as Command.Hover // 11,9°: centrada
        assertEquals(0.5, near.forwardMps, 1e-9)
        assertEquals(8.9, near.yawDps, 1e-9)
        val off = c.tick(at(3.0, x = 0.35), 400) as Command.Hover // 12,25°: primero la centra
        assertEquals(0.0, off.forwardMps, 0.0)
        assertEquals(9.25, off.yawDps, 1e-9)
        val gimbalTurned = c.tick(at(3.0, x = 0.0).copy(gimbalYawDeg = 15.0), 500) as Command.Hover
        assertEquals(0.0, gimbalTurned.forwardMps, 0.0) // centrada en la imagen pero el morro mira a otro lado
        val noGimbal = c.tick(at(3.0, x = 0.0).copy(gimbalYawDeg = null), 600) as Command.Hover
        assertEquals(0.0, noGimbal.forwardMps, 0.0) // sin saber dónde mira la cámara no se acerca
    }

    @Test
    fun `no persigue una deteccion a mas de 5 m`() {
        val c = holding(instant())
        assertEquals(0.0, forward(c, at(5.01)), 0.0)
        assertEquals(0.0, forward(c, at(60.0)), 0.0) // 60 m = el sensor no ve nada
    }

    @Test
    fun `la mediana del sensor quita los saltos a lo lejos pero no los de cerca`() {
        val c = holding(TakeoffController(forwardAccelMps2 = 1e9)) // ventana de 0,6 s
        assertEquals(0.5, (c.tick(at(3.0), 300) as Command.Hover).forwardMps, 1e-9)
        assertEquals(0.5, (c.tick(at(3.0), 400) as Command.Hover).forwardMps, 1e-9)
        // Una lectura cercana no se filtra: es justo la que importa (revisión del 03/12/2026).
        assertEquals(-0.4, (c.tick(at(0.4), 500) as Command.Hover).forwardMps, 1e-9)
        // «Nada a la vista» justo después de algo muy cerca: puede ser la zona ciega, cuenta como cerca.
        assertEquals(-0.4, (c.tick(at(60.0), 600) as Command.Hover).forwardMps, 1e-9)
        assertEquals(0.0, (c.tick(at(null), 700) as Command.Hover).forwardMps, 0.0) // sin dato: se para
        // Y un salto hacia arriba (otro objeto más lejos) tampoco la hace avanzar estando cerca.
        val d = holding(TakeoffController(forwardAccelMps2 = 1e9))
        d.tick(at(0.5), 300)
        d.tick(at(0.5), 400)
        assertEquals(-0.4, (d.tick(at(4.0), 500) as Command.Hover).forwardMps, 1e-9)
    }

    @Test
    fun `avanzar y retroceder aceleran poco a poco y frenan el doble de rapido`() {
        val c = holding(TakeoffController(frontWindowMs = 0)) // 0,8 m/s²: 0,08 por ciclo
        assertEquals(0.08, (c.tick(at(3.0), 300) as Command.Hover).forwardMps, 1e-9)
        assertEquals(0.16, (c.tick(at(3.0), 400) as Command.Hover).forwardMps, 1e-9)
        assertEquals(0.0, (c.tick(at(1.0), 500) as Command.Hover).forwardMps, 1e-9) // frena 0,16
        assertEquals(-0.08, (c.tick(at(0.4), 600) as Command.Hover).forwardMps, 1e-9)
    }

    @Test
    fun `no se desplaza en tierra, despegando, aterrizando ni en manual`() {
        val g = TakeoffController()
        assertEquals(Command.None, g.tick(ground.copy(personOffsetX = 0.0, frontM = 3.0, rearM = 5.0), 0))
        g.requestTakeoff()
        g.tick(ground, 100)
        assertEquals(Command.None, g.tick(climbing(0.6).copy(personOffsetX = 0.0, frontM = 0.3, rearM = 5.0), 200))
        assertEquals(Command.None, landing().tick(at(0.3), 400))
        val m = holding()
        m.pilotTookControl()
        assertEquals(Command.None, m.tick(at(0.3), 1_000))
    }

    @Test
    fun `clearance lee delante y detras en una vuelta completa`() {
        val none = 60_000
        val list = MutableList(72) { none }
        list[0] = 960; list[1] = 1_200; list[71] = 1_100 // delante: ±15° = índices 69..71 y 0..3
        list[36] = 3_280; list[38] = 2_960 // detrás: 33..39
        list[18] = 500 // a un lado: no cuenta
        assertEquals(0.96 to 2.96, clearance(list))
        assertEquals(60.0 to 60.0, clearance(List(72) { none }))
    }

    @Test
    fun `clearance sin lecturas validas devuelve null`() {
        assertEquals(null to null, clearance(emptyList()))
        assertEquals(null to null, clearance(listOf(960, 960, 960))) // lista demasiado corta para fiarse
        assertEquals(null to null, clearance(List(72) { 0 })) // 0 = sin lectura
        val onlyRear = MutableList(72) { 0 }.also { it[36] = 2_000 }
        assertEquals(null to 2.0, clearance(onlyRear))
        assertEquals(null to null, clearance(List(72) { -5 }))
    }

    @Test
    fun `clearance con pocos sectores mira al menos uno a cada lado`() {
        val list = mutableListOf(1_000, 700, 9_000, 9_000, 5_000, 9_000, 9_000, 800)
        assertEquals(0.7 to 5.0, clearance(list)) // delante: 7, 0 y 1; detrás: 3, 4 y 5
    }

    @Test
    fun `una persona nueva necesita el 50 por ciento`() {
        for (since in listOf(1_000L, 60_000L, Long.MAX_VALUE)) {
            assertTrue(acceptsPerson(0.5f, since))
            assertTrue(!acceptsPerson(0.49f, since))
        }
    }

    @Test
    fun `a quien se veia hace menos de 1 s se le sigue con el 30 por ciento`() {
        assertTrue(acceptsPerson(0.3f, 0))
        assertTrue(acceptsPerson(0.3f, 999))
        assertTrue(!acceptsPerson(0.3f, 1_000))
        assertTrue(!acceptsPerson(0.29f, 100))
        assertTrue(!acceptsPerson(0.4f, -5)) // reloj incoherente: se exige el umbral alto
        assertTrue(!acceptsPerson(Float.NaN, 100))
    }

    @Test
    fun `si el dron empieza a aterrizar solo la app lo acompana hasta el suelo`() {
        val c = holding()
        assertEquals(Command.None, c.tick(landingMode(1.2), 300)) // deja de mandar joysticks
        assertEquals(Phase.LANDING, c.phase)
        assertEquals(Command.None, c.tick(landingMode(0.5), 60_000)) // sin reintentos: ya aterriza
        c.tick(ground, 60_100)
        assertEquals(Phase.ON_GROUND, c.phase)
    }

    @Test
    fun `si ese aterrizaje se cancela con el mando la app pasa a manual`() {
        val c = holding()
        c.tick(landingMode(1.2), 300)
        assertEquals(Command.None, c.tick(flying(1.0), 400))
        assertEquals(Phase.MANUAL, c.phase)
    }

    @Test
    fun `los abortos van antes que acompanar un aterrizaje ajeno`() {
        val c = holding()
        val cmd = c.tick(landingMode(1.81), 300)
        assertTrue(cmd is Command.Land && cmd.reason.contains("altura"))
    }

    // ---- Altura objetivo (ADR-006) ----

    @Test
    fun `los botones cambian la altura objetivo de 10 en 10 cm entre 0,5 y 1,4 m`() {
        val c = holding()
        c.changeTargetAltitude(0.1)
        assertEquals(1.4, c.targetAltitudeM!!, 1e-9)
        c.changeTargetAltitude(0.1)
        assertEquals(1.4, c.targetAltitudeM!!, 1e-9) // tope arriba
        assertEquals(0.1, (c.tick(flying(1.3), 300) as Command.Hover).verticalMps, 1e-9) // sube hacia 1,4
        repeat(20) { c.changeTargetAltitude(-0.1) }
        assertEquals(0.5, c.targetAltitudeM!!, 1e-9) // tope abajo
        repeat(3) { c.changeTargetAltitude(0.1) }
        assertEquals(0.8, c.targetAltitudeM!!, 0.0) // sin restos de coma flotante
    }

    @Test
    fun `la altura objetivo empieza donde lo deja el corte, dentro de los limites, y solo existe en el aire`() {
        val c = TakeoffController()
        assertNull(c.targetAltitudeM)
        c.changeTargetAltitude(0.1) // en tierra no hace nada
        assertNull(c.targetAltitudeM)
        c.requestTakeoff()
        c.tick(ground, 0)
        c.tick(autoTakeoff, 100)
        c.tick(flying(1.45), 200)
        assertEquals(1.4, c.targetAltitudeM!!, 1e-9) // por encima de 1,4: baja a 1,4
        c.requestLanding()
        c.tick(flying(1.4), 300)
        assertNull(c.targetAltitudeM)
        val low = holding(TakeoffController())
        assertEquals(1.3, low.targetAltitudeM!!, 1e-9)
    }

    // ---- Acercarse (ADR-006) ----

    @Test
    fun `descentrada se acerca por el tamano del recuadro, como mucho a 0,3 m s`() {
        val c = holding(instant())
        val side = at(60.0, x = 0.5).copy(personWidth = 0.22) // 17,5°; 0,44 / 0,22 = 2 m
        assertEquals(0.3, forward(c, side), 1e-9)
        assertEquals(0.12, forward(c, side.copy(personWidth = 0.44 / 1.2)), 1e-9) // 1,2 m estimados
        assertEquals(0.0, forward(c, side.copy(personWidth = 0.44)), 0.0) // 1 m: ya está
        assertEquals(0.0, forward(c, side.copy(personWidth = 0.05)), 0.0) // 8,8 m: no se fía
        assertEquals(0.0, forward(c, side.copy(personWidth = Double.NaN)), 0.0)
    }

    @Test
    fun `descentrada no avanza con algo a menos de 1 m delante ni sin dato del sensor`() {
        val c = holding(instant())
        val side = at(0.95, x = 0.5).copy(personWidth = 0.22)
        assertEquals(0.0, forward(c, side), 0.0)
        assertEquals(0.3, forward(c, side.copy(frontM = 1.0)), 1e-9)
        assertEquals(0.0, forward(c, side.copy(frontM = null)), 0.0)
    }

    @Test
    fun `con la camara inclinada mas de 15 grados hacia abajo no se acerca pero si retrocede`() {
        val c = holding(instant())
        assertEquals(0.5, forward(c, at(3.0).copy(gimbalPitchDeg = -15.0)), 1e-9)
        assertEquals(0.0, forward(c, at(3.0).copy(gimbalPitchDeg = -15.1)), 0.0)
        assertEquals(0.0, forward(c, at(60.0, x = 0.5).copy(personWidth = 0.22, gimbalPitchDeg = -30.0)), 0.0)
        assertEquals(-0.4, forward(c, at(0.5).copy(gimbalPitchDeg = -30.0)), 1e-9)
    }

    // ---- Inclinación de la cámara (ADR-006) ----

    private fun pitchDps(c: TakeoffController, t: Telemetry, ms: Long) = (c.tick(t, ms) as Command.Hover).gimbalPitchDps

    @Test
    fun `la camara busca la cara, con la cabeza al 20 por ciento de la imagen desde arriba`() {
        val c = holding(instant())
        // Cabeza en el centro de la imagen: hay que bajar la cámara 0,6 × 22,5° = 13,5° para subirla en la imagen.
        assertEquals(-20.25, pitchDps(c, person(0.0).copy(personTopY = 0.0, gimbalPitchDeg = 0.0), 300), 1e-9)
        // Recuadro cortado arriba (vuelo del 10/12/2026: la cámara bajaba a ver los pies): sube 9°.
        assertEquals(13.5, pitchDps(c, person(0.0).copy(personTopY = -1.0, gimbalPitchDeg = -20.0), 400), 1e-9)
        assertEquals(0.0, pitchDps(c, person(0.0).copy(personTopY = -0.5, gimbalPitchDeg = 0.0), 500), 0.0) // 2,25°: zona muerta
        assertEquals(0.0, pitchDps(c, person(0.0).copy(personTopY = 0.0), 600), 0.0) // sin dato del gimbal
    }

    @Test
    fun `la inclinacion en el aire no pasa de -45 ni de +20 grados`() {
        val c = holding(instant())
        assertEquals(0.0, pitchDps(c, person(0.0).copy(personTopY = 1.0, gimbalPitchDeg = -45.0), 300), 0.0)
        assertEquals(0.0, pitchDps(c, person(0.0).copy(personTopY = -1.0, gimbalPitchDeg = 20.0), 400), 0.0)
        assertEquals(13.5, pitchDps(c, person(0.0).copy(personTopY = -1.0, gimbalPitchDeg = 10.0), 500), 1e-9) // antes, tope en +10°
        assertEquals(-60.0, pitchDps(c, person(0.0).copy(personTopY = 0.0, gimbalPitchDeg = 60.0), 600), 1e-9) // 40° de error: tope de velocidad
    }

    @Test
    fun `sin persona la camara espera 1 s y vuelve a horizontal`() {
        val c = holding(instant())
        pitchDps(c, person(0.0).copy(personTopY = 0.0, gimbalPitchDeg = -20.0), 300)
        assertEquals(0.0, pitchDps(c, flying(1.3).copy(gimbalPitchDeg = -20.0), 1_200), 0.0)
        assertEquals(30.0, pitchDps(c, flying(1.3).copy(gimbalPitchDeg = -20.0), 1_300), 1e-9)
        assertEquals(0.0, pitchDps(c, flying(1.3).copy(gimbalPitchDeg = -0.5), 1_400), 0.0) // ya horizontal
    }

    // ---- Despegue automático (ADR-005) ----

    /** En tierra, con una persona clara, entera, a ~2 m delante y todo en orden. */
    private val ready = ground.copy(
        personOffsetX = 0.0, personTopY = -0.5, personWidth = 0.22, personScore = 0.8,
        frontM = 2.0, gimbalYawDeg = 0.0, batteryPercent = 80,
    )

    private fun armed(): TakeoffController = TakeoffController().also { it.armAutoTakeoff(true) }

    @Test
    fun `despega solo tras 2 s viendo a la persona y 3 s de cuenta atras`() {
        val c = armed()
        assertEquals(Command.None, c.tick(ready, 0))
        assertEquals(Command.None, c.tick(ready, 1_900))
        assertNull(c.autoCountdownS)
        assertEquals(Command.None, c.tick(ready, 2_000))
        assertEquals(3, c.autoCountdownS)
        assertEquals(Command.None, c.tick(ready, 3_500))
        assertEquals(2, c.autoCountdownS)
        assertEquals(Command.None, c.tick(ready, 4_999))
        assertEquals(1, c.autoCountdownS)
        assertEquals(Command.TakeOff, c.tick(ready, 5_000))
        assertEquals(Phase.TAKING_OFF, c.phase)
        assertFalse(c.autoArmed) // un despegue por vez
    }

    @Test
    fun `un fallo antes de los 2 s o en la cuenta atras vuelve a empezar`() {
        val c = armed()
        c.tick(ready, 0)
        c.tick(ready.copy(personTopCut = true), 1_900)
        assertEquals("aléjate: no se te ve la cabeza", c.autoBlocker)
        c.tick(ready, 2_000)
        assertEquals(Command.None, c.tick(ready, 3_900)) // solo 1,9 s desde el fallo
        assertNull(c.autoCountdownS)
        c.tick(ready, 4_000)
        assertEquals(3, c.autoCountdownS)
        c.tick(ready.copy(personOffsetX = null), 5_000) // desaparece en la cuenta atrás
        assertNull(c.autoCountdownS)
        assertEquals("no ve a nadie", c.autoBlocker)
        assertEquals(Command.None, c.tick(ready, 7_000))
        assertEquals(Command.None, c.tick(ready, 9_000)) // 2 s otra vez → empieza la cuenta
        assertEquals(Command.TakeOff, c.tick(ready, 12_000))
    }

    /** ¿Despega con [t] después de 5 s? */
    private fun takesOffWith(t: Telemetry): Boolean {
        val c = armed()
        c.tick(t, 0)
        c.tick(t, 2_000)
        return c.tick(t, 5_000) == Command.TakeOff
    }

    @Test
    fun `no despega solo con calor, pero la bateria no lo limita`() {
        assertTrue(takesOffWith(ready.copy(batteryPercent = 5))) // sin mínimo (ADR-007); DJI rechaza por debajo de ~10 %
        assertTrue(takesOffWith(ready.copy(batteryPercent = null)))
        assertFalse(takesOffWith(ready.copy(isOverheating = true)))
    }

    @Test
    fun `no despega solo con una persona dudosa, cortada o demasiado cerca`() {
        assertFalse(takesOffWith(ready.copy(personScore = 0.49)))
        assertFalse(takesOffWith(ready.copy(personScore = null)))
        assertFalse(takesOffWith(ready.copy(personTopCut = true))) // solo se le ven las piernas
        assertTrue(takesOffWith(ready.copy(personWidth = 0.29)))
        assertFalse(takesOffWith(ready.copy(personWidth = 0.30))) // < 1,5 m estimados
        assertFalse(takesOffWith(ready.copy(personWidth = null)))
    }

    @Test
    fun `el sensor delantero decide tambien si la persona esta centrada`() {
        assertFalse(takesOffWith(ready.copy(frontM = 1.4)))
        assertTrue(takesOffWith(ready.copy(frontM = 1.5)))
        assertTrue(takesOffWith(ready.copy(frontM = 60.0))) // nada a la vista: decide el recuadro
        assertTrue(takesOffWith(ready.copy(frontM = null))) // sin dato: decide el recuadro
        assertTrue(takesOffWith(ready.copy(frontM = 1.4, personOffsetX = 0.5))) // a un lado no la mide
    }

    @Test
    fun `sin casilla, volando o sin conexion no despega solo`() {
        val off = TakeoffController()
        for (ms in 0L..6_000L step 500) assertEquals(Command.None, off.tick(ready, ms))
        assertFalse(takesOffWith(ready.copy(isFlying = null)))
        val flyingNow = holding()
        flyingNow.armAutoTakeoff(true)
        assertFalse(flyingNow.autoArmed) // solo se marca en tierra
    }

    @Test
    fun `DESPEGAR desmarca el despegue automatico`() {
        val c = armed()
        c.requestTakeoff()
        assertFalse(c.autoArmed)
        assertEquals(Command.TakeOff, c.tick(ready, 0))
    }

    private fun autoHolding(): TakeoffController {
        val c = armed()
        c.tick(ready, 0)
        c.tick(ready, 2_000)
        assertEquals(Command.TakeOff, c.tick(ready, 5_000))
        c.tick(autoTakeoff, 5_100)
        c.tick(flying(1.3), 5_200)
        assertEquals(Phase.HOLDING, c.phase)
        return c
    }

    @Test
    fun `en un vuelo automatico aterriza tras 15 s sin ver a nadie`() {
        val c = autoHolding()
        assertTrue(c.tick(flying(1.3), 20_100) is Command.Hover) // 14,9 s
        val cmd = c.tick(flying(1.3), 20_200)
        assertTrue(cmd is Command.Land && cmd.reason.contains("sin ver a nadie"))
    }

    @Test
    fun `ver a la persona reinicia los 15 s`() {
        val c = autoHolding()
        c.tick(person(0.0), 15_000)
        assertTrue(c.tick(flying(1.3), 29_900) is Command.Hover)
        assertTrue(c.tick(flying(1.3), 30_000) is Command.Land)
    }

    @Test
    fun `en un vuelo con DESPEGAR no aterriza por no ver a nadie`() {
        val c = holding()
        assertTrue(c.tick(flying(1.3), 600_000) is Command.Hover)
        // Y tras un vuelo automático, el siguiente con DESPEGAR tampoco.
        val a = autoHolding()
        a.requestLanding()
        a.tick(flying(1.3), 6_000)
        a.tick(ground, 7_000)
        assertEquals(Phase.ON_GROUND, a.phase)
        a.requestTakeoff()
        a.tick(ground, 8_000)
        a.tick(autoTakeoff, 8_100)
        a.tick(flying(1.3), 8_200)
        assertTrue(a.tick(flying(1.3), 60_000) is Command.Hover)
    }

    @Test
    fun `la distancia de la pantalla sale del sensor si esta centrada y si no del recuadro`() {
        val c = TakeoffController()
        assertEquals(2.0 to false, c.personDistance(at(2.0).copy(personWidth = 0.44)))
        assertEquals(2.0 to true, c.personDistance(at(60.0).copy(personWidth = 0.22))) // sensor sin nada: recuadro
        assertEquals(2.0 to true, c.personDistance(at(0.8, x = 0.5).copy(personWidth = 0.22))) // a un lado
        assertNull(c.personDistance(at(60.0))) // sin ancho
        assertNull(c.personDistance(at(2.0).copy(personOffsetX = null))) // sin persona
        assertNull(c.personDistance(at(60.0).copy(personWidth = 0.05))) // 8,8 m: no se fía
    }

    // ---- Pantalla en tierra, cámara a la cara, altura con la persona y giro según su velocidad (ADR-008) ----

    @Test
    fun `aterrizando con la altura a 0 la pantalla ya lo da por en tierra`() {
        val c = landing()
        assertTrue(c.isAirborne(flying(0.1)))
        assertFalse(c.isAirborne(flying(0.0))) // motores aún girando: dice «volando» 2–6 s más
        assertTrue(c.isAirborne(flying(null))) // sin dato de altura, prudente: en el aire
        val t = TakeoffController()
        assertFalse(t.isAirborne(ground))
        assertTrue(t.isAirborne(flying(0.0))) // app reiniciada en vuelo: ATERRIZAR
        t.requestTakeoff()
        t.tick(ground, 0)
        assertTrue(t.isAirborne(climbing(0.0))) // despegando desde el suelo: ATERRIZAR
    }

    private fun aim(c: TakeoffController, t: Telemetry, ms: Long) = (c.tick(t, ms) as Command.AimCamera).pitchDps

    @Test
    fun `en tierra con la casilla la camara sube a buscar la cabeza, entre 0 y 45 grados`() {
        val c = armed()
        assertEquals(13.5, aim(c, ready.copy(personTopY = -1.0, gimbalPitchDeg = 0.0), 0), 1e-9) // cortada: sube
        assertEquals(0.0, aim(c, ready.copy(personTopY = -1.0, gimbalPitchDeg = 45.0), 100), 0.0) // tope
        assertEquals(0.0, aim(c, ready.copy(personTopY = 0.5, gimbalPitchDeg = 0.0), 200), 0.0) // no mira al suelo
        assertEquals(0.0, aim(c, ground.copy(gimbalPitchDeg = 30.0), 300), 0.0) // la acaba de perder: espera 1 s
        assertEquals(-45.0, aim(c, ground.copy(gimbalPitchDeg = 30.0), 1_300), 1e-9) // y vuelve a horizontal
        assertEquals(Command.None, c.tick(ready.copy(personTopY = -1.0), 1_400)) // sin dato del gimbal
        c.armAutoTakeoff(false)
        assertEquals(Command.None, c.tick(ready.copy(personTopY = -1.0, gimbalPitchDeg = 0.0), 1_500)) // sin casilla, nada
    }

    /** Persona centrada a 1 m por el recuadro (0,44 / 0,44), sin sensor, con la cabeza ya al 20 % desde arriba. */
    private fun face(alt: Double, pitch: Double = 0.0) = person(0.0).copy(
        altitudeM = alt, personTopY = -0.6, personWidth = 0.44, gimbalPitchDeg = pitch, gimbalYawDeg = 0.0,
    )

    @Test
    fun `la altura sigue a la cara de la persona, entre 0,5 y 1,4 m`() {
        // Cabeza 13,5° por encima, a 1 m: 1,0 + tan(13,5°) = 1,24 m; la cara, 0,2 m más abajo.
        val up = holding(instant())
        up.tick(face(1.0), 300)
        assertEquals(1.24, up.headM!!, 0.005)
        assertEquals(1.04, up.targetAltitudeM!!, 1e-9)
        // Agachada: cámara a -20°, cabeza a 1,3 + tan(-6,5°) = 1,19 m → objetivo 0,99 m.
        val down = holding(instant())
        down.tick(face(1.3, pitch = -20.0), 300)
        assertEquals(0.99, down.targetAltitudeM!!, 1e-9)
        val floor = holding(instant())
        floor.tick(face(0.6, pitch = -45.0).copy(personTopY = 0.0), 300) // cabeza por debajo del dron
        assertEquals(0.5, floor.targetAltitudeM!!, 1e-9)
        val high = holding(instant())
        high.tick(face(1.3, pitch = 20.0), 300) // cabeza a 1,96 m
        assertEquals(1.4, high.targetAltitudeM!!, 1e-9)
    }

    @Test
    fun `la altura no cambia sin cabeza a la vista, con la camara moviendose, sin distancia ni por menos de 10 cm`() {
        val c = holding(instant())
        c.tick(face(1.0).copy(personTopCut = true), 300) // cortada: no se sabe dónde acaba la cabeza
        c.tick(face(1.0).copy(personTopY = 0.0), 400) // la cámara aún tiene que bajar 13,5°
        c.tick(face(1.0).copy(personWidth = null), 500)
        assertEquals(1.3, c.targetAltitudeM!!, 1e-9)
        assertNull(c.headM)
        val small = holding(instant())
        small.tick(face(1.3), 300) // cabeza a 1,54 m → cara a 1,34 m: solo 4 cm más
        assertEquals(1.3, small.targetAltitudeM!!, 1e-9)
    }

    @Test
    fun `para la altura usa la menor distancia entre el recuadro y el sensor`() {
        val far = holding(instant())
        far.tick(face(1.0).copy(frontM = 4.5), 300) // agachada, el sensor mide la pared: vale el recuadro, 1 m
        assertEquals(1.04, far.targetAltitudeM!!, 1e-9)
        val near = holding(instant())
        near.tick(face(1.0).copy(frontM = 0.5), 300) // 1,0 + 0,5 × tan(13,5°) = 1,12 → cara 0,92
        assertEquals(0.92, near.targetAltitudeM!!, 1e-9)
    }

    @Test
    fun `los botones desplazan la altura respecto a la cara`() {
        val c = holding(instant())
        c.changeTargetAltitude(-0.3)
        c.tick(face(1.0), 300) // cara a 1,04 m, 30 cm por debajo
        assertEquals(0.74, c.targetAltitudeM!!, 1e-9)
    }

    @Test
    fun `el giro es mas fuerte cuanto mas deprisa se mueve la persona`() {
        val c = holding(instant())
        yaw(c, person(0.0).copy(headingDeg = 0.0), 300)
        // De 0° a 7° en 0,1 s: 70 °/s, suavizado al 30 % → 21 °/s → ×(1 + 11/30).
        assertEquals(4.0 * (1 + 11.0 / 30), yaw(c, person(0.2).copy(headingDeg = 0.0), 400), 1e-9)
        assertEquals(21.0, c.personSpeedDps, 1e-9)
        val noHeading = holding(instant())
        yaw(noHeading, person(0.0), 300)
        assertEquals(4.0, yaw(noHeading, person(0.2), 400), 1e-9) // sin rumbo no se sabe: como siempre
    }

    @Test
    fun `girar el dron hacia una persona quieta no cuenta como que se mueve`() {
        val c = holding(instant())
        assertEquals(14.5, yaw(c, person(0.5).copy(headingDeg = 0.0), 300), 1e-9)
        // El dron ha girado 1,45° y ella sigue en el mismo sitio: ahora está a 16,05° del morro.
        assertEquals(13.05, yaw(c, person(16.05 / 35).copy(headingDeg = 1.45), 400), 1e-9)
        assertEquals(0.0, c.personSpeedDps, 1e-9)
    }

    @Test
    fun `el refuerzo del giro tiene tope de 2,5 veces y de 60 grados s, y cruzar el norte no es una vuelta`() {
        val c = holding(instant())
        yaw(c, person(0.0).copy(headingDeg = 0.0), 300)
        assertEquals(60.0, yaw(c, person(1.0).copy(headingDeg = 0.0), 400), 1e-9)
        assertEquals(2.5, c.yawBoost, 1e-9)
        yaw(c, flying(1.3), 500) // la pierde: sin refuerzo
        assertEquals(1.0, c.yawBoost, 1e-9)
        val n = holding(instant())
        yaw(n, person(0.0).copy(headingDeg = 359.0), 300)
        yaw(n, person(0.0).copy(headingDeg = 1.0), 400)
        assertEquals(6.0, n.personSpeedDps, 1e-9) // 2° en 0,1 s, no -358°
        assertEquals(1.0, n.yawBoost, 1e-9)
    }
}
