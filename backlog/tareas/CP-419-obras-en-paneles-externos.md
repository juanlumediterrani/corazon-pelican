---
id: CP-419
titulo: Obras en los paneles externos · cuaderno, exposición y sprites en /memoria para Valley Pulse
estado: en-curso
fecha: 2026-12-11
prioridad: P2
hito: F4
depende_de: [CP-415, CP-416, CP-418]
tipo: code-light
complejidad: baja
duracion_min: 90
sensibilidad: public
reglas: [R-10]
---

## Objetivo

Que el panel Valley Pulse de Yuki en Discord muestre lo nuevo de 0.3.0: el proyecto en curso con su fase, las obras expuestas en casa, las ideas del cuaderno y la imagen de los cuadros de Leah.

## Cambio (0.3.1)

- `GET /api/v1/memoria/{personaje}` añade `cuaderno[]` (las últimas 10 semillas), `exposicion[]` (`obra_id`, `hueco`) y `sprites[]` (`obra_id`, `hash_sprite`, `png_base64`). Se omiten si están vacíos.
- No cambia `Obra` ni `schemas/`: la instantánea es un modelo de la API, no del contrato motor ↔ mente.
- `portafolio[]` ya traía `fase`, `plan`, `reposo_hasta`, `sesiones` y `revisiones` desde 0.3.0.
- Yuki (`src/pelican/pelican_canvas.py`, en una rama de su repositorio) usa estos campos en la pestaña Works y en el lector de obras.

## Pendiente

- Prueba 🎮: abrir Valley Pulse con una obra de Leah pintada por el minimodelo y comprobar la imagen en Discord.
