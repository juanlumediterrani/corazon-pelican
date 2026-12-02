---
id: CP-413
titulo: Articulación completa de regalos, humor e impresión relacional entre cuerpo, mente y partida
estado: hecha
fecha: 2026-12-02
prioridad: P1
hito: F5
depende_de: [CP-210, CP-501, CP-503, CP-504, CP-612, CP-613]
tipo: code-heavy
complejidad: media
duracion_min: 180
sensibilidad: public
reglas: [R-07, R-08, R-10, R-15]
---

## Objetivo

Conectar de extremo a extremo la entrega de regalos, la impresión acumulada sobre cada jugador y el impacto bidireccional del humor en mente y conducta corporal (`ADR-0008`).

## Alcance

- **Suceso de regalo enriquecido:** incluir `objeto_id`, `objeto`, `gusto` (`encanta`, `gusta`, `neutral`, `no_gusta`, `detesta`) y la etiqueta `"suceso"` en observación/pulso (`hechos.regalo_recibido`), además de reacción emocional determinista en `GestorHumor` anclada a episodio real del diario.
- **Intercepción en vivo (`DialogoModule` / `ObservadorJuego`):** capturar regalos entregados en mano sin alterar amistad ni límites vanilla (`showResponse = false`), iniciar turno de regalo hacia la mente y conectar la entrega real desde las opciones `regalar:<itemId>` de `GeneradorOpcionesJugador`.
- **Impresión relacional (`GestorRelaciones`):** proyectar `pulso.relaciones` y validar/aplicar `respuesta.relacion` (`{ con, impresion, origen_diario }`) con persistencia ligada a la partida (`R-10`) y anclaje de menciones (`R-15`).
- **Modulación corporal por humor:** reflejar tono/valencia del humor vigente en saliencia social, `IniciativaSocial` (positivo anima, negativo retrae) y reflejos de saludo.

## Criterios de aceptación

- [x] `schemas/` y DTOs C#/Python validan `hechos.regalo_recibido`, `pulso.relaciones`, `respuesta.relacion`, `gusto`/`objeto` opcionales en `acepta_regalo` y `valencia` opcional en humor sin alterar campos obligatorios raíz (`obligatorios.json`).
- [x] `RegalosHumorRelacionTests` (C#): un regalo `encanta` / `detesta` crea episodio en diario, siembra humor con valencia, modula saliencia/iniciativa/reflejos, permite que la mente acepte el regalo y guarde impresión relacional validada por `origen_diario` (y rechaza orígenes inventados), persistiendo al guardar/cargar (`R-10`).
- [x] `test_regalos_humor_relacion.py` (Python): el esquema estrechado restringe `relacion.con` al pulso, el prompt incluye `## Regalo recibido` y `## Tu impresión de los demás`, y las respuestas completas validan contra el contrato.
- [ ] Verificación completa en vivo (`CorazonDev_*` 🎮): pendiente de sesión autorizada con juego vivo.
