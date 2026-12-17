# 10 · SDK de DJI para el Mini 3 Pro

Comprobado online el **03/11/2026** en la documentación oficial de DJI. Antes de fijar o subir de
versión, vuelve a mirar las [notas de versión](https://developer.dji.com/doc/mobile-sdk-tutorial/en/).

## Qué SDK sirve

El Mini 3 Pro **solo** se programa con el **Mobile SDK V5 (MSDK) para Android**. No lo admiten el
MSDK V4, el Onboard SDK, el Payload SDK, el Windows SDK ni el MSDK para iOS. El SDK corre en un
móvil Android conectado por USB al mando; no hay código dentro del dron.

| Dato | Valor |
| --- | --- |
| Versión actual | **5.18.0** (22/05/2026; añade páginas de 16 KB y OID) |
| Mini 3 Pro admitido desde | 5.3.0 (07/04/2023) |
| Mandos admitidos | **DJI RC-N1** (con móvil) y **DJI RC Pro**. El DJI RC (pantalla de 5,5″) **no** |
| Firmware probado por DJI con 5.18.0 | Dron 01.00.09.00 · RC-N1 04.14.07.00 · RC Pro 03.02.09.00 |
| Licencia | Propietaria de DJI; enlaza FFmpeg sin modificar (LGPL-2.1) |
| Requisito | Cuenta de desarrollador DJI y **App Key** ligada al nombre de paquete de la app |

## Enlaces oficiales

- Tutoriales y notas de versión: https://developer.dji.com/doc/mobile-sdk-tutorial/en/
- Referencia de la API Android: https://developer.dji.com/api-reference-v5/android-api/Components/IWaypointMissionManager/IWaypointMissionManager.html
  (menú lateral con todas las clases: `ISDKManager`, `IKeyManager`, `IVirtualStickManager`,
  `ISimulatorManager`, `IMediaDataCenter`, `IPerceptionManager`, `IFlyZoneManager`,
  `IUASRemoteIDManager`, `IFlightLogManager`…)
- Repositorio con la app de ejemplo y la API en local (`Docs/Android_API`):
  https://github.com/dji-sdk/Mobile-SDK-Android-V5 (rama `dev-sdk-main`; la app de ejemplo está en
  `SampleCode-V5/`)
- Integrar el MSDK en un proyecto vacío: https://developer.dji.com/doc/mobile-sdk-tutorial/en/quick-start/user-project-caution.html
- App Key: https://developer.dji.com/user/apps
- Foro de soporte (pide iniciar sesión): https://sdk-forum.dji.net/hc/en-us

Tutoriales útiles para este proyecto (todos bajo `…/mobile-sdk-tutorial/en/`):
`tutorials/keymanager.html` (telemetría y órdenes), `tutorials/virtual-stick.html`,
`tutorials/simulator.html`, `tutorials/video-stream/video-stream2.html`,
`basic-introduction/basic-concepts/flight-control.html` (ejes y marcos de coordenadas),
`quick-start/version-differences.html` (diferencias V4 → V5: no copies código V4 de tutoriales).

## Integración (versiones que recomienda DJI para 5.18.0)

Java 17 · Kotlin 2.1.0 · Gradle 8.12 · AGP 8.7.0 · `minSdk 24` · `compileSdk`/`targetSdk 35`.

```groovy
android {
    defaultConfig {
        ndk { abiFilters 'arm64-v8a' }   // el MSDK solo trae arm64-v8a
    }
    packagingOptions {
        pickFirst 'lib/arm64-v8a/libc++_shared.so'
        // + la lista de doNotStrip "*/*/lib….so" del tutorial de integración
    }
}
dependencies {
    implementation  "com.dji:dji-sdk-v5-aircraft:5.18.0"
    compileOnly     "com.dji:dji-sdk-v5-aircraft-provided:5.18.0"
    runtimeOnly     "com.dji:dji-sdk-v5-networkImp:5.18.0"  // red (registro, mapas…); sin ella el control funciona
}
```

- `AndroidManifest.xml`: `android:extractNativeLibs="true"` en `<application>` (obligatorio desde
  5.17.0), `uses-feature android.hardware.usb.accessory` y la App Key como `meta-data`
  `com.dji.sdk.API_KEY`. La App Key no se sube a git.
- En `Application.attachBaseContext` va `com.cySdkyc.clx.Helper.install(this)` (desde 5.10.0;
  el antiguo `com.secneo.sdk.Helper` ya no arranca el MSDK).
- No sirve en emulador x86: hace falta un móvil arm64 real.

## Qué ofrece para el Mini 3 Pro

| Función | Estado en el Mini 3 Pro | API |
| --- | --- | --- |
| Telemetría (batería, posición, actitud, estado de vuelo, señal) | Sí | `KeyManager` + `FlightControllerKey`, `BatteryKey`… |
| Despegue, aterrizaje, vuelta a casa | Sí | `FlightControllerKey.KeyStartTakeoff`, `KeyStartAutoLanding`, `KeyStartGoHome` |
| Joysticks virtuales | Sí (camino previsto en el plan) | `IVirtualStickManager` |
| Simulador | Sí | `ISimulatorManager` |
| Vídeo en directo | Sí (probado el 26/11/2026 en el RC Pro: `putCameraStreamSurface` y `addFrameListener` en RGBA) | `IMediaDataCenter` / `ICameraStreamManager` |
| Datos de obstáculos | Sí desde 5.9.0 | `IPerceptionManager` |
| Rutas KMZ/WPML (`IWaypointMissionManager`) | **No.** DJI responde en su foro que Mini 3 y Mini 3 Pro no admiten misiones de waypoints | — |
| Vuelo inteligente y detección de personas (track, POI, `AutoSensing`…) | **No** (en 5.14.0 solo Mini 4 Pro y modelos Enterprise); se detecta en el mando con MediaPipe (ADR-002) | — |

Sin rutas nativas, todo desplazamiento autónomo se hace con joysticks virtuales desde la app; si
se pierde el enlace móvil–mando–dron, la misión se interrumpe (lo que hace el dron entonces lo
decide su acción de pérdida de señal, no la app).

### Joysticks virtuales (lo que dice la documentación)

- `enableVirtualStick()` toma el control; `disableVirtualStick()` lo devuelve al mando. Si el
  mando recupera el control, hay que volver a llamar a `enableVirtualStick()`.
- El dron no puede estar en otra tarea automática y el mando debe estar en su modo normal.
- Modo avanzado (`setVirtualStickAdvancedModeEnabled(true)` + `sendVirtualStickAdvancedParam`):
  velocidades/ángulos en roll-pitch, velocidad angular en yaw y velocidad o altura en vertical, en
  marco del cuerpo o de tierra. Con él activo, `getLeftStick()`/`getRightStick()` se ignoran.
- Frecuencia de envío recomendada: **5–25 Hz** (el plan usa 10 Hz).
- Marco de tierra NED; en el del cuerpo, pitch positivo = hacia atrás. Confirmar ejes en el
  simulador antes de volar (tarea P1).

## Problemas conocidos del Mini 3 Pro con el MSDK

- Al cambiar de mando, el dron puede quedarse con el error «binding device mismatch or under
  verification»: hay que volver a emparejar con **DJI Fly**.
- `isVirtualStickEnable` daba estado erróneo (arreglado en 5.7.0) y tras reconectar (5.11.0).
- Se cerraba al arrancar en la UE (arreglado en 5.10.0). Si reaparece, el atajo oficial era
  `UASRemoteIDManager` con estrategia de EE. UU.
- No obtenía la información del firmware (arreglado en 5.11.0).
- El plan recoge además, del foro, que tras despegar hay que volver a llamar a
  `enableVirtualStick()` (tarea C1.6). No aparece en las notas oficiales: verificarlo en P0/P1.

## Lo aprendido en las pruebas (Mini 3 Pro + DJI RC Pro, MSDK 5.18.0)

Medido con `tools/prueba-despegue` y `adb logcat -s PruebaDespegue` el 19/11/2026 y el 26/11/2026,
en interior. Cada dato dice cuántas veces se vio; lo no medido está marcado.

### Despegue y altura

- El despegue automático (`KeyStartTakeoff`) sube a ~0,5 m/s. Sin intervención llegó a 1,6 m
  (19/11, 1 vuelo) y a 1,5 m seguía subiendo (26/11, 1 vuelo). En el simulador acaba solo a 1,1 m:
  **el simulador no reproduce la altura del despegue real.**
- Mientras dura (`FlightMode.AUTO_TAKE_OFF`) el dron rechaza:
  - los joysticks virtuales: `CONTROL_AUTH_TAKING_OFF` (19/11, simulador);
  - `KeyStopTakeoff`: `StopTakeoff:-7` en 5 de 6 intentos (26/11: 3 de 3 en vuelo real; en
    simulador 2 rechazos y 1 OK cuando el despegue ya terminaba).
- **Sí obedece `KeyStartAutoLanding`**, y ese aterrizaje se puede cancelar con
  `KeyStopAutoLanding`. Es la forma de fijar la altura. 4 vuelos reales el 26/11 (corte a 0,8 m una
  vez y a 1,1 m tres veces): las dos órdenes dieron OK siempre, el dron sube ~0,2 m más desde la
  orden, la cancelación tarda 0,1–0,3 s y `enableVirtualStick` se acepta 0,3–0,4 s después, al
  primer intento. Con corte a 1,1 m queda en espera a 1,2–1,4 m.
- Ordenar aterrizar a 1,2 m sin cancelar: máximo 1,4 m y en tierra 3 s después (1 vuelo).
- `KeyAltitude` llega en pasos de 0,1 m. Tras aterrizar puede leer -0,1 m.
- `KeyUltrasonicHeight` da 0 en vuelo real (en simulador sí da la altura, en dm): no sirve.
- La orden de aterrizar puede aceptarse sin efecto justo al acabar el despegue (19/11): hay que
  repetirla hasta ver un modo de aterrizaje.
- Tras tocar suelo, el dron sigue 10–15 s en `AUTO_LANDING` con `KeyIsFlying = true` (3 vuelos el
  26/11). Sin confirmar si los motores siguen girando ese tiempo.

### Joysticks virtuales

- `verticalThrottle` en modo `VELOCITY`: negativo baja (confirmado en simulador y en vuelo). El
  dron frena con retraso: pidiendo bajar a 0,3 m/s hasta 0,8 m se pasó 0,2 m (quedó a 0,6 m).
- `yaw` en `ANGULAR_VELOCITY`: positivo aumenta el rumbo (`KeyCompassHeading`) y gira a la derecha
  visto desde arriba (confirmado en 3 vuelos reales el 26/11).
- `KeyAircraftVelocity.z` es positivo hacia abajo (NED).
- En `FlightCoordinateSystem.BODY` con `RollPitchControlMode.VELOCITY`, **`pitch` positivo mueve el dron a la derecha**, no adelante (simulador, 26/11/2026, 1 vuelo: 0,2 m/s pedidos, 0,14–0,20 m/s medidos a la derecha y 0 de frente). Se avanza con `roll`, y `roll` positivo es adelante (simulador, 1 vuelo: 0,20 m/s pedidos, 0,19–0,20 medidos de frente). La documentación de DJI se contradice en esto. Sin confirmar en vuelo real.

### Simulador

- Tras un vuelo simulado hay que apagar y encender el dron: el siguiente despegue da
  `StartTakeoff:-7` con motivo `SIMULATOR_STARTED` aunque se desactive el simulador.
- Activarlo recién conectado puede dar `INVALID_REQUEST_IN_CURRENT_STATE`; a la segunda entra.
- En el simulador la cámara y los sensores siguen siendo los reales (el dron no se mueve): sirve
  para probar la detección, no el seguimiento.

### Vídeo y detección de personas

- `ICameraStreamManager.putCameraStreamSurface` (en un `SurfaceView`) y `addFrameListener` en
  `RGBA_8888` funcionan a la vez, también en tierra y en el simulador.
- El MSDK no ofrece su detección de personas para el Mini 3 Pro (ver tabla de arriba). Se usa
  MediaPipe `tasks-vision` 0.10.35 con EfficientDet-Lite0 en el RC Pro (ADR-002).
- Puntuaciones vistas: 50–57 % con la persona lejos o mal encuadrada, 72–89 % a 1–4 m de frente.
  Con el umbral en 50 % la detección parpadea en el límite, y de lado a 1–2 m baja al 30–50 %: la app usa histéresis (50 % para aparecer, 30 % para seguir).
- Tamaño del recuadro frente a la distancia del sensor delantero (26/11, 1 persona de pie, dron en
  una mesa): ancho 0,15 de la imagen a 4,0 m; 0,20–0,21 a 2,2–2,5 m; 0,41 a 1,1 m. La altura del
  recuadro se satura (≥ 0,95) por debajo de ~1,5 m: **el recuadro no sirve para medir distancias
  cortas.**
- Seguimiento con giro (40 °/s × desvío horizontal, zona muerta ±0,1): no oscila, pero con la
  persona caminando alrededor la lleva a ~0,3 del centro girando a ~13 °/s (3 vuelos).

### Sensores de obstáculos

- `PerceptionManager.addObstacleDataListener` **sí da datos en el Mini 3 Pro**, también en tierra
  con los motores parados: `horizontalObstacleDistance` en mm, 60000 = nada a la vista. Las
  primeras posiciones de la lista siguen a lo que hay delante de la cámara: leyeron 4,0 m, 2,5 m,
  1,1 m y 0,96 m con una persona a esas distancias.
- **A veces la lista llega vacía** (`n=0`, intervalo 0) durante minutos: 4,5 min tras abrir la app
  a las 17:43 y más de 2 min a las 17:56 del 26/11. Sin saber qué la activa. La app no se desplaza
  sin lectura reciente (< 0,5 s).
- La lista trae 360 valores, uno por grado (`horizontalAngleInterval = 1`); el índice 0 es delante. Con una persona a ~3 m delante y una pared detrás: 3,0–3,1 m en ±15° de 0 y 2,56 m alrededor de 180 (26/11/2026). Tras encender el dron tardó ~50 s en llegar la primera lista con datos.

### Enlace, calor y batería

- DJI Fly abierto en segundo plano corta el enlace cada ~6 s: cerrarlo con
  `adb shell am force-stop dji.go.v5`.
- El dron encendido en el suelo se sobrecalienta: `KeyChipOverHeatLevel = SERIOUS_ON_GROUND` con
  la batería a 41–50 °C tras 5–10 min, y poco después se apaga solo (3 veces el 26/11). Hay que
  apagarlo entre pruebas.
- Sin aviso de calor, `KeyChipOverHeatLevel` da `UNKNOWN` (475 de 584 lecturas en 8 vuelos del
  03/12 y el 10/12/2026); con calor, `PROTECT_IN_AIR`, `SERIOUS_IN_AIR` o `SERIOUS_ON_GROUND`.
  La app trata todo lo que no es `UNKNOWN` como aviso (ADR-005: no despega sola con calor).
- `KeyFailsafeAction = HOVER` al conectar da a veces `REQUEST_TIMEOUT`; la app lo reintenta cada 5 s.
- El primer `KeyStartTakeoff` tras conectar puede dar `REQUEST_TIMEOUT` o `-7` con motivo
  `FC_AUTH_STATE`; a los pocos segundos entra.
- Cerrar la app durante el despegue no para el dron: sigue subiendo solo.
- El MSDK no arranca en una app depurable (`NoClassDefFoundError`), y sus pantallas no se pueden
  capturar con `adb screencap` con la pantalla apagada (`input keyevent KEYCODE_WAKEUP` antes).

## Pendiente de comprobar con el dron real

- Firmware real del dron y del RC-N1 frente al probado por DJI (tabla de arriba).
- Apagado automático en reposo y comportamiento al perder el enlace (P0).
- Que la App Key se registra con el nombre de paquete definitivo.
- Inclinar el gimbal con `KeyRotateBySpeed` (`GimbalSpeedRotation`, pitch positivo = arriba):
  **signo medido en vuelo real el 10/12/2026** (17:45:48, −11 °/s pedidos: de −12° a −29°). El SDK
  da un cabeceo de −90…+60° (`KeyGimbalAttitudeRange`). Hacia arriba en tierra (hasta +45°,
  ADR-008): sin probar. En la traza, `cabeceo=` y `v_cabeceo=`.
