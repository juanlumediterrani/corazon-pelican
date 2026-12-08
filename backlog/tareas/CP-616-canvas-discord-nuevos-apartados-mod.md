---
id: CP-616
titulo: Articular nuevos apartados del mod en el menú Canvas de Discord (Routine & Schedule, Bonds & Mail, Valley Pulse)
estado: hecha
fecha: 2026-12-08
prioridad: P2
hito: F6
depende_de: [CP-614, CP-615]
tipo: code
complejidad: media
duracion_min: 180
sensibilidad: public
proyecto_destino: Corazón Pelican / Yuki
---

## Objetivo

Articular en el menú Canvas efímero de `#pelican-live` (`Yuki/src/pelican/pelican_canvas.py`) los apartados restantes de **Corazón Pelican** que hoy quedan invisibles para los jugadores y administradores: rutina diaria e iniciativa propia, estado corporal y presupuesto de pulsos, cartas de prórroga y apertura social, diario paginado y vista panorámica multi-personaje.

## Diagnóstico (evidencia AWS 2026-12-08)

Actualmente `CorazonCanvasView` solo ofrece 3 pestañas (`Pulse & Mood`, `Diary & Memories`, `Works & Activity`), omitiendo la mayor parte de la vida simulada del mod:
- No muestra el horario del día (`ScheduleKey`), el progreso de hitos (`AgendaDia`), los cambios propios sobre la rutina (`CP-306`) ni los hitos elegibles del catálogo (`CP-910`).
- No distingue si el personaje está siguiendo la rutina canónica de Stardew Valley o reclamado por una intención propia (`CorazonPelican.Control`, `CP-303`), ni muestra su actividad continua, intención activa legible, energía o foco de atención.
- No informa de la salud operativa del ciclo (pulsos consumidos del presupuesto diario, `despertar`/`acostarse`, estado de la mente o degradación automática).
- En la ficha de cada personaje tampoco existe un apartado propio para relación personal, regalos recientes, compromisos, cartas de prórroga (`CorreoProrrogaModule`, `CP-509`) y umbrales de apertura (`3/6/9` corazones), ni una vista panorámica comparada de todos los habitantes gobernados.

## Alcance (`Yuki/src/pelican/pelican_canvas.py` + `Yuki/tests/test_pelican_canvas.py`)

Manteniendo silencio estricto de LLM (`0` tokens), respuestas `ephemeral=True`, privacidad por `DiscordUserId` y caché TTL (25 s):

1. **Nueva pestaña `🗓️ Routine & Schedule` (en `CorazonCanvasView`):**
   - Clave de horario vigente (`ScheduleKey`, p. ej. `summer` / `Fri` / `rain`) y estado de festival/`NightHold`.
   - Línea temporal de los hitos del día con iconos de estado (`✅ cumplido`, `▶️ en_curso`, `⏳ pendiente`, `⏭️ saltado`, `🔄 sustituido`, `🕒 movido`) y cambios propios de rutina o hitos de catálogo activos.
   - Estado corporal (`En rutina canónica` vs `Iniciativa propia`), intención activa legible (`objetivo` y `porque`), actividad continua (p. ej. esculpiendo, dibujando, escribiendo) y barra de presupuesto diario de pulsos (`usados/limite`) junto con estado de `despertar`/`acostarse` y salud de la mente.
2. **Nueva pestaña `🤝 Bonds & Mail` (por personaje):**
   - Bloque privado del solicitante (solo si su Discord está vinculado): corazones actuales, impresión personal del personaje, última interacción y último regalo recibido + gusto, compromisos pendientes y estado de cartas de prórroga (`CorreoProrrogaModule`, `CP-509`), además de indicador discreto (sin spoilers de texto) de si hay saludo/diálogo preparado.
   - Bloque público del personaje: tabla de apertura social (`enseñar`, `encargos`, `regalar` según corazones) y conteo agregado de vínculos/compromisos en el valle sin exponer nombres ni impresiones de terceros.
3. **Mejoras en `💓 Pulse & Mood`:**
   - Añadir estado corporal (`rutina` vs `reclamado`), actividad continua, intención activa legible, nivel de energía real, estado de atención (`abierta` / `estrecha`) e indicador de `NightHold` / festival.
4. **Mejoras en `📖 Diary & Memories`:**
   - Paginación (`◀` / `▶`) sobre entradas del diario y recuerdos consolidados, fechas estacionales reales y colapso visual de micro-observaciones repetitivas sin perder privacidad entre jugadores.
5. **Vista panorámica `💛 Valley Pulse` (Overview multi-personaje + eventos públicos):**
   - Acceso directo en el Hub o selector inicial con tarjeta comparativa de todos los personajes activos (`corazon.resumen`) —ubicación actual, ánimo/valencia, actividad/control, pulsos del día y salud de mente— más últimos eventos públicos saneados de `corazon.eventos` (`/api/v1/eventos`), manteniendo el límite de ≤5 filas y ≤5 botones por fila en Discord UI.

## Criterios de aceptación

- [x] `Yuki/tests/test_pelican_canvas.py` valida el renderizado completo de `Routine & Schedule`, `Bonds & Mail`, `Valley Pulse` y las mejoras de `Pulse & Mood` y `Diary & Memories`.
- [x] Validación explícita de límites de Discord UI (≤5 filas de acción, ≤5 botones por fila, campos ≤1024 caracteres, descripción ≤4096 caracteres).
- [x] Pruebas de privacidad: un jugador no ve impresiones, regalos ni prórrogas de otro jugador ni en `Bonds & Mail` ni en `Valley Pulse` / `Diary & Memories`.
- [x] Degradación limpia cuando la API aún no devuelva algún subcampo opcional o cuando el mundo esté descargado (`mundo_cargado: false`).
