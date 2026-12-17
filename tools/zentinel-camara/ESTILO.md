# Guía de estilo — sala de control

Futurista pero sobrio: superficies grafito casi negras, líneas finas de 1 px, **un solo acento cian** y los
tres colores de estado. Nada de brillos, degradados, ruido de "HUD" ni más colores de acento. Mucho aire.

Regla de oro: el color significa algo. Cian = interfaz/selección/objetivo. Verde = bien. Ámbar = atención.
Rojo = alarma. Todo lo demás es gris.

## 1. Paleta

| Nombre | Hex | ARGB (Android) | Uso |
|---|---|---|---|
| Bg | `#0B0D10` | `0xFF0B0D10` | Fondo de la pantalla |
| Panel | `#111418` | `0xFF111418` | Barras superior/inferior, panel lateral, diálogos |
| Card | `#15191E` | `0xFF15191E` | Tarjetas, campos de texto, filas |
| CardHi | `#1E242B` | `0xFF1E242B` | Hover / pulsado / fila seleccionada |
| Video | `#07090B` | `0xFF07090B` | Fondo detrás del vídeo; placas de etiqueta sobre vídeo (al 78 %, `0xC807090B`) |
| Border | `#262C34` | `0xFF262C34` | Línea fina por defecto (tarjetas, separadores) |
| Edge | `#3A434E` | `0xFF3A434E` | Línea marcada: botón secundario, campos, esquinas de encuadre en reposo |
| Text | `#E6EAEE` | `0xFFE6EAEE` | Texto principal (14,6:1 sobre Card) |
| Dim | `#8A94A0` | `0xFF8A94A0` | Texto secundario, iconos inactivos (5,7:1 sobre Card) |
| Accent | `#22B8CF` | `0xFF22B8CF` | Acento: botón principal (texto Bg encima, 8,2:1), foco, selección, objetivos |
| AccentHi | `#67D8E8` | `0xFF67D8E8` | Acento para texto pequeño y cifras destacadas |
| AccentSmoke | `#0C262C` | `0xFF0C262C` | Fondo de interruptor activo |
| Green | `#4ADE80` | `0xFF4ADE80` | En línea, persona conocida, IA viendo gente |
| Amber | `#F5A623` | `0xFFF5A623` | Atención: conectando, sin nombre, zona vigilada |
| AmberSmoke | `#2E210A` | `0xFF2E210A` | Fondo de chip ámbar |
| Red | `#C8242C` | `0xFFC8242C` | Alarma **rellena**, siempre con texto blanco (5,6:1) |
| SoftRed | `#FF6E6E` | `0xFFFF6E6E` | Alarma como línea o texto sobre oscuro (6,5:1) |
| RedSmoke | `#341012` | `0xFF341012` | Fondo de chip de error |

Texto: nunca por debajo de 4,5:1. Edge y Border son solo para líneas, no para texto.

## 2. Tipografía

**Tipografía de marca: Michroma** (elegida el 17/12/2026 entre 20 candidatas; la muestra está en `docs/estilo/tipografias.html` del repo, por si se quiere cambiar). Licencia OFL. Windows la carga de `fuentes\Michroma-Regular.ttf` (`Theme.Display`); Android la lleva en `res/font/michroma.ttf` (`DISPLAY`). En el mando va en todo el texto; en el PC, en marca, títulos, botones y etiquetas de detección, y la tabla de abajo queda para el resto. Para cambiarla basta con sustituir ese fichero en las dos apps.

| Papel | Windows | Android |
|---|---|---|
| Texto normal | Segoe UI Variable Text 9,5 pt | Roboto 14 sp |
| Títulos, nombres de cámara, botones | Bahnschrift SemiBold SemiCondensed | Roboto Condensed Medium (`sans-serif-condensed-medium`) |
| Etiquetas de sección | Bahnschrift SemiBold SemiCondensed 9,5 pt, MAYÚSCULAS, espaciado ancho | Roboto Condensed Medium 12 sp, mayúsculas, `letterSpacing = 0.15em` |
| Cifras (fps, ms, m, horas, IP) | Cascadia Mono (o Consolas) 8,5 pt | Roboto Mono / `monospace` 12 sp (o `fontFeatureSettings = "tnum"`) |

- Etiquetas de sección y botones: `DETECCIONES`, `CARAS`, `GUARDAR`. El resto del texto en minúscula normal.
- Toda cifra que cambia en vivo va en monoespaciada para que no "baile".
- Textos en español.

## 3. Líneas, radios y espacios

- Líneas: **1 px** (1 dp). 2 px solo para alarma y para la raya del interruptor activo.
- Radios: **4** en tarjetas, botones y campos; **3** en chips; **2** en fotos pequeñas. Nada de píldoras.
- Rejilla de 4: márgenes 8/12/16. Separación entre tarjetas de vídeo 12; borde de pantalla 16.
- Cabecera de tarjeta de vídeo: 46 px de alto; el vídeo queda a 10 px de los bordes de la tarjeta.
- Sin sombras ni degradados. La jerarquía la dan el color de fondo (Bg → Panel → Card → CardHi) y las líneas.

## 4. Componentes

**Botones** (alto 36, radio 4, texto en mayúsculas espaciadas):
- Principal: relleno Accent, texto Bg. Hover: Accent un 15 % más claro. Pulsado: Accent un 25 % más oscuro. Con foco: línea AccentHi de 1 px.
- Secundario: sin relleno, línea Edge, texto Text. Hover: relleno CardHi y línea Dim. Pulsado: relleno Card y línea Accent.
- Desactivado: sin relleno, línea Border, texto Dim.
- Solo icono: igual que secundario, 34×32, icono 16 px.

**Interruptores** (Detección IA, Caras, Plano…): botón de barra con icono + texto.
- Apagado: sin fondo; hover CardHi + línea Edge.
- Encendido: fondo AccentSmoke, línea Accent al 55 % y **raya inferior Accent de 2 px**. Texto e icono siguen en Text.
- Marca de menú (check): icono en Accent.

**Chips / badges** (alto 22, radio 3, padding horizontal 8):
- Información (resolución, fps, ms): sin fondo ni línea, texto Dim en monoespaciada.
- IA: sin fondo, línea Edge, texto Dim; si ve personas, texto Green y línea Green al 47 %.
- Atención: fondo AmberSmoke, línea y texto Amber. Error: fondo RedSmoke, línea y texto SoftRed.
- Alarma (`PERSONA`, `REC`): relleno Red, texto blanco en mayúsculas espaciadas, sin línea. Es lo único sólido en rojo.

**Paneles y listas**:
- Panel lateral: fondo Panel, línea Border a la izquierda. Cabecera: etiqueta de sección en Text + debajo el contador en Dim.
- Filas de eventos: planas, sin tarjeta. Raya de estado de 2 px a la izquierda (SoftRed persona / Amber otro), icono 16 px del mismo color, nombre en Text, hora a la derecha en mono Dim, detalle en Dim, línea Border debajo. Seleccionada: fondo CardHi.
- Tarjeta de cara: fondo Card, radio 4, línea Border (Green/Amber si se está viendo ahora), foto con radio 2, estatura a la derecha en mono AccentHi.
- Campos de texto: fondo Card, línea Edge, foco = línea Accent. Etiqueta encima en mayúsculas espaciadas, Dim, 8 pt.

**Tarjeta de vídeo**:
- Fondo Card, radio 4, línea 1 px: Border normal, **Accent si está seleccionada**, **SoftRed si hay alarma**.
- Esquinas de encuadre: cuatro escuadras de 12 px a 4 px por fuera del vídeo. Edge (1,5 px) normal, Accent seleccionada, SoftRed (2 px) en alarma. No dibujar el recuadro entero.
- Cabecera: punto de estado de 6 px (Green en línea, Amber conectando, SoftRed error), nombre en condensada Text, IP en mono Dim; chips a la derecha.
- Sin imagen: icono de vídeo 40 px Dim centrado y el estado debajo en Dim (Amber si es de acceso).

**Recuadros sobre el vídeo** (grosores para vídeo de 1280 px de ancho; escalar con el ancho):
- Persona / objetivo: recuadro fino Accent al 60 % (1,25 px) con halo negro al 55 % (4 px) para suelos claros, y **esquinas Accent de 3 px** (largo = 18 % del lado corto, mínimo 10 px). Esqueleto blanco al 67 % de 1,75 px, articulaciones de 2,5 px.
- Etiqueta: placa Video al 78 %, raya de color de 2 px a la izquierda, texto del color en condensada (`PERSONA 91%`), justo encima del recuadro.
- Cara: solo esquinas de 2 px (Green conocida, Amber sin nombre, Text sin reconocer) y etiqueta igual debajo.
- Dron: esquinas en Text (blanco neutro, no es un estado); perdido = recuadro discontinuo al 47 %.
- Medidas (estatura, distancia): mono sobre placa Video al 78 %; estatura en AccentHi, distancia en blanco.
- Zonas: polígono discontinuo de 1,5 px (SoftRed prohibida, Amber vigilada), nombre en mayúsculas espaciadas.

**Alertas** (acción sospechosa, alarma):
- En el vídeo: recuadro SoftRed de 1,5 px + esquinas SoftRed de 3,5 px y placa Red sólida con el texto en blanco y mayúsculas (`CAÍDA`).
- En la tarjeta: línea y esquinas en SoftRed + chip `PERSONA` en Red.
- Sin parpadeos rápidos ni brillos; si hace falta llamar la atención, un pulso lento de opacidad (1 s) en la línea, nunca en el fondo.

**Icono de la app**: placa grafito redondeada con línea Edge, cuatro escuadras cian de encuadre, dron y cámara de vigilancia en blanco, objetivo de la cámara con punto cian. Fuente en `src/app.ico` y `src/logo.png` (512 px).
