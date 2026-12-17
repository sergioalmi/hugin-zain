# Prueba de despegue: seguir a una persona a 1 m, girando y avanzando, a ~1,3 m de altura (Mini 3 Pro + DJI RC Pro)

La app se llama **Zentinel Drone** (paquete `es.certodia.dronebridge`, el de la App Key; el código
sigue en `com.huginzain.pruebadespegue`). Su pareja en el PC es **Zentinel Cámara**
(`GestorCamaras.exe`): ver «Zentinel Cámara: enrolado, vídeo al PC, caras y cámaras» más abajo.

App Android mínima para probar el MSDK V5 5.18.0. De fondo muestra **lo que ve la cámara del
dron** y busca personas en esa imagen (MediaPipe, modelo EfficientDet-Lite0, en el propio mando y
sin internet; las imágenes no se guardan). La línea `Persona: SÍ (87 %) · desvío +0,32` /
`Persona: no` funciona también en tierra; el desvío va de -1 (borde izquierdo) a +1 (derecho).
DESPEGAR o ATERRIZAR están siempre en pantalla; CERRAR, ▲ Subir, ▼ Bajar y las casillas, en el
menú lateral (☰ Menú):

- **DESPEGAR**: despegue automático. El del Mini 3 Pro sube solo hasta ~1,6 m y no deja que la app
  tome el control ni lo pare mientras dura (`CONTROL_AUTH_TAKING_OFF` el 19/11/2026;
  `KeyStopTakeoff` rechazado en 5 de 6 intentos el 26/11/2026). Lo único que obedece es aterrizar.
  Por eso, a **1,1 m** la app ordena aterrizar para cortar la subida y cancela ese aterrizaje en
  cuanto empieza; después toma los joysticks virtuales y se queda quieta donde está, a **~1,3 m**
  (algo más alto que una mesa). Medido en vuelo real el 26/11/2026 con el corte a 0,8 m: máximo
  1,0 m, cancelación en 0,1 s y joysticks activos 0,3 s después.
  **Mientras ve a una persona, el dron gira sobre sí mismo para tenerla centrada** (hasta 60 °/s;
  no gira si está a menos de 3° del centro; **cuanto más deprisa te mueves de lado, más fuerte
  corrige**: por encima de 10 °/s, hasta ×2,5, ADR-008) **y se mantiene a 1 m de ella**: si se aleja, se
  acerca (a 0,5 m/s como mucho); si se acerca, retrocede (hasta 0,4 m/s). No se mueve entre 0,85 y
  1,15 m. Con la persona centrada delante del morro (a menos de 12°), la distancia la mide el
  sensor de obstáculos delantero; a un lado, se estima por el tamaño del recuadro (≈ 0,44 / ancho)
  y se acerca más despacio (0,3 m/s), y nunca con algo a menos de 1 m delante. Necesita lectura
  del sensor de hace menos de 0,5 s y, para retroceder, al menos 1 m libre detrás. No se acerca a
  nada que esté a más de 5 m. **La cámara se inclina para buscarte la cara**: deja lo alto de tu
  cabeza al 20 % de la imagen desde arriba (entre −45° y +20°; vuelve a horizontal 1 s después de
  perderte), y con la cámara a más de 15° hacia abajo no se acerca (agachada, el sensor puede
  pasarte por encima). **La altura sigue a tu cara** (ADR-008): se pone 0,2 m por debajo de lo alto
  de tu cabeza, entre 0,5 y 1,4 m; si te agachas, baja, y si te levantas, sube. Solo la recalcula
  con tu cabeza a la vista y la cámara quieta, y solo si cambia 10 cm o más. Nunca se mueve de lado. Si deja de ver a la persona, se
  queda quieto. Una persona nueva necesita un 50 % de puntuación; a la que ya veía la sigue con un
  30 %, para no perderla cuando se pone de lado. **Ya no aterriza al ver a alguien: aterriza con
  ATERRIZAR.** **Si pierde el posicionamiento (modo ATTI) más de 0,5 s mientras sigue, aterriza**: sin él deriva
  sin freno (10/12/2026: 2,5 m hacia atrás en 5 s tras retroceder a 0,6 m/s). Si el dron empieza a aterrizar por su cuenta (el piloto con el mando, batería
  baja), la app lo acompaña hasta el suelo. **▲ Subir / ▼ Bajar** cambian la altura
  objetivo de 10 en 10 cm entre **0,5 y 1,4 m**, y la dejan desplazada eso respecto a tu cara
  mientras te sigue; va hasta ella a 0,2 m/s. Empieza donde lo deja el
  corte (1,1–1,3 m). Si lee más de **1,5 m**, aterriza (ADR-005 y ADR-006).
  Los sensores tardan ~50 s en dar datos tras encender el dron: hasta entonces gira pero no se
  desplaza (`frente=null` en la traza).
- **ATERRIZAR**: aterrizaje automático; la orden se repite cada 2 s hasta que el dron está en
  tierra. Confirma sola la parada a unos 0,5 m del suelo.
- **CERRAR**: cierra la app. **Solo sale con el dron en tierra**; en el aire, para el dron con
  ATERRIZAR o con el botón de pausa del mando. (Si se cierra la app de otra forma durante el
  despegue, el dron sigue subiendo solo: visto el 26/11/2026.)

**Despegue automático** (ADR-005): con el dron en tierra, marca **«Despegar al ver a una persona»** y
ponte delante. **La cámara sube sola a buscarte la cabeza** (entre 0° y +45°; ADR-008), así que
basta con estar a ≥ 1,5 m. Si te ve **2 s
seguidos** cumpliendo todo, sale en el centro la cuenta atrás «3, 2, 1» (círculo con aro cian; cada
número entra con una animación y el 1 sale en cian) y despega como con DESPEGAR.
Si algo falla durante la cuenta atrás, se cancela y vuelve a contar desde cero; la franja ámbar
dice qué falta («aléjate: no se te ve la cabeza», «no ve a nadie»…). Hace falta:
puntuación ≥ 50 %, el recuadro sin tocar el borde de arriba, ancho ≤ 0,29 de la imagen (≈ 1,5 m),
el sensor delantero a ≥ 1,5 m si te ve centrada y sin aviso de calor. **No mira la batería**
(ADR-007): por debajo de ~10 % lo rechaza el propio dron. Un despegue
por marca: la casilla se desmarca al despegar (y con DESPEGAR). **En un vuelo que empezó solo, si
pasa 15 s sin ver a nadie, aterriza.** Al abrir la app la casilla siempre está desmarcada.

Pantalla: **arriba a la izquierda, ☰ Menú** y, a su lado, el resumen (si en vuelo los datos no
caben en una fila, se desplazan con el dedo): el estado en palabras («En tierra», «Despegando»,
«Siguiendo», «Buscando persona», «Aterrizando»; «Estado (simulador)» con el simulador), la altura →
objetivo, la distancia a la persona («≈» si sale del recuadro), tiempo de vuelo y espacio libre
detrás. Debajo, la **franja de avisos** (no se pliega nunca): roja lo que pide actuar (enlace
inestable, ATTI, calor y, durante 10 s, por qué DJI no deja despegar, p. ej. «batería del dron muy
baja») y ámbar lo que informa: por qué no despega solo y **batería baja** («Batería del dron baja»
por debajo del 30 %, «del mando» por debajo del 20 %), porque las baterías viven en el menú. **Abajo
a la derecha, la tecla principal, siempre a la vista:** DESPEGAR (en tierra) o ATERRIZAR (en el
aire), nunca las dos. Al tocar el suelo ya cuenta como en tierra, aunque los motores sigan girando
unos segundos: el estado dice «Parando motores» y DESPEGAR sale apagado hasta que se paran.

**☰ Menú** abre un panel lateral (se cierra con el mismo botón). Arriba, el logo, «ZENTINEL» y las
dos baterías: la del dron con su temperatura («Dron 80 % · 32 °C»; por debajo del 30 % o con
calor, en rojo suave y con «(baja)») y la del mando («Mando 85 %»; por debajo del 20 %, igual).
Secciones:

| Sección | Qué hay |
| --- | --- |
| Vista | **Cámaras de vigilancia** / **Vídeo del dron**: cambia el fondo entre el vídeo del dron y el mosaico de las cámaras del PC |
| Sobre el vídeo | Pestañas que pliegan lo que se ve encima del vídeo: **Resumen**, **Datos del dron** (texto técnico, plegado al abrir) y **Quién es** |
| Vuelo | ▲ Subir y ▼ Bajar (en el aire); casillas Modo simulador y Despegar al ver a una persona (en tierra) |
| Zentinel Cámara | Estado del enrolado y **Enrolar** / **Desenrolar** |
| Aplicación | CERRAR (solo en tierra) |

Al conectar, la app activa en el dron el giro de la cámara hacia arriba (sin él no pasa de
~+10°); en «Datos del dron» sale «Cámara hacia arriba ampliada». Desactivada, una tecla o casilla
se ve sin relleno, con borde discontinuo y el texto apagado; una casilla marcada, con borde y marca
en ámbar. Colores y tipografía siguen `GestorCamaras\ESTILO.md` (grafito y un solo acento cian
`#22B8CF`); el logo es `res/drawable/ic_hugin_mark.xml`, con icono adaptativo.

Sobre el vídeo, cada persona detectada lleva un recuadro: **rojo «Siguiendo»** la persona a la que va
el dron (solo en `HOLDING`) y **verde «Persona»** las que ve sin ir a por ellas. Sin recuadro, no ve
a nadie.

Al conectar con el dron, la app fija la acción de pérdida de señal en **estacionario** (`Sin señal:
HOVER` en pantalla), para que no intente volver a casa, que hace subir al dron. **Ese ajuste se
queda guardado en el dron**: antes de volar en exterior con DJI Fly, vuelve a ponerlo en «Volver a
casa» (*Seguridad → Acción ante pérdida de señal*).

También tiene la casilla **Modo simulador (motores parados)**: con ella marcada, el dron vuela solo
dentro del simulador del MSDK.

La app se instala **en el propio DJI RC Pro**, que es un Android con pantalla. No hace falta móvil.
Con un RC-N1 iría en un móvil Android arm64 conectado al mando por USB.

Abortos automáticos (aterriza sola):

| Caso | Límite |
| --- | --- |
| Altura, en cualquier momento | > 1,5 m |
| Vuelo que empezó solo, sin ver a nadie | 15 s |
| Sin dato de altura | > 1 s |
| Despegue sin terminar | > 15 s |
| Fallo al activar los joysticks virtuales | 5 intentos (uno por segundo) |

Si el detector no arranca (`Detector: NO DISPONIBLE`) o no llega vídeo (`Vídeo: sin imagen del
dron`), el dron no verá a nadie: se queda quieto sin girar hasta que pulses ATERRIZAR.

Si el piloto recupera el control con el mando (botón de pausa), la app deja de enviar órdenes. El
botón ATERRIZAR sigue funcionando.

### Zentinel Cámara: enrolado, vídeo al PC, caras y cámaras

Solo por cable USB al PC con Zentinel Cámara abierto y, antes de nada, **enrolado** (ADR-009):
☰ Menú → Zentinel Cámara → **Enrolar**; el mando pasa a «Pendiente» y, cuando en el PC lo aceptan
(Dron → Drones enrolados…), a «Enrolado en Zentinel Cámara como «Mando XXXX»». Sin enrolar no sale
ni entra nada. Detalle del lado del PC en `GestorCamaras\README.md`.

- **Id del mando:** 8 caracteres de un UUID, creado la primera vez y guardado en el mando
  (`SharedPreferences` «munin»); el nombre es «Mando» + sus 4 primeros. `MuninLink.kt` pide
  `GET /enlace?id&nombre&bat&mando&alt&estado&conectado` al PC cada 2 s (por `adb reverse` al
  `127.0.0.1:8095`), y con eso el PC muestra en la cabecera de la cámara del dron las baterías del
  dron y del mando, la altura y el estado. **Desenrolar** avisa al PC y corta el vídeo.
- **Vídeo al PC** (`VideoServer.kt`): MJPEG (~12 fps, JPEG 70) en `127.0.0.1:8096` del mando; el PC
  llega con `adb forward`. Solo a un mando enrolado (si no, 403); `/id` responde siempre con el id,
  para que el PC sepa qué mando hay en cada cable. Sin nadie mirando no comprime nada.
- **Quién es** (`FaceFeed.kt`, ☰ Menú → Sobre el vídeo): nombre, distancia y foto de la última cara
  reconocida por el PC (`/dron/cara`, `/dron/cara.jpg`), en la cámara del dron o en las fijas;
  manda la del dron.
- **Cámaras de vigilancia** (`CamerasPanel.kt`, ☰ Menú → Vista): mosaico de las cámaras fijas del
  PC (`/camaras`, `/camara/<n>.jpg` a 640 px). Doble toque amplía una a pantalla completa (pide
  1280 px, `?grande`); otro doble toque vuelve al mosaico. Solo pide imágenes mientras se ve.
- **Red:** `res/xml/network_security_config.xml` solo permite HTTP sin cifrar hacia `127.0.0.1`.

Limitaciones conocidas: hace falta el cable USB (no hay Wi-Fi); el vídeo del dron no se graba en el
PC; en la calibración del plano de la sala el dron sale como si fuera una cámara fija. Probado el
17/12/2026 solo con el dron apagado: el enrolado llega a «Pendiente» y la solicitud sale en el PC.
Falta probar aceptar, el vídeo real y las caras.

## 1. Una sola vez en cada PC

1. Instala las herramientas (≈1,5 GB, en `%LOCALAPPDATA%\hugin-zain-toolchain`) y el modelo del
   detector (4,6 MB, en `app/src/main/assets/`; sin él la compilación falla y te lo dice). Si ya lo
   ejecutaste antes de tener detector, ejecútalo otra vez. En Git Bash, desde la raíz del
   repositorio:

   ```bash
   bash scripts/instalar_android.sh
   ```

   Al final debe verse `Listo. JDK: openjdk version "17…"`.
2. Pide la **App Key** en https://developer.dji.com/user/apps (tipo *Mobile SDK*, Android). La App
   Key solo vale para el nombre de paquete con el que la registres. Añade las dos cosas a
   `tools/prueba-despegue/local.properties` (no se sube a git):

   ```
   dji.appKey=TU_APP_KEY
   dji.applicationId=el.paquete.de.tu.app.key
   ```

   Sin `dji.applicationId` se usa `com.huginzain.pruebadespegue`.

## 2. Compilar y probar

```bash
export JAVA_HOME="$LOCALAPPDATA/hugin-zain-toolchain/jdk"
cd tools/prueba-despegue && ./gradlew :app:testDebugUnitTest :app:lintDebug :app:assembleDebug
```

Debe terminar con `BUILD SUCCESSFUL`. El APK queda en `app/build/outputs/apk/debug/app-debug.apk`
(≈166 MB, por las librerías del MSDK).

## 3. Instalar en el DJI RC Pro

Usa una de estas dos formas:

- Copia el APK al mando por USB-C y ábrelo con su gestor de archivos. Hay que permitir la
  instalación de apps de origen desconocido.
- Si el mando tiene la depuración USB activada:

  ```bash
  "$LOCALAPPDATA/hugin-zain-toolchain/sdk/platform-tools/adb.exe" install -r app/build/outputs/apk/debug/app-debug.apk
  ```

**Cierra DJI Fly antes de abrir la app.** La primera vez el mando necesita internet (Wi-Fi) para
registrar la App Key.

## 4. Procedimiento de prueba

**Primero, en el simulador:**

1. Pon el dron sobre una superficie plana y enciende el dron y el mando.
2. Abre la app. Espera a ver `MSDK: App Key registrada`, `Dron: conectado` y la imagen de la
   cámara de fondo. Ponte delante del dron: debe salir `Persona: SÍ`; al apartarte, `Persona: no`.
   Para la prueba, empieza **fuera del encuadre**.
3. Marca **Modo simulador** y espera a ver `Simulador: SÍ` y la casilla marcada (la casilla solo
   se marca cuando el dron confirma el simulador; si no se marca, vuelve a pulsarla). Los motores no arrancan en el simulador.
4. Comprueba que pone `Sin señal: HOVER`. Pulsa **DESPEGAR**. La fase debe pasar a `TAKING_OFF`
   y después a `HOLDING` con «Joysticks virtuales activos». En el simulador el despegue acaba solo
   a 1,1 m, así que «Cortar subida: OK» y «Cancelar aterrizaje: OK» pueden no salir; en vuelo real
   sí. Tras un vuelo simulado hay que apagar y encender el dron: el siguiente despegue falla con
   `StartTakeoff:-7` y la app vuelve a `ON_GROUND`.
5. Ponte delante de la cámara del dron, a un lado de la imagen. Debe salir `Persona: SÍ` con un
   desvío distinto de 0 y, en `adb logcat -s PruebaDespegue`, la traza debe mostrar `giro=` con el
   mismo signo que `desvio=` y `rumbo=` cambiando (en el simulador el dron real no gira, así que
   la imagen no se centra). El dron **no aterriza** al verte: pulsa **ATERRIZAR** para acabar.
6. Repite la prueba 3 veces. Prueba también el botón de pausa del mando en `HOLDING`: la fase
   debe pasar a `MANUAL`. En el aire no debe verse CERRAR; tras aterrizar, sí.
7. **Altura:** en `HOLDING`, pulsa ▲ y ▼ y mira en la barra que el objetivo cambia de 10 en 10 cm
   (0,5–1,4 m) y la altura lo sigue.
8. **Despegue automático** (dron en tierra, simulador marcado): marca «Despegar al ver a una
   persona» y ponte de pie delante a 1, 1,5, 2, 3 y 4 m, centrada y a un lado. Solo debe salir la
   cuenta atrás donde se te ve la cabeza y nunca a menos de 1,5 m; la franja ámbar dice por qué no.
   Deja que despegue, sal de la imagen y comprueba que aterriza a los 15 s.

**Después, de verdad:**

- Desmarca el simulador.
- Necesitas un espacio despejado con al menos 4 m de altura libre (el 19/11/2026 el dron subió hasta un techo de ~2,5 m; causa
  sin confirmar), sin personas debajo y con el
  suelo con textura (los sensores de abajo lo necesitan en interior).
- La persona que se va a detectar se queda a más de 3 m del dron y fuera del encuadre hasta que la
  fase sea `HOLDING`; entonces entra en el encuadre a 3 m y deja que el dron se acerque solo hasta ~1 m. Camina despacio; da un paso hacia él para ver que retrocede. **El primer vuelo con desplazamiento, con el dedo en ATERRIZAR o en el botón de pausa.** **Si el dron gira hacia el lado contrario al tuyo, pulsa ATERRIZAR y avisa**: el signo del giro estaría al revés (sin confirmar en vuelo a 26/11/2026).
- El piloto debe tener el mando en la mano, listo para el botón de pausa o para aterrizar a mano.

Repite los pasos 4 y 5. El primer despegue automático real, igual: con el dedo en ATERRIZAR.

## 5. Si algo falla

| Síntoma | Causa probable |
| --- | --- |
| `Fallo al registrar la App Key` | Falta `dji.appKey`, la App Key es de otro nombre de paquete o el mando no tiene internet |
| `Dron: NO conectado` | DJI Fly sigue abierto, o el dron está apagado o sin emparejar (emparejar con DJI Fly) |
| Error «binding device mismatch» | Se cambió de mando: vuelve a emparejar con DJI Fly |
| `Despegue falló: …` | Brújula sin calibrar, batería baja, motores bloqueados o zona restringida; lee el mensaje |
| `Vídeo: sin imagen del dron` | El dron no envía vídeo: comprueba el enlace y que DJI Fly está cerrado |
| No sale `Persona: SÍ` con alguien delante | Se necesita ver buena parte del cuerpo y luz suficiente; el umbral es 50 % (`MIN_SCORE` en `PersonDetector.kt`). En logcat sale `Persona a la vista: SÍ/NO` |
| Mensajes del MSDK | En el PC: `adb logcat -s PruebaDespegue`. Durante el vuelo hay una traza a 2 Hz (`T fase=… alt=… ultra=… vz=… modo=…`) |
| La app se cierra nada más abrirla (`NoClassDefFoundError` en `adb logcat -b crash`) | Se compiló como depurable: el protector del MSDK no arranca así. `app/build.gradle.kts` debe tener `debug { isDebuggable = false }` |
| El enlace se corta cada ~6 s (`Enlace con el controlador de vuelo: NO` en logcat; aterriza por «sin dato de altura») | DJI Fly sigue abierto en segundo plano y compite por el dron. Ciérralo del todo: *Ajustes → Aplicaciones → DJI Fly → Forzar detención*, o `adb shell am force-stop dji.go.v5`. Quitarlo de recientes no basta: Android lo vuelve a arrancar en segundo plano (visto el 03/12/2026, 17:37). Medido el 19/11/2026 en el RC Pro: 9 cortes en 166 s con DJI Fly abierto, 0 en 90 s cerrado |
| El dron se apaga solo en tierra | Sobrecalentamiento: sin hélices girando no se refrigera. La pantalla y el registro muestran `Dron: batería … % · … °C · calor …`; con `calor SERIOUS_ON_GROUND` hay que apagarlo y dejarlo enfriar. Medido el 19/11/2026: batería a 57,4 °C y `SERIOUS_ON_GROUND` tras una tarde encendido en el suelo |
