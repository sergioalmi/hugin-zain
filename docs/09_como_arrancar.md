# Cómo arrancar Hugin-Zain

Guía práctica para poner en marcha todo lo hecho hasta ahora (estado a {{RELLENAR: fecha}}). Está
pensada para quien olvidó cómo se hacía o llega nuevo al proyecto: pasos que se copian y pegan,
qué debe verse al hacerlos y qué hacer si falla. **Se revisa contra el diff antes de cada PR**
(`CLAUDE.md`, «Cómo trabajamos»).
Si es la primera vez en un PC nuevo, haz antes la instalación del `README.md`.
Todos los comandos se lanzan **desde la raíz del repositorio**.

## 1. Las piezas

| # | Pieza | Qué hace | Dónde escucha |
| --- | --- | --- | --- |
| 1 | Zentinel Drone (`tools/prueba-despegue`, en el DJI RC Pro) | Vuela el Mini 3 Pro, detecta y sigue personas; da su vídeo al PC si está enrolado | Mando, `127.0.0.1:8096` |
| 2 | Zentinel Cámara (`GestorCamaras.exe`, ver `GestorCamaras\README.md`) | Cámaras IP, IA, caras; muestra el vídeo y los datos del dron; da caras y cámaras al mando | PC, `127.0.0.1:8095` |

Se unen solo por cable USB (adb). Ninguna de las dos lee aún `config/config.yaml`.

## 2. Una sola vez en cada PC

1. {{RELLENAR: descargas (modelos, binarios) con su script}}
2. {{RELLENAR: instalar dependencias de cada pieza}}
3. **Configuración:** copia `config/config.example.yaml` a `config/config.yaml` y ajusta lo de la
   sección 5. `config.yaml` no se sube a git.
4. {{RELLENAR: lo que no está en git y se copia a mano, compilaciones}}

## 3. Arrancar (cada vez)

{{RELLENAR: el comando o doble clic que lo arranca todo, qué hace (orden, esperas, lo que salta si
ya está en marcha), sus opciones y cómo se para. Después, «A mano, una terminal por pieza», con el
mensaje de «listo» que hay que esperar en cada una.}}

### Comprobar que todo responde

```
{{RELLENAR: comprobaciones de salud (URL /health, puertos, consumo de recursos)}}
```

## 4. Usar el producto

| Acción | Qué pasa |
| --- | --- |
| Conectar el mando al PC por USB (depuración USB activada) con las dos apps abiertas | En ≤ 5 s el PC pone `adb reverse tcp:8095` y pregunta al mando su id |
| Mando: ☰ Menú → Zentinel Cámara → **Enrolar** | El mando pasa a «Pendiente» |
| PC: Dron → **Drones enrolados…** → Aceptar | Se crea la cámara «Dron …» con el vídeo del dron y, en su cabecera, batería del dron y del mando, altura y estado. El mando pasa a «Enrolado» |
| Mando: ☰ Menú → Vista → **Cámaras de vigilancia** | Mosaico de las cámaras fijas del PC; doble toque amplía a pantalla completa |
| Mando: ☰ Menú → Sobre el vídeo → **Quién es** | Nombre, distancia y foto de la última cara reconocida por el PC (manda la del dron sobre las fijas) |
| Mando: Desenrolar, o PC: Quitar | Se corta el vídeo y el mando deja de recibir caras y cámaras; el PC borra su cámara al quitarlo |

## 5. `config/config.yaml`: qué se puede cambiar

Tras cambiar algo, reinicia las piezas que leen esa sección (columna «Lo lee»).

### Lo que se toca de verdad

| Opción | Valores | Lo lee | Para qué |
| --- | --- | --- | --- |
| {{RELLENAR}} | {{RELLENAR}} | {{RELLENAR}} | {{RELLENAR}} |

### Lo que no hay que tocar (o aún no hace nada)

- {{RELLENAR: opciones reservadas para fases futuras, las que rompen la compatibilidad entre piezas}}

## 6. Planes B

| Problema | Qué hacer |
| --- | --- |
| {{RELLENAR}} | {{RELLENAR}} |

## 7. Herramientas de prueba

| Para | Comando |
| --- | --- |
| Probar el despegue del Mini 3 Pro: sigue a una persona a 1 m, girando, avanzando e inclinando la cámara; altura con ▲/▼ (0,5–1,4 m) y despegue automático al verte entera a ≥ 1,5 m (casilla «Despegar al ver a una persona») (DJI RC Pro) | Ver `tools/prueba-despegue/README.md`: instalación, App Key, compilar, instalar en el mando, pantalla y procedimiento (primero en simulador) |
| Ver el vídeo del dron en el PC y las cámaras del PC en el mando | Sección 4 y `GestorCamaras\README.md` (enrolado) |

## 8. Si algo falla

| Síntoma | Causa probable |
| --- | --- |
| Mando: «Esperando a Zentinel Cámara» | El PC no tiene la app abierta, el cable no es de datos, falta la depuración USB o el PC no encuentra `adb` (`%LOCALAPPDATA%\hugin-zain-toolchain\sdk\platform-tools` o en el `PATH`) |
| La solicitud no sale en «Drones enrolados…» | Caduca a los 10 s sin peticiones del mando: comprueba que sigue en «Pendiente» |
| Cámara del dron: «Mando no enrolado» | El mando de ese puerto no está aceptado, o se quitó |
| Cámara del dron sin imagen estando enrolado | Hasta 5 s tras aceptar (pasada de adb); dron apagado o sin vídeo en el mando |
