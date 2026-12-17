# 02 · Arquitectura

## Visión general

```
Mini 3 Pro ──enlace DJI──► DJI RC Pro                    cable USB (adb)          PC
                           Zentinel Drone                                          Zentinel Cámara
                           :8096 vídeo MJPEG + /id ──── adb forward ────────────►  :8096, :8097… (uno por mando)
                           /enlace cada 2 s, caras,     adb reverse
                           cámaras de vigilancia  ◄────────────────────────────►  :8095 API
                                                                                   ▲ RTSP + ISAPI (red local)
                                                                                   cámaras IP fijas
```

Nombres: la app del mando es **Zentinel Drone** (paquete `es.certodia.dronebridge`; el código sigue
en `com.huginzain.pruebadespegue`) y la del PC, **Zentinel Cámara** (`GestorCamaras.exe`, otro
carpeta: `C:\Users\almi\Desktop\GestorCamaras`). El 17/12/2026 se usaron un rato los nombres Hugin
y Munin: quedan en el código (`MuninLink.kt`, comentarios). Los nombres de clases y archivos no
cambian. Estilo visual común en
`GestorCamaras\ESTILO.md` (grafito, un solo acento cian `#22B8CF`); logos en
`res/drawable/ic_hugin_mark.xml` (+ icono adaptativo) y `GestorCamaras\src\app.ico`.

Principios (adapta los que apliquen):

- **Cada pieza se prueba sola.** Cada una funciona con un doble de prueba de las demás (cliente o
  servidor de mentira, grabaciones, fixtures), sin hardware ni servicios externos.
- **Interfaces sustituibles.** Lo lento, caro o externo (modelos, APIs, hardware, notificadores)
  va detrás de una interfaz y se elige por configuración.
- **Una sola fuente de configuración:** `config/config.yaml`.
- {{RELLENAR: reparto de responsabilidades, p. ej. «el servidor decide, la interfaz representa»}}

## Piezas

| Pieza | Arranca con | Escucha en | Notas |
| --- | --- | --- | --- |
| Zentinel Drone (mando DJI RC Pro) | Abrir la app (ver `tools/prueba-despegue/README.md`) | Mando, `127.0.0.1:8096` (vídeo MJPEG y `/id`) | Vídeo solo a un mando enrolado; `/id` responde siempre |
| Zentinel Cámara (PC) | `GestorCamaras.exe` (ver su `README.md`) | PC, `127.0.0.1:8095` (API) | Cada 5 s pone los `adb reverse`/`forward` con cada mando por USB |

## Protocolo entre piezas (versión 1)

Mensajes en {{RELLENAR: JSON…}} con un sobre común `{ "type", "data", ... }`. La fuente de verdad es
{{RELLENAR: el archivo con los modelos de los mensajes}}; hay ejemplos de cada mensaje en
`tests/fixtures/protocol/` que usan los tests de **todas** las piezas. Cambiar el protocolo exige
subir la versión, actualizar los ejemplos y una ADR.

| Mensaje | Sentido | Datos | Cuándo |
| --- | --- | --- | --- |
| {{RELLENAR}} | {{RELLENAR}} | {{RELLENAR}} | {{RELLENAR}} |

### Mando ↔ PC (HTTP sobre USB, hoy)

Sin sobre común ni fixtures todavía: GET simples con `id` del mando en la query. Detalle de la API
en `GestorCamaras\README.md`; decisión en ADR-009.

| Petición | Sentido | Datos | Cuándo |
| --- | --- | --- | --- |
| `GET /enlace?id&nombre&bat&mando&alt&estado&conectado` | Mando → PC | `{"estado":"pendiente"\|"enrolado"\|"rechazado"}` | Cada 2 s tras pulsar Enrolar |
| `GET /desenrolar?id` | Mando → PC | — | Al pulsar Desenrolar |
| `GET /dron/cara?id`, `/dron/cara.jpg?id` | Mando → PC | Nombre, cámara, si es del dron, antigüedad; foto de la ficha | Enrolado, con «Quién es» |
| `GET /camaras?id`, `/camara/<n>.jpg?id[&grande]` | Mando → PC | Lista de cámaras fijas; JPEG de 640 px (1280 con `grande`) | Enrolado, con «Cámaras de vigilancia» abierto |
| `GET /id` (8096 del mando) | PC → mando | `{"id","nombre","enrolado"}` | Cada mando nuevo por USB |
| `GET /` (8096 del mando) | PC → mando | MJPEG ~12 fps | Mando enrolado; si no, 403 |

## Enrolado de un mando

1. Piloto: ☰ Menú → Zentinel Cámara → **Enrolar**. El mando pide `/enlace` cada 2 s («Pendiente»).
2. PC: Dron → **Drones enrolados…** muestra «Pide enrolarse» (caduca a los 10 s sin peticiones).
   Aceptar lo guarda en `drones.txt`, le da puerto de vídeo (desde el 8096) y crea su cámara.
3. En la siguiente pasada de adb (≤ 5 s) el PC lleva el 8096 del mando a ese puerto: sale el vídeo
   con sus datos en la cabecera, y el mando empieza a recibir caras y cámaras.

## Estados

{{RELLENAR o BORRAR: máquina de estados, quién la cambia y qué ve la persona en cada estado.}}

## Flujo principal

{{RELLENAR: pasos numerados del caso de uso principal, de la entrada a la salida.}}

## Presupuesto de tiempo (o de recursos)

| Etapa | Objetivo | Medido |
| --- | --- | --- |
| {{RELLENAR}} | {{RELLENAR}} | {{RELLENAR: cifra, fecha y herramienta}} |
