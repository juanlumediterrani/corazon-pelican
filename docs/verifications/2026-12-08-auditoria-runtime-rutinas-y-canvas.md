# Auditoría del runtime en AWS, coherencia de rutinas y menú Canvas de Discord

**Fecha:** 8 de diciembre de 2026 (`Europe/Madrid`)  
**Ámbito:** servidor AWS `putre-pelican` (`eu-north-1`, instancia `i-053e53c1536f541fd`), **Corazón Pelican `0.2.1`**, partida `Pelican4Ever_453869176` y menú Canvas de Discord en **Yuki** (`src/pelican/pelican_canvas.py`) / **pelican-ops**.  
**Ventana analizada:** del 4 al 8 de diciembre de 2026 (`días de juego 25..29`).

---

## 1. Estado del servidor y servicios en AWS

- **Host EC2:** `putre-pelican`, `uptime` 29 días, carga media `0.18, 0.33, 0.35`.
- **Unidades activas en la comprobación (`2026-12-08 03:05 CET`):**
  - `pelican4ever-host.service` (usuario `pelican`) y `pelican4ever-xvfb.service` — activos.
  - `corazon-pelican-mente.service` (Leah) y `corazon-pelican-mente-elliott.service` (Elliott) — activos, ambos en `Bedrock` (`eu.amazon.nova-2-lite-v1:0`, límite `CORAZON_LIMITE_COSTE_USD_DIA=0.50`, `CORAZON_IDIOMA=en`).
  - `putre-ops.service` y `yuki-daemon.service` — activos.
  - `hermes-putre-discord.service` y `hermes-putre.service` — inactivos (sustituidos por `yuki-daemon.service`).
- **Versión y época en vivo (`/api/v1/salud`):**
  - Mod desplegado: `CorazonPelican 0.2.1`, contrato `v1`, `mundo_cargado: true`, época `01M98S46PY91WGYEJ5PZXSKP0Z`, `idioma_interior: en`, personajes `["leah", "elliott"]`.
  - En `SMAPI-latest.txt`, la persistencia (`checkpoint/rollover Pelican; personajes: 2, esquema v2`) y los hooks `CP-604` y `CP-611` operan sin errores críticos.
  - Se registraron 10 desconexiones breves de loopback en los últimos 7 días (`Server disconnected without sending a response.` seguido de `Connection refused`), coincidentes con reinicios/rollover del host y reconexión automática en ~25 s.
  - Nota operativa: la API de host de Pelican4Ever en `127.0.0.1:25556` devolvió `Connection refused` durante el sondeo directo (el menú Canvas consulta a través de `pelican_ops`).

---

## 2. Telemetría de pulsos, tasa de rechazos y costes

Resumen agregado de los ficheros de telemetría en `/var/lib/corazon-pelican*/` y `/opt/pelican/game/Mods/CorazonPelican/telemetria/Pelican4Ever_453869176/`:

- **`telemetria-mente.jsonl` (Leah + Elliott):**
  - `225` `pensamiento_aceptado`
  - `178` `reintento_local`
  - `121` `rechazo_local`
  - `41` `rechazo_motor`
  - `14` `cadena_parcial`
  - `13` `pulso_omitido_presupuesto`
- **Desglose por servicio (`journalctl` últimos 7 días):**
  - Leah (`corazon-pelican-mente`): `102` aceptadas (`27+27+24+17+7`), `50` `rechazada_local` (`48` con 2 intentos, `2` con 4), `3` `rechazada_motor`.
  - Elliott (`corazon-pelican-mente-elliott`): `94` aceptadas (`32+29+14+12+7`), `45` `rechazada_local` (`44` con 2 intentos, `1` con 5), `2` `rechazada_motor`.
  - Aproximadamente un **40 %+** de las respuestas evaluadas acaban en `reintento_local` o `rechazo_local`.
- **Costes en Bedrock (`costes-mente.jsonl`):**
  - Leah: `562` llamadas, **`$1.2842`**.
  - Elliott: `312` llamadas, **`$0.9191`**.
  - Total acumulado: `874` llamadas, **`$2.2033`**.
- **Errores dominantes en validación local (`telemetria-mente.jsonl`):**
  1. `intencion: 'plan' is a required property` (`32` rechazos locales + `23` reintentos).
  2. Confusión entre `actos` (actos de habla/mundo) y acciones físicas (`ir_a`, `dibujar`), p. ej. `actos/0: {'acto': 'ir_a', 'lugar': 'mesa_de_esculpir'}` (`11+11`), `ir_a tu_casa` (`7+6`), `dibujar nueva` (`7+6`).
  3. Verbos inventados en `intencion.plan` fuera del vocabulario del personaje (`'dibujar'` en Elliott o `'escribir'`, y propiedades extra como `'formato'`).
  4. Uso del ID interno `talla-ep-685` como campo `obra` u `objetivo` (`8+7+7+6`).
  5. `obra/decision: 'continuar' is not of type 'object'` (`7` rechazos).
- **Rechazos del motor (`rechazos.jsonl`, 5 rechazos semánticos):**
  - 4 en Elliott el `2026-12-04` (`objetivo_ausente`: `agua:Beach:orilla` desde su cabaña, y `mencion_no_anclada`: `Waves`).
  - 1 en Leah el `2026-12-05` (`lugar_no_sentable`: `your sculpting table`).

---

## 3. Incoherencias críticas de rutinas y sensorio

### 3.1. Bucle de pulsos `TerminarPlanIntencion` (agotamiento matinal)

En `CorazonPelican.Core/Intencion/Cuerpo.cs`, las acciones instantáneas o continuas de arranque inmediato (`AccionSentarse` cuando ya está en sitio con `DuracionAsentamientoSentarseMs == 0`, `AccionMirar`, `AccionMurmurar`, `AccionVolverARutina` y `AccionDibujar` con `EsContinua = true`) llaman a `this.Cumplir()` sincrónicamente dentro de `AlIniciar`.

Consecuencia en cadena:
1. `EjecutorCuerpo.AvanzarCola()` emite `PlanTerminado` en el mismo tick (`MotorHabitante.cs:586-600`).
2. `MotorHabitante` invoca `Disparadores.TerminarPlanIntencion(idPlan, obs, ahoraMs)` (`Disparadores.cs:266-278`).
3. Como el último pulso ocurrió al enviar la respuesta o antes del inicio síncrono, `UltimoPulsoMs > inicio` es `false`.
4. Se inserta un nuevo disparo `Motivos.Hito` (`int-N`, `origen: "intencion"`) en `rutinaPendiente`.
5. En `Disparadores.Observar` (`Disparadores.cs:149-154`), `rutinaPendiente` **no pasa por `refractario.EnVentana(ahoraMs)`** (a diferencia de `Estimulos` y `DetectarAnticipacion`).

Efecto observado en el servidor:
- **Elliott:** quemó los 10 pulsos ordinarios del día en **43–56 segundos** en un solo bloque matinal:
  - Día 26 (`2026-12-05 05:00:01..05:00:54` UTC): `despertar` + `int-2..int-11` en `ElliottHouse`.
  - Día 27 (`2026-12-06 06:50:00..06:50:43` UTC): `Sun:800` + `int-1..int-9`.
  - Día 28 (`2026-12-07 06:50:00..06:50:40` UTC): `summer:800` + `int-3..int-9` (más `summer:1100` + `int-15` a las `09:50`).
  - Balance de escenas en `escenas.jsonl` (43 escenas de Elliott): **`ElliottHouse` = 38 (88 %)**, `Saloon` = 4, `Beach` = 1; **0** escenas en biblioteca, puente del pueblo, ribera o tienda de Pierre.
- **Leah:** ráfagas idénticas de 5–10 pulsos en menos de un minuto:
  - Día 26 (`14:51–14:52` UTC): 5 pulsos seguidos con `volver_a_rutina`.
  - Día 27 (`07:50–07:51` UTC): 9 pulsos seguidos ejecutando `dibujar obra: nueva`.
  - Día 28 (`2026-12-07 20:50` UTC / `21:50 CET` hora juego `2150`): al recibir `Mon:2200`, Leah respondió con `volver_a_rutina` para descansar → rebote inmediato `int-1` 2 segundos después → el pulso `int-1` recibió toda la agenda desde la mañana (`Mon:900..2400`) como `pendiente` (`MotorHabitante.cs:2122-2154`) → y con `energia: "alta"`, decidió caminar al bosque de noche (`LeahHouse` → `Forest@{33,25}` a las `21:50`, `esperar` 30 min observando `Weeds` y `Stone`, regreso `22:21`).

### 3.2. Desfase de calendario (`TotalDays` 0-based vs 1-based)

- `Game1.Date.TotalDays` es 0-based (`28` equivale a **Summer 1**; el `ScheduleKey` de Elliott en el día 28 ya fue `summer:800..2400`).
- Sin embargo, `PlantillasProsa.EstacionDe(int dia)` (`PlantillasProsa.cs:177-184`) aplica `((diaPositivo - 1) / 28) % 4`, devolviendo **`spring` día 28** cuando `dia == 28` y **`summer` día 1** solo a partir de `dia == 29` (`NightHold 2550` observado el `2026-12-08`).
- Consecuencia directa: durante todo el día real de **Summer 1**, la escena de Elliott narró *"spring"* mientras su agenda mostraba `summer:800..2400`.

### 3.3. Luz interior nocturna, madrugada `2550` y energía fija

- `LuzAmbiental.Calcular` (`LuzAmbiental.cs:12,21-24`) devuelve siempre `LuzInterior = 0.85` (`clara`) en interiores a cualquier hora del día o la noche.
- `PlantillasProsa.ClaveFranja` (`PlantillasProsa.cs:157-165`) clasifica `hora >= 2400` en `"madrugada"`, cuyas plantillas en inglés dicen *"Dawn is only just beginning..."* / *"early morning"*. Durante el `NightHold` (`hora = 2550`, `01:50 AM`), las escenas en vivo describen un amanecer luminoso.
- `EstadoAtencion.Energia` permanece fijo en `1.0` (`"alta"`), incluso a las `21:50`–`23:50`, favoreciendo desplazamientos nocturnos poco verosímiles.

### 3.4. Fugas internas, idioma mixto y saturación del diario

- `MotorHabitante.cs` (`líneas 640, 799, 1727`) pasa `IntencionActivaVigente.Id` (`int-9`, `int-1`) como `ContextoEscena.IntencionActiva` y `Pulso.IntencionActiva.Objetivo`, generando frases literales como *"You remain occupied with the idea of int-9."*.
- `hechos.pieza_en_mesa` expone el ID técnico `talla-ep-685`, que Leah repite literalmente en pensamientos y recuerdos (`rec-99`).
- `GeneradorAccion.cs` deja fragmentos sin traducir en escenas en inglés (`paso.Tipo` en línea 39 → *"You make a courteous gesture of pensativa"*; línea 157 → `"un instante"`), y `GestorPortafolio.cs:205` deja en español `"Has empezado a preparar «...»."`.
- `leah.en.json` describe `claro_del_bosque` como *"the forest clearing where you draw in spring"* aunque sea verano o noche.
- El diario de Leah alcanzó `921` entradas en 4 días, saturado de micro-observaciones repetidas de `Weeds` y `Stone`.

### 3.5. Obras literarias duplicadas y escultura atascada

- **Elliott (`40` obras en `portafolio`):**
  - El 100 % son `apunte` (`120g`), con `0` poemas y `0` manuscritos.
  - Contiene **8** obras tituladas `"Primavera en la playa"`, **3** `"Spring's Turning Point"`, **2** `"Spring's Turning Point and Summer's Whisper"`, etc.
  - No existe forma de continuar o revisar una obra `en_curso`: cada pulso que emite `obra` crea un nuevo `obra_id` (`elliott-0001..0040`).
  - En `mente/cliente_motor.py:748`, si el modelo devuelve `"intentos": 0`, se omite `elaborar_obra_texto`, dejando `elliott-0001` y `elliott-0004` atascadas en `en_curso`.
  - En `mente/obras_texto.py:284`, `elaborar_obra_texto` sobreescribe `decision.nota` con la evaluación de autocrítica (*"El texto refleja fielmente mi voz y mi oficio..."*).
  - Pese a `idioma_interior: en`, en las primeras sesiones y en títulos posteriores hubo deriva hacia títulos en español (`"Primavera en la claridad del amanecer"`).
- **Leah (`TallaMesa`):**
  - `talla-ep-685` (`hoja`, `etapa: acabado`, `ultimo_dia: 25`) quedó completada y `TallaMesa.cs:32` (`pieza.Etapa >= 2`) devuelve siempre `[]` en `opciones_talla`, bloqueando nuevas esculturas indefinidamente y sin archivar la pieza terminada.
  - Su `portafolio` de pintura sigue vacío (`0` obras) porque el taller visual de Leah (`CP-401..406`) permanece en Fase 2 / dormido, aunque el motor siga anunciando `formatos_obra: ["boceto", "cuadro_pequeno", "cuadro_mediano"]` y la mente intente ejecutar acciones inválidas como `dibujar nueva`.

---

## 4. Auditoría del menú Canvas de Discord (`pelican_canvas.py` + API)

Análisis de lo observado en `Yuki/src/pelican/pelican_canvas.py` frente al volcado de Elliott reportado en Discord y los contratos actuales de `CorazonPelican.Core/Api`:

1. **Por qué Elliott muestra 5 `"Primavera en la playa"` repetidas y la autocrítica en `Portfolio`:**
   - `build_corazon_embed` (`tab == "works"`, línea `478`) itera `obras[:5]`, mostrando las **5 primeras (más antiguas)** del total de 40 en lugar de las más recientes.
   - Muestra `o.get("nota") or dec.get("nota")`, donde `elaborar_obra_texto` guardó la meta-autocrítica interna en vez de una sinopsis o extracto de `texto`.
   - No hay paginación, filtros por estado/formato ni lector para consultar el `texto` completo de las obras.
2. **`Sculpture on Table` invisible en Leah:**
   - `pelican_canvas.py:501` consulta `mem.get("talla")`, pero `InstantaneaMemoria` (`ModelosApi.cs:39-46` y `Consolidacion.cs:305-378`) **no expone ningún campo `talla`** (solo `hechos.pieza_en_mesa` en los pulsos).
3. **`My Bonds` y `Your Commitments` no emparejan vínculos reales:**
   - `extract_personal_bonds` (`pelican_canvas.py:197-228`) y `Your Commitments` (`línea 521`) comparan `caller_name` (p. ej. `"mTx"`) contra las claves de `relaciones` y `compromisos.con`, pero el motor guarda claves con formato **`farmer:<PlayerId>`** (observado en vivo en Leah: `"farmer:-1375562964767351794"`). Nunca coinciden.
4. **Desajuste en `valencia` de humor:**
   - `GestorHumor` emite `positivo` / `negativo` / `neutro`, mientras `pelican_canvas.py:542-546` busca `positiva` / `negativa` / `neutra`.
5. **Calendario incompleto en diario, relaciones y compromisos:**
   - `_format_tiempo_juego` recibe `{dia, hora}` sin estación/año y muestra `Day 28` sin correspondencia con el calendario del tablero (`Summer 1, Year 1`).
6. **Apartados del mod sin representación en Canvas:**
   - Horario del día (`ScheduleKey` y progreso de hitos de la `Agenda`), cambios propios de rutina (`CP-306`) e hitos de catálogo (`CP-910`).
   - Estado corporal actual (`rutina` vs `reclamado`, actividad continua, intención activa legible, energía y atención).
   - Salud operativa de la mente y presupuesto diario de pulsos consumidos/disponibles.
   - Cartas de prórroga (`CorreoProrrogaModule`, `CP-509`), corazones/último regalo y tabla de apertura del personaje (`3/6/9`).
   - Vista panorámica multi-personaje del valle y visor de eventos públicos del motor (`/api/v1/eventos`).

---

## 5. Tareas inscritas en el backlog

Para abordar de raíz las incidencias detectadas y articular el menú Canvas completo, se han creado las siguientes tareas en `backlog/tareas/` y enlazado en `backlog/README.md`:

| ID | Área | Prioridad |
| --- | --- | --- |
| `CP-112` | Sensorio temporal (`TotalDays`, NightHold, luz interior, energía circadiana, ruido `Weeds`/`Stone` y fugas i18n) | P1 |
| `CP-217` | Cortar bucle `TerminarPlanIntencion`, enfriamiento de intenciones, progreso real de `AgendaDia` y prosa en `IntencionActiva` | P1 |
| `CP-218` | Reducir >40 % de `rechazo_local`, propagar `idioma_interior` y alinear rutinas canónicas de Leah/Elliott con su oficio | P1 |
| `CP-414` | Continuación/cupo de obras literarias, separar `autocritica` de `decision.nota` y rotación de `TallaMesa` | P1 |
| `CP-614` | Ampliar API de solo lectura de Corazón Pelican (`/memoria`, `/escena`, `/resumen`, `/eventos`) y acciones `pelican-ops` | P1 |
| `CP-615` | Corregir en Canvas Discord el portafolio (orden inverso, lector, sinopsis), `talla`, cruce `farmer:<PlayerId>`, `valencia` y fechas | P1 |
| `CP-616` | Articular nuevos apartados del Canvas Discord (`Routine & Schedule`, `Bonds & Mail`, `Valley Pulse` y mejoras de `Pulse`/`Diary`) | P2 |
