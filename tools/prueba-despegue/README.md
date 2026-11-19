# Prueba de despegue con límite de 1 m (Mini 3 Pro + DJI RC Pro)

App Android mínima para probar el MSDK V5 5.18.0. Tiene tres botones:

- **DESPEGAR**: despegue automático. El dron no debe pasar de **1 m**, y su despegue automático
  sube solo hasta ~1,6 m sin dejar que la app tome el control (`CONTROL_AUTH_TAKING_OFF`). Por eso,
  al llegar a 0,5 m la app pide el control y, como el dron lo rechaza, ordena aterrizar: el vuelo es
  un salto de menos de 1 m, sin estacionario. **La app nunca ordena subir**; si lee más de 1 m,
  aterriza.
- **ATERRIZAR**: aterrizaje automático; la orden se repite cada 2 s hasta que el dron está en
  tierra. Confirma sola la parada a unos 0,5 m del suelo.
- **CERRAR**: devuelve el control al mando (el dron se queda quieto donde está) y cierra la app
  cuando el dron lo confirma; si está aterrizando, espera a que termine. Una segunda pulsación
  cierra sin esperar.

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
| Altura | > 1 m |
| Sin dato de altura | > 1 s |
| Despegue sin terminar | > 15 s |
| Fallo al activar los joysticks virtuales | — |

Si el piloto recupera el control con el mando (botón de pausa), la app deja de enviar órdenes. El
botón ATERRIZAR sigue funcionando.

## 1. Una sola vez en cada PC

1. Instala las herramientas (≈1,5 GB, en `%LOCALAPPDATA%\hugin-zain-toolchain`). En Git Bash,
   desde la raíz del repositorio:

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
(≈160 MB, por las librerías del MSDK).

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
2. Abre la app. Espera a ver `MSDK: App Key registrada` y `Dron: conectado`.
3. Marca **Modo simulador** y espera a ver `Simulador: SÍ` y la casilla marcada (la casilla solo
   se marca cuando el dron confirma el simulador; si no se marca, vuelve a pulsarla). Los motores no arrancan en el simulador.
4. Comprueba que pone `Sin señal: HOVER`. Pulsa **DESPEGAR**. La fase debe pasar por
   `TAKING_OFF → HOLDING → LANDING → ON_GROUND` sin tocar nada, con «No se pudieron activar los
   joysticks: CONTROL_AUTH_TAKING_OFF» y sin pasar de 1,00 m (el 19/11/2026, con el corte a 0,8 m,
   el máximo fue 1,1 m). Tras un vuelo simulado hay que apagar y encender el dron: el siguiente
   despegue falla con `StartTakeoff:-7`.
5. Pulsa **ATERRIZAR**. La fase pasa a `LANDING` y después a `ON_GROUND`.
6. Repite la prueba 3 veces. Prueba también el botón de pausa del mando en `HOLDING`: la fase
   debe pasar a `MANUAL`. Prueba también **CERRAR** en `HOLDING`: la app se cierra y el simulador
   sigue en estacionario.

**Después, de verdad:**

- Desmarca el simulador.
- Necesitas un espacio despejado con al menos 4 m de altura libre (el 19/11/2026 el dron subió hasta un techo de ~2,5 m; causa
  sin confirmar), sin personas debajo y con el
  suelo con textura (los sensores de abajo lo necesitan en interior).
- El piloto debe tener el mando en la mano, listo para el botón de pausa o para aterrizar a mano.

Repite los pasos 4 y 5.

## 5. Si algo falla

| Síntoma | Causa probable |
| --- | --- |
| `Fallo al registrar la App Key` | Falta `dji.appKey`, la App Key es de otro nombre de paquete o el mando no tiene internet |
| `Dron: NO conectado` | DJI Fly sigue abierto, o el dron está apagado o sin emparejar (emparejar con DJI Fly) |
| Error «binding device mismatch» | Se cambió de mando: vuelve a emparejar con DJI Fly |
| `Despegue falló: …` | Brújula sin calibrar, batería baja, motores bloqueados o zona restringida; lee el mensaje |
| Mensajes del MSDK | En el PC: `adb logcat -s PruebaDespegue`. Durante el vuelo hay una traza a 2 Hz (`T fase=… alt=… ultra=… vz=… modo=…`) |
| La app se cierra nada más abrirla (`NoClassDefFoundError` en `adb logcat -b crash`) | Se compiló como depurable: el protector del MSDK no arranca así. `app/build.gradle.kts` debe tener `debug { isDebuggable = false }` |
| El enlace se corta cada ~6 s (`Enlace con el controlador de vuelo: NO` en logcat; aterriza por «sin dato de altura») | DJI Fly sigue abierto en segundo plano y compite por el dron. Ciérralo del todo (recientes → deslizar) o `adb shell am force-stop dji.go.v5`. Medido el 19/11/2026 en el RC Pro: 9 cortes en 166 s con DJI Fly abierto, 0 en 90 s cerrado |
| El dron se apaga solo en tierra | Sobrecalentamiento: sin hélices girando no se refrigera. La pantalla y el registro muestran `Dron: batería … % · … °C · calor …`; con `calor SERIOUS_ON_GROUND` hay que apagarlo y dejarlo enfriar. Medido el 19/11/2026: batería a 57,4 °C y `SERIOUS_ON_GROUND` tras una tarde encendido en el suelo |
