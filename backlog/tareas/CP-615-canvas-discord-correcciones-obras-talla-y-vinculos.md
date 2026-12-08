---
id: CP-615
titulo: Corregir en el menú Canvas de Discord el portafolio de obras, escultura en mesa, vínculos por PlayerId, valencia y fechas
estado: hecha
fecha: 2026-12-08
prioridad: P1
hito: F6
depende_de: [CP-414, CP-614]
tipo: code
complejidad: media
duracion_min: 150
sensibilidad: public
proyecto_destino: Corazón Pelican / Yuki
---

## Objetivo

Corregir los defectos de representación, cruce de identidad y lectura detectados en producción sobre el menú Canvas efímero de `#pelican-live` (`Yuki/src/pelican/pelican_canvas.py`), eliminando la confusión observada en Discord en la vista *Works & Activity* de Elliott, la invisibilidad de *Sculpture on Table* en Leah y el fallo de emparejamiento en *My Bonds*.

## Diagnóstico (evidencia AWS 2026-12-08)

1. **Portafolio (`Works & Activity`, `pelican_canvas.py:475-493`):**
   - Toma `obras[:5]` en orden de inserción (las 5 obras más antiguas), por lo que en Elliott con 40 obras muestra cinco veces `"Primavera en la playa"` de la primera jornada e ignora las obras recientes.
   - Imprime `nota`, donde `obras_texto.py` guardó la meta-autocrítica interna (*"El texto refleja fielmente mi voz y mi oficio..."*), sin ofrecer sinopsis real ni posibilidad de leer `texto` ni paginar.
   - Mezcla obras `descartada` y `en_curso` repetidas sin desglose agregado.
2. **Escultura en mesa (`pelican_canvas.py:501`):**
   - Busca `mem.get("talla")`, campo inexistente en `InstantaneaMemoria`, por lo que nunca se renderiza en Leah pese a tener `talla-ep-685` (`hoja`, `acabado`) en la partida.
3. **Emparejamiento privado roto en `My Bonds` y `Your Commitments` (`pelican_canvas.py:197-228,521`):**
   - Compara `caller_name` (nombre del granjero, p. ej. `"mTx"`) frente a las claves de `relaciones` y `compromisos.con`, pero Corazón Pelican guarda **`farmer:<PlayerId>`** (`farmer:-1375562964767351794`). Como resultado, ningún jugador ve sus impresiones reales ni sus compromisos personales.
4. **Insignia `valencia` desalineada (`pelican_canvas.py:542-546`):**
   - El diccionario espera `positiva`/`negativa`/`neutra` mientras `GestorHumor` emite `positivo`/`negativo`/`neutro`.
5. **Fechas sin estación (`_format_tiempo_juego`, `pelican_canvas.py:237-251`):**
   - Cuando `tiempo_juego` trae solo `{dia, hora}`, muestra `Day 28` en lugar de la fecha estacional del valle (`Spring 28` / `Summer 1`).

## Alcance (`Yuki/src/pelican/pelican_canvas.py` + `Yuki/tests/test_pelican_canvas.py`)

- **Portafolio ordenado, limpio y legible:**
  - Ordenar `portafolio` de más reciente a más antigua (`reversed`), ocultar `descartada` por defecto (mostrando contador agregado por estado y formato: `apuntes`, `poemas`, `manuscritos`, `en_curso`, `terminadas`).
  - Mostrar `decision.tema` / `decision.nota` o un breve extracto del `texto` real en vez de la autocrítica editorial.
  - Añadir paginación (`◀` / `▶`) sobre el portafolio y un selector/botón efímero **`📖 Read Work`** para abrir la lectura íntegra del `texto` de la obra seleccionada (paginando por fragmentos si supera el límite de Discord).
- **Conectar `Sculpture on Table` a `memoria.talla` (`CP-614`):**
  - Renderizar motivo actual, progreso visual (`1/3 bloque` · `2/3 desbaste` · `3/3 acabado`) y contador/lista de esculturas terminadas.
- **Resolver vínculos por `farmer:<PlayerId>` (`DiscordUserId`):**
  - Extraer `PlayerId` del `caller` resuelto por `resolve_caller_farmer` (conservando el respaldo por nombre legible) para emparejar `relaciones["farmer:<PlayerId>"]` y `compromisos` cuyo `con` sea `farmer:<PlayerId>` sin filtrar jamás datos de otros jugadores ni del anfitrión.
- **Normalizar `valencia` y calendario estacional:**
  - Aceptar `positivo`/`positiva`, `negativo`/`negativa` y `neutro`/`neutra` en `build_corazon_embed`.
  - Formatear fechas con estación/día/año (usando el campo estructurado de `CP-614` o cálculo consistente con el calendario del servidor desde `clock`).

## Criterios de aceptación

- [x] `Yuki/tests/test_pelican_canvas.py` verifica: orden más reciente primero en `Works & Craft`, contador por estado/formato, ocultación de `descartada` por defecto, lectura íntegra paginada de `texto` y no exhibición de `autocritica` como sinopsis.
- [x] `test_pelican_canvas.py` verifica el renderizado de `memoria.talla` en `Sculpture on Table`.
- [x] `extract_personal_bonds` y `Your Commitments` emparejan correctamente claves `farmer:<PlayerId>` para el solicitante y bloquean/ocultan las de otros jugadores.
- [x] `valencia` (`positivo`/`negativo`/`neutro`) muestra sus insignias correctas y las fechas usan estación/día/año reales.
- [x] Cero llamadas a LLM; todas las interacciones mantienen `ephemeral=True` y caché TTL de 25 s.
