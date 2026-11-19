package com.huginzain.pruebadespegue

/** Fases de la prueba de despegue. */
enum class Phase { ON_GROUND, TAKING_OFF, HOLDING, LANDING, MANUAL }

/** Telemetría mínima que necesita la prueba; `isFlying` y `altitudeM` son null si no hay enlace o dato. */
data class Telemetry(
    val isFlying: Boolean?,
    val isAutoTakeoff: Boolean,
    val altitudeM: Double?,
    /** El dron está en modo de aterrizaje automático. */
    val isLanding: Boolean = false,
)

/** Orden que la actividad traduce a llamadas del MSDK. */
sealed interface Command {
    data object None : Command
    data object TakeOff : Command
    /** Quedarse quieto: velocidad cero en los tres ejes con joysticks virtuales. */
    data object Hover : Command
    data class Land(val reason: String) : Command
}

/**
 * Lógica pura de la prueba: despegar, quedarse quieto a la altura del despegue automático
 * y aterrizar, con abortos. La app nunca ordena subir: a [takeoverAltitudeM] corta el despegue
 * automático pidiendo velocidad cero, y aterriza si lee más de [maxAltitudeM]. Sin dependencias de DJI ni de Android, para probarla en la JVM. Se llama a
 * 10 Hz con [tick].
 */
class TakeoffController(
    private val maxAltitudeM: Double = 1.0,
    /**
     * Altura a la que la app corta el despegue automático, que en vuelo real sube hasta ~1,6 m.
     * En simulador el dron sube ~0,3 m más desde que se alcanza hasta que obedece.
     */
    private val takeoverAltitudeM: Double = 0.5,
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

    /** Botón DESPEGAR: solo vale en tierra. */
    fun requestTakeoff() {
        if (phase == Phase.ON_GROUND) takeoffRequested = true
    }

    /** Botón ATERRIZAR: vale siempre (en tierra solo si el dron vuela). */
    fun requestLanding() {
        landRequested = true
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
            if (!takeoffRequested) return Command.None
            takeoffRequested = false
            if (t.isFlying != false) return Command.None // sin enlace o ya en vuelo: no se despega
            lastAltitudeMs = nowMs
            enter(Phase.TAKING_OFF, nowMs)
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

        abortReason(t, nowMs)?.let { return land(it, nowMs) }

        val highEnough = t.altitudeM != null && t.altitudeM >= takeoverAltitudeM
        if (phase == Phase.TAKING_OFF && t.isFlying == true && (!t.isAutoTakeoff || highEnough)) {
            enter(Phase.HOLDING, nowMs)
        }
        return if (phase == Phase.HOLDING) Command.Hover else Command.None
    }

    private fun abortReason(t: Telemetry, nowMs: Long): String? = when {
        landRequested -> "aterrizaje pedido"
        phase == Phase.HOLDING && t.isFlying == false -> "el dron ya no vuela"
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
        phase = p
        phaseStartMs = nowMs
    }
}
