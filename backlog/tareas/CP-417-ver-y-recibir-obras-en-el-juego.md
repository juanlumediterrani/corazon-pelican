---
id: CP-417
titulo: El jugador ve y recibe las obras · lectura y sprite en pantalla, cuadro entregado y petición «¿Me enseñas en qué trabajas?»
estado: en-curso
fecha: 2026-12-10
prioridad: P1
hito: F4
depende_de: [CP-415, CP-403, CP-410, CP-504]
tipo: code-light
complejidad: media
duracion_min: 240
sensibilidad: public
reglas: [R-08, R-10]
---

## Objetivo

Que las obras de Elliott y Leah, que viven en `EstadoPersonaje.Portafolio`, lleguen al jugador: verlas cuando el personaje las enseña y recibir el objeto cuando las regala o las vende. El jugador también puede pedir ver en qué trabaja el personaje.

## Diagnóstico (rama de CP-415, 2026-12-10)

1. `ObrasTextoModule.OnObraTextoEntregada` con `ensena` solo escribía una traza en el log.
2. `MotorHabitante` emitía `ObraTextoEntregada` solo para formatos de texto. Un `regala`/`vende` de un cuadro no entregaba ningún objeto.
3. `ObrasModule` registraba en `Data/Furniture` solo las obras `terminada`. Al regalarla, la obra pasa a `regalada` y el mueble dejaría de existir: el ítem entregado sería un objeto de error.
4. Las opciones del jugador (CP-504) no incluían ninguna petición sobre la obra.

## Alcance implementado

- **Core (sin SMAPI):**
  - `PlanificadorEntregaObra` traduce acto y obra a `LecturaEnPantalla`, `SpriteEnPantalla`, `CartaTexto`, `MuebleObra` o `Ninguna`, con el precio que hay que cobrar y el título visible. Una obra `en_curso` se titula «… (borrador)». También aporta `TieneMuebleRegistrable` (sprite y estado `terminada`/`colgada`/`regalada`/`vendida`) y la carta `Data/Mail` con el mueble adjunto (`%item id (F)CorazonPelican.Obra.<id> 1 %%`).
  - `GestorPortafolio.FormatearLecturaObraTexto` marca el borrador.
  - `MotorHabitante.ObraEntregada` se emite para toda obra. `ObraTextoEntregada` se conserva para texto.
  - `GeneradorOpcionesJugador` ofrece `obra:ensenar` («¿Me enseñas en qué trabajas?») solo con apertura `ensenar` y algo enseñable en el portafolio. `MotorHabitante.PedirVerObra` emite un pulso de interlocución con esa petición tal cual, y la mente decide si responde con `ensena`.
  - `ProtocoloMultijugador.MsgObraMostrar` / `ObraMostrarRemota` sirven para mostrar la obra a un granjero remoto.
- **Host (SMAPI):**
  - `PresentadorObra` abre la lectura (`LetterViewerMenu`) o el sprite (`MenuObraVisual`) solo en la pantalla del destinatario. En local espera a que el jugador esté libre, para no tapar la frase. A un granjero remoto se le envía por mensaje de mod.
  - `ObrasTextoModule`: `ensena` abre la lectura. `regala`/`vende` siguen siendo carta, y `vende` cobra el precio.
  - `ObrasModule`: se suscribe a `ObraEntregada` para obras visuales. `ensena` muestra el sprite. `regala`/`vende` entregan el mueble: va al inventario si el destinatario es el jugador local y cabe; si no, llega por carta `CorazonPelican.ObraRegalo.<id>`. `vende` cobra el precio fijo.
  - `DialogoModule`: en una pregunta preparada añade la opción `obra:ensenar` si hay hueco (anfitrión y jugador local). Al elegirla, consume la pregunta y llama a `PedirVerObra`.

## Criterios de aceptación

- [x] `EntregaObraTests`: plan de lectura, borrador marcado, carta de texto con precio, sprite solo con PNG, mueble regalado/vendido que sigue registrado, carta con objeto adjunto, `ObraEntregada` emitida para un cuadro regalado (y no `ObraTextoEntregada`), opción `obra:ensenar` según apertura y portafolio, y pulso de interlocución con la petición.
- [x] `dotnet build`, `dotnet test` (519) y `python3 -m pytest -q` (176) en verde con compilación segura (`-p:EnableModDeploy=false -p:EnableModZip=false`).
- [ ] **Prueba en vivo 🎮 pendiente** (slot DEV `CorazonDev_*`, `python3 tools/escenarios.py`, sin partida de producción):
  - Elliott a ≥ 3 corazones enseña un poema terminado y otro `en_curso`: se abre la carta en pantalla y el segundo lleva «(borrador)». No se abre en la pantalla de otro jugador.
  - Leah a ≥ 9 corazones regala un cuadro con sprite: aparece en el inventario con el sprite correcto. Con el inventario lleno llega por carta con el mueble adjunto, que se puede recoger y colocar.
  - Venta de un cuadro: se cobra el precio fijo y se entrega el mueble.
  - Enseñar un cuadro abre `MenuObraVisual` a escala entera y se cierra con clic o Esc.
  - En una pregunta preparada aparece «¿Me enseñas en qué trabajas?» solo con la apertura y el portafolio adecuados. Al elegirla se emite el pulso y la mente responde.

## Siguientes pasos (fuera de esta entrega)

- **Granjeros remotos:** el mensaje `MsgObraMostrar` ya lleva la lectura o el PNG, pero el mueble y las cartas (`Data/Furniture`, `Data/Mail`) solo se inyectan con el estado del anfitrión. Un farmhand que recibe un cuadro por carta necesita replicar esas entradas (ligado a `CP-404`, dormida). Lo mismo pasa con las cartas de obras en texto existentes de CP-410.
- **Opción `obra:ensenar` para farmhands:** hoy solo se ofrece al jugador local del anfitrión, igual que la opción de regalo. Para un farmhand haría falta un mensaje cliente → anfitrión que dispare `PedirVerObra`.
- **Petición de regalo («¿Me regalarías una de tus obras?»)** con apertura `regalar`: no se implementa. La mente ya puede regalar por iniciativa propia.
- Colocar el cuadro regalado en la casa del granjero como decoración por defecto, y que la mente lo vea en la observación.

## Fuera de alcance

- Generación del sprite (CP-415/CP-416) y sincronización multijugador de cuadros (`CP-404`).
