---
id: CP-910
titulo: Catálogo de hitos elegibles y variaciones de los existentes
estado: hecha
prioridad: profunda
hito: Futuro
depende_de: [CP-306, CP-208]
tipo: planning
complejidad: alta
duracion_min: 120
sensibilidad: public
---

## Objetivo

Dar al personaje más flexibilidad que su horario: hitos posibles que pueda elegir para su agenda y formas de variar los que ya tiene.

## Contexto

Dirección futura (GSS §14). Hoy los hitos de rutina salen solo del horario que el juego elige cada día; el perfil los anota y el personaje puede saltarlos, moverlos o sustituirlos (CP-306). Conviene esperar a medir la cadencia real (CP-208) antes de ampliar.

## Alcance (a concretar al despertarla)

- Catálogo de hitos opcionales por personaje como datos del perfil (p. ej. Leah: «dibujar en la pasarela al atardecer», «buscar madera en el bosque»), con condiciones de estación, clima, hora y relación.
- Variaciones de hitos existentes: otro sitio del léxico, otra hora, otra actividad compatible.
- Efecto en la cadencia y en el presupuesto.

## Criterios de aceptación

- [x] `schemas/perfil.schema.json`, `PerfilPersonaje.CatalogoHitos` y `PerfilValidator` validan catálogos opcionales de hitos y sus variaciones sobre lugares reales del léxico (`leah.json` y `elliott.json`).
- [x] `CatalogoHitos.FiltrarElegibles` y `ProponerVariacion` seleccionan hitos según estación, clima, hora y relación, con variaciones deterministas de lugar, hora y actividad.
- [x] `CatalogoHitos.IntegrarEnAgenda` inserta hitos opcionales en `AgendaDia` manteniendo orden cronológico y respetando la reserva de cadenas de rutina (`CatalogoYArnesTests`).

## Fuera de alcance

- Hitos con efecto mecánico (GSS §14, pregunta 5).
