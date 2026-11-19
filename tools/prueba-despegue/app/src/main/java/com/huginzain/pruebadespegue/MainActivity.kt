package com.huginzain.pruebadespegue

import android.app.Activity
import android.graphics.Color
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.util.Log
import android.util.TypedValue
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.WindowManager
import android.widget.Button
import android.widget.CheckBox
import android.widget.LinearLayout
import android.widget.TextView
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import dji.sdk.keyvalue.key.BatteryKey
import dji.sdk.keyvalue.key.DJIKey
import dji.sdk.keyvalue.key.FlightControllerKey
import dji.sdk.keyvalue.key.KeyTools
import dji.sdk.keyvalue.value.common.EmptyMsg
import dji.sdk.keyvalue.value.common.LocationCoordinate2D
import dji.sdk.keyvalue.value.flightcontroller.FailsafeAction
import dji.sdk.keyvalue.value.flightcontroller.FlightControlAuthorityChangeReason
import dji.sdk.keyvalue.value.flightcontroller.FlightCoordinateSystem
import dji.sdk.keyvalue.value.flightcontroller.FlightMode
import dji.sdk.keyvalue.value.flightcontroller.RollPitchControlMode
import dji.sdk.keyvalue.value.flightcontroller.VerticalControlMode
import dji.sdk.keyvalue.value.flightcontroller.VirtualStickFlightControlParam
import dji.sdk.keyvalue.value.flightcontroller.YawControlMode
import dji.v5.common.callback.CommonCallbacks
import dji.v5.common.error.IDJIError
import dji.v5.manager.KeyManager
import dji.v5.manager.aircraft.simulator.InitializationSettings
import dji.v5.manager.aircraft.simulator.SimulatorManager
import dji.v5.manager.aircraft.virtualstick.VirtualStickManager
import dji.v5.manager.aircraft.virtualstick.VirtualStickState
import dji.v5.manager.aircraft.virtualstick.VirtualStickStateListener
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
    private var wasSimulating: Boolean? = null
    private var lastTelemetryLogMs = 0L

    private lateinit var statusText: TextView
    private lateinit var simulatorBox: CheckBox
    private lateinit var takeoffButton: Button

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
        sticks.setVirtualStickStateListener(stickListener)
        // El bucle no se para en segundo plano: de él dependen el techo, los abortos y los reintentos.
        handler.post(loop)
    }

    override fun onDestroy() {
        handler.removeCallbacks(loop)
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
        }
        val simulating = SimulatorManager.getInstance().isSimulatorEnabled
        if (simulating != wasSimulating) {
            wasSimulating = simulating
            Log.i(PruebaApp.TAG, "Simulador: ${if (simulating) "SÍ" else "NO"}")
        }
        val telemetry = Telemetry(
            isFlying = if (connected) keys.getValue(isFlyingKey) else null,
            isAutoTakeoff = keys.getValue(flightModeKey) == FlightMode.AUTO_TAKE_OFF,
            altitudeM = if (connected) keys.getValue(altitudeKey) else null,
            isLanding = connected && keys.getValue(flightModeKey) in LANDING_MODES,
        )
        when (val cmd = controller.tick(telemetry, SystemClock.elapsedRealtime())) {
            Command.None -> Unit
            Command.TakeOff -> action(KeyTools.createKey(FlightControllerKey.KeyStartTakeoff), "Despegue")
            Command.Hover -> hover()
            is Command.Land -> land(cmd.reason)
        }
        if (controller.phase == Phase.LANDING) confirmLandingIfAsked()
        if (controller.phase != Phase.HOLDING) releaseSticks()
        if (connected) ensureHoverOnSignalLoss()
        if (connected) logHealth()
        // CERRAR espera a que el dron suelte los joysticks y a que termine un aterrizaje en curso.
        if (closing && !sticksEnabled && !enablingSticks && controller.phase != Phase.LANDING) exit()
        logTelemetry(telemetry, simulating)
        render(connected, telemetry)
    }

    /** Velocidad cero en los tres ejes: la app nunca ordena subir. */
    private fun hover() {
        if (sticksReady) {
            sticks.sendVirtualStickAdvancedParam(VirtualStickFlightControlParam().apply {
                rollPitchCoordinateSystem = FlightCoordinateSystem.GROUND
                rollPitchControlMode = RollPitchControlMode.VELOCITY
                roll = 0.0
                pitch = 0.0
                yawControlMode = YawControlMode.ANGULAR_VELOCITY
                yaw = 0.0
                verticalControlMode = VerticalControlMode.VELOCITY
                verticalThrottle = 0.0
            })
            return
        }
        if (enablingSticks) return
        // Se activan después del despegue automático: el Mini 3 Pro los pierde al despegar.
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
                event("Joysticks virtuales activos")
            }

            override fun onFailure(error: IDJIError) = runOnUiThread {
                enablingSticks = false
                event("No se pudieron activar los joysticks: ${error.description() ?: error.errorCode()}")
                controller.requestLanding()
            }
        })
    }

    /** Batería y temperatura del dron cada 10 s: el dron se ha apagado solo en tierra (19/11/2026). */
    private fun logHealth() {
        val now = SystemClock.elapsedRealtime()
        if (now - lastHealthLogMs < 10_000) return
        lastHealthLogMs = now
        Log.i(PruebaApp.TAG, "Dron: ${health()}")
    }

    private fun health() =
        "batería ${keys.getValue(batteryKey)} % · ${keys.getValue(batteryTempKey)} °C · calor ${keys.getValue(chipHeatKey)}"

    /** Traza a 2 Hz mientras hay vuelo, para diagnosticar con `adb logcat -s PruebaDespegue`. */
    private fun logTelemetry(t: Telemetry, simulating: Boolean) {
        val now = SystemClock.elapsedRealtime()
        if ((controller.phase == Phase.ON_GROUND && t.isFlying != true) || now - lastTelemetryLogMs < 500) return
        lastTelemetryLogMs = now
        Log.i(
            PruebaApp.TAG,
            "T sim=$simulating fase=${controller.phase} alt=${t.altitudeM} ultra=${keys.getValue(ultrasonicKey)} " +
                "vz=${keys.getValue(velocityKey)?.z} modo=${keys.getValue(flightModeKey)} volando=${t.isFlying} joysticks=$sticksReady",
        )
    }

    /**
     * Botón CERRAR: devuelve el control al mando (el dron queda en estacionario) y cierra la app
     * cuando consta que el dron ha soltado los joysticks. Una segunda pulsación cierra sin esperar.
     */
    private fun closeApp() {
        if (closing) return exit()
        closing = true
        controller.pilotTookControl()
        stopSending()
        event("Cerrando: el dron queda quieto, a cargo del mando")
    }

    private fun exit() {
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

    private fun action(key: DJIKey.ActionKey<EmptyMsg, EmptyMsg>, name: String) {
        keys.performAction(key, object : CommonCallbacks.CompletionCallbackWithParam<EmptyMsg> {
            override fun onSuccess(result: EmptyMsg?) = event("$name: OK")
            override fun onFailure(error: IDJIError) {
                Log.w(PruebaApp.TAG, "$name falló: $error")
                // El SDK suele dar SYSTEM_ERROR; el motivo real del rechazo está en esta clave.
                val motorError = keys.getValue(KeyTools.createKey(FlightControllerKey.KeyTakeoffFailureError))
                event("$name falló: ${error.description() ?: error.errorCode()} · motivo: $motorError")
                // Si el despegue no arranca, el controlador lo aborta por tiempo; si falla el
                // aterrizaje, el piloto debe aterrizar con el mando.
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

    private fun render(connected: Boolean, t: Telemetry) {
        val alt = t.altitudeM?.let { "%.2f m".format(it) } ?: "sin dato"
        statusText.text = """
            MSDK: ${PruebaApp.sdkStatus}
            Dron: ${if (connected) "conectado" else "NO conectado"} · Simulador: ${if (SimulatorManager.getInstance().isSimulatorEnabled) "SÍ" else "no"}
            Fase: ${controller.phase} · Altura: $alt · Volando: ${if (t.isFlying == true) "sí" else "no"} · Sin señal: ${keys.getValue(failsafeKey) ?: "?"}
            Dron: ${health()}
            Último evento: $lastEvent
        """.trimIndent()
        val onGround = controller.phase == Phase.ON_GROUND
        takeoffButton.isEnabled = onGround && connected && t.isFlying == false
        simulatorBox.isEnabled = onGround && connected && t.isFlying == false
        takeoffButton.alpha = if (takeoffButton.isEnabled) 1f else 0.4f // desactivado debe verse distinto
        simulatorBox.isChecked = SimulatorManager.getInstance().isSimulatorEnabled
    }

    private fun buildLayout(): LinearLayout {
        val pad = dp(16)
        statusText = TextView(this).apply {
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 18f)
            setTextColor(Color.WHITE)
        }
        simulatorBox = CheckBox(this).apply {
            text = "Modo simulador (motores parados)"
            setTextSize(TypedValue.COMPLEX_UNIT_SP, 18f)
            setTextColor(Color.WHITE)
            minHeight = dp(48)
            // La casilla muestra el estado real del simulador (render); el clic solo lo pide.
            setOnClickListener { setSimulator(isChecked) }
        }
        takeoffButton = bigButton("DESPEGAR", Color.rgb(0, 90, 160)) { controller.requestTakeoff() }
        val landButton = bigButton("ATERRIZAR", Color.rgb(180, 0, 0)) { controller.requestLanding() }
        val closeButton = bigButton("CERRAR", Color.rgb(90, 90, 90)) { closeApp() }
        val buttons = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            addView(takeoffButton, LinearLayout.LayoutParams(0, dp(96), 1f).apply { marginEnd = pad })
            addView(landButton, LinearLayout.LayoutParams(0, dp(96), 1f).apply { marginEnd = pad })
            addView(closeButton, LinearLayout.LayoutParams(0, dp(96), 0.6f))
        }
        return LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setBackgroundColor(Color.rgb(20, 20, 20))
            setPadding(pad, pad, pad, pad) // Android < 15 no siempre llama al listener de abajo
            // Desde Android 15 la app ocupa toda la pantalla: sin esto las barras tapan los botones.
            ViewCompat.setOnApplyWindowInsetsListener(this) { v, insets ->
                val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout())
                v.setPadding(pad + bars.left, pad + bars.top, pad + bars.right, pad + bars.bottom)
                insets
            }
            addView(statusText, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
            addView(simulatorBox, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
            addView(buttons, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        }
    }

    private fun bigButton(label: String, color: Int, onClick: () -> Unit) = Button(this).apply {
        text = label
        setTextSize(TypedValue.COMPLEX_UNIT_SP, 24f)
        setTextColor(Color.WHITE)
        setBackgroundColor(color)
        setOnClickListener { onClick() }
    }

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    private companion object {
        const val TICK_MS = 100L // 10 Hz; DJI recomienda enviar entre 5 y 25 Hz
        val LANDING_MODES = setOf(FlightMode.AUTO_LANDING, FlightMode.FORCE_LANDING, FlightMode.ATTI_LANDING)
    }
}
