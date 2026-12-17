# Zentinel Cámara

Visor de cámaras IP (Hikvision/HiWatch) para Windows con IA en el propio PC: personas y esqueleto
(YOLOv8-pose), caras (YuNet + SFace), búsqueda del dron, posiciones en metros sobre un plano de la
sala y avisos de acciones sospechosas. También muestra el vídeo y los datos de los drones de
**Zentinel Drone** (la app del mando DJI RC Pro) y les pasa caras y cámaras, siempre que el mando
esté **enrolado**. Todo es local: nada sale del PC salvo al mando enrolado, por USB.

El ejecutable y el código siguen llamándose `GestorCamaras` (ventana «Zentinel Cámara»; en
comentarios aún salen Hugin y Munin, nombres usados un rato el 17/12/2026). Estilo visual en
`ESTILO.md` (grafito y un solo acento cian `#22B8CF`), común con Zentinel Drone; icono en
`src\app.ico`.

## Compilar

Doble clic en `src\build.bat`. Usa el compilador de C# que trae Windows (.NET Framework 4, sin
instalar nada) y deja `GestorCamaras.exe` en la carpeta de arriba. Compila `GestorCamaras.cs Pose.cs
Ui.cs Onnx.cs Faces.cs Geo.cs Map.cs Drone.cs Tracks.cs Actions.cs Enrol.cs`: un archivo nuevo hay
que añadirlo ahí.

Junto al `.exe` hacen falta `ffmpeg\ffmpeg.exe` y los modelos de `ia\`. Para los drones, `adb`: se
busca en `%LOCALAPPDATA%\hugin-zain-toolchain\sdk\platform-tools\adb.exe` (lo instala
`scripts/instalar_android.sh` del proyecto de drones) y, si no, en el `PATH`.

## Archivos (junto al `.exe`)

| Archivo o carpeta | Qué guarda |
| --- | --- |
| `camaras.txt` | Una cámara por línea, separada por tabuladores: nombre, ip, puerto, canal, usuario, contraseña (cifrada con DPAPI: solo la descifra el mismo usuario de Windows), autograbar. Una cámara de dron tiene de ip `http://127.0.0.1:<puerto>/` y sin contraseña |
| `ajustes.txt` | `clave=valor`: `anchoMaximo`, `ia`, `caras`, `plano`, `api` (puerto de la API, 8095; 0 = apagada), `diasGuardar`, `maxGB`, `dronAuto`, `acciones`, `merodeoSeg` |
| `drones.txt` | Mandos enrolados, uno por línea con tabuladores: id, nombre, puerto de vídeo en el PC |
| `Caras\` | Una ficha por persona: `<nombre>.jpg` (foto, la que ve el mando en «Quién es») y `<nombre>.txt` |
| `Grabaciones\`, `Eventos\` | Vídeos y fotos de eventos; se borran solos por antigüedad (`diasGuardar`) o tamaño (`maxGB`) |
| `Calibracion\` | Calibración de cada cámara, zonas (`<cámara>_zonas.txt`) y aspecto del dron |
| `Diagnostico\` | `rendimiento.log` y `acciones.log` |

## Cámara de dron

Una cámara cuya ip empieza por `http` es un dron: ffmpeg lee el MJPEG del mando (`-f mpjpeg`) en vez
de RTSP. En ella solo se buscan personas y caras (no se buscan drones), no se graba, no tiene eventos
ISAPI y en su cabecera salen los datos del mando («Dron 85 % · 1.2 m · Mando 92 % · En tierra»; «Sin
datos del mando» si pasan 6 s sin llegar). Si su puerto no es de un mando enrolado, dice «Mando no
enrolado». Se crea sola al aceptar un mando y se borra al quitarlo. No sale en `/camaras`.

## Enrolado de mandos (ADR-009 del proyecto de drones)

Nada pasa entre un mando y el PC hasta que el piloto lo pide en Zentinel Drone (☰ Menú → Zentinel
Cámara → Enrolar) y aquí se acepta en **Dron → Drones enrolados…**. Admite varios mandos. Solo por
cable USB (adb), con la depuración USB activada en el mando.

1. Cada 5 s el PC ejecuta `adb devices` y, con cada mando: `adb reverse tcp:8095 tcp:8095` (para
   que pueda pedir el enrolado); si aún no sabe su id, lo pregunta con un `adb forward` temporal
   (desde el 18096) a su `/id` del 8096; si está enrolado, `adb forward tcp:<su puerto> tcp:8096`.
2. El mando enrolándose pide `/enlace` cada 2 s y sale en la ventana como «Pide enrolarse». La
   solicitud caduca si pasa 10 s sin pedirse.
3. **Aceptar** lo guarda en `drones.txt` con el primer puerto libre desde el 8096 y crea su cámara
   «Dron …». **Rechazar** se lo dice al mando una vez. **Quitar** (de un enrolado) borra su cámara;
   deja de recibir caras y cámaras.

## API local (`127.0.0.1:8095`)

Solo escucha en `127.0.0.1`; el mando llega por `adb reverse`. Las marcadas con * exigen `?id=` de
un mando enrolado (si no, 403).

| Petición | Respuesta |
| --- | --- |
| `GET /posiciones` | JSON con las cámaras (calibración, posición en la sala), el dron y las personas en metros (con `desde_dron`) |
| `GET /enlace?id&nombre&bat&mando&alt&estado&conectado` | Pide o mantiene el enrolado y manda los datos del dron: `{"estado":"pendiente"\|"enrolado"\|"rechazado"}` |
| `GET /desenrolar?id` | Quita el mando (o su solicitud) |
| `GET /camaras` * | `[{"n":0,"nombre":"Camara 175","personas":1}, …]`, sin cámaras de dron |
| `GET /camara/<n>.jpg` * | Último fotograma de la cámara `n`, JPEG de 640 px; con `&grande`, 1280 px |
| `GET /dron/cara` * | Última persona reconocida: `{"nombre","camara","dron","hace_s"}` o `{"nombre":null}`. Manda la del dron: una de cámara fija no la sustituye hasta 5 s después |
| `GET /dron/cara.jpg` * | Foto de su ficha en `Caras\` |
| `GET /dron/altura?m=1.5` | El dron da su altura sobre el suelo (0 = posado) |
| `GET /` | Texto de ayuda |

## Limitaciones conocidas

- Solo por cable USB; no hay enlace por Wi-Fi.
- El vídeo del dron no se graba.
- En la calibración del plano de la sala, el dron sale como si fuera una cámara fija.
- Enrolado probado el 17/12/2026 solo con el dron apagado, hasta la solicitud pendiente.
