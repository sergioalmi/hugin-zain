package com.huginzain.pruebadespegue

import android.app.Activity
import android.graphics.Color
import android.graphics.Typeface
import android.content.res.ColorStateList
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.StateListDrawable
import androidx.core.content.res.ResourcesCompat
import androidx.core.graphics.ColorUtils
import android.os.BatteryManager
import android.text.SpannableStringBuilder
import android.text.style.RelativeSizeSpan
import android.text.style.StyleSpan
import android.view.Gravity
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.util.Log
import android.util.TypedValue
import android.view.SurfaceHolder
import android.view.SurfaceView
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.WindowManager
import android.widget.Button
import android.widget.CheckBox
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.HorizontalScrollView
import android.widget.ImageView
import android.widget.ScrollView
import android.widget.TextView
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import dji.sdk.keyvalue.key.BatteryKey
import dji.sdk.keyvalue.key.DJIKey
import dji.sdk.keyvalue.key.FlightControllerKey
import dji.sdk.keyvalue.key.GimbalKey
import dji.sdk.keyvalue.key.KeyTools
import dji.sdk.keyvalue.value.common.ComponentIndexType
import dji.sdk.keyvalue.value.common.EmptyMsg
import dji.sdk.keyvalue.value.common.LocationCoordinate2D
import dji.sdk.keyvalue.value.flightcontroller.FailsafeAction
import dji.sdk.keyvalue.value.flightcontroller.FlightControlAuthorityChangeReason
import dji.sdk.keyvalue.value.flightcontroller.FlightCoordinateSystem
import dji.sdk.keyvalue.value.flightcontroller.FlightMode
import dji.sdk.keyvalue.value.flightcontroller.ChipOverHeatLevel
import dji.sdk.keyvalue.value.flightcontroller.RollPitchControlMode
import dji.sdk.keyvalue.value.flightcontroller.VerticalControlMode
import dji.sdk.keyvalue.value.flightcontroller.VirtualStickFlightControlParam
import dji.sdk.keyvalue.value.flightcontroller.YawControlMode
import dji.v5.common.callback.CommonCallbacks
import dji.v5.common.error.IDJIError
import dji.v5.manager.KeyManager
import dji.v5.manager.aircraft.simulator.InitializationSettings
import dji.v5.manager.aircraft.perception.PerceptionManager
import dji.v5.manager.aircraft.perception.data.ObstacleData
import dji.v5.manager.aircraft.perception.listener.ObstacleDataListener
import dji.v5.manager.aircraft.simulator.SimulatorManager
import dji.v5.manager.aircraft.virtualstick.VirtualStickManager
import dji.v5.manager.aircraft.virtualstick.VirtualStickState
import dji.v5.manager.aircraft.virtualstick.VirtualStickStateListener
import dji.v5.manager.datacenter.MediaDataCenter
import dji.v5.manager.interfaces.ICameraStreamManager
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.sin
import kotlin.system.exitProcess

/**
 * Pantalla de la prueba: DESPEGAR, ATERRIZAR y CERRAR. Traduce las órdenes de [TakeoffController]
 * a llamadas del MSDK en un bucle a 10 Hz.
 */
class MainActivity : Activity() {

    private val controller = TakeoffController()
    private val handler = Handler(Looper.getMainLooper())
    private val keys = KeyManager.getInstance()
    private val sticks = VirtualStickManager.getInstance()

    private val altitudeKey = KeyTools.createKey(FlightControllerKey.KeyAltitude)
    private val isFlyingKey = KeyTools.createKey(FlightControllerKey.KeyIsFlying)
    private val flightModeKey = KeyTools.createKey(FlightControllerKey.KeyFlightMode)
    private val connectionKey = KeyTools.createKey(FlightControllerKey.KeyConnection)
    private val confirmNeededKey = KeyTools.createKey(FlightControllerKey.KeyIsLandingConfirmationNeeded)
    private val failsafeKey = KeyTools.createKey(FlightControllerKey.KeyFailsafeAction)
    private val ultrasonicKey = KeyTools.createKey(FlightControllerKey.KeyUltrasonicHeight)
    private val velocityKey = KeyTools.createKey(FlightControllerKey.KeyAircraftVelocity)
    private val batteryKey = KeyTools.createKey(BatteryKey.KeyChargeRemainingInPercent)
    private val batteryTempKey = KeyTools.createKey(BatteryKey.KeyBatteryTemperature)
    private val headingKey = KeyTools.createKey(FlightControllerKey.KeyCompassHeading)
    private val gimbalYawKey = KeyTools.createKey(GimbalKey.KeyYawRelativeToAircraftHeading, ComponentIndexType.LEFT_OR_MAIN)
    private val gimbalSpeedKey = KeyTools.createKey(GimbalKey.KeyRotateBySpeed, ComponentIndexType.LEFT_OR_MAIN)
    // Solo para la traza: la lectura relativa se congeló en la prueba de mesa del 03/12/2026; se comparan las tres.
    private val gimbalJointKey = KeyTools.createKey(GimbalKey.KeyGimbalJointAttitude, ComponentIndexType.LEFT_OR_MAIN)
    private val gimbalAttitudeKey = KeyTools.createKey(GimbalKey.KeyGimbalAttitude, ComponentIndexType.LEFT_OR_MAIN)
    // Solo para la traza: el 03/12/2026 (17:18) el dron no retrocedía aunque se le pedía; ¿freno anticolisión o posicionamiento?
    private val brakeKey = KeyTools.createKey(FlightControllerKey.KeyEmergencyBrakeDirection)
    private val visionLevelKey = KeyTools.createKey(FlightControllerKey.KeyVisionPositioningLevel)
    private val positioningKey = KeyTools.createKey(FlightControllerKey.KeyPositioningDataSource)
    private val chipHeatKey = KeyTools.createKey(FlightControllerKey.KeyChipOverHeatLevel)

    /** true cuando los joysticks virtuales y el modo avanzado están activos y se pueden enviar órdenes. */
    private var sticksReady = false
    /** true desde que el dron acepta los joysticks virtuales hasta que consta que los ha soltado. */
    private var sticksEnabled = false
    private var enablingSticks = false
    private var closing = false
    private var lastReleaseMs = 0L
    private var lastFailsafeMs = 0L
    private var lastHealthLogMs = 0L
    private var lastConfirmMs = 0L
    @Volatile private var lastEvent = "" // lo escriben callbacks del MSDK desde otros hilos
    private var wasConnected: Boolean? = null
    private val linkFlaps = LinkFlapDetector()
    private var gimbalLogged = false
    private var warnedFlapping = false
    private var wasSimulating: Boolean? = null
    private var lastTelemetryLogMs = 0L
    private var lastEnableMs = 0L
    private var stickFailures = 0
    private var wasPerson = false
    private var lastYawDps = 0.0 // último giro ordenado, para la traza
    private var lastCalibrationLogMs = 0L
    /** Última lectura de los sensores de obstáculos, tal cual la da el MSDK (llega desde otro hilo). */
    @Volatile private var obstacles: ObstacleData? = null
    @Volatile private var obstaclesAtMs = 0L
    private val obstacleListener = ObstacleDataListener {
        obstacles = it
        obstaclesAtMs = SystemClock.elapsedRealtime()
    }
    private var lastForwardMps = 0.0
    private var lastGimbalDps = 0.0
    private var lastGimbalPitchDps = 0.0
    private var lastVerticalMps = 0.0
    private var lastAutoState: String? = null
    /** Último rechazo del despegue por el dron, en palabras, y cuándo: sale 10 s en la franja roja. */
    private var takeoffRefusal: Pair<String, Long>? = null
    private var flightStartMs: Long? = null
    private var buttonsOpen = true
    private var gimbalStopTicks = 0

    private val streams = MediaDataCenter.getInstance().cameraStreamManager
    private lateinit var detector: PersonDetector
    private val link by lazy { MuninLink(this) }
    private val videoServer by lazy { VideoServer(link) }
    private val faceFeed by lazy { FaceFeed(link) }
    private lateinit var camerasPanel: CamerasPanel
    private lateinit var camerasButton: Button
    private lateinit var linkStatus: TextView
    private lateinit var linkButton: Button
    private lateinit var faceCard: LinearLayout
    private lateinit var faceName: TextView
    private lateinit var facePhoto: ImageView
    private var faceOpen = true
    private var facePhotoShown: android.graphics.Bitmap? = null
    private lateinit var boxOverlay: BoxOverlay
    private lateinit var statusText: TextView
    private lateinit var simulatorBox: CheckBox
    private lateinit var autoBox: CheckBox
    private lateinit var checkRow: LinearLayout
    private lateinit var takeoffButton: Button
    private lateinit var landButton: Button
    private lateinit var closeButton: Button
    private lateinit var upButton: Button
    private lateinit var downButton: Button
    private lateinit var stateChip: TextView
    private lateinit var altitudeChip: TextView
    private lateinit var distanceChip: TextView
    private lateinit var droneBatteryText: TextView
    private lateinit var rcBatteryText: TextView
    private lateinit var timeChip: TextView
    private lateinit var rearChip: TextView
    private lateinit var warningText: TextView
    /** Tipografía de marca (Michroma, res/font): marca, títulos de sección, pestañas y teclas. */
    private val DISPLAY: Typeface by lazy { ResourcesCompat.getFont(this, R.font.michroma) ?: CONDENSED_BOLD }
    /** Abre o cierra el menú lateral con el gesto: deslizar a la derecha en el tercio izquierdo lo abre; hacia la izquierda lo cierra. */
    private var menuSwipe: (Boolean) -> Unit = {}
    private var swipeX = -1f
    private var swipeY = 0f
    override fun dispatchTouchEvent(ev: MotionEvent): Boolean {
        when (ev.actionMasked) {
            MotionEvent.ACTION_DOWN -> { swipeX = ev.x; swipeY = ev.y }
            MotionEvent.ACTION_MOVE -> if (swipeX >= 0) {
                val dx = ev.x - swipeX
                if (abs(dx) > dp(70) && abs(dx) > 2 * abs(ev.y - swipeY)) {
                    // tercio izquierdo y no el borde: desde el borde mismo Android lo toma como «atrás» y cierra la app
                    if (dx > 0 && swipeX < window.decorView.width / 3) menuSwipe(true) else if (dx < 0) menuSwipe(false)
                    swipeX = -1f // un gesto, una acción
                }
            }
        }
        return super.dispatchTouchEvent(ev)
    }
    private lateinit var countdownText: TextView
    private lateinit var countdownRing: View
    private lateinit var countdownBox: FrameLayout
    private var lastCountdown: Int? = null

    private val loop = object : Runnable {
        override fun run() {
            tick()
            handler.postDelayed(this, TICK_MS)
        }
    }

    private val stickListener = object : VirtualStickStateListener {
        override fun onVirtualStickStateUpdate(state: VirtualStickState) = runOnUiThread {
            // El mando ha recuperado el control (p. ej. botón de pausa): la app deja de mandar.
            if (state.isVirtualStickEnable) return@runOnUiThread
            sticksEnabled = false
            if (sticksReady) {
                sticksReady = false
                controller.pilotTookControl()
                event("El mando ha tomado el control")
            }
        }

        override fun onChangeReasonUpdate(reason: FlightControlAuthorityChangeReason) {
            Log.i(PruebaApp.TAG, "Cambio de autoridad de vuelo: $reason")
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        setContentView(buildLayout())
        detector = PersonDetector(this)
        streams.addFrameListener(ComponentIndexType.LEFT_OR_MAIN, ICameraStreamManager.FrameFormat.RGBA_8888, detector)
        streams.addFrameListener(ComponentIndexType.LEFT_OR_MAIN, ICameraStreamManager.FrameFormat.RGBA_8888, videoServer)
        videoServer.start()
        faceFeed.start()
        link.start()
        PerceptionManager.getInstance().addObstacleDataListener(obstacleListener)
        sticks.setVirtualStickStateListener(stickListener)
        // El bucle no se para en segundo plano: de él dependen el techo, los abortos y los reintentos.
        handler.post(loop)
    }

    override fun onDestroy() {
        handler.removeCallbacks(loop)
        streams.removeFrameListener(detector)
        streams.removeFrameListener(videoServer)
        videoServer.stop()
        faceFeed.stop()
        link.stop()
        camerasPanel.show(false)
        PerceptionManager.getInstance().removeObstacleDataListener(obstacleListener)
        sticks.removeVirtualStickStateListener(stickListener)
        // Quitada de recientes: último intento de devolver el control al mando.
        if (sticksEnabled) sticks.disableVirtualStick(logCallback("Desactivar joysticks"))
        super.onDestroy()
    }

    private fun tick() {
        val connected = keys.getValue(connectionKey) == true
        // Enlace real con el controlador de vuelo; los avisos de producto del SDK no lo reflejan.
        if (connected != wasConnected) {
            wasConnected = connected
            Log.i(PruebaApp.TAG, "Enlace con el controlador de vuelo: ${if (connected) "SÍ" else "NO"}")
            if (!connected) linkFlaps.onLinkLost(SystemClock.elapsedRealtime())
            if (connected && !gimbalLogged) logGimbal()
        }
        val simulating = SimulatorManager.getInstance().isSimulatorEnabled
        if (simulating != wasSimulating) {
            wasSimulating = simulating
            Log.i(PruebaApp.TAG, "Simulador: ${if (simulating) "SÍ" else "NO"}")
        }
        val now = SystemClock.elapsedRealtime()
        val (front, rear) = clearanceNow(now)
        val seen = detector.person(now)
        val offset = seen?.offsetX
        val person = offset != null
        if (person != wasPerson) {
            wasPerson = person
            Log.i(PruebaApp.TAG, "Persona a la vista: ${if (person) "SÍ (%.0f %%)".format(detector.lastScore * 100) else "NO"}")
        }
        val telemetry = Telemetry(
            isFlying = if (connected) keys.getValue(isFlyingKey) else null,
            isAutoTakeoff = keys.getValue(flightModeKey) == FlightMode.AUTO_TAKE_OFF,
            altitudeM = if (connected) keys.getValue(altitudeKey) else null,
            isLanding = connected && keys.getValue(flightModeKey) in LANDING_MODES,
            isAtti = connected && keys.getValue(flightModeKey) == FlightMode.ATTI,
            personOffsetX = offset,
            frontM = front,
            rearM = rear,
            gimbalYawDeg = if (connected) keys.getValue(gimbalYawKey) else null,
            personSampleId = detector.personSampleId(),
            personTopY = seen?.topY,
            headingDeg = if (connected) keys.getValue(headingKey) else null,
            personWidth = seen?.width,
            personTopCut = seen?.topCut == true,
            personScore = seen?.score,
            gimbalPitchDeg = if (connected) keys.getValue(gimbalAttitudeKey)?.pitch else null,
            batteryPercent = if (connected) keys.getValue(batteryKey) else null,
            // UNKNOWN es lo que da sin aviso: 475 de 584 lecturas en 8 vuelos del 03/12 y el 10/12/2026; el resto, PROTECT_/SERIOUS_ con el dron caliente.
            isOverheating = connected && keys.getValue(chipHeatKey).let { it != null && it != ChipOverHeatLevel.UNKNOWN },
        )
        val cmd = controller.tick(telemetry, now)
        when (cmd) {
            Command.None -> Unit
            is Command.AimCamera -> {
                rotateGimbal(0.0, cmd.pitchDps)
                gimbalStopTicks = 10 // al desmarcar la casilla, 1 s de «quieto»
            }
            Command.TakeOff -> action(KeyTools.createKey(FlightControllerKey.KeyStartTakeoff), "Despegue") { reason ->
                runOnUiThread { // el controlador solo se toca en el hilo principal
                    controller.takeoffRejected()
                    val battery = keys.getValue(batteryKey)
                    // shortcut: el dron dio motivo NONE al 7–8 % (10/12/2026, 18:01); < 15 % se da por batería sin medir el umbral exacto de DJI.
                    val text = if ("LOW_POWER" in reason.toString() || (battery != null && battery < 15)) {
                        "DJI no deja despegar: batería del dron muy baja (${battery ?: "?"} %). Cámbiala"
                    } else {
                        "DJI no deja despegar (motivo: $reason)"
                    }
                    takeoffRefusal = text to SystemClock.elapsedRealtime()
                }
            }
            Command.CutTakeoff -> action(KeyTools.createKey(FlightControllerKey.KeyStartAutoLanding), "Cortar subida")
            Command.CancelLanding -> action(KeyTools.createKey(FlightControllerKey.KeyStopAutoLanding), "Cancelar aterrizaje")
            is Command.Hover -> hover(cmd.verticalMps, cmd.yawDps, cmd.forwardMps, cmd.gimbalYawDps, cmd.gimbalPitchDps)
            is Command.Land -> land(cmd.reason)
        }
        if (controller.phase != Phase.HOLDING) {
            stickFailures = 0
            lastYawDps = 0.0
            lastForwardMps = 0.0
            lastVerticalMps = 0.0
            // Al salir de HOLDING: 1 s de «quieto» (una orden suelta se puede perder). No se recentra:
            // GimbalResetType.ONLY_YAW puso la cámara mirando al suelo en vuelo (03/12/2026, 17:06:55).
            if (gimbalStopTicks > 0 && cmd !is Command.AimCamera) {
                rotateGimbal(0.0)
                gimbalStopTicks--
            }
        }
        if (controller.phase == Phase.LANDING) confirmLandingIfAsked()
        if (controller.phase != Phase.HOLDING) releaseSticks()
        if (connected) ensureHoverOnSignalLoss()
        if (connected) logHealth()
        logCalibration(now)
        // CERRAR espera a que el dron suelte los joysticks y a que termine un aterrizaje en curso.
        if (closing && !sticksEnabled && !enablingSticks && controller.phase != Phase.LANDING) exit()
        logTelemetry(telemetry, simulating)
        render(connected, telemetry)
    }

    /** [verticalMps] en vertical (positivo sube), giro [yawDps], avance hacia donde mira la cámara y giro e inclinación del gimbal. */
    private fun hover(verticalMps: Double, yawDps: Double, forwardMps: Double, gimbalDps: Double, gimbalPitchDps: Double) {
        lastYawDps = yawDps
        lastForwardMps = forwardMps
        lastVerticalMps = verticalMps
        rotateGimbal(gimbalDps, gimbalPitchDps)
        gimbalStopTicks = 10
        if (sticksReady) {
            sticks.sendVirtualStickAdvancedParam(VirtualStickFlightControlParam().apply {
                rollPitchCoordinateSystem = FlightCoordinateSystem.BODY // respecto al morro, no al norte
                rollPitchControlMode = RollPitchControlMode.VELOCITY
                // En el marco del cuerpo, `pitch` positivo mueve a la derecha (simulador, 26/11/2026): se avanza con `roll`.
                // y `roll` positivo avanza (simulador, 26/11/2026: 0,20 m/s pedidos, 0,19–0,20 medidos de frente).
                roll = forwardMps
                pitch = 0.0
                yawControlMode = YawControlMode.ANGULAR_VELOCITY
                yaw = yawDps
                verticalControlMode = VerticalControlMode.VELOCITY
                verticalThrottle = verticalMps
            })
            return
        }
        val now = SystemClock.elapsedRealtime()
        if (enablingSticks || now - lastEnableMs < 1_000) return
        lastEnableMs = now
        // Se activan después del despegue automático: el Mini 3 Pro los rechaza mientras despega.
        enablingSticks = true
        // El estado se toca solo en el hilo principal, el mismo del bucle de 10 Hz.
        sticks.enableVirtualStick(object : CommonCallbacks.CompletionCallback {
            override fun onSuccess() = runOnUiThread {
                enablingSticks = false
                sticksEnabled = true
                // Si llegó tarde (aterrizando, en manual o cerrando), el bucle los suelta.
                if (controller.phase != Phase.HOLDING || closing) return@runOnUiThread
                sticks.setVirtualStickAdvancedModeEnabled(true)
                sticksReady = true
                stickFailures = 0
                event("Joysticks virtuales activos")
            }

            override fun onFailure(error: IDJIError) = runOnUiThread {
                enablingSticks = false
                stickFailures++
                event("No se pudieron activar los joysticks ($stickFailures de $MAX_STICK_FAILURES): ${error.description() ?: error.errorCode()}")
                // Justo al acabar el despegue el dron aún puede rechazarlos: se reintenta cada segundo.
                if (stickFailures >= MAX_STICK_FAILURES) controller.requestLanding()
            }
        })
    }

    /** Gira el gimbal a [dps] en horizontal y lo inclina a [pitchDps]; se manda también el 0, porque sin él sigue girando ~0,6 s. */
    private fun rotateGimbal(dps: Double, pitchDps: Double = 0.0) {
        lastGimbalDps = dps
        lastGimbalPitchDps = pitchDps
        keys.performAction(
            gimbalSpeedKey,
            dji.sdk.keyvalue.value.gimbal.GimbalSpeedRotation(pitchDps, dps, 0.0, dji.sdk.keyvalue.value.gimbal.CtrlInfo()),
            object : CommonCallbacks.CompletionCallbackWithParam<EmptyMsg> {
                override fun onSuccess(result: EmptyMsg?) = Unit
                override fun onFailure(error: IDJIError) = Unit // a 10 Hz: un fallo suelto no importa, la siguiente orden llega en 0,1 s
            },
        )
    }

    /** Una vez por conexión: qué ejes del gimbal se pueden mover (para decidir si sigue con el gimbal). */
    /**
     * Pone la cámara en horizontal si está en modo vertical (alabeo ±90°): DJI Fly la dejó así el
     * 03/12/2026 (17:38) y el detector y el giro esperan la imagen horizontal. Solo toca el alabeo.
     */
    private fun levelGimbal(currentRoll: Double) {
        event("Cámara girada (alabeo %.0f°): poniéndola horizontal".format(currentRoll))
        val rotation = dji.sdk.keyvalue.value.gimbal.GimbalAngleRotation().apply {
            mode = dji.sdk.keyvalue.value.gimbal.GimbalAngleRotationMode.ABSOLUTE_ANGLE
            pitch = 0.0
            roll = 0.0
            yaw = 0.0
            pitchIgnored = true
            yawIgnored = true
            rollIgnored = false
            duration = 2.0
        }
        keys.performAction(
            KeyTools.createKey(GimbalKey.KeyRotateByAngle, ComponentIndexType.LEFT_OR_MAIN),
            rotation,
            object : CommonCallbacks.CompletionCallbackWithParam<EmptyMsg> {
                override fun onSuccess(result: EmptyMsg?) = event("Cámara horizontal: orden aceptada")
                override fun onFailure(error: IDJIError) = event("Cámara horizontal falló: ${error.description() ?: error.errorCode()}")
            },
        )
        // Comprobación: se registra cómo quedó, para saber si la orden funciona en este dron.
        handler.postDelayed({
            val att = keys.getValue(KeyTools.createKey(GimbalKey.KeyGimbalAttitude, ComponentIndexType.LEFT_OR_MAIN))
            event("Cámara tras ponerla horizontal: $att")
        }, 3_000)
    }

    private fun logGimbal() {
        gimbalLogged = true
        handler.postDelayed({
            val range = keys.getValue(KeyTools.createKey(GimbalKey.KeyGimbalAttitudeRange, ComponentIndexType.LEFT_OR_MAIN))
            val att = keys.getValue(KeyTools.createKey(GimbalKey.KeyGimbalAttitude, ComponentIndexType.LEFT_OR_MAIN))
            val rel = keys.getValue(KeyTools.createKey(GimbalKey.KeyYawRelativeToAircraftHeading, ComponentIndexType.LEFT_OR_MAIN))
            Log.i(
                PruebaApp.TAG,
                "Gimbal: guiñada ${range?.yaw?.min}…${range?.yaw?.max} · cabeceo ${range?.pitch?.min}…${range?.pitch?.max} · " +
                    "alabeo ${range?.roll?.min}…${range?.roll?.max} · actitud $att · guiñada respecto al dron $rel",
            )
            val roll = att?.roll
            if (roll != null && abs(roll) > 5 && controller.phase == Phase.ON_GROUND) levelGimbal(roll)
            // Sin la ampliación la cámara no pasa de ~+10° hacia arriba (10/12/2026, 18:01: pedía +10 °/s
            // y se quedaba en 9°): en tierra no se ve la cabeza de quien está cerca (ADR-008).
            val upKey = KeyTools.createKey(GimbalKey.KeyPitchRangeExtensionEnabled, ComponentIndexType.LEFT_OR_MAIN)
            val up = keys.getValue(upKey)
            event("Cámara hacia arriba ampliada: $up")
            if (up != true) keys.setValue(upKey, true, logCallback("Ampliar la cámara hacia arriba"))
            // Solo lectura: en «BYPASS» el dron sube o rodea los obstáculos por su cuenta al avanzar.
            dji.v5.manager.aircraft.perception.PerceptionManager.getInstance().getObstacleAvoidanceType(
                object : CommonCallbacks.CompletionCallbackWithParam<dji.v5.manager.aircraft.perception.data.ObstacleAvoidanceType> {
                    override fun onSuccess(type: dji.v5.manager.aircraft.perception.data.ObstacleAvoidanceType?) = event("Anticolisión del dron: $type")
                    override fun onFailure(error: IDJIError) = event("Anticolisión del dron: no se pudo leer (${error.errorCode()})")
                },
            )
            // Solo lectura: a 1,5–1,6 m de la persona el dron no avanzaba aunque se le pedía (03/12/2026, 17:26).
            val horizontal = dji.v5.manager.aircraft.perception.data.PerceptionDirection.HORIZONTAL
            dji.v5.manager.aircraft.perception.PerceptionManager.getInstance().getObstacleAvoidanceBrakingDistance(
                horizontal,
                object : CommonCallbacks.CompletionCallbackWithParam<Double> {
                    override fun onSuccess(d: Double?) = event("Anticolisión: frena a $d m")
                    override fun onFailure(error: IDJIError) = event("Anticolisión: distancia de frenado sin leer (${error.errorCode()})")
                },
            )
            dji.v5.manager.aircraft.perception.PerceptionManager.getInstance().getObstacleAvoidanceWarningDistance(
                horizontal,
                object : CommonCallbacks.CompletionCallbackWithParam<Double> {
                    override fun onSuccess(d: Double?) = event("Anticolisión: avisa a $d m")
                    override fun onFailure(error: IDJIError) = event("Anticolisión: distancia de aviso sin leer (${error.errorCode()})")
                },
            )
        }, 3_000)
    }


    /** Batería y temperatura del dron cada 10 s: el dron se ha apagado solo en tierra (19/11/2026). */
    private fun logHealth() {
        val now = SystemClock.elapsedRealtime()
        if (now - lastHealthLogMs < 10_000) return
        lastHealthLogMs = now
        Log.i(PruebaApp.TAG, "Dron: ${health()}")
    }

    /**
     * Cada segundo que hay una persona a la vista: tamaño de su recuadro y lectura de los sensores
     * de obstáculos. Sirve para calibrar la distancia con alguien a 1, 2 y 3 m (también en tierra).
     */
    private fun logCalibration(now: Long) {
        val person = detector.personOffsetX(now) != null
        // Con persona, cada segundo; sin ella, cada 5 s, para ver qué miden los sensores en reposo.
        if (now - lastCalibrationLogMs < if (person) 1_000 else 5_000) return
        val data = obstacles ?: return
        lastCalibrationLogMs = now
        val (front, rear) = clearanceNow(now)
        Log.i(
            PruebaApp.TAG,
            "Calib persona=${if (person) "${personSize()} punt=%.2f".format(detector.lastScore) else "no"} frente=$front atras=$rear " +
                "n=${data.horizontalObstacleDistance.size} intervalo=${data.horizontalAngleInterval} " +
                "lista=${data.horizontalObstacleDistance}",
        )
    }

    /** Distancia libre delante y detrás (m); sin lectura en el último medio segundo, (null, null). */
    private fun clearanceNow(now: Long): Pair<Double?, Double?> {
        val data = obstacles?.takeIf { now - obstaclesAtMs < 500 } ?: return null to null
        return clearance(data.horizontalObstacleDistance)
    }

    /** Velocidad real hacia delante y hacia la derecha (m/s), a partir de la velocidad norte/este y el rumbo. */
    private fun bodySpeed(): String {
        val v = keys.getValue(velocityKey) ?: return "v_avance=null v_lateral=null"
        val heading = Math.toRadians(keys.getValue(headingKey) ?: return "v_avance=null v_lateral=null")
        val forward = v.x * cos(heading) + v.y * sin(heading)
        val right = -v.x * sin(heading) + v.y * cos(heading)
        return "v_avance=%.2f v_lateral=%.2f".format(forward, right)
    }

    private fun personSize() = "ancho=%.2f alto=%.2f".format(detector.lastWidth, detector.lastHeight)

    private fun health() =
        "batería ${keys.getValue(batteryKey)} % · ${keys.getValue(batteryTempKey)} °C · calor ${keys.getValue(chipHeatKey)}"

    /** Traza a 2 Hz mientras hay vuelo, para diagnosticar con `adb logcat -s PruebaDespegue`. */
    private fun logTelemetry(t: Telemetry, simulating: Boolean) {
        val now = SystemClock.elapsedRealtime()
        if ((controller.phase == Phase.ON_GROUND && t.isFlying != true && !controller.autoArmed) || now - lastTelemetryLogMs < 500) return
        lastTelemetryLogMs = now
        Log.i(
            PruebaApp.TAG,
            "T sim=$simulating fase=${controller.phase} alt=${t.altitudeM} ultra=${keys.getValue(ultrasonicKey)} " +
                "vz=${keys.getValue(velocityKey)?.z} rumbo=${keys.getValue(headingKey)} giro=${"%.0f".format(lastYawDps)} gimbal=${keys.getValue(gimbalYawKey)?.let { "%.1f".format(it) }} junta=${keys.getValue(gimbalJointKey)?.yaw?.let { "%.1f".format(it) }} g_abs=${keys.getValue(gimbalAttitudeKey)?.yaw?.let { "%.1f".format(it) }} v_gimbal=${"%.0f".format(lastGimbalDps)} avance=${"%.2f".format(lastForwardMps)} ${bodySpeed()} frente=${clearanceNow(now).first} atras=${clearanceNow(now).second} desvio=${detector.personOffsetX(now)?.let { "%.2f".format(it) }} freno=${keys.getValue(brakeKey)} vision=${keys.getValue(visionLevelKey)} posic=${keys.getValue(positioningKey)} modo=${keys.getValue(flightModeKey)} volando=${t.isFlying} joysticks=$sticksReady cabeceo=${t.gimbalPitchDeg?.let { "%.1f".format(it) }} v_cabeceo=${"%.0f".format(lastGimbalPitchDps)} vertical=${"%.2f".format(lastVerticalMps)} objetivo=${controller.targetAltitudeM} ancho=${t.personWidth?.let { "%.2f".format(it) }} cortada=${t.personTopCut} cara=${controller.headM?.let { "%.2f".format(it) }} vel_ang=${"%.0f".format(controller.personSpeedDps)} ganancia=${"%.1f".format(controller.yawBoost)} auto=$lastAutoState",
        )
    }

    /**
     * Botón CERRAR: devuelve el control al mando (el dron queda en estacionario) y cierra la app
     * cuando consta que el dron ha soltado los joysticks. Una segunda pulsación cierra sin esperar.
     */
    private fun closeApp() {
        if (closing) return exit()
        closing = true
        // Despegando, el dron sigue subiendo solo aunque la app se cierre (26/11/2026): aquí CERRAR aterriza.
        if (controller.phase == Phase.TAKING_OFF) {
            controller.requestLanding()
            return event("Cerrando: aterrizando antes de cerrar")
        }
        controller.pilotTookControl()
        stopSending()
        event("Cerrando: el dron queda quieto, a cargo del mando")
    }

    private fun exit() {
        rotateGimbal(0.0) // por si se sale con el gimbal girando (segunda pulsación de CERRAR)
        finishAndRemoveTask()
        exitProcess(0) // sin esto el MSDK sigue vivo en segundo plano
    }

    private fun stopSending() {
        sticksReady = false
        sticks.setVirtualStickAdvancedModeEnabled(false)
    }

    /** Si se pierde la señal del mando, el dron se queda quieto en vez de volver a casa (que sube). */
    private fun ensureHoverOnSignalLoss() {
        val now = SystemClock.elapsedRealtime()
        if (keys.getValue(failsafeKey) == FailsafeAction.HOVER || now - lastFailsafeMs < 5_000) return
        lastFailsafeMs = now
        keys.setValue(failsafeKey, FailsafeAction.HOVER, logCallback("Sin señal → estacionario"))
    }

    /** Devuelve el control al mando; se repite cada segundo hasta que el dron lo confirma. */
    private fun releaseSticks() {
        val now = SystemClock.elapsedRealtime()
        if (!sticksEnabled || now - lastReleaseMs < 1_000) return
        lastReleaseMs = now
        stopSending()
        sticks.disableVirtualStick(object : CommonCallbacks.CompletionCallback {
            override fun onSuccess() = runOnUiThread {
                sticksEnabled = false
                event("Joysticks desactivados")
            }

            override fun onFailure(error: IDJIError) =
                event("Desactivar joysticks falló: ${error.description() ?: error.errorCode()}")
        })
    }

    private fun land(reason: String) {
        event("Aterrizando ($reason)")
        stopSending()
        keys.performAction(
            KeyTools.createKey(FlightControllerKey.KeyStartAutoLanding),
            object : CommonCallbacks.CompletionCallbackWithParam<EmptyMsg> {
                override fun onSuccess(result: EmptyMsg?) = event("Aterrizaje: OK")

                override fun onFailure(error: IDJIError) =
                    event("Aterrizaje falló: ${error.description() ?: error.errorCode()}")
            },
        )
    }

    /** El Mini 3 Pro se para a ~0,5 m del suelo y pide confirmación; la damos una vez por segundo. */
    private fun confirmLandingIfAsked() {
        val now = SystemClock.elapsedRealtime()
        if (keys.getValue(confirmNeededKey) == true && now - lastConfirmMs > 1_000) {
            lastConfirmMs = now
            action(KeyTools.createKey(FlightControllerKey.KeyConfirmLanding), "Confirmar aterrizaje")
        }
    }

    private fun setSimulator(enabled: Boolean) {
        val sim = SimulatorManager.getInstance()
        if (enabled == sim.isSimulatorEnabled) return
        if (enabled) {
            // shortcut: posición fija del simulador (Bilbao), da igual para subir en vertical; leerla de config si se usa para rutas.
            val settings = InitializationSettings.createInstance(LocationCoordinate2D(43.2630, -2.9350), 15)
            sim.enableSimulator(settings, logCallback("Simulador activado"))
        } else {
            sim.disableSimulator(logCallback("Simulador desactivado"))
        }
    }

    /** [onRejected] recibe el motivo que da el dron (`KeyTakeoffFailureError`). */
    private fun action(key: DJIKey.ActionKey<EmptyMsg, EmptyMsg>, name: String, onRejected: (Any?) -> Unit = {}) {
        keys.performAction(key, object : CommonCallbacks.CompletionCallbackWithParam<EmptyMsg> {
            override fun onSuccess(result: EmptyMsg?) = event("$name: OK")
            override fun onFailure(error: IDJIError) {
                Log.w(PruebaApp.TAG, "$name falló: $error")
                // El SDK suele dar SYSTEM_ERROR; el motivo real del rechazo está en esta clave.
                val motorError = keys.getValue(KeyTools.createKey(FlightControllerKey.KeyTakeoffFailureError))
                event("$name falló: ${error.description() ?: error.errorCode()} · motivo: $motorError")
                // Si falla confirmar el aterrizaje, se reintenta cada segundo (confirmLandingIfAsked).
                onRejected(motorError)
            }
        })
    }

    private fun logCallback(name: String) = object : CommonCallbacks.CompletionCallback {
        override fun onSuccess() = event("$name: OK")
        override fun onFailure(error: IDJIError) = event("$name falló: ${error.description() ?: error.errorCode()}")
    }

    private fun event(msg: String) {
        Log.i(PruebaApp.TAG, msg)
        lastEvent = msg
    }

    /** Registra cada cambio del despegue automático: casilla, motivo de espera y cuenta atrás. */
    private fun logAutoTakeoff() {
        val state = when {
            !controller.autoArmed -> "desmarcado"
            controller.autoCountdownS != null -> "cuenta atrás ${controller.autoCountdownS}"
            else -> controller.autoBlocker?.let { "en espera: $it" } ?: "viendo a la persona"
        }
        if (state == lastAutoState) return
        lastAutoState = state
        Log.i(PruebaApp.TAG, "Despegue automático: $state")
    }

    private fun render(connected: Boolean, t: Telemetry) {
        logAutoTakeoff()
        val alt = t.altitudeM?.let { "%.2f m".format(it) } ?: "sin dato"
        val now = SystemClock.elapsedRealtime()
        val phase = controller.phase
        val simulating = SimulatorManager.getInstance().isSimulatorEnabled
        boxOverlay.update(detector.boxes(now), phase == Phase.HOLDING, detector.frameAspect)
        val flapping = linkFlaps.isFlapping(now)
        if (flapping != warnedFlapping) {
            warnedFlapping = flapping
            Log.w(PruebaApp.TAG, "Enlace inestable: ${if (flapping) "SÍ" else "no"} (${linkFlaps.recentLosses(now)} cortes en 30 s)")
        }
        if (phase == Phase.ON_GROUND) flightStartMs = null else if (flightStartMs == null) flightStartMs = now
        val rcBattery = rcBatteryPercent()
        val droneBattery = t.batteryPercent
        val lowDrone = connected && droneBattery != null && droneBattery < LOW_DRONE_BATTERY
        val lowRc = rcBattery != null && rcBattery < LOW_RC_BATTERY
        // Datos del dron para Munin (solo salen si este mando está enrolado: ver MuninLink).
        link.telemetry = "bat=${droneBattery ?: ""}&mando=${rcBattery ?: ""}" +
            "&alt=${t.altitudeM?.let { String.format(java.util.Locale.US, "%.1f", it) } ?: ""}" +
            "&estado=" + java.net.URLEncoder.encode(stateWords(connected, phase, t), "UTF-8") + "&conectado=$connected"
        linkStatus.text = link.describe()
        linkStatus.setTextColor(when (link.state) {
            MuninLink.State.ENROLLED -> ACCENT
            MuninLink.State.PENDING, MuninLink.State.NO_PC -> AMBER
            MuninLink.State.REJECTED -> SOFT_RED
            MuninLink.State.OFF -> DIM
        })
        linkButton.text = if (link.wanted || link.enrolled) "Desenrolar" else "Enrolar"

        // Barra de arriba: lo que hay que ver de un vistazo.
        setChip(stateChip, if (simulating) "Estado (simulador)" else "Estado", stateWords(connected, phase, t), alert = !connected)
        val target = controller.targetAltitudeM
        setChip(altitudeChip, "Altura", (t.altitudeM?.let(::meters) ?: "—") + (target?.let { " → ${meters(it)}" } ?: ""))
        val distance = controller.personDistance(t)?.let { (d, estimated) -> (if (estimated) "≈ " else "") + meters(d) }
        setChip(distanceChip, "Persona", distance ?: "—")
        // Recuadro de la esquina: quién es (lo reconocen las cámaras del PC), a cuánto está y su foto.
        val faceLabel = FaceFeed.label(faceFeed.face, detector.person(now) != null, distance)
        faceCard.visibility = if (faceOpen && faceLabel != null) View.VISIBLE else View.GONE
        if (faceLabel != null) {
            faceName.text = faceLabel
            val photo = faceFeed.face?.photo
            if (photo !== facePhotoShown) { facePhoto.setImageBitmap(photo); facePhotoShown = photo }
            facePhoto.visibility = if (photo != null) View.VISIBLE else View.GONE
        }
        // Las baterías van aparte, pequeñas y en una esquina: avisan sin tapar nada. El calor sí sale en la franja.
        val temp = keys.getValue(batteryTempKey)?.let { " · %.0f °C".format(it) } ?: ""
        droneBatteryText.text = "Dron ${droneBattery?.let { "$it %" } ?: "—"}$temp${if (lowDrone) " (baja)" else ""}"
        droneBatteryText.setTextColor(if (lowDrone || t.isOverheating) SOFT_RED else DIM)
        rcBatteryText.text = "Mando ${rcBattery?.let { "$it %" } ?: "—"}${if (lowRc) " (baja)" else ""}"
        rcBatteryText.setTextColor(if (lowRc) SOFT_RED else DIM)
        setChip(timeChip, "Vuelo", flightStartMs?.let { ((now - it) / 1000).let { s -> "%d:%02d".format(s / 60, s % 60) } } ?: "—")
        // El sensor da 60 m cuando no ve nada.
        setChip(rearChip, "Detrás", t.rearM?.let { if (it >= 10) "libre" else meters(it) } ?: "—")

        // Avisos: rojo lo que pide actuar ya; ámbar lo que solo informa.
        val critical = buildList {
            // Con el enlace cortándose no hay vídeo ni despegue: casi siempre es DJI Fly abierto.
            if (flapping) add("Enlace inestable: ${linkFlaps.recentLosses(now)} cortes en 30 s. ¿DJI Fly abierto? Ciérralo del todo: Ajustes → Aplicaciones → DJI Fly → Forzar detención")
            if (connected && t.isAtti) add("Sin posicionamiento (ATTI): el dron deriva")
            if (t.isOverheating) add("El dron avisa de calor: apágalo para que se enfríe")
            takeoffRefusal?.takeIf { now - it.second < REFUSAL_SHOW_MS }?.let { add(it.first) }
        }
        val info = buildList {
            // Las baterías viven en el menú: si bajan, el aviso tiene que verse sin abrirlo.
            if (lowDrone) add("Batería del dron baja: $droneBattery %")
            if (lowRc) add("Batería del mando baja: $rcBattery %")
            if (controller.autoArmed && controller.autoCountdownS == null) {
                add(controller.autoBlocker?.let { "Despegue automático en espera: $it" } ?: "Despegue automático: te veo, no te muevas")
            }
        }
        warningText.visibility = if (critical.isEmpty() && info.isEmpty()) View.GONE else View.VISIBLE
        warningText.text = (critical + info).joinToString("\n")
        if (warningText.tag != critical.isEmpty()) {
            warningText.tag = critical.isEmpty()
            warningText.setTextColor(if (critical.isEmpty()) Color.BLACK else Color.WHITE)
            warningText.background = rounded(if (critical.isEmpty()) AMBER else RED)
        }
        val countdown = controller.autoCountdownS
        countdownBox.visibility = if (countdown == null) View.GONE else View.VISIBLE
        if (countdown != lastCountdown) {
            lastCountdown = countdown
            if (countdown != null) {
                // Salida de carrera, pero sobria: cada número entra grande y transparente y se asienta.
                countdownText.text = countdown.toString()
                countdownText.setTextColor(if (countdown <= 1) ACCENT else Color.WHITE)
                countdownText.scaleX = 1.8f; countdownText.scaleY = 1.8f; countdownText.alpha = 0f
                countdownText.animate().scaleX(1f).scaleY(1f).alpha(1f).setDuration(350)
                    .setInterpolator(android.view.animation.DecelerateInterpolator(2f)).start()
                countdownRing.scaleX = 1.08f; countdownRing.scaleY = 1.08f
                countdownRing.animate().scaleX(1f).scaleY(1f).setDuration(350).start()
            }
        }

        statusText.text = """
            MSDK: ${PruebaApp.sdkStatus}
            Dron: ${if (connected) "conectado" else "NO conectado"} · Simulador: ${if (simulating) "SÍ" else "no"}
            Fase: $phase · Altura: $alt · Volando: ${if (t.isFlying == true) "sí" else "no"} · Sin señal: ${keys.getValue(failsafeKey) ?: "?"}
            Dron: ${health()}
            ${personLine()}
            Último evento: $lastEvent
        """.trimIndent()

        // Botones según dónde está el dron: en tierra nunca ATERRIZAR, en el aire nunca DESPEGAR. Vuela
        // aunque la app crea que está en tierra (se reinició en vuelo): cuenta como «en el aire». Tocado el suelo, en tierra.
        val inAir = controller.isAirborne(t)
        val canTakeOff = phase == Phase.ON_GROUND && connected && t.isFlying == false
        fun View.shown(on: Boolean) { visibility = if (on) View.VISIBLE else View.GONE }
        takeoffButton.shown(!inAir && buttonsOpen)
        closeButton.shown(!inAir && buttonsOpen)
        checkRow.shown(!inAir && buttonsOpen)
        landButton.shown(inAir) // nunca se pliega
        upButton.shown(inAir && buttonsOpen)
        downButton.shown(inAir && buttonsOpen)
        camerasButton.shown(buttonsOpen)
        takeoffButton.isEnabled = canTakeOff
        simulatorBox.isEnabled = canTakeOff
        autoBox.isEnabled = canTakeOff
        upButton.isEnabled = target != null
        downButton.isEnabled = target != null
        simulatorBox.isChecked = simulating
        autoBox.isChecked = controller.autoArmed
    }

    private fun stateWords(connected: Boolean, phase: Phase, t: Telemetry) = when {
        !connected -> "Sin dron"
        phase == Phase.ON_GROUND && t.isFlying == true -> "En el aire"
        phase == Phase.ON_GROUND -> "En tierra"
        phase == Phase.TAKING_OFF -> "Despegando"
        phase == Phase.HOLDING && t.personOffsetX != null -> "Siguiendo"
        phase == Phase.HOLDING -> "Buscando persona"
        phase == Phase.LANDING && !controller.isAirborne(t) -> "Parando motores"
        phase == Phase.LANDING -> "Aterrizando"
        else -> "Mando"
    }

    private fun meters(m: Double) = "%.1f m".format(m)

    private fun rcBatteryPercent(): Int? =
        (getSystemService(BATTERY_SERVICE) as? BatteryManager)
            ?.getIntProperty(BatteryManager.BATTERY_PROPERTY_CAPACITY)?.takeIf { it in 0..100 }

    /** Escribe un dato de la barra: etiqueta pequeña encima y valor grande; en rojo si [alert]. */
    private fun setChip(chip: TextView, label: String, value: String, alert: Boolean = false) {
        val text = SpannableStringBuilder(label).apply {
            setSpan(RelativeSizeSpan(0.6f), 0, length, 0)
            append("\n")
            val start = length
            append(value)
            setSpan(StyleSpan(Typeface.BOLD), start, length, 0)
        }
        if (chip.text.toString() != text.toString()) chip.text = text
        if (chip.tag != alert) {
            chip.tag = alert
            chip.background = rounded(if (alert) RED else PANEL)
        }
    }

    private fun personLine(): String {
        val now = SystemClock.elapsedRealtime()
        return when {
            detector.error != null -> "Detector: NO DISPONIBLE (${detector.error})"
            !detector.hasVideo(now) -> "Vídeo: sin imagen del dron"
            else -> detector.personOffsetX(now)?.let { "Persona: SÍ (%.0f %%) · desvío %+.2f · ${personSize()}".format(detector.lastScore * 100, it) } ?: "Persona: no"
        }
    }

    /** El vídeo del dron ocupa toda la pantalla; los datos y los botones van encima. */
    private fun buildLayout(): FrameLayout {
        val video = SurfaceView(this).apply {
            holder.addCallback(object : SurfaceHolder.Callback {
                override fun surfaceCreated(holder: SurfaceHolder) = Unit

                override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) =
                    streams.putCameraStreamSurface(
                        ComponentIndexType.LEFT_OR_MAIN, holder.surface, width, height,
                        ICameraStreamManager.ScaleType.CENTER_INSIDE,
                    )

                override fun surfaceDestroyed(holder: SurfaceHolder) = streams.removeCameraStreamSurface(holder.surface)
            })
        }
        // Cuenta atrás del despegue automático: círculo grafito con aro cian fino, etiqueta y número grande.
        countdownText = TextView(this).apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 80f)
            typeface = DISPLAY
            setTextColor(Color.WHITE)
            gravity = Gravity.CENTER
            includeFontPadding = false
        }
        countdownRing = View(this).apply {
            background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(Color.argb(200, 11, 13, 16))
                setStroke(dp(2), ACCENT)
            }
        }
        countdownBox = FrameLayout(this).apply {
            addView(countdownRing, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
            addView(LinearLayout(context).apply {
                orientation = LinearLayout.VERTICAL
                gravity = Gravity.CENTER_HORIZONTAL
                addView(TextView(context).apply {
                    text = "DESPEGUE"
                    setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f)
                    typeface = DISPLAY
                    letterSpacing = 0.15f
                    setTextColor(DIM)
                })
                addView(countdownText)
            }, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.CENTER))
            visibility = View.GONE
        }
        return FrameLayout(this).apply {
            setBackgroundColor(Color.rgb(20, 20, 20))
            addView(video, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
            boxOverlay = BoxOverlay(context)
            addView(boxOverlay, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
            // Las cámaras van debajo de los controles: la barra de arriba y ATERRIZAR siguen a la vista.
            camerasPanel = CamerasPanel(context, link) { shape(Color.argb(255, 20, 24, 28), EDGE, 6) }
            val panelGap = FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT).apply { setMargins(dp(16), dp(130), dp(16), dp(100)) }
            addView(camerasPanel, panelGap)
            // Ampliada ocupa toda la pantalla (los controles siguen encima); sin ampliar vuelve a su hueco.
            camerasPanel.onZoom = { big ->
                camerasPanel.layoutParams = if (big) FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT) else panelGap
            }
            addView(buildControls(), FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
            addView(countdownBox, FrameLayout.LayoutParams(dp(220), dp(220), Gravity.CENTER))
        }
    }

    private fun buildControls(): View {
        val pad = dp(16)
        val gap = dp(8)
        fun chip() = TextView(this).apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 14f)
            typeface = DISPLAY
            setTextColor(Color.WHITE)
            gravity = Gravity.CENTER
            setPadding(dp(12), dp(4), dp(12), dp(6))
        }
        stateChip = chip()
        altitudeChip = chip()
        distanceChip = chip()
        fun smallPill() = TextView(this).apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 11f)
            typeface = DISPLAY
            background = shape(SMOKE, null, PILL)
            setPadding(dp(10), dp(2), dp(10), dp(2))
        }
        droneBatteryText = smallPill()
        rcBatteryText = smallPill()
        val batteries = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.END
            addView(droneBatteryText, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { bottomMargin = dp(4) })
            addView(rcBatteryText, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT))
        }
        timeChip = chip()
        rearChip = chip()
        val chips = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            for (c in listOf(stateChip, altitudeChip, distanceChip, timeChip, rearChip)) {
                addView(c, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginEnd = gap })
            }
        }
        // Si en vuelo los valores no caben en una fila, se desplazan con el dedo en vez de cortarse.
        val chipsScroll = HorizontalScrollView(this).apply {
            isHorizontalScrollBarEnabled = false
            addView(chips)
        }
        // Los avisos de la franja no se pliegan: siguen saliendo con el resumen plegado.
        val summaryHeader = foldHeader("Resumen", open = true) { chipsScroll.visibility = if (it) View.VISIBLE else View.GONE }
        // Menú lateral deslizante: todo lo que no es DESPEGAR/ATERRIZAR, para dejar ver el vídeo.
        lateinit var drawer: FrameLayout
        fun openMenu(open: Boolean) {
            val hidden = -(if (drawer.width > 0) drawer.width else dp(340)).toFloat() - pad
            if (open) {
                drawer.visibility = View.VISIBLE
                drawer.translationX = hidden
                drawer.animate().translationX(0f).setDuration(220).withEndAction(null).start()
            } else {
                drawer.animate().translationX(hidden).setDuration(180).withEndAction { drawer.visibility = View.GONE }.start()
            }
        }
        menuSwipe = { open -> if (open != (drawer.visibility == View.VISIBLE)) openMenu(open) }
        val menuButton = key("☰  Menú", SMOKE, primary = false) { openMenu(drawer.visibility != View.VISIBLE) }
        val topBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            addView(menuButton, LinearLayout.LayoutParams(dp(150), dp(56)))
            addView(chipsScroll, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply {
                marginStart = gap
                marginEnd = gap
            })
        }
        warningText = TextView(this).apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 14f)
            typeface = DISPLAY
            gravity = Gravity.CENTER
            setPadding(dp(16), dp(6), dp(16), dp(6))
            visibility = View.GONE
        }
        statusText = TextView(this).apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 11f); typeface = DISPLAY
            setTextColor(Color.WHITE)
            background = rounded(PANEL)
            setPadding(dp(8), dp(4), dp(8), dp(4))
        }
        val statusHeader = foldHeader("Datos del dron", open = false) { statusText.visibility = if (it) View.VISIBLE else View.GONE }
        facePhoto = ImageView(this).apply {
            scaleType = ImageView.ScaleType.CENTER_CROP
            clipToOutline = true
            background = shape(SMOKE, null, KEY)
        }
        faceName = TextView(this).apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 15f)
            typeface = DISPLAY
            setTextColor(Color.WHITE)
        }
        faceCard = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            background = shape(SMOKE, EDGE, KEY)
            foreground = Brackets(ACCENT, dp(10).toFloat(), dp(2).toFloat())
            setPadding(dp(8), dp(8), dp(16), dp(8))
            addView(facePhoto, LinearLayout.LayoutParams(dp(72), dp(72)).apply { marginEnd = dp(12) })
            addView(faceName, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT))
            visibility = View.GONE
        }
        // Se pliega como el resto: con «▸ Quién es» el recuadro no sale aunque haya a quien enseñar.
        val faceHeader = foldHeader("Quién es", open = true) { faceOpen = it; if (!it) faceCard.visibility = View.GONE }
        val faceColumn = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.END
            addView(faceCard, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT))
        }
        // Las casillas muestran el estado real (render); el clic solo lo pide.
        simulatorBox = toggle("Modo simulador (motores parados)").apply { setOnClickListener { setSimulator(isChecked) } }
        autoBox = toggle("Despegar al ver a una persona").apply {
            setOnClickListener {
                controller.armAutoTakeoff(isChecked)
                event("Despegue automático: ${if (controller.autoArmed) "marcado" else "desmarcado"}")
            }
        }
        checkRow = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            addView(simulatorBox, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = gap })
            addView(autoBox, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        }
        // Tecla principal (sólida) y secundarias (cristal ahumado con borde).
        takeoffButton = key("DESPEGAR", BLUE, primary = true) { controller.requestTakeoff() }
        landButton = key("ATERRIZAR", RED, primary = true) { controller.requestLanding() }
        closeButton = key("CERRAR", SMOKE, primary = false) { closeApp() }
        upButton = key("▲ Subir", SMOKE, primary = false) { changeAltitude(ALTITUDE_STEP_M) }
        downButton = key("▼ Bajar", SMOKE, primary = false) { changeAltitude(-ALTITUDE_STEP_M) }
        camerasButton = key("Cámaras de vigilancia", SMOKE, primary = false) {
            camerasPanel.show(!camerasPanel.isOpen)
            camerasButton.text = if (camerasPanel.isOpen) "Vídeo del dron" else "Cámaras de vigilancia"
            openMenu(false)
        }
        // ATERRIZAR no se pliega nunca: tiene que estar a mano en vuelo.
        // La tecla principal va siempre abajo a la derecha, bajo el pulgar: DESPEGAR en tierra, ATERRIZAR en el aire.
        val buttons = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            addView(View(context), LinearLayout.LayoutParams(0, 0, 1f))
            for (b in listOf(takeoffButton, landButton)) addView(b, LinearLayout.LayoutParams(dp(220), dp(64)))
        }
        val screen = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(pad, pad, pad, pad) // Android < 15 no siempre llama al listener de abajo
            // Desde Android 15 la app ocupa toda la pantalla: sin esto las barras tapan los botones.
            ViewCompat.setOnApplyWindowInsetsListener(this) { v, insets ->
                val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout())
                v.setPadding(pad + bars.left, pad + bars.top, pad + bars.right, pad + bars.bottom)
                insets
            }
            addView(FrameLayout(context).apply {
                addView(topBar, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
            }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
            // La pestaña de los datos y los avisos comparten fila: los datos ganan altura para verse enteros.
            addView(LinearLayout(context).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                addView(FrameLayout(context).apply {
                    addView(warningText, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.CENTER))
                }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginStart = gap })
                addView(faceColumn, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply {
                    marginStart = gap
                    gravity = Gravity.TOP
                })
            }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = gap })
            // Los datos ocupan solo el hueco (que deja ver el vídeo) y se desplazan si no caben: nunca
            // empujan los botones fuera de la pantalla (con todo abierto, ATERRIZAR quedaba cortado).
            addView(ScrollView(context).apply { addView(statusText) }, LinearLayout.LayoutParams(WRAP_CONTENT, 0, 1f).apply {
                topMargin = gap
                bottomMargin = gap
            })
            addView(buttons, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        }
        // Menú por secciones: qué se ve, qué sale encima del vídeo, el vuelo y la app. Lo que no aplica en ese
        // momento se oculta solo (render): Subir/Bajar solo en el aire; las casillas y CERRAR solo en tierra.
        fun section(title: String) = TextView(this).apply {
            text = title.uppercase()
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 10f)
            typeface = DISPLAY
            letterSpacing = 0.08f
            setTextColor(DIM)
        }
        fun item(v: View, h: Int = WRAP_CONTENT) = LinearLayout.LayoutParams(MATCH_PARENT, h).apply { bottomMargin = gap }
        fun title(v: TextView) = LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = gap * 2; bottomMargin = gap }
        val menuItems = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(pad, pad / 2, pad, pad)
            // Cabecera: marca de la app a la izquierda y baterías a la derecha (si bajan, el aviso sale en pantalla).
            addView(LinearLayout(context).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                addView(ImageView(context).apply {
                    setImageResource(R.drawable.ic_hugin_mark)
                    background = shape(Color.rgb(17, 20, 24), EDGE, KEY)
                }, LinearLayout.LayoutParams(dp(56), dp(56)).apply { marginEnd = dp(12) })
                addView(LinearLayout(context).apply {
                    orientation = LinearLayout.VERTICAL
                    addView(TextView(context).apply {
                        text = "ZENTINEL"
                        setTextSize(TypedValue.COMPLEX_UNIT_SP, 16f)
                        typeface = DISPLAY
                        letterSpacing = 0.02f
                        setTextColor(Color.WHITE)
                        maxLines = 1 // Michroma es ancha: la marca nunca parte línea
                    })
                    addView(section("Drone · control de vuelo"))
                }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                addView(batteries, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT))
            }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = gap })
            section("Vista").let { addView(it, title(it)) }
            addView(camerasButton, item(camerasButton, dp(52)))
            section("Sobre el vídeo").let { addView(it, title(it)) }
            for (h in listOf(summaryHeader, statusHeader, faceHeader)) addView(h, item(h))
            section("Vuelo").let { addView(it, title(it)) }
            addView(upButton, item(upButton, dp(52)))
            addView(downButton, item(downButton, dp(52)))
            addView(checkRow, item(checkRow))
            // Enrolado en Munin (cámaras del PC): nada sale ni entra hasta que el piloto lo pide y Munin lo acepta.
            section("Zentinel Cámara").let { addView(it, title(it)) }
            linkStatus = TextView(context).apply { setTextSize(TypedValue.COMPLEX_UNIT_SP, 11f); typeface = DISPLAY }
            addView(linkStatus, item(linkStatus))
            linkButton = key("Enrolar", SMOKE, primary = false) {
                if (link.wanted || link.enrolled) link.unenroll() else link.enroll()
            }
            addView(linkButton, item(linkButton, dp(52)))
            section("Aplicación").let { addView(it, title(it)) }
            addView(closeButton, item(closeButton, dp(52)))
        }
        // marco fijo (fondo opaco y escuadras) con el contenido desplazable dentro: las escuadras no se van con el scroll
        drawer = FrameLayout(this).apply {
            addView(ScrollView(context).apply { addView(menuItems) })
            background = shape(Color.rgb(17, 20, 24), EDGE, KEY) // Panel #111418
            foreground = Brackets(ACCENT, dp(14).toFloat(), dp(2).toFloat())
            visibility = View.GONE
        }
        return FrameLayout(this).apply {
            addView(screen, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
            // Bajo «☰ Menú» (se cierra con el mismo botón); DESPEGAR/ATERRIZAR quedan siempre a la vista.
            addView(drawer, FrameLayout.LayoutParams(dp(340), MATCH_PARENT, Gravity.START).apply {
                setMargins(pad, dp(92), 0, 0)
            })
        }
    }

    private fun changeAltitude(deltaM: Double) {
        controller.changeTargetAltitude(deltaM)
        event("Altura objetivo: ${controller.targetAltitudeM?.let(::meters)}")
    }

    /** Pestaña en píldora que pliega o despliega algo; la flecha dice si está a la vista. */
    private fun foldHeader(label: String, open: Boolean, onChange: (Boolean) -> Unit) = TextView(this).apply {
        setTextSize(TypedValue.COMPLEX_UNIT_SP, 13f)
        typeface = DISPLAY
        setTextColor(Color.WHITE)
        gravity = Gravity.CENTER_VERTICAL
        minHeight = dp(48) // objetivo táctil mínimo
        setPadding(dp(16), 0, dp(20), 0)
        var isOpen = open
        fun show() {
            // activo = borde y texto cian sobre fondo teñido; inactivo = grafito: se ve en el menú qué está a la vista
            background = states(
                pressed = shape(ColorUtils.blendARGB(SMOKE, Color.WHITE, 0.2f), Color.WHITE, PILL),
                normal = if (isOpen) shape(ColorUtils.blendARGB(SMOKE, ACCENT, 0.18f), ACCENT, PILL) else shape(SMOKE, EDGE, PILL),
            )
            setTextColor(if (isOpen) ACCENT_HI else DIM)
            text = "${if (isOpen) "▾" else "▸"}  $label"
            onChange(isOpen)
        }
        show()
        setOnClickListener {
            isOpen = !isOpen
            show()
        }
    }

    /** Interruptor en píldora: activo, borde y marca en ámbar (además de la marca de la casilla). */
    private fun toggle(label: String) = CheckBox(this).apply {
        text = label
        setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f)
        typeface = DISPLAY
        setTextColor(enabledColors(Color.WHITE))
        buttonTintList = ColorStateList(
            arrayOf(intArrayOf(-android.R.attr.state_enabled), intArrayOf(android.R.attr.state_checked), intArrayOf()),
            intArrayOf(DIM, ACCENT, Color.WHITE),
        )
        background = StateListDrawable().apply {
            addState(intArrayOf(-android.R.attr.state_enabled), shape(SMOKE, DIM, PILL, dashed = true))
            addState(intArrayOf(android.R.attr.state_checked), shape(ACCENT_SMOKE, ACCENT, PILL))
            addState(intArrayOf(), shape(SMOKE, EDGE, PILL))
        }
        minHeight = dp(48)
        setPadding(dp(4), 0, dp(20), 0)
    }

    /**
     * Tecla: la principal, de color sólido; las secundarias, de cristal ahumado con borde. Pulsada,
     * más oscura y con borde blanco; desactivada, sin relleno, con borde discontinuo y el texto apagado.
     */
    private fun key(label: String, fill: Int, primary: Boolean, onClick: () -> Unit) = Button(this).apply {
        text = label
        isAllCaps = true
        setTextSize(TypedValue.COMPLEX_UNIT_SP, if (primary) 18f else 12f)
        typeface = DISPLAY
        letterSpacing = 0.04f
        // Sobre el cian el texto va oscuro (blanco no llega a 3:1); sobre grafito y rojo, blanco.
        setTextColor(enabledColors(if (fill == ACCENT) INK else Color.WHITE))
        background = StateListDrawable().apply {
            addState(intArrayOf(-android.R.attr.state_enabled), shape(SMOKE, DIM, KEY, dashed = true))
            addState(intArrayOf(android.R.attr.state_pressed), shape(ColorUtils.blendARGB(fill, Color.BLACK, 0.25f), ACCENT, KEY))
            addState(intArrayOf(), shape(fill, if (primary) null else EDGE, KEY))
        }
        stateListAnimator = null // sin sombra: sobre el vídeo solo ensucia
        setPadding(dp(12), 0, dp(12), 0)
        setOnClickListener { onClick() }
    }

    private fun enabledColors(color: Int) =
        ColorStateList(arrayOf(intArrayOf(-android.R.attr.state_enabled), intArrayOf()), intArrayOf(DIM, color))

    private fun states(pressed: GradientDrawable, normal: GradientDrawable) = StateListDrawable().apply {
        addState(intArrayOf(android.R.attr.state_pressed), pressed)
        addState(intArrayOf(), normal)
    }

    /** Forma redondeada de [radiusDp] con relleno [fill] y, si hay [stroke], borde de 2 dp. */
    private fun shape(fill: Int, stroke: Int?, radiusDp: Int, dashed: Boolean = false) = GradientDrawable().apply {
        setColor(fill)
        cornerRadius = dp(radiusDp).toFloat()
        if (stroke != null) {
            if (dashed) setStroke(dp(1), stroke, dp(6).toFloat(), dp(4).toFloat()) else setStroke(dp(1), stroke)
        }
    }

    private fun rounded(color: Int) = shape(color, null, KEY)

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    private companion object {
        const val TICK_MS = 100L // 10 Hz; DJI recomienda enviar entre 5 y 25 Hz
        const val MAX_STICK_FAILURES = 5
        val LANDING_MODES = setOf(FlightMode.AUTO_LANDING, FlightMode.FORCE_LANDING, FlightMode.ATTI_LANDING)
        const val LOW_DRONE_BATTERY = 30 // solo aviso: el despegue automático no tiene mínimo (ADR-007)
        const val LOW_RC_BATTERY = 20
        const val REFUSAL_SHOW_MS = 10_000L
        const val ALTITUDE_STEP_M = 0.1
        val PANEL = Color.argb(150, 0, 0, 0) // fondo para que el texto se lea sobre el vídeo
        // Paleta «sala de control», la misma que GestorCamaras (ver GestorCamaras/ESTILO.md): grafito, un solo
        // acento cian y los colores de estado. El color significa algo: cian interfaz, ámbar atención, rojo alarma.
        val RED = Color.rgb(200, 36, 44)          // #C8242C alarma rellena, texto blanco
        val AMBER = Color.rgb(245, 166, 35)       // #F5A623 atención
        val ACCENT = Color.rgb(34, 184, 207)      // #22B8CF acento: tecla principal (texto INK), selección
        val BLUE = ACCENT                         // DESPEGAR
        val INK = Color.rgb(11, 13, 16)           // #0B0D10 texto sobre el acento
        val SMOKE = Color.argb(215, 17, 20, 24)   // grafito translúcido: deja intuir el vídeo y el texto se lee al sol
        val ACCENT_SMOKE = Color.argb(230, 12, 38, 44) // #0C262C interruptor activo
        val EDGE = Color.rgb(58, 67, 78)          // #3A434E línea fina
        val DIM = Color.rgb(138, 148, 160)        // #8A94A0 texto secundario
        val ACCENT_HI = Color.rgb(103, 216, 232) // #67D8E8 texto activo sobre grafito
        val SOFT_RED = Color.rgb(255, 110, 110)   // #FF6E6E alarma como texto sobre oscuro
        const val KEY = 4 // radio de teclas y tarjetas, dp: nada de píldoras
        const val PILL = 4
        val CONDENSED_BOLD: Typeface = Typeface.create("sans-serif-condensed", Typeface.BOLD)
    }
}
