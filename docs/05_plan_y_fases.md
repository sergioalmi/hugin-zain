# 05 · Plan y fases

> **BORRADOR v0 (30/10/2026), pendiente de la entrevista (`grilling`).** Las decisiones marcadas
> con (?) dependen de las respuestas. Fuente: `docs/previa/Prototipo dron de seguridad – Documento
> técnico.docx` (22/10/2026) y la verificación técnica del 30/10/2026.

Cada fase termina con algo que se puede **enseñar funcionando** y se cierra solo cuando sus
pruebas de hardware (P0–P11) están superadas. Cada fase es un hito de GitHub; cada feature, una
incidencia → rama → PR → `/clear`. Marca las tareas al completarlas (`[x]` con fecha, incidencia y
la cifra clave) y actualiza la línea «Fase actual» de `CLAUDE.md` al cambiar de fase.

## Cómo se avanza (protocolo de sesión)

1. Claude dice **qué toca** (la primera tarea sin marcar cuyas dependencias están hechas) y con
   qué frase abrir la sesión.
2. Feature de código: `ponytail` → (si no hay spec y toca varias piezas) `grilling` →
   `docs/specs/<feature>.md` → modo plan → implementación con tests → `ponytail-review` →
   commit(s) → revisión de `docs/09` → PR con `Closes #n` → fusión con merge commit.
3. Tarea de hardware (H) o prueba (P): Claude prepara la checklist y la plantilla de informe
   (`docs/seguimiento/pruebas/Pxx.md`); la persona la ejecuta en el pabellón y trae los datos;
   Claude los analiza y cierra o abre incidencias de corrección.
4. Al fusionar: traspaso en la incidencia siguiente y `/clear`. Dentro de una feature larga:
   `/compact` con foco. Al cerrar fase: `ponytail-audit` + `ponytail-debt` → `docs/seguimiento/`.

Leyenda: **[C]** código (Claude + revisión), **[H]** hardware o gestión (persona),
**[P]** prueba en el pabellón (operador), **[D]** documentación.

## Resumen

| Fase | Duración estimada | Resultado visible | Cierre |
| --- | --- | --- | --- |
| F0 · Cimientos | 1–1,5 sem | Repositorio con CI, protocolo v1, app y servidor vacíos que compilan y pasan tests; app de ejemplo DJI leyendo telemetría | P0 |
| F1 · App mínima | 2 sem | Una orden MQTT hace despegar, mantenerse y aterrizar el dron; todo probado antes en simulador | P1, P2 |
| F2 · Vuelo por zonas | 2 sem | El dron va de la base a cualquier zona por rutas fijas y vuelve; abortos probados | P3, P4, P6, P7 |
| F3 · Detección y seguimiento | 2,5 sem | Una persona real dispara la misión; el dron la encuadra, envía fotos y hace relevos | P5, P8, P9, P10 |
| F4 · Demo y cierre | 1 sem | Misión completa de 10 min sin intervención, documentación y vídeo | P11 |

Duraciones: estimación del documento técnico + 1 semana de margen; se recalculan al cerrar F0.

## Arquitectura de trabajo (lo que permite avanzar sin dron)

- **Núcleo Kotlin puro** (`app-android/core`): protocolo, máquina de estados, seguridad, mapa de
  zonas, estimador de posición y control de vuelo. Sin Android ni DJI: se prueba en la JVM.
- **Puerto `Dron`** (interfaz) con dos implementaciones: `dji` (MSDK V5) y `sim` (dron simulado
  cinemático con deriva, batería y fallos inyectables). Toda misión se ejecuta antes en `sim`.
- **Protocolo v1** en `protocolo/` (JSON Schema + fixtures válidas e inválidas) que validan los
  tests de Kotlin **y** de Python: si una pieza cambia un mensaje, fallan las dos.
- **Límites de seguridad con techo en código** (5 m, 1 m/s, 0,5 m/s, 12 min, 35 %): la
  configuración puede bajarlos, nunca subirlos.

## F0 · Cimientos

- [ ] **H0.1** Compras: RC-N1 (salvo que el mando negro sea DJI RC Pro), móvil Android, protector
      360°, mini PC con GPU, marcas de suelo; inventario de baterías (?)
- [ ] **H0.2** Cuenta de desarrollador DJI y App Key ligada al nombre de paquete (?)
- [ ] **H0.3** Pabellón: plano con medidas, cámaras (RTSP), Wi-Fi en la base, luces, zonas,
      puntos de observación y rutas → `docs/02` y `config/config.example.yaml`
- [ ] **D0.1** Rellenar `CLAUDE.md`, `AGENTS.md` y `docs/` con este plan y las ADR iniciales
- [ ] **C0.1** Esqueleto del servidor (`servidor/`): uv, ruff, pytest, carga y validación tipada de
      `config.yaml` con tests
- [ ] **C0.2** Esqueleto de la app (`app-android/`): Gradle multi-módulo (`core`, `sim`, `dji`,
      `app`), ktlint/detekt, JUnit 5, MSDK 5.18.0 que compila; App Key fuera de git
- [ ] **C0.3** Protocolo v1: esquemas de `cmd`, `estado`, `evento` y `config`; fixtures; modelos en
      Python y Kotlin con tests de contrato sobre las mismas fixtures; ADR
- [ ] **C0.4** CI en GitHub Actions: lint + tests de ambas piezas y compilación de la app en cada PR (?)
- [ ] **P0** App de ejemplo DJI 5.18.0 con RC-N1 y móvil: batería, estado de vuelo y vídeo;
      firmware anotado; **medir ya el apagado automático en reposo** (adelanta el riesgo de P7)

**Terminado cuando:** P0 superada, CI en verde con tests de contrato del protocolo y el pabellón
medido en `config.example.yaml`.

## F1 · App mínima: despegar y aterrizar por orden

- [ ] **C1.1** Broker: `infra/` con Mosquitto en Docker, CA propia (script), TLS, usuarios y ACL
      (solo el servidor publica en `cmd`); test de integración de la ACL en un puerto efímero
- [ ] **C1.2** `tools/orden` y `tools/monitor`: enviar órdenes (válidas, caducadas, duplicadas) y
      ver estado y eventos; es la herramienta de P2
- [ ] **C1.3** Núcleo · máquina de estados: 8 estados, función pura `(estado, evento) → (estado,
      efectos)`, reglas de órdenes (DESPLEGAR solo en REPOSO, ABORTAR prioritaria, caducidad 10 s,
      duplicados por `id`), temporizadores inyectables; test de la tabla completa estado × evento
- [ ] **C1.4** Núcleo · seguridad: límites con techo, precondiciones de despegue (batería ≥ 60 %,
      brújula, motores, modo de vuelo) y condiciones de aborto
- [ ] **C1.5** Dron simulado (`sim`) y ejecutor de misiones en la JVM
- [ ] **C1.6** Adaptador DJI: registro, conexión, despegue, aterrizaje con confirmación, telemetría,
      joysticks virtuales (re-`enableVirtualStick` tras despegar, bug conocido del Mini 3 Pro),
      vigilante de envío a 10 Hz, quién manda (pausa → MANUAL), acción ante pérdida de enlace
- [ ] **C1.7** Cliente MQTT (HiveMQ): TLS, reconexión, QoS 1, ACK, estado retenido cada 1 s, LWT
      «desconectado», eventos; servicio en primer plano
- [ ] **C1.8** Pantalla del operador v1 (`frontend-design`): estado, batería, enlaces, vídeo,
      ABORTAR grande, registro de eventos; modo simulado para demos sin dron
- [ ] **P1** Simulador del MSDK: despegue, joysticks y aterrizaje; ejes pitch/roll confirmados (ADR)
- [ ] **P2** 10 de 10 ciclos DESPLEGAR(base) → despegue → hover → aterrizaje sin intervención

**Terminado cuando:** P1 y P2 superadas con informe en `docs/seguimiento/pruebas/`.

## F2 · Vuelo por zonas

- [ ] **C2.1** Mapa de zonas: puntos, rutas a vecinas y a la base desde la configuración,
      validación (alturas 3–5 m, rutas conexas) y planificador de rutas
- [ ] **C2.2** Configuración al móvil: el servidor publica la config retenida con versión y hash;
      la app la valida y no despega sin una válida (?)
- [ ] **C2.3** Estimador de posición (interfaz): integración de velocidad y rumbo con
      incertidumbre creciente; probado en `sim` con deriva
- [ ] **C2.4** Control de vuelo a 10 Hz: subir a altura de crucero, orientar, avanzar con perfil de
      velocidad ≤ 1 m/s, frenar y llegar con tolerancia; corredor de ruta como geocerca
- [ ] **C2.5** Seguridad en vuelo: tiempo máximo, batería 35 %, brújula, pérdida de
      posicionamiento visual (modo ATTI), pérdida de enlace, pausa → MANUAL
- [ ] **C2.6** Registro de vuelo: telemetría a 10 Hz en el móvil, subida al servidor al aterrizar y
      `tools/analizar_vuelo` (deriva, error final, gráficas) para P3/P4
- [ ] **P3** Hover de 2 min a 4 m: deriva < 0,5 m
- [ ] **P4** Ruta a cada zona: error final < 1 m en 8 de 10 vuelos
- [ ] **P6** Abortos: pausa, ABORTAR, batería baja simulada, app cerrada a la fuerza
- [ ] **P7** Reposo encendido: autonomía y apagado automático

**Terminado cuando:** P3, P4, P6 y P7 superadas.

## F3 · Detección, evidencias y seguimiento

- [ ] **C3.1** Frigate en `infra/` con GPU: cámaras RTSP, detección de personas, latencia medida
- [ ] **C3.2** Ollama + Qwen: script de descarga, prompt con esquema JSON, banco de imágenes
      (personas y falsos positivos) con precisión y latencia medidas; ADR del modelo
- [ ] **C3.3** Puente: `frigate/events` → armado → Qwen con tiempo límite (ante la duda, alerta) →
      DESPLEGAR a la zona de la cámara; una misión a la vez; registro de eventos (?)
- [ ] **C3.4** Armado y desarmado del sistema (?)
- [ ] **C3.5** Servidor de evidencias: subida HTTP autenticada, almacenamiento en `data/`,
      retención de 30 días, registros sin datos personales
- [ ] **C3.6** Cámara en la app: vídeo a la microSD y JPEG del vídeo en directo cada 5 s al
      servidor con cola y reintentos (?)
- [ ] **C3.7** Seguimiento: detector de personas en el móvil (?), giro del dron + pitch del gimbal
      para centrar, PERSONA_PERDIDA con histéresis; herramienta de reproducción con vídeos grabados
- [ ] **C3.8** Relevos: CAMBIAR_ZONA desde el puente, límite de relevos por misión
- [ ] **P5** Señal real → foto en el servidor en < 30 s
- [ ] **P8** P3 y P4 con la luz de la alarma
- [ ] **P9** Persona en el encuadre ≥ 90 % durante 2 min
- [ ] **P10** Relevo a zona vecina en < 20 s y reencuadre

**Terminado cuando:** P5, P8, P9 y P10 superadas.

## F4 · Demo y cierre

- [ ] **C4.1** Script de arranque de todo el mini PC y comprobación de salud
- [ ] **P11** Misión completa: 10 min con relevos y regreso, batería > 30 % al aterrizar
- [ ] **D4.1** `docs/08_despliegue.md`, `docs/09_como_arrancar.md` final, vídeo de la demo
- [ ] **D4.2** `ponytail-audit` + `ponytail-debt` e informe final en `docs/seguimiento/`

**Terminado cuando:** P11 superada y la guía permite a alguien nuevo arrancar todo.

## Fuera del plan base (solo si una prueba lo exige)

- Cámara cenital con marca ArUco para corregir la deriva (si fallan P4 o P10).
- Base de carga automática, vuelo en exterior, aviso a central receptora.

## Registro para los seguimientos

Un archivo por seguimiento en `docs/seguimiento/` con: tareas cerradas, indicadores alcanzados,
riesgos materializados, horas, personas implicadas y materiales generados. Informes de prueba en
`docs/seguimiento/pruebas/Pxx.md` (fecha, operador, condiciones, repeticiones, resultado, datos).
