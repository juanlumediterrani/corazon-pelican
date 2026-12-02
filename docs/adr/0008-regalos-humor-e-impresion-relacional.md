# ADR-0008 · Regalos, humor e impresión relacional articulados con la mente y el cuerpo

* **Estado:** Aceptado
* **Fecha:** 2026-12-02
* **Ámbito:** `CorazonPelican.Core/Sensorio/Observacion.cs`, `CorazonPelican.Core/Memoria/{Humor,GestorRelaciones,Consolidacion,PersistenciaEstado}.cs`, `CorazonPelican.Core/Atencion/{IniciativaSocial,MotorHabitante}.cs`, `CorazonPelican.Core/Intencion/Reflejos.cs`, `CorazonPelican.Core/Dialogo/{Actos,ValidadorActos,ValidadorMenciones,ProtocoloMultijugador}.cs`, `CorazonPelican/Adaptador/ObservadorJuego.cs`, `CorazonPelican/Modules/DialogoModule.cs`, `schemas/{comun,pulso,respuesta}.schema.json`, `mente/{modelos,ensamblador}.py`

Los regalos del jugador, la interacción directa y el humor formaban piezas parcialmente aisladas: el diálogo pasaba por el humor y la mente, pero la entrega de un regalo caía en la respuesta estática de vanilla, el suceso de regalo carecía de objeto y gusto (`encanta`, `gusta`, `neutral`, `no_gusta`, `detesta`) y de la etiqueta `suceso`, el regalo no dejaba efecto directo en el humor, la impresión por jugador en `EstadoPersonaje.Relaciones` nunca se actualizaba ni viajaba en el pulso, la opción «Regalar X» de `GeneradorOpcionesJugador` no ejecutaba la entrega ni existía modulación del humor sobre atención, reflejos e iniciativa negativa.

## Decisión

1. **Suceso de regalo enriquecido y ponderado:** `SucesoObservado` transporta opcionalmente `objeto_id`, `objeto` y `gusto` (`encanta`, `gusta`, `neutral`, `no_gusta`, `detesta`), y la entidad perceptible asociada incluye siempre las etiquetas `"regalo"`, `"suceso"` y `"persona"` para que el rasgo `suceso` de cada perfil pondere su saliencia. El adaptador registra el regalo concreto recibido en el día y lo proyecta en `hechos.regalo_recibido`.
2. **Intercepción viva de regalos sin romper las reglas de Stardew:** cuando el personaje está gobernado, fuera de evento/festival y sin cesión a *ValleyTalk*, el anfitrión suprime la frase estática vanilla (`showResponse = false`) al recibir un regalo elegible, conserva íntegras la amistad, límites diarios/semanales y entrega material del juego, e inicia un turno de regalo (`IniciarTurnoRegalo`) con reflejo inmediato y pulso de interlocución hacia la mente (y respaldo vanilla en caso de caducidad). La opción «Regalar X» del menú de diálogo ejecuta la entrega real mediante la misma ruta verificada.
3. **Regalo → diario → humor y modulación conductual:** un regalo no neutral crea un episodio en el diario del día (deduplicado por referencia de suceso) y siembra o sustituye el `EstadoHumor` vigente citando dicho episodio real, con valencia derivada (`positivo` / `neutro` / `negativo`). La mente puede proponer `humor` (incluyendo `valencia` opcional) respaldado en `origen_diario`. Mientras existe humor activo, su valencia e intensidad modulan de forma acotada la saliencia social, la disposición en `IniciativaSocial` y los reflejos afectivos de saludo.
4. **Impresión relacional verificable en el contrato:** `pulso.relaciones` expone la impresión vigente sobre las personas relevantes en escena y el interlocutor actual. La mente puede proponer `respuesta.relacion` (`{ con, impresion, origen_diario }`), validada contra episodios reales del diario (`ADR-0005`, `R-10`, `R-15`) antes de actualizar `EstadoPersonaje.Relaciones[con].Impresion` y persistir junto con la partida (`ADR-0004`).

## Consecuencias

- Las reacciones a regalos usan la voz, el humor y la memoria acumulada del personaje sin perder amistad, inventario ni límites vanilla.
- Ningún cambio de humor ni impresión relacional puede nacer de episodios inexistentes; ambos sobreviven al guardado y desaparecen si se recarga sin guardar (`R-10`).
- Cuando la mente cae o está deshabilitada, el personaje vuelve íntegro a la respuesta de regalo vanilla (`R-11`).

## Verificación

[CP-413](../../backlog/tareas/CP-413-regalos-humor-impresion-relacion.md), `RegalosHumorRelacionTests`, `mente/tests/test_regalos_humor_relacion.py`, `ArquitecturaTests`, `BrainContractTests`.
