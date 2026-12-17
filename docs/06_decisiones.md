# 06 · Registro de decisiones (ADR)

Formato: una entrada por decisión, la más reciente al final. Para cambiar una decisión no se
borra: se añade una nueva que la sustituye («Sustituye a ADR-00X») y se cambia el estado de la
antigua. Una decisión que se apoya en datos los incluye en «Medido».

```
## ADR-0XX · Título
- Fecha: AAAA-MM-DD · Estado: propuesta | aceptada (quién, cuándo) | sustituida por ADR-0YY
- Contexto: qué problema hay
- Decisión: qué se hace
- Medido: qué se probó, con qué, cuántas veces y el resultado (si aplica)
- Consecuencias: qué implica, qué se descarta, qué hay que vigilar
```

## ADR-001 · Qué modelo de Claude hace cada trabajo
- Fecha: 2026-11-10 · Estado: propuesta (pendiente de aceptar por el equipo)
- Contexto: el 09/11/2026 salió Fable 5.2. La guía de Anthropic «Which Claude model should you
  build with?» (09/11/2026) recomienda Opus 5.5 en `medium` como punto de partida; Fable 5.2 para
  lo más difícil (planificación de arquitectura, investigación a fondo, refactorizaciones grandes);
  modelos pequeños solo para trabajo fácil de comprobar (buscar archivos, ejecutar tests, leer
  logs). Precio por millón de tokens de entrada/salida: Fable 5.2 8/40 $, Opus 5.5 4/20 $,
  Haiku 5.5 0,10/0,50 $ (hasta 100K).
- Decisión: sesión principal con Opus 5.5 `medium` (`.claude/settings.json`), que implementa y
  escribe los tests. Agentes en `.claude/agents/`: `Plan`, `investigador` y `revisor` con Fable 5.2
  `high`; `Explore` y `pruebas` con Haiku 5.5. Escalado: comprobación automática → `/effort high`
  → Fable; nunca Opus en `xhigh`/`max` (la guía mide que `xhigh` da +1,4 puntos por 2,5 veces el
  coste). Resumen operativo en `CLAUDE.md`, «Modelos y esfuerzo».
- Medido: nada aún. La guía avisa de que repartir «planifica el fuerte, implementa el otro» hay
  que medirlo antes de darlo por bueno.
- Consecuencias: el paso de Fable a Opus pierde el razonamiento y la caché, así que el plan y las
  conclusiones se escriben en archivo. Hay que medir las 3 primeras incidencias con `/usage`
  (coste y si el `revisor` encontró fallos reales) y anotarlo aquí; si Fable no aporta, se vuelve
  a Opus `high` para revisar y planificar con una ADR nueva.

## ADR-002 · Detección de personas en el mando con MediaPipe; espera a 0,8 m tras el despegue automático
- Fecha: 2026-11-26 · Estado: aceptada (sergioalmi, 26/11/2026, para `tools/prueba-despegue`); altura, techos y aterrizaje al detectar, sustituidos por ADR-003
- Contexto: la prueba pide despegar, esperar a 0,8 m y aterrizar al ver a una persona. El MSDK
  5.18.0 trae clases de seguimiento y detección (`SmartTrackMissionManager`, `AutoSensingManager`),
  pero las notas de la 5.14.0 solo las dan para Mavic 3 Enterprise, Matrice 300/350 RTK, Matrice 4
  y Mini 4 Pro, no para el Mini 3 Pro. Además, su despegue automático sube hasta ~1,6 m y rechaza
  los joysticks virtuales mientras dura (`CONTROL_AUTH_TAKING_OFF`, 19/11/2026).
- Decisión: detectar en el RC Pro sobre el vídeo de `ICameraStreamManager` con
  `com.google.mediapipe:tasks-vision:0.10.35` (Apache 2.0) y el modelo EfficientDet-Lite0 int8
  (4,6 MB, lo descarga `scripts/instalar_android.sh`), clase «person», umbral 50 %, 1 s seguido.
  A 0,8 m la app corta la subida ordenando aterrizar y cancela ese aterrizaje (`KeyStopAutoLanding`; `KeyStopTakeoff` fue rechazado en 5 de 6 intentos el 26/11/2026), se coloca a 0,8 m sin ordenar nunca subir
  y el techo es 1,2 m en todo momento (pedido por sergioalmi el 26/11/2026 tras 4 vuelos reales en los que el despegue seguía subiendo a 0,5 m/s; el techo de 2 m inicial era demasiado). Sustituye al techo único de 1 m.
- Medido: 26/11/2026, RC Pro (Android 10) con el dron en tierra, 1 arranque: el modelo carga, el
  vídeo se ve y el detector recibe imágenes. 1 vuelo en simulador: máximo 1,1 m, joysticks al primer intento, bajó a 0,9 m (margen de 0,1 m, después reducido a 0,05 m) y aterrizó 1 s después de ver a una persona (57 %). 49 tests de
  `TakeoffController` en verde. **Sin medir:** tiempo por imagen, bajada hasta 0,8 m con el margen nuevo
  , si el Mini 3 Pro deja cancelar el aterrizaje del corte y vuelo real completo. Vuelo real del 26/11/2026 17:06 con techo 1,2 m: orden de aterrizar a 1,2 m, máximo 1,4 m, en tierra 3 s después.
- Consecuencias: descartada la 1.2.3 de MediaPipe (arrastra `litertlm-android`, que no se usa) y
  ML Kit (solo caras, licencia no libre). El APK pasa de ~160 a 166 MB. El dron sube más de 1 m
  durante unos segundos: hacen falta ≥ 4 m libres. Vigilar el signo de la velocidad vertical en el
  simulador antes de volar.

## ADR-003 · La prueba sigue a la persona girando en el sitio, a ~1,3 m, con corte del despegue por aterrizaje cancelado
- Fecha: 2026-11-26 · Estado: aceptada (sergioalmi, 26/11/2026, para `tools/prueba-despegue`).
  Sustituye de ADR-002 la altura (0,8 m), los techos y «aterrizar al ver a una persona»; el
  detector (MediaPipe) no cambia.
- Contexto: se pide que el dron, al ver a una persona, se quede en el sitio y gire para seguirla
  con la cámara, a 1,2–1,5 m («algo más alto que una mesa»). El despegue automático no se deja
  parar (`KeyStopTakeoff`: `-7` en 5 de 6 intentos) ni tomar con joysticks mientras sube.
- Decisión: a 1,1 m la app ordena aterrizar para cortar la subida y cancela ese aterrizaje
  (`KeyStopAutoLanding`) en cuanto empieza; se queda donde lo deja el corte (~1,3 m), solo baja si
  queda por encima de 1,5 m y aterriza si lee más de 1,8 m. En espera gira (yaw) a
  40 °/s × desvío horizontal de la persona en la imagen (-1…+1), con zona muerta de ±0,1; sin
  persona no gira. No se mueve en horizontal ni mueve el gimbal. Se aterriza con el botón.
- Medido: vuelo real del 26/11/2026 17:19 (RC Pro, 1 vuelo, traza a 2 Hz) con el corte a 0,8 m:
  orden con lectura 0,7–0,9 m, máximo 1,0 m, «Cancelar aterrizaje: OK» 0,1 s después, joysticks
  activos a los 0,3 s, 8 s en espera a 0,6–0,7 m y aterrizaje al ver a una persona (52 %). Vuelo
  real de las 17:06 sin corte y con techo 1,2 m: máximo 1,4 m. 49 tests de `TakeoffController` en
  verde. **Sin medir:** el corte a 1,1 m, el giro (signo, oscilación, retardo del vídeo) y el
  tiempo por imagen del detector.
- Consecuencias: el sentido del giro hay que confirmarlo en el primer vuelo (si es el contrario,
  la persona sale de la imagen y el dron deja de girar). Con varias personas sigue a la de mayor
  puntuación, que puede cambiar de una imagen a otra. El dron se sobrecalienta encendido en el
  suelo (50 °C y `SERIOUS_ON_GROUND` el 26/11/2026): apagarlo entre pruebas.

## ADR-004 · La prueba mantiene 1 m con la persona usando los sensores de obstáculos del dron
- Fecha: 2026-11-26 · Estado: aceptada (sergioalmi, 26/11/2026, para `tools/prueba-despegue`).
  Amplía ADR-003 (el giro y la altura no cambian).
- Contexto: se pide que, además de girar, el dron se acerque si la persona se aleja y retroceda si
  se acerca, manteniendo ~1 m.
- Decisión: la distancia es la lectura delantera (±15° del índice 0) de
  `PerceptionManager.addObstacleDataListener`, no el tamaño del recuadro. Con la persona centrada
  (|desvío| ≤ 0,3) avanza a 0,5 m/s por metro de error, con zona muerta de ±0,15 m, máximo
  0,2 m/s para acercarse y 0,4 m/s para apartarse. No retrocede con menos de 1 m libre detrás
  (±15° del índice 180) ni sin ese dato; no se acerca a más de 5 m; sin lectura de hace menos de
  0,5 s no se desplaza. Se avanza con `roll` en el marco del cuerpo. La detección usa histéresis:
  50 % para aparecer, 30 % para seguir a quien se vio hace menos de 1 s.
- Medido (26/11/2026, RC Pro + Mini 3 Pro en una mesa): el sensor leyó 4,0 m, 2,5 m, 1,1 m y
  0,96 m con una persona a esas distancias; la altura del recuadro se satura (≥ 0,95) por debajo de
  ~1,5 m. Simulador, 2 vuelos: con `pitch` = 0,2 el dron se movió 0,14–0,20 m/s a la derecha; con
  `roll` = 0,2, 0,19–0,20 m/s de frente y ≤ 0,08 de lado. De lado a 1–2 m la puntuación baja al
  30–50 % (6 de 26 lecturas por debajo del 50 %). 65 tests en verde. **Sin medir:** el
  desplazamiento en vuelo real, si el anticolisión del dron deja acercarse a 1 m y el retroceso.
- Consecuencias: el sensor mide lo más cercano delante, sea o no la persona; por eso solo se
  desplaza con ella centrada. A 1 m las hélices quedan al alcance de la mano: es decisión de quien
  encarga la prueba; la distancia es un parámetro (`followDistanceM`). Los sensores tardan ~50 s
  en dar datos tras encender.

## ADR-005 · La prueba puede despegar sola al ver a una persona entera a ≥ 1,5 m
- Fecha: 2026-12-10 · Estado: aceptada (sergioalmi, 10/12/2026, tras la entrevista de ese día).
  Detalle en `docs/specs/despegue-al-detectar.md`.
- Contexto: se pide que el dron despegue solo cuando detecte a una persona. Despegar cerca de
  alguien pone las hélices a su alcance, y en tierra el sensor delantero solo mide lo que tiene
  delante del morro (±15°).
- Decisión: casilla desmarcada al abrir la app; un despegue por activación. Despega tras 2 s
  seguidos con persona ≥ 50 %, se le ve la cabeza (el recuadro no toca el borde de arriba), ancho
  del recuadro ≤ 0,29 y, si está centrada y hay dato, sensor delantero ≥ 1,5 m; batería ≥ 30 % y
  sin aviso de calor. Cuenta atrás de 3 s cancelable. En vuelos automáticos aterriza tras 15 s sin
  persona. Altura máxima 1,5 m en todos los vuelos: aterriza por encima de 1,5 m y baja por encima
  de 1,4 m (sustituye de ADR-003 el 1,8 m y el 1,5 m). Se descartó exigir la persona centrada delante (sergioalmi prefirió estimar por el
  recuadro) y un ancho de 0,22 (≈ 2 m).
- Medido: 329 muestras de vuelo (03/12 y 10/12/2026) con recuadro y sensor a la vez: distancia ≈
  0,44 / ancho entre 1 y 3 m. Con ancho ≤ 0,29 pasa el 14 % de las muestras sueltas con la persona
  a < 1,5 m, y el 100 % a 2–3 m. **Sin medir:** el ancho y la regla de la cabeza con la cámara en el
  suelo (se miden antes del primer vuelo).
- Consecuencias: para que despegue hay que ponerse lejos (de pie, ~3–4 m); luego el dron se acerca
  solo hasta 1 m. El detector no distingue personas «sospechosas».

## ADR-006 · La app controla la altura, se acerca más deprisa y la cámara se inclina con la persona
- Fecha: 2026-12-10 · Estado: aceptada (sergioalmi, 10/12/2026, tras la entrevista de ese día).
  Detalle en `docs/specs/despegue-al-detectar.md`. Sustituye de
  ADR-003 «la app nunca ordena subir» y «no mueve el gimbal», y de ADR-004 los 0,2 m/s para
  acercarse y la condición de tener a la persona centrada.
- Contexto: se pide controlar la altura desde la app, que siga a la persona cuando se aleja y que la
  cámara baje cuando se agacha.
- Decisión: altura objetivo con ▲/▼ de 10 cm entre 0,5 y 1,4 m, a 0,2 m/s. Acercarse hasta
  0,5 m/s centrada; descentrada (> 12°), por la distancia estimada del recuadro hasta 0,3 m/s; nunca
  con algo a < 1 m delante ni con la cámara a menos de −15°. Inclinación del gimbal entre −45° y
  +10° para centrar el recuadro en vertical. Pantalla: botones según la fase, barra de datos y
  franja de avisos.
- Medido: vuelos reales vuelo4–vuelo7 (03/12 y 10/12/2026), muestras con la persona a más de 1,1 m:
  descentrada más de 12° en 75 de 165, 63 de 101, 0 de 41 y 7 de 30 (no avanzaba); centrada,
  máximo 0,2 m/s. **Sin medir:** si a 0,5 m/s el dron sube sin pedirlo (a 0,4 m/s lo hizo el
  03/12/2026, 17:05 y 17:06) y la distancia por el recuadro con la persona a un lado.
- Consecuencias: la app ya puede ordenar subir. El Mini 3 Pro no tiene sensor hacia arriba: el
  techo de la sala no se ve, y el límite es solo la altura (aterriza por encima de 1,5 m).

## ADR-007 · El despegue automático no exige batería mínima
- Fecha: 2026-12-10 · Estado: aceptada (sergioalmi, 10/12/2026). Sustituye de ADR-005 la condición
  «batería ≥ 30 %» (y la de tener dato de batería).
- Contexto: sergioalmi pide quitar la limitación de batería del despegue automático.
- Decisión: el despegue automático no mira la batería. Queda el límite propio de DJI: por debajo de
  ~10 % rechaza el despegue (`SERIOU_LOW_POWER`, visto el 10/12/2026), y la app vuelve a tierra.
  La barra sigue mostrando la batería en rojo por debajo del 30 %, solo como aviso.
- Consecuencias: puede despegar solo con poca batería y quedarse poco tiempo en el aire; el
  aterrizaje por batería baja del propio dron sigue funcionando (la app lo acompaña al suelo).

## ADR-008 · La cámara busca la cara, la altura sigue a la persona y el giro se acelera con ella
- Fecha: 2026-12-10 · Estado: aceptada (pedida por sergioalmi el 10/12/2026). Sustituye de ADR-006
  «la cámara centra el recuadro a media altura» y saca del «fuera de alcance» de la especificación
  que el dron baje cuando la persona se agacha.
- Contexto: en el vuelo real del 10/12/2026 (17:44–17:48):
  - En tierra, con la casilla marcada, no despegó en 2 min: «no se te ve la cabeza» una y otra vez.
    Con la cámara horizontal a ~10 cm del suelo, la cabeza de alguien de pie solo entra lejos.
  - En el aire, centrar el recuadro llevó la cámara a −33…−42° con el recuadro cortado arriba: a
    ~1 m no cabe una persona entera y la cámara bajaba a ver los pies.
  - La cámara respondió con el signo esperado (−11 °/s pedidos, de −12° a −29°): el signo queda medido.
  - Tras tocar el suelo, el dron siguió diciendo «volando» 2–6 s en los vuelos reales y 3,5 min en
    un vuelo simulado (vuelo8), y mientras tanto la pantalla mostraba ATERRIZAR.
- Decisión:
  - **Cámara a la cara:** se inclina para dejar el borde de arriba del recuadro (la cabeza) al 20 %
    de la imagen desde arriba. Si el recuadro toca el borde, sube hasta que deja de tocarlo. En el
    aire, entre −45° y +20°. En tierra, solo con la casilla marcada, entre 0° y +45° (el SDK da
    −90…+60°); sin persona espera 1 s y vuelve a horizontal.
  - **Altura con la persona:** altura de la cabeza = altura del dron + distancia × tan(ángulo del
    borde de arriba). Para la distancia, la menor entre la del recuadro y la del sensor (centrada): la
    del sensor se pasa de largo con alguien agachado (4,5 m medidos con ella a ~1,4 m). Solo con la
    cabeza a la vista y la cámara quieta. La altura objetivo pasa a ser cabeza − 0,2 m (la cara),
    suavizada, dentro de 0,5–1,4 m, y solo cambia si se mueve ≥ 0,1 m. ▲/▼ suben o bajan 10 cm
    respecto a la cara (±0,9 m).
  - **Giro según la velocidad de la persona:** velocidad angular = cambio de su dirección entre
    imágenes + lo que gira el dron, suavizada. Por encima de 10 °/s, la ganancia del giro sube
    1 vez más por cada 30 °/s, hasta ×2,5. Alguien andando de lado a 1,5 m va a ~50 °/s (×2,3). El
    tope de 60 °/s no cambia.
  - **Pantalla:** aterrizando con la altura a 0, ya cuenta como en tierra: sale DESPEGAR (apagado
    hasta que el dron deja de volar) y el estado dice «Parando motores».
  - **Cámara hacia arriba ampliada:** en la prueba en tierra del 10/12/2026 (18:01) la app pedía
    +10 °/s y la cámara se quedaba en ~+9°. Al conectar, la app activa
    `KeyPitchRangeExtensionEnabled` (el «girar la cámara hacia arriba» de DJI) y lo registra.
  - **Rechazo del despegue a la vista:** esa misma prueba hizo «3, 2, 1» y DJI rechazó el despegue
    (`StartTakeoff:-7`, motivo `NONE`, batería al 7–8 %) sin que se viera en pantalla. Ahora sale 10 s
    en la franja roja («DJI no deja despegar: batería del dron muy baja»; por debajo del 15 % se da
    por batería, umbral sin medir).
  - **Baterías en la esquina:** la del dron pasa a una pastilla pequeña encima de la del mando
    («Dron 8 % · 32 °C (baja)»), pedido por sergioalmi el 10/12/2026; deja la franja roja y la barra.
- Consecuencias:
  - Puede despegar solo con la persona más cerca, porque ahora se le ve la cabeza; el ancho máximo
    (≈ 1,5 m) y el sensor siguen mandando.
  - El dron baja a 0,5 m si la persona se agacha o se sienta en el suelo. El techo de 1,5 m y el
    no acercarse con la cámara a menos de −15° siguen igual.
  - Sin probar en vuelo: la ganancia del giro y la altura con la persona se ajustan con la traza
    (`cara=`, `vel_ang=`, `ganancia=`).

## ADR-009 · Enrolado explícito de mandos en Zentinel Cámara
- Fecha: 2026-12-17 · Estado: aceptada (implementada el 17/12/2026).
- Contexto: Zentinel Cámara (PC, `GestorCamaras.exe`) ya recibe el vídeo del dron, y el mando
  recibe del PC las caras reconocidas y las cámaras de vigilancia. Son imágenes y nombres de
  personas: no deben circular solo por enchufar un cable, y al mismo PC puede haber más de un mando
  conectado.
- Decisión:
  - **Nada pasa entre un mando y el PC hasta que los dos lo quieren:** el piloto lo pide en Zentinel
    Drone (☰ Menú → Zentinel Cámara → Enrolar) y quien maneja el PC lo acepta (Dron → Drones
    enrolados…). Sin enrolar, el mando no da vídeo (403 en su 8096) y el PC no da caras ni cámaras
    (403 en `/camaras`, `/camara/<n>.jpg` y `/dron/cara*`).
  - Cada mando tiene su id (8 caracteres de un UUID, guardado en el mando). El PC guarda los
    aceptados en `drones.txt` y da a cada uno un puerto de vídeo (8096, 8097…) y su cámara «Dron …».
    Admite varios mandos a la vez.
  - Solo por USB/adb: el PC abre el camino (`adb reverse`/`forward`) cada 5 s; nada escucha fuera
    de `127.0.0.1`.
  - Rechazar y quitar se hacen en el PC; desenrolar, también desde el mando.
- Medido: 17/12/2026, con el dron apagado: el mando llega a «Pendiente» y la solicitud sale en el
  PC. Aceptar y ver vídeo real, sin probar.
- Consecuencias: un paso más la primera vez con cada mando. Sin adb en el PC no se puede enrolar.
  El enlace no lleva cifrado ni autenticación: se confía en que USB y `127.0.0.1` son locales; el
  id distingue mandos, no es un secreto.

## Dudas abiertas

| Pregunta | Estado a {{RELLENAR: fecha}} | Cómo se trabaja mientras tanto |
| --- | --- | --- |
| {{RELLENAR}} | Sin respuesta (preguntar a …) | {{RELLENAR: configurable, interfaz con dos implementaciones…}} |
