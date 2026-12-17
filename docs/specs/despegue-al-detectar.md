# Especificación · Despegue al ver a una persona, control de altura, mejor seguimiento y pantalla nueva

Acordada el 10/12/2026 en una entrevista `/grill-me` con sergioalmi, en cinco rondas (Q1–Q26).
Decisiones en ADR-005 (despegue automático y altura máxima) y ADR-006 (altura desde la app,
seguimiento y pantalla). Para `tools/prueba-despegue`.

## Qué hace

**Despegue automático (Q1–Q13)**

1. Con el dron en tierra, marcas la casilla **«Despegar al ver a una persona»**. Al abrir la app
   siempre está desmarcada, y solo se puede marcar en tierra.
2. Te pones delante del dron, a la distancia suficiente para que se te vea entero (de pie, unos
   3–4 m; sentado, unos 2 m).
3. Cuando el dron te ve **2 s seguidos** cumpliendo todas las condiciones de abajo, sale en grande
   «Despegando en 3… 2… 1…».
4. Si durante la cuenta atrás desapareces, dejas de cumplir alguna condición o desmarcas la casilla,
   se cancela y vuelve a contar los 2 s desde cero.
5. Al terminar la cuenta atrás despega igual que con DESPEGAR, y la casilla se desmarca sola: un
   despegue por cada vez que la marcas.
6. En vuelo te sigue. Si lleva **15 s sin ver a nadie**, aterriza solo. Esto vale solo en los vuelos
   que empezaron solos.

**Altura (Q14–Q17 y altura máxima)**

7. En el aire, **▲ Subir** y **▼ Bajar** cambian la altura objetivo en 10 cm por pulsación, entre
   **0,5 y 1,4 m**. El dron va hasta ella a **0,2 m/s**. Al despegar, el objetivo empieza en la
   altura a la que lo deja el corte (1,1–1,3 m).
8. **Altura máxima 1,5 m en todos los vuelos:** si pasa de 1,4 m, baja; si lee más de 1,5 m,
   aterriza (antes, 1,5 y 1,8 m). En los vuelos reales del 03/12 y el 10/12/2026 el seguimiento se
   quedó en 1,1–1,4 m; solo una muestra pasó de 1,5 m (03/12, 1,6 m, la subida sin explicar).

**Seguimiento (Q19–Q23)**

9. Para acercarse, hasta **0,5 m/s** (antes, 0,2). Retroceder sigue a 0,4 m/s como máximo.
10. Si no estás centrada delante del morro (> 12°), se acerca igualmente usando la distancia
    estimada por el recuadro (≈ 0,44 / ancho), hasta **0,3 m/s**. Si el sensor delantero ve algo a
    menos de 1 m, no avanza nunca.
11. La cámara se **inclina para buscarte la cara**: deja el borde de arriba de tu recuadro al 20 %
    de la imagen desde arriba (ADR-008, sustituye a «centro del recuadro a media altura»). Zona
    muerta de ±5°, entre **−45° y +20°**. Si te pierde, espera 1 s y vuelve a horizontal. En tierra,
    con la casilla marcada, hace lo mismo entre 0° y +45° para verte la cabeza antes de despegar.
11b. La **altura sigue a tu cara** (ADR-008): se pone 0,2 m por debajo de lo alto de tu cabeza,
    entre 0,5 y 1,4 m. Si te agachas, baja; si te levantas, sube. ▲/▼ la desplazan 10 cm respecto a
    tu cara.
11c. El **giro se acelera contigo** (ADR-008): cuanto más deprisa te mueves de lado, más fuerte
    corrige (hasta ×2,5 por encima de 10 °/s), con el mismo tope de 60 °/s.
12. Con la cámara inclinada **más de 15° hacia abajo, no se acerca** (solo se queda o retrocede):
    agachada, el sensor delantero puede pasarte por encima.

**Pantalla (Q18 y Q24–Q26)**

13. **En el suelo** se ven DESPEGAR, CERRAR y las casillas. **En el aire** (despegando, siguiendo o
    aterrizando), ATERRIZAR, ▲ Subir y ▼ Bajar. ATERRIZAR no se pliega nunca; «▾ Botones» pliega el
    resto. Aterrizando con la altura a 0 ya cuenta como en tierra (ADR-008): el dron dice «volando»
    2–6 s más con los motores girando.
14. **Barra fina arriba**, en números grandes: estado en palabras («En tierra», «Despegando»,
    «Siguiendo», «Aterrizando», «Simulador»), altura actual → objetivo, distancia a la persona
    («≈» si sale del recuadro), tiempo de vuelo y espacio libre detrás. Las baterías del dron (con
    su temperatura) y del mando van aparte, en pequeño en la esquina de arriba a la derecha, en rojo
    suave y con «(baja)» por debajo del 30 % (dron, o con calor) y del 20 % (mando), y no entran en
    la franja de avisos: lo pidió sergioalmi el 10/12/2026 para que no molesten al piloto (ADR-008).
15. **Franja de avisos** de color arriba en el centro, que se quitan solos: enlace inestable, calor,
    ATTI, por qué DJI no deja despegar (10 s), por qué no despega solo y la cuenta atrás.
16. El texto técnico de hoy pasa al desplegable «Datos del dron», plegado al abrir. Botones con
    esquinas redondeadas y algo de transparencia.

## Condiciones para despegar solo (todas, en cada imagen de los 2 s)

Sin mínimo de batería (ADR-007, 10/12/2026, sustituye al 30 % acordado antes): DJI ya rechaza el
despegue por debajo de ~10 % (`SERIOU_LOW_POWER`, 10/12/2026).

| Condición | Valor | Por qué |
| --- | --- | --- |
| Persona detectada | Puntuación ≥ 50 % | Mismo umbral que para empezar a seguir a alguien (ADR-004) |
| Se le ve la cabeza | El recuadro no toca el borde de arriba de la imagen | Desde el suelo, alguien cerca solo muestra las piernas, que dan un recuadro estrecho que parece «lejos» |
| Ancho del recuadro | ≤ 0,29 de la imagen (≈ 1,5 m) | Distancia ≈ 0,44 / ancho, medido en 329 muestras de vuelo entre 1 y 3 m |
| Sensor delantero | ≥ 1,5 m, **si** la persona está centrada (≤ 12°) y hay dato | Cuando puede medirla, el sensor también tiene que estar de acuerdo |
| Calor | Sin aviso de calor del dron | Se sobrecalienta en tierra (`SERIOUS_ON_GROUND`, 26/11/2026) |
| Estado | En tierra, conectado, sin volar | Igual que el botón DESPEGAR |

## Alcance

| Pieza | Decisión |
| --- | --- |
| `TakeoffController` | Despegue automático (2 s, cuenta atrás, cancelaciones, 15 s sin persona), altura objetivo y techos, velocidades y reglas de acercamiento, inclinación del gimbal. Todo con tests, sin Android |
| `PersonDetector` | Expone del recuadro elegido el ancho, el centro vertical y si toca el borde de arriba |
| `MainActivity` | Casilla, botones según la fase, ▲/▼, barra de arriba, franja de avisos, desplegables; manda la inclinación al gimbal; registra cada paso |
| Simulador | Todo funciona también con el simulador; las primeras pruebas, en simulador |
| `README.md` y `docs/09_como_arrancar.md` | Cómo se usa y cómo se prueba |

**Fuera de alcance:** distinguir personas «sospechosas» (el detector solo sabe «persona»);
despegues encadenados sin volver a marcar la casilla; reposo o apagado del dron; exigir la persona
centrada delante para despegar; el umbral de ancho de 0,22 (≈ 2 m); subir o bajar manteniendo
pulsado; calidad de la
señal, velocidad, ángulos de la cámara y número de personas en la barra.

## Planes B

- Si en la sala no cabe alejarse lo bastante para que se vea la cabeza, el margen del borde de
  arriba y el ancho máximo son parámetros del controlador: se cambian ahí, con una medición nueva
  en el suelo.
- Si a 0,5 m/s vuelve a subir sin pedirlo más de lo que corrige la altura objetivo, se baja la
  velocidad (parámetro) y se anota la medición.
- Si la cuenta atrás no se ve bien al sol, se añade una vibración del mando (`KeyRcShakeMotor`; sin
  probar en el RC Pro).

## Criterio de terminado

- Tests de `TakeoffController`, cada uno de seguridad fallando sin su condición:
  - **Despegue automático:** 2 s justos, un fallo a 1,9 s que reinicia la cuenta, cancelación en la
    cuenta atrás, casilla desmarcada tras despegar, aterrizaje a los 15 s solo en vuelos
    automáticos, calor; la batería no lo impide (ADR-007).
  - **Altura:** objetivo entre 0,5 y 1,4 m, baja por encima de 1,4 m, aterriza por encima de 1,5 m.
  - **Acercamiento:** a 0,5 m/s centrada; a 0,3 m/s descentrada; nunca con algo a < 1 m; nunca con
    la cámara a menos de −15°.
  - **Gimbal:** inclinación con zona muerta, límites y vuelta a 0°.
  - **ADR-008:** cámara a la cara en el aire y en tierra con la casilla; altura con la cara (límites,
    sin cabeza o con la cámara moviéndose no cambia, la menor distancia, ▲/▼ desplazan); giro
    reforzado según la velocidad (tope, dron girando ante alguien quieto, cruce del norte); al tocar
    el suelo la pantalla ya está en tierra. Comprobado que fallan sin cada regla (10/12/2026).
- Prueba en el suelo en simulador, con la persona de pie a 1, 1,5, 2, 3 y 4 m, delante y a un
  lado: solo despega donde se le ve la cabeza y nunca a menos de 1,5 m.
- Un vuelo completo en simulador con capturas de pantalla: cuenta atrás, despegue, ▲/▼ con la
  altura objetivo cambiando, botones según la fase, barra y avisos, y aterrizaje a los 15 s de salir
  de la imagen.
- Lint y tests en verde.
- El primer vuelo real lo hace la persona, con el dedo en ATERRIZAR.

## Notas

- La relación distancia ≈ 0,44 / ancho se midió con la cámara a ~1 m de altura (en vuelo). En el
  suelo la cámara está más baja: se comprueba en la prueba del suelo antes de volar.
- Las cifras de la geometría (cabeza visible a 3–4 m de pie, −45° para alguien agachado a 1 m) salen
  de un campo de visión vertical de ~45°; se confirman en las pruebas.
- Por qué no seguía al alejarse (vuelos reales vuelo4–vuelo7, muestras a más de 1,1 m): descentrada
  más de 12° el 0–62 % del tiempo según el vuelo (no avanzaba), y centrada iba a 0,2 m/s como
  máximo.
