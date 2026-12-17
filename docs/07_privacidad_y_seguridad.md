# 07 · Privacidad, seguridad y contenido

{{RELLENAR: quién usa el producto y por qué estas reglas pesan más que cualquier funcionalidad.}}

## Datos personales

- **Dónde viven:** solo en `data/` (fuera de git). {{RELLENAR: base legal}}. Hoy, en dos máquinas
  y sin salir de ellas: Zentinel Drone (mando) no guarda imágenes, solo las pasa por memoria;
  Zentinel Cámara (PC) guarda junto al `.exe` las fichas de caras (`Caras\`), las grabaciones y las
  fotos de eventos. Nada va a internet (el mando solo la usa para registrar la App Key de DJI).
- **Del PC al mando:** nombre y foto de la última cara reconocida e imágenes de las cámaras de
  vigilancia, **solo a un mando enrolado** (ADR-009) y solo por el cable USB (adb, `127.0.0.1`).
  Del mando al PC, con la misma condición: vídeo del dron y sus datos (baterías, altura, estado).
- **Mínimo necesario:** {{RELLENAR: qué se guarda y por qué}}.
- **Lo que nunca se guarda:** contraseñas en claro (las de las cámaras van cifradas con DPAPI en
  `camaras.txt`: solo las descifra el mismo usuario de Windows) ni el vídeo del dron (no se graba).
  {{RELLENAR: resto}}.
- **Registros (`logs/`):** sin datos personales ni contenido de la persona usuaria; solo tiempos,
  errores y eventos técnicos.
- **Derechos:** cómo se consultan y borran los datos de una persona.
- **Consentimiento:** {{RELLENAR: cuándo hace falta y cómo se recoge}}.

## Normativa aplicable

| Norma | Qué exige al producto | Dónde se cumple (código o proceso) |
| --- | --- | --- |
| {{RELLENAR: RGPD, accesibilidad, Ley de IA…}} | {{RELLENAR}} | {{RELLENAR}} |

## Riesgos para la persona usuaria o el sistema

- **Siempre hay piloto con el mando.** El vuelo empieza con DESPEGAR (o con la casilla del
  despegue automático, ADR-005, que también marca el piloto) y ATERRIZAR está siempre en pantalla.
  El vuelo autónomo sin piloto es una fase posterior: primero en el simulador y después con alguien
  sujetando el mando.
- **Enrolado explícito (ADR-009):** un mando conectado por USB no recibe nada ni manda vídeo hasta
  que el piloto lo pide y el PC lo acepta; el PC puede quitarlo en cualquier momento.
- {{RELLENAR: resto de situaciones de riesgo, respuesta del software y quién revisa textos y listas.}}

## Contenido

{{RELLENAR o BORRAR: tono, temas prohibidos, revisión de textos por personas, idiomas.}}

## Seguridad técnica

- Servicios escuchando solo en `127.0.0.1` salvo lo que deba verse en red (y entonces, cuál y por qué).
  Hoy: la API de Zentinel Cámara en el 8095 del PC y el vídeo de Zentinel Drone en el 8096 del
  mando, unidos solo por USB (`adb reverse`/`forward`). En el mando,
  `res/xml/network_security_config.xml` solo permite HTTP sin cifrar hacia `127.0.0.1`.
- Secretos en `.env` (nunca en git ni en `config.yaml`); `.env.example` con las claves vacías.
- Validación de toda entrada en las fronteras de confianza (red, archivos, configuración).
