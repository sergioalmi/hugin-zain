package com.huginzain.pruebadespegue

import kotlin.math.abs

/** Fases de la prueba de despegue. */
enum class Phase { ON_GROUND, TAKING_OFF, HOLDING, LANDING, MANUAL }

/** Telemetría mínima que necesita la prueba; `isFlying` y `altitudeM` son null si no hay enlace o dato. */
data class Telemetry(
    val isFlying: Boolean?,
    val isAutoTakeoff: Boolean,
    val altitudeM: Double?,
    /** El dron está en modo de aterrizaje automático. */
    val isLanding: Boolean = false,
    /** El dron ha perdido su posicionamiento (modo ATTI): no mantiene el sitio y deriva. */
    val isAtti: Boolean = false,
    /**
     * Posición horizontal de la persona en la imagen del dron: -1 = borde izquierdo, 0 = centro,
     * +1 = borde derecho. null si el detector no ve a nadie ahora mismo.
     */
    val personOffsetX: Double? = null,
    /** Distancia al obstáculo más cercano delante y detrás (m), de los sensores del dron; null sin dato. */
    val frontM: Double? = null,
    val rearM: Double? = null,
    /** Giro horizontal del gimbal respecto al morro del dron (grados, positivo = a la derecha); null sin dato. */
    val gimbalYawDeg: Double? = null,
    /** Número de la detección de la que sale [personOffsetX]; si no cambia, la imagen es la misma. null = siempre nueva. */
    val personSampleId: Long? = null,
    /** Borde de arriba del recuadro de la persona (su cabeza): -1 = arriba de la imagen, +1 = abajo; null sin persona. */
    val personTopY: Double? = null,
    /** Ancho del recuadro de la persona como fracción de la imagen (0–1); null sin persona. */
    val personWidth: Double? = null,
    /** El recuadro toca el borde de arriba: no se le ve la cabeza (está cerca o cortada). */
    val personTopCut: Boolean = false,
    /** Puntuación (0–1) de la persona que se sigue; null sin persona. */
    val personScore: Double? = null,
    /** Inclinación de la cámara respecto al horizonte (grados, negativo = hacia abajo); null sin dato. */
    val gimbalPitchDeg: Double? = null,
    /** Batería del dron (%); null sin dato. */
    val batteryPercent: Int? = null,
    /** El dron avisa de calor (`KeyChipOverHeatLevel` distinto de normal). */
    val isOverheating: Boolean = false,
    /** Rumbo del dron (grados); null sin dato. Sirve para saber lo deprisa que se mueve la persona. */
    val headingDeg: Double? = null,
)

/** Puntuación mínima (0–1) para dar por detectada a una persona que no se estaba viendo. */
const val ACQUIRE_SCORE = 0.5f

/** Lo más que se puede mover la persona en la imagen de una detección a la siguiente para seguir siendo ella. */
const val MAX_JUMP = 0.4

/** Cuánto vale una lectura «muy cerca» si después el sensor dice «nada a la vista». */
const val NEAR_MEMORY_MS = 2_000L

/** Puntuación mínima para seguir viendo a quien ya se veía: de lado baja del 50 % (26/11/2026). */
const val KEEP_SCORE = 0.3f

/**
 * ¿Vale esta detección? Para aparecer hace falta [ACQUIRE_SCORE]; a quien se vio hace menos de 1 s
 * se le sigue con [KEEP_SCORE], para no perderlo cuando se gira sin dar por persona cualquier cosa.
 */
fun acceptsPerson(score: Float, msSinceLastSeen: Long): Boolean =
    score >= ACQUIRE_SCORE || (score >= KEEP_SCORE && msSinceLastSeen in 0 until 1_000)

/**
 * Elige a quién seguir entre las personas de una imagen ([candidates]: desvío -1…+1 y puntuación).
 * Si se vio a alguien hace menos de 1 s, sigue a la más cercana a donde estaba ([lastOffsetX]); si
 * no, a la de mayor puntuación. Sin esto saltaba de una persona a otra (vuelo del 03/12/2026: el
 * desvío pasaba de -0,77 a +0,79 y vuelta en 1 s con dos personas sentadas al fondo).
 */
fun pickPerson(candidates: List<Pair<Double, Float>>, lastOffsetX: Double, msSinceLastSeen: Long): Pair<Double, Float>? {
    val valid = candidates.filter { acceptsPerson(it.second, msSinceLastSeen) }
    return if (msSinceLastSeen in 0 until 1_000) {
        // Solo cerca de donde estaba: si desaparece, no se engancha a otra persona al otro lado de la imagen.
        valid.filter { abs(it.first - lastOffsetX) <= MAX_JUMP }.minByOrNull { abs(it.first - lastOffsetX) }
    } else {
        valid.maxByOrNull { it.second }
    }
}

/**
 * Distancia libre delante y detrás a partir de la lista del MSDK (`ObstacleData`): mm por sector,
 * una vuelta completa empezando por delante; 60000 = nada a la vista. Devuelve (delante, detrás) en
 * metros, cada una null si su sector no trae lecturas válidas. Se mira un sector de ±15°.
 */
fun clearance(distancesMm: List<Int>): Pair<Double?, Double?> {
    val n = distancesMm.size
    if (n < 8) return null to null
    val half = maxOf(1, n / 24)
    fun sector(center: Int) = (-half..half)
        .map { distancesMm[(center + it + n) % n] }
        .filter { it > 0 }
        .minOrNull()?.let { it / 1000.0 }
    return sector(0) to sector(n / 2)
}

/** Orden que la actividad traduce a llamadas del MSDK. */
sealed interface Command {
    data object None : Command
    data object TakeOff : Command
    /** Cortar la subida del despegue automático ordenando aterrizar; la prueba sigue. */
    data object CutTakeoff : Command
    /** Cancelar el aterrizaje que cortó la subida, para quedarse en el aire. */
    data object CancelLanding : Command
    /**
     * Órdenes de joysticks virtuales. [verticalMps] lleva al dron a la altura objetivo (positivo
     * sube); [yawDps] gira sobre sí mismo (grados/s, positivo = a la derecha); [forwardMps] avanza
     * hacia donde mira la cámara (m/s, negativo = retroceder). Nunca se mueve de lado. [gimbalYawDps]
     * gira solo la cámara (grados/s, positivo = a la derecha) y [gimbalPitchDps] la inclina (positivo
     * = hacia arriba): hay que mandarlos siempre, también el 0, porque el gimbal sigue girando ~0,6 s
     * tras la última orden (medido en tierra el 03/12/2026).
     */
    data class Hover(
        val verticalMps: Double,
        val yawDps: Double = 0.0,
        val forwardMps: Double = 0.0,
        val gimbalYawDps: Double = 0.0,
        val gimbalPitchDps: Double = 0.0,
    ) : Command
    data class Land(val reason: String) : Command
    /** En tierra con la casilla marcada: solo inclina la cámara (positivo = arriba) para verle la cabeza. */
    data class AimCamera(val pitchDps: Double) : Command
}

/**
 * Lógica pura de la prueba: despegar, girar sobre sí mismo para mantener centrada a la persona que ve
 * y avanzar o retroceder para quedarse a [followDistanceM] de ella, hasta que se pulse ATERRIZAR, con abortos.
 * El despegue automático del Mini 3 Pro sube a 0,5 m/s hasta ~1,6 m y mientras dura rechaza los
 * joysticks (`CONTROL_AUTH_TAKING_OFF`, 19/11/2026) y `KeyStopTakeoff` (`-7`, 26/11/2026). Lo único
 * que obedece es aterrizar: a [takeoverAltitudeM] la app ordena aterrizar para cortar la subida y
 * cancela ese aterrizaje en cuanto lo ve empezar. En vuelo real (26/11/2026, corte a 0,8 m): sube
 * 0,2 m más, cancela en 0,1 s y acepta los joysticks 0,3 s después. Después se mantiene en la altura
 * objetivo (la que deja el corte, cambiable con [changeTargetAltitude] entre [minTargetM] y
 * [maxTargetM]) y aterriza si lee más de [maxAltitudeM] (ADR-006). Con [armAutoTakeoff] despega solo al
 * ver a una persona entera a ≥ 1,5 m (ADR-005). Sin dependencias de DJI ni de Android, para probarla
 * en la JVM. Se llama a 10 Hz con [tick].
 */
class TakeoffController(
    /** Altura objetivo más baja y más alta que se puede pedir con ▲/▼; por encima de la más alta, baja. */
    private val minTargetM: Double = 0.5,
    private val maxTargetM: Double = 1.4,
    /** Margen alrededor de la altura objetivo que se da por bueno (el dron da la altura en pasos de 0,1 m). */
    private val holdBandM: Double = 0.05,
    /** Techo en todo momento; por encima, aterriza (1,5 m pedido por sergioalmi el 10/12/2026). */
    private val maxAltitudeM: Double = 1.5,
    /** Altura a la que se corta la subida; el dron sube ~0,2 m más hasta que obedece (queda a ~1,3 m). */
    private val takeoverAltitudeM: Double = 1.1,
    private val cutRetryMs: Long = 500,
    /** Velocidad vertical máxima hacia la altura objetivo. */
    private val verticalMps: Double = 0.2,
    /** Medio campo de visión horizontal del vídeo: un desvío de ±1 son estos grados. */
    private val halfFovDeg: Double = 35.0,
    /** Suavizado del desvío (0–1, más bajo = más suave): el detector salta entre imágenes. */
    private val offsetSmoothing: Double = 0.5,
    /** El gimbal sigue a la persona en la imagen: grados/s por grado de desvío. Es la corrección rápida. */
    private val gimbalGain: Double = 1.5,
    private val maxGimbalDps: Double = 60.0,
    /**
     * Topes del gimbal respecto al morro. El SDK dice ±20°, pero en vuelo se para en -11,0° y +16,5°
     * (03/12/2026, mesa y vuelo): sin margen, la app seguía empujándolo contra el tope.
     */
    private val gimbalLeftLimitDeg: Double = -10.0,
    private val gimbalRightLimitDeg: Double = 15.0,
    /** El dron gira hacia donde está la persona (gimbal + imagen): grados/s por grado. Es la corrección lenta. */
    // 0,6 no alcanzaba a una persona que rodea el dron (03/12/2026, 17:17:47: el gimbal en su tope 10 s a 19 °/s).
    private val bodyYawGain: Double = 1.0,
    /** Sin persona, el gimbal espera esto antes de volver al centro: suele reaparecer por donde se fue. */
    private val gimbalHoldMs: Long = 1_000,
    /** Ángulo que se da por centrado: evita que el dron tiemble con la persona delante. */
    private val bodyDeadbandDeg: Double = 3.0,
    private val maxYawDps: Double = 60.0,
    /** Aceleración máxima del giro del dron: quita los tirones. */
    private val yawAccelDps2: Double = 150.0,
    /** Distancia a la que se mantiene de la persona, medida por el sensor delantero. */
    private val followDistanceM: Double = 1.0,
    /** Margen alrededor de [followDistanceM] en el que no se mueve. */
    private val distanceBandM: Double = 0.1,
    /** Velocidad por metro de error fuera del margen. */
    private val distanceGain: Double = 1.2,
    // 0,2 no alcanzaba a una persona andando (vuelos del 03/12 y 10/12/2026). A 0,4 subió solo el 03/12
    // (17:05 y 17:06); ahora la altura objetivo corrige esas subidas (ADR-006).
    private val maxApproachMps: Double = 0.5,
    /** Con la persona a un lado el sensor no la mide: se acerca por el tamaño del recuadro, más despacio. */
    private val offCenterApproachMps: Double = 0.3,
    /** Distancia ≈ esto / ancho del recuadro (329 muestras de vuelo, 03/12 y 10/12/2026, entre 1 y 3 m). */
    private val widthToDistanceM: Double = 0.44,
    /** Con algo más cerca que esto delante no avanza nunca, vea a quien vea. */
    private val minFrontClearM: Double = 1.0,
    /** Con la cámara más inclinada hacia abajo que esto no se acerca: el sensor puede pasar por encima de alguien agachado. */
    private val noApproachPitchDeg: Double = -15.0,
    /** Medio campo de visión vertical del vídeo (estimado: ~45° en 16:9). */
    private val halfVFovDeg: Double = 22.5,
    /** Límites de la inclinación de la cámara para seguir a la persona, en el aire y en tierra (el SDK da −90…+60°). */
    private val gimbalPitchMinDeg: Double = -45.0,
    private val gimbalPitchMaxDeg: Double = 20.0,
    private val groundPitchMaxDeg: Double = 45.0,
    /** Dónde se deja la cabeza (borde de arriba del recuadro): al 20 % de la imagen desde arriba (ADR-008). */
    private val aimTopY: Double = -0.6,
    /** La altura objetivo queda esto por debajo de lo alto de la cabeza: a la altura de la cara. */
    private val faceBelowTopM: Double = 0.2,
    /** Suavizado de la altura de la cabeza por imagen, y cambio mínimo de la altura objetivo por ella. */
    private val headSmoothing: Double = 0.2,
    private val followStepM: Double = 0.1,
    /** Giro según la velocidad de la persona: suavizado, velocidad sin efecto, °/s por cada «una vez más» y tope. */
    private val speedSmoothing: Double = 0.3,
    private val speedDeadbandDps: Double = 10.0,
    private val speedRefDps: Double = 30.0,
    private val maxYawBoost: Double = 2.5,
    /** Aterrizando con la altura por debajo de esto, la pantalla ya lo da por en tierra. */
    private val touchdownM: Double = 0.05,
    /** Diferencia de inclinación que no se corrige: evita que la cámara tiemble. */
    private val pitchDeadbandDeg: Double = 5.0,
    // 0,6 m/s: el 10/12/2026 (16:31:34) perdió el posicionamiento retrocediendo a 0,6 y derivó a esa velocidad.
    private val maxRetreatMps: Double = 0.4,
    /** Aceleración máxima al avanzar o retroceder: quita los tirones. */
    private val forwardAccelMps2: Double = 0.8,
    /** Solo se desplaza con la persona así de centrada respecto al morro: si no, el sensor delantero mide otra cosa. */
    private val centeredDeg: Double = 12.0,
    /** Por debajo de esto el sensor puede dejar de ver (zona ciega): un «nada a la vista» justo después cuenta como cerca. */
    private val nearM: Double = 0.6,
    /** Se usa la mediana de las lecturas del sensor delantero de este periodo: filtra los saltos. */
    private val frontWindowMs: Long = 600,
    /** Más lejos que esto no se acerca: una detección sin nada a esa distancia no es fiable. */
    private val maxFollowRangeM: Double = 5.0,
    /** No retrocede con menos espacio libre detrás, ni sin dato del sensor trasero. */
    private val rearMinM: Double = 1.0,
    /** En ATTI más de esto, aterriza: sin posicionamiento deriva sin freno (10/12/2026: 2,5 m hacia atrás en 5 s). */
    private val attiLandMs: Long = 500,
    /** Despegue automático: tiempo seguido cumpliendo las condiciones y cuenta atrás. */
    private val autoSeenMs: Long = 2_000,
    private val autoCountdownMs: Long = 3_000,
    /** Despegue automático: ancho máximo del recuadro (≈ 1,5 m) y distancia mínima del sensor. Sin mínimo de batería (ADR-007). */
    private val autoMaxWidth: Double = 0.29,
    private val autoMinFrontM: Double = 1.5,
    /** En un vuelo que empezó solo, aterriza tras este tiempo sin ver a nadie. */
    private val autoNoPersonLandMs: Long = 15_000,
    private val takeoffTimeoutMs: Long = 15_000,
    private val telemetryTimeoutMs: Long = 1_000,
    private val landRetryMs: Long = 2_000,
) {
    var phase = Phase.ON_GROUND
        private set
    private var phaseStartMs = 0L
    private var lastAltitudeMs = 0L
    private var takeoffRequested = false
    private var landRequested = false
    private var landingSeen = false
    private var takeoffRejected = false
    private var lastCutMs: Long? = null
    private var lastCancelMs: Long? = null
    private var attiSinceMs: Long? = null

    // Estado del seguimiento; se reinicia al entrar en HOLDING.
    private var smoothedOffset: Double? = null
    private var lastSampleId: Long? = null
    private var targetBearing: Double? = null
    private var lastPersonMs: Long? = null
    private var lastNear: Pair<Long, Double>? = null
    private var yawCmd = 0.0
    private var forwardCmd = 0.0
    private var lastHoverMs: Long? = null
    private val frontSamples = ArrayDeque<Pair<Long, Double>>()
    private var smoothedTopY: Double? = null
    private var targetPitch: Double? = null
    private var lastWorldBearing: Pair<Long, Double>? = null
    /** Lo que ▲/▼ han desplazado la altura respecto a la cara. */
    private var followOffsetM = 0.0

    /** Altura estimada de lo alto de la cabeza (m, suavizada); null si no se sabe. */
    var headM: Double? = null
        private set
    /** Velocidad angular de la persona alrededor del dron (°/s, suavizada) y multiplicador del giro que da. */
    var personSpeedDps = 0.0
        private set
    var yawBoost = 1.0
        private set

    /** Altura a la que se mantiene en el aire; null hasta que la app toma el control tras el despegue. */
    var targetAltitudeM: Double? = null
        private set

    /** Casilla «Despegar al ver a una persona» marcada. Se desmarca sola al despegar o al dejar el suelo. */
    var autoArmed = false
        private set
    /** Por qué no despega solo ahora mismo (null si no está marcada o si todo se cumple). */
    var autoBlocker: String? = null
        private set
    /** Segundos que faltan para el despegue automático (3, 2, 1) o null si no hay cuenta atrás. */
    var autoCountdownS: Int? = null
        private set
    private var autoOkSinceMs: Long? = null
    private var countdownStartMs: Long? = null
    private var autoFlight = false

    /** Botón DESPEGAR: solo vale en tierra. Desmarca el despegue automático: un despegue por vez. */
    fun requestTakeoff() {
        if (phase != Phase.ON_GROUND) return
        takeoffRequested = true
        armAutoTakeoff(false)
    }

    /** Casilla del despegue automático: solo se puede marcar en tierra. */
    fun armAutoTakeoff(on: Boolean) {
        autoArmed = on && phase == Phase.ON_GROUND
        autoOkSinceMs = null
        countdownStartMs = null
        autoCountdownS = null
        autoBlocker = null
    }

    /**
     * Botones ▲/▼: cambia la altura objetivo en [deltaM], entre [minTargetM] y [maxTargetM], y la deja
     * desplazada eso respecto a la cara mientras la sigue (ADR-008). Solo en el aire.
     */
    fun changeTargetAltitude(deltaM: Double) {
        val target = targetAltitudeM ?: return
        targetAltitudeM = cm(target + deltaM).coerceIn(minTargetM, maxTargetM)
        followOffsetM = cm(followOffsetM + deltaM).coerceIn(minTargetM - maxTargetM, maxTargetM - minTargetM)
    }

    /**
     * Para la pantalla: en el aire (ATERRIZAR) o en tierra (DESPEGAR). Aterrizando con la altura a 0 ya
     * está en tierra: el dron dice «volando» 2–6 s más con los motores girando (vuelos reales del
     * 03/12 y 10/12/2026) y en el simulador hasta 3,5 min (ADR-008).
     */
    fun isAirborne(t: Telemetry): Boolean {
        if (phase == Phase.LANDING && t.altitudeM?.let { it < touchdownM } == true) return false
        return phase != Phase.ON_GROUND || t.isFlying == true
    }

    /** Botón ATERRIZAR: vale siempre (en tierra solo si el dron vuela). */
    fun requestLanding() {
        landRequested = true
    }

    /** El dron ha rechazado la orden de despegue (p. ej. `StartTakeoff:-7` tras un vuelo simulado). */
    fun takeoffRejected() {
        if (phase == Phase.TAKING_OFF) takeoffRejected = true
    }

    /** El mando ha recuperado el control: la app deja de enviar órdenes de vuelo. */
    fun pilotTookControl() {
        if (phase != Phase.ON_GROUND && phase != Phase.LANDING) phase = Phase.MANUAL
    }

    fun tick(raw: Telemetry, nowMs: Long): Command {
        // Una altura NaN o infinita no es un dato: sin esto NaN nunca supera el techo ni caduca.
        val t = if (raw.altitudeM?.isFinite() == false) raw.copy(altitudeM = null) else raw
        if (t.altitudeM != null) lastAltitudeMs = nowMs

        if (phase == Phase.MANUAL) {
            if (landRequested) return land("aterrizaje pedido", nowMs)
            if (t.isFlying == false) enter(Phase.ON_GROUND, nowMs)
            return Command.None
        }

        if (phase == Phase.ON_GROUND) {
            // Vuela pese a estar «en tierra»: la app se reinició en vuelo. ATERRIZAR debe funcionar.
            // Sin enlace no se sabe si vuela: la petición queda pendiente hasta saberlo.
            if (landRequested) {
                if (t.isFlying == true) return land("aterrizaje pedido", nowMs)
                if (t.isFlying == false) landRequested = false
            }
            val auto = !takeoffRequested && autoTakeoffDue(t, nowMs)
            if (!takeoffRequested && !auto) return if (autoArmed && t.isFlying == false) aimOnGround(t, nowMs) else Command.None
            takeoffRequested = false
            if (t.isFlying != false) return Command.None // sin enlace o ya en vuelo: no se despega
            lastAltitudeMs = nowMs
            takeoffRejected = false
            lastCutMs = null
            lastCancelMs = null
            enter(Phase.TAKING_OFF, nowMs) // desmarca la casilla: un despegue por vez
            autoFlight = auto
            return Command.TakeOff
        }
        if (phase == Phase.LANDING) {
            if (t.isFlying == false) {
                landRequested = false
                enter(Phase.ON_GROUND, nowMs)
                return Command.None
            }
            if (t.isLanding) {
                landingSeen = true
                landRequested = false
                return Command.None
            }
            // Empezó a aterrizar y ya no: el piloto lo canceló con el mando y manda él.
            if (landingSeen && t.isFlying == true) {
                phase = Phase.MANUAL
                return Command.None
            }
            // La orden puede perderse (sin enlace) o aceptarse sin efecto (al final del despegue
            // automático); las dos pasaron el 19/11/2026. Se repite hasta ver el modo de aterrizaje.
            if (landRequested) return land("aterrizaje pedido de nuevo", nowMs)
            if (nowMs - phaseStartMs > landRetryMs) return land("reintento", nowMs)
            return Command.None
        }

        // Despegue rechazado y el dron sigue en el suelo: no hay nada que aterrizar ni que esperar.
        // Si pese al rechazo vuela, sigue el flujo normal con sus abortos.
        if (phase == Phase.TAKING_OFF && takeoffRejected && t.isFlying == false) {
            landRequested = false
            enter(Phase.ON_GROUND, nowMs)
            return Command.None
        }

        attiSinceMs = if (phase == Phase.HOLDING && t.isAtti) attiSinceMs ?: nowMs else null
        abortReason(t, nowMs)?.let { return land(it, nowMs) }

        // El dron ha empezado a aterrizar sin pedírselo la app (el piloto con el mando, batería
        // baja…): la app deja de mandar joysticks y lo acompaña hasta el suelo. Sin esto se quedaba
        // parado a 0,5 m esperando una confirmación que nadie daba (simulador, 26/11/2026).
        if (phase == Phase.HOLDING && t.isLanding) {
            landingSeen = true
            enter(Phase.LANDING, nowMs)
            return Command.None
        }

        // Ni despegando ni aterrizando (el aterrizaje del corte, ya cancelado): la app toma los joysticks.
        if (phase == Phase.TAKING_OFF && t.isFlying == true && !t.isAutoTakeoff && !t.isLanding) {
            enter(Phase.HOLDING, nowMs)
            // Empieza donde lo deja el corte; ▲/▼ la cambian después.
            targetAltitudeM = (t.altitudeM ?: takeoverAltitudeM).coerceIn(minTargetM, maxTargetM)
        }
        if (phase != Phase.HOLDING) {
            val cut = lastCutMs
            val cancel = lastCancelMs
            // No se pudo cancelar el aterrizaje del corte y el dron ha llegado al suelo.
            if (cut != null && t.isFlying == false) {
                enter(Phase.ON_GROUND, nowMs)
                return Command.None
            }
            // Las dos órdenes se repiten cada [cutRetryMs] hasta que el dron cambia de modo.
            if (cut != null && t.isLanding) {
                if (cancel != null && nowMs - cancel < cutRetryMs) return Command.None
                lastCancelMs = nowMs
                return Command.CancelLanding
            }
            val high = t.altitudeM != null && t.altitudeM >= takeoverAltitudeM
            if (t.isFlying != true || !t.isAutoTakeoff || !high) return Command.None
            if (cut != null && nowMs - cut < cutRetryMs) return Command.None
            lastCutMs = nowMs
            return Command.CutTakeoff
        }

        val dt = ((nowMs - (lastHoverMs ?: nowMs)) / 1000.0).coerceIn(0.0, 0.5)
        lastHoverMs = nowMs
        val gimbal = t.gimbalYawDeg?.takeIf { it.isFinite() }
        val pitch = t.gimbalPitchDeg?.takeIf { it.isFinite() }
        if (track(t, nowMs, gimbal, pitch)) followHead(t, pitch)
        // Hacia la altura objetivo, más despacio al acercarse; sin dato de altura o dentro del margen, quieto.
        val heightError = targetAltitudeM?.let { target -> t.altitudeM?.let { target - it } }
        val vertical = if (heightError != null && abs(heightError) > holdBandM) heightError.coerceIn(-verticalMps, verticalMps) else 0.0
        val bearing = targetBearing

        // El gimbal va hacia la persona (rápido); sin ella espera [gimbalHoldMs] y vuelve al centro.
        val lostFor = lastPersonMs?.let { nowMs - it }
        val gimbalWanted = when {
            gimbal == null -> 0.0
            bearing != null -> gimbalGain * (bearing.coerceIn(gimbalLeftLimitDeg, gimbalRightLimitDeg) - gimbal)
            lostFor != null && lostFor < gimbalHoldMs -> 0.0
            else -> -gimbalGain * gimbal
        }.coerceIn(-maxGimbalDps, maxGimbalDps)
        val gimbalAtLimit = gimbal != null &&
            ((gimbal >= gimbalRightLimitDeg && gimbalWanted > 0) || (gimbal <= gimbalLeftLimitDeg && gimbalWanted < 0))
        val gimbalDps = if (gimbalAtLimit) 0.0 else gimbalWanted

        val pitchDps = pitchSpeed(pitch, lostFor, gimbalPitchMinDeg, gimbalPitchMaxDeg)

        // El dron gira hacia la persona (lento) para que el gimbal vuelva al centro; sin persona, se para.
        // Cuanto más deprisa se mueve ella, más fuerte corrige (ADR-008).
        yawBoost = (1 + maxOf(0.0, abs(personSpeedDps) - speedDeadbandDps) / speedRefDps).coerceAtMost(maxYawBoost)
        val yawWanted = bearing?.let {
            (Math.signum(it) * maxOf(0.0, abs(it) - bodyDeadbandDeg) * bodyYawGain * yawBoost).coerceIn(-maxYawDps, maxYawDps)
        } ?: 0.0
        yawCmd = approach(yawCmd, yawWanted, yawAccelDps2 * dt)
        forwardCmd = approach(forwardCmd, forwardSpeed(bearing, gimbal, pitch, t, nowMs), forwardAccelMps2 * dt)
        return Command.Hover(vertical, yawCmd, forwardCmd, gimbalDps, pitchDps)
    }

    /**
     * Lee la persona de [t]. Con cada imagen nueva actualiza su dirección respecto al morro, su
     * velocidad angular y la inclinación que deja su cabeza en [aimTopY]. true = imagen nueva.
     */
    private fun track(t: Telemetry, nowMs: Long, gimbal: Double?, pitch: Double?): Boolean {
        // Un desvío fuera de [-1, 1] o no finito (detector roto) se recorta o se ignora.
        val seen = t.personOffsetX?.takeIf { it.isFinite() }?.coerceIn(-1.0, 1.0)
        if (seen == null) {
            smoothedOffset = null
            targetBearing = null
            smoothedTopY = null
            targetPitch = null
            lastWorldBearing = null
            personSpeedDps = 0.0
            return false
        }
        lastPersonMs = nowMs
        // Cada detección se usa una vez: repetir la misma imagen mientras el gimbal ya gira
        // corregiría dos veces el mismo desvío (revisión del 03/12/2026).
        val fresh = t.personSampleId == null || t.personSampleId != lastSampleId
        if (!fresh && targetBearing != null) return false
        lastSampleId = t.personSampleId
        val smoothed = smoothedOffset?.let { it + offsetSmoothing * (seen - it) } ?: seen
        smoothedOffset = smoothed
        // Dirección de la persona respecto al morro: lo que gira el gimbal más su posición en la imagen.
        val bearing = (gimbal ?: 0.0) + smoothed * halfFovDeg
        targetBearing = bearing
        // Su velocidad: lo que cambia su dirección respecto al norte (rumbo del dron + dirección) por segundo.
        val world = t.headingDeg?.takeIf { it.isFinite() }?.let { it + bearing }
        val before = lastWorldBearing
        lastWorldBearing = world?.let { nowMs to it }
        if (world != null && before != null) {
            val dtS = (nowMs - before.first) / 1000.0
            val turned = ((world - before.second) % 360 + 540) % 360 - 180 // de -180 a 180: cruzar el norte no es una vuelta
            if (dtS in 0.05..1.0) personSpeedDps += speedSmoothing * (turned / dtS - personSpeedDps)
        }
        // En vertical: inclinación de la cámara más lo que falta para dejar la cabeza en [aimTopY].
        val top = t.personTopY?.takeIf { it.isFinite() }?.coerceIn(-1.0, 1.0)
        val smoothedTop = top?.let { y -> smoothedTopY?.let { it + offsetSmoothing * (y - it) } ?: y }
        smoothedTopY = smoothedTop
        targetPitch = smoothedTop?.let { (pitch ?: 0.0) + (aimTopY - it) * halfVFovDeg }
        return true
    }

    /**
     * Inclinación de la cámara hacia [targetPitch] entre [minDeg] y [maxDeg] (si se agacha, baja con
     * ella); sin persona espera [gimbalHoldMs] y vuelve a horizontal.
     */
    private fun pitchSpeed(pitch: Double?, lostFor: Long?, minDeg: Double, maxDeg: Double): Double {
        val target = targetPitch
        return when {
            pitch == null -> 0.0
            target != null -> (target.coerceIn(minDeg, maxDeg) - pitch).let { if (abs(it) <= pitchDeadbandDeg) 0.0 else gimbalGain * it }
            lostFor != null && lostFor < gimbalHoldMs -> 0.0
            abs(pitch) <= 1.0 -> 0.0
            else -> -gimbalGain * pitch
        }.coerceIn(-maxGimbalDps, maxGimbalDps)
    }

    /** En tierra con la casilla marcada: la cámara sube a buscarle la cabeza, para que se le vea entera (ADR-008). */
    private fun aimOnGround(t: Telemetry, nowMs: Long): Command {
        val pitch = t.gimbalPitchDeg?.takeIf { it.isFinite() } ?: return Command.None // sin dato del gimbal no lo mueve
        track(t, nowMs, t.gimbalYawDeg?.takeIf { it.isFinite() }, pitch)
        return Command.AimCamera(pitchSpeed(pitch, lastPersonMs?.let { nowMs - it }, 0.0, groundPitchMaxDeg))
    }

    /**
     * Con cada imagen nueva, altura de lo alto de la cabeza = altura del dron + distancia × tan(ángulo
     * del borde de arriba), y la altura objetivo pasa a la de la cara más lo de ▲/▼ (ADR-008). Solo con
     * la cabeza a la vista y la cámara quieta: moviéndose, la imagen y el ángulo leído no son del mismo instante.
     */
    private fun followHead(t: Telemetry, pitch: Double?) {
        val top = t.personTopY?.takeIf { it.isFinite() } ?: return
        val alt = t.altitudeM ?: return
        val target = targetAltitudeM ?: return
        if (pitch == null || t.personTopCut) return
        val aim = targetPitch?.coerceIn(gimbalPitchMinDeg, gimbalPitchMaxDeg) ?: return
        if (abs(aim - pitch) > pitchDeadbandDeg) return
        // La menor de las dos: agachada, el sensor le pasa por encima y mide la pared (4,5 m el 10/12/2026).
        val byBox = t.personWidth?.takeIf { it.isFinite() && it > 0 }?.let { widthToDistanceM / it }
        val bySensor = personDistance(t)?.takeIf { !it.second }?.first
        val d = listOfNotNull(byBox, bySensor).minOrNull()?.takeIf { it <= maxFollowRangeM } ?: return
        val head = alt + d * Math.tan(Math.toRadians(pitch - top * halfVFovDeg))
        val smoothed = headM?.let { it + headSmoothing * (head - it) } ?: head
        headM = smoothed
        val wanted = cm(smoothed - faceBelowTopM + followOffsetM).coerceIn(minTargetM, maxTargetM)
        if (abs(wanted - target) >= followStepM - 1e-6) targetAltitudeM = wanted
    }

    /** Redondeo a cm: diez pulsaciones de 0,1 no deben dejar 1,0999999. */
    private fun cm(m: Double) = Math.round(m * 100) / 100.0

    /**
     * Cuenta del despegue automático: [autoSeenMs] seguidos sin nada que lo impida y después
     * [autoCountdownMs] de cuenta atrás; cualquier fallo vuelve a empezar. true = despegar ya.
     */
    private fun autoTakeoffDue(t: Telemetry, nowMs: Long): Boolean {
        if (!autoArmed) return false
        autoBlocker = autoReason(t)
        if (autoBlocker != null) {
            autoOkSinceMs = null
            countdownStartMs = null
            autoCountdownS = null
            return false
        }
        val okSince = autoOkSinceMs ?: nowMs.also { autoOkSinceMs = it }
        if (nowMs - okSince < autoSeenMs) return false
        val countdown = countdownStartMs ?: nowMs.also { countdownStartMs = it }
        val left = autoCountdownMs - (nowMs - countdown)
        if (left <= 0) return true
        autoCountdownS = ((left + 999) / 1000).toInt()
        return false
    }

    /**
     * Distancia a la persona para la pantalla y si es estimada: con ella centrada delante del morro, la
     * del sensor delantero; si no, la del recuadro (≈ [widthToDistanceM] / ancho). null si no se sabe.
     */
    fun personDistance(t: Telemetry): Pair<Double, Boolean>? {
        val x = t.personOffsetX?.takeIf { it.isFinite() } ?: return null
        val front = t.frontM?.takeIf { it.isFinite() && it > 0 && it <= maxFollowRangeM }
        if (front != null && abs(x * halfFovDeg + (t.gimbalYawDeg ?: 0.0)) <= centeredDeg) return front to false
        val width = t.personWidth?.takeIf { it.isFinite() && it > 0 } ?: return null
        return (widthToDistanceM / width).takeIf { it <= maxFollowRangeM }?.let { it to true }
    }

    /** Lo que impide ahora el despegue automático, en palabras para la pantalla; null si nada (ADR-005). */
    private fun autoReason(t: Telemetry): String? {
        val x = t.personOffsetX?.takeIf { it.isFinite() }
        val width = t.personWidth?.takeIf { it.isFinite() && it > 0 }
        val front = t.frontM?.takeIf { it.isFinite() && it > 0 }
        val centered = x != null && abs(x * halfFovDeg + (t.gimbalYawDeg ?: 0.0)) <= centeredDeg
        return when {
            t.isFlying != false -> "sin conexión con el dron"
            t.isOverheating -> "el dron avisa de calor"
            x == null -> "no ve a nadie"
            (t.personScore ?: 0.0) < ACQUIRE_SCORE -> "persona poco clara"
            t.personTopCut -> "aléjate: no se te ve la cabeza"
            width == null || width > autoMaxWidth -> "aléjate: estás a menos de 1,5 m"
            // El sensor solo mide lo que tiene delante del morro: si la ve centrada, también decide él.
            centered && front != null && front < autoMinFrontM -> "aléjate: el sensor te mide a menos de 1,5 m"
            else -> null
        }
    }

    /**
     * Avance para quedarse a [followDistanceM] de la persona. Con ella centrada respecto al morro, la
     * distancia la da el sensor delantero (va fijo al morro); a un lado, el tamaño del recuadro, más
     * despacio y solo con [minFrontClearM] libres delante. Con la cámara inclinada hacia abajo no se
     * acerca. Retroceder no exige verla: si algo está demasiado cerca delante, se aparta (revisión del
     * 03/12/2026: de cerca el detector deja de verla y el dron se quedaba quieto).
     */
    private fun forwardSpeed(bearingDeg: Double?, gimbal: Double?, pitch: Double?, t: Telemetry, nowMs: Long): Double {
        // En ATTI el dron no controla su velocidad: una orden de avance lo inclina y deriva (vuelo del 03/12/2026, 17:04:56).
        if (t.isAtti) return 0.0
        val raw = t.frontM?.takeIf { it.isFinite() && it > 0 }
        val reading = raw?.takeIf { it <= maxFollowRangeM }
        if (reading != null) {
            frontSamples.addLast(nowMs to reading)
            if (reading < nearM) lastNear = nowMs to reading
        } else if (raw != null) {
            // «Nada a la vista» justo tras ver algo muy cerca: puede ser la zona ciega del sensor.
            lastNear?.takeIf { nowMs - it.first <= NEAR_MEMORY_MS }?.let { frontSamples.addLast(nowMs to it.second) }
        }
        while (frontSamples.isNotEmpty() && nowMs - frontSamples.first().first > frontWindowMs) frontSamples.removeFirst()
        if (t.frontM == null) frontSamples.clear() // sin dato reciente del sensor no se desplaza
        // Mediana baja de la ventana (quita los saltos a lo lejos) y nunca más lejos que la última lectura.
        val sorted = frontSamples.map { it.second }.sorted()
        // null = el sensor no ve nada a menos de [maxFollowRangeM] (libre); sin dato ya se ha salido arriba.
        val front = if (sorted.isEmpty()) null else minOf(sorted[(sorted.size - 1) / 2], frontSamples.last().second)
        if (front == null && raw == null) return 0.0
        val error = front?.let { it - followDistanceM }
        if (error != null && error < -distanceBandM) {
            val rearClear = t.rearM?.let { it.isFinite() && it >= rearMinM } == true
            return if (rearClear) -minOf(maxRetreatMps, distanceGain * (-error - distanceBandM)) else 0.0
        }
        // Agachada, el sensor puede pasarle por encima y medir «libre» (ADR-006).
        if (pitch != null && pitch < noApproachPitchDeg) return 0.0
        if (bearingDeg == null || gimbal == null) return 0.0
        if (abs(bearingDeg) <= centeredDeg) {
            return if (error != null && error > distanceBandM) minOf(maxApproachMps, distanceGain * (error - distanceBandM)) else 0.0
        }
        // A un lado el sensor no la mide: se estima por el recuadro, con el sensor solo como freno.
        if (front != null && front < minFrontClearM) return 0.0
        val width = t.personWidth?.takeIf { it.isFinite() && it > 0 } ?: return 0.0
        val estimated = (widthToDistanceM / width).takeIf { it <= maxFollowRangeM } ?: return 0.0
        val estError = estimated - followDistanceM
        return if (estError > distanceBandM) minOf(offCenterApproachMps, distanceGain * (estError - distanceBandM)) else 0.0
    }

    /**
     * Acerca [current] a [target] como mucho [maxStep] por ciclo. Si hay que frenar (incluido cambiar de
     * sentido) se frena el doble de rápido, pero se pasa por 0 antes de acelerar al otro lado.
     */
    private fun approach(current: Double, target: Double, maxStep: Double): Double {
        val braking = current != 0.0 && Math.signum(target - current) == -Math.signum(current)
        if (!braking) return current + (target - current).coerceIn(-maxStep, maxStep)
        val brake = 2 * maxStep
        if (Math.signum(target) != -Math.signum(current)) return current + (target - current).coerceIn(-brake, brake)
        // Cambio de sentido: frena hasta 0 al doble y, con lo que sobre del ciclo, acelera al otro lado.
        if (abs(current) > brake) return current - Math.signum(current) * brake
        val rest = (1 - abs(current) / brake) * maxStep
        return Math.signum(target) * minOf(abs(target), rest)
    }

    private fun abortReason(t: Telemetry, nowMs: Long): String? = when {
        landRequested -> "aterrizaje pedido"
        phase == Phase.HOLDING && t.isFlying == false -> "el dron ya no vuela"
        attiSinceMs?.let { nowMs - it >= attiLandMs } == true -> "sin posicionamiento (ATTI): deriva sin control"
        phase == Phase.HOLDING && autoFlight && nowMs - (lastPersonMs ?: phaseStartMs) >= autoNoPersonLandMs ->
            "${autoNoPersonLandMs / 1000} s sin ver a nadie (vuelo automático)"
        t.altitudeM != null && t.altitudeM > maxAltitudeM -> "altura ${t.altitudeM} m > $maxAltitudeM m"
        nowMs - lastAltitudeMs > telemetryTimeoutMs -> "sin dato de altura"
        phase == Phase.TAKING_OFF && nowMs - phaseStartMs > takeoffTimeoutMs -> "tiempo agotado en $phase"
        else -> null
    }

    private fun land(reason: String, nowMs: Long): Command {
        landRequested = false
        landingSeen = false
        enter(Phase.LANDING, nowMs)
        return Command.Land(reason)
    }

    private fun enter(p: Phase, nowMs: Long) {
        if (p == Phase.HOLDING && phase != Phase.HOLDING) {
            smoothedOffset = null
            lastSampleId = null
            targetBearing = null
            lastPersonMs = null
            lastNear = null
            yawCmd = 0.0
            forwardCmd = 0.0
            lastHoverMs = null
            frontSamples.clear()
            smoothedTopY = null
            targetPitch = null
            lastWorldBearing = null
            personSpeedDps = 0.0
            yawBoost = 1.0
            headM = null
            followOffsetM = 0.0
        }
        if (p != Phase.HOLDING) targetAltitudeM = null
        if (p != Phase.ON_GROUND && autoArmed) armAutoTakeoff(false) // un despegue por vez
        if (p == Phase.ON_GROUND) autoFlight = false
        phase = p
        phaseStartMs = nowMs
    }
}
