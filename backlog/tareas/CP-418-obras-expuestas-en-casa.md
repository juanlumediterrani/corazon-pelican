---
id: CP-418
titulo: Obras expuestas en casa · el personaje expone o retira, mueble protegido y menú bidireccional para el jugador
estado: en-curso
fecha: 2026-12-10
prioridad: P1
hito: F4
depende_de: [CP-417, CP-415, CP-403]
tipo: code-heavy
complejidad: alta
duracion_min: 420
sensibilidad: public
reglas: [R-08, R-10]
---

## Objetivo

Que Leah y Elliott puedan tener a la vista en su casa alguna de sus obras terminadas, como objeto del juego, y que el jugador pueda interactuar con ella. El jugador puede mirarla o leerla, preguntar por ella, pedirla o comprarla, siempre a través del personaje.

Decisión: [`ADR-0010`](../../docs/adr/0010-obras-expuestas-en-casa.md) (aceptado). El usuario eligió que los textos se expongan como **mueble tipo libro**, no como objeto de `Data/Objects`.

## Alcance implementado

- **Contrato (write-back en ADR-0005, ADR-0009 y ADR-0010):**
  - `respuesta.exposicion` (`accion` ∈ `expone | retira`, `obra_id`, `hueco` obligatorio al exponer) y `comun.$defs.accionExposicion`.
  - `pulso.hechos.exposicion` (`expuestas`, `huecos_libres`, `exponibles`).
  - `perfil.huecos_exposicion` (id, ubicación, casilla, formatos, prosa; máx. 4).
  - En `obra.schema.json`: estado `colgada` y campo `hueco`.
  - Ejemplos `respuesta--exposicion.json` (válido) y `respuesta--exposicion-sin-hueco.json` (inválido).
- **Perfiles:** Leah tiene `pared_ventana` (`LeahHouse` 10,2; cuadros de todos los tamaños) y `pared_taller` (12,2; boceto y cuadro pequeño). Elliott tiene `escritorio` (`ElliottHouse` 7,5; poema y manuscrito). Las versiones `.en.json` son iguales salvo la prosa. `PerfilValidator` comprueba ids únicos, casilla y formatos ⊆ `formatos_obra`.
- **Core:**
  - `GestorExposicion`: proyección, validación contra el estado vigente, aplicación (`colgada` + `hueco` ↔ `terminada`) y entrada de diario.
  - `MotorHabitante`: publica `hechos.exposicion`, rechaza la respuesta si la exposición no vale y la revalida tras los actos. Emite `ExposicionActualizada` al exponer, al retirar o al regalar/vender una obra expuesta; `AplicarActo` libera el hueco.
  - `OpcionesObraExpuesta` (menú según presencia y apertura) y `MotorHabitante.PedirSobreObraExpuesta` (pulso de interlocución, sin transferir nada).
  - `PlanificadorEntregaObra.IdMuebleExpuesto` distingue cuadro (`CorazonPelican.Obra.`) y libro (`CorazonPelican.ObraLibro.`).
- **Mente:** `estrechar_esquema` cierra `exposicion` a las acciones, obras y huecos que ofrece el pulso; sin nada que decidir, el campo desaparece. El prompt explica la exposición solo cuando hay algo que decidir.
- **Host (`ExposicionModule`, nuevo):**
  - Colocación solo en el anfitrión, reconciliada al cargar, al empezar el día y en cada `ExposicionActualizada`. El mueble se marca con `modData["CorazonPelican.Expuesta"]`. Si la casilla está ocupada por otro mueble, avisa y no expone.
  - Entrada `Data/Furniture` del libro con textura `assets/obras/libro.png`.
  - Protección: el clic o la acción sobre una obra expuesta se suprime y abre un menú (`createQuestionDialogue`). «Mirar»/«Leer» usa `PresentadorObra`; preguntar, pedir y comprar emiten el pulso.
  - Comando `cp_exposicion` para listar y recolocar.
- **Desinstalación (CP-405):** `cp_preparar_desinstalacion confirmar` exporta además los textos expuestos (`.txt`) y retira de las casas los muebles expuestos (cuadros y libros) en vez de sustituirlos por vanilla.

## Criterios de aceptación

- [x] `ExposicionObrasTests`: huecos válidos en los perfiles; proyección de expuestas, huecos libres y exponibles; 8 rechazos (obra en curso o sin sprite, inexistente, hueco inexistente, formato no admitido, hueco ocupado, ya expuesta, retirar lo no expuesto); el motor aplica, anota en el diario y avisa, y una exposición imposible rechaza la respuesta; regalar lo expuesto libera el hueco; menú según presencia y apertura; pedir solo habla con el personaje; ids de mueble.
- [x] `mente/tests/test_exposicion.py`: el pulso valida, el esquema se estrecha a lo ofrecido y el prompt solo explica la exposición cuando hay algo que decidir.
- [x] `dotnet build`, `dotnet test` (537) y `python3 -m pytest -q` (182) en verde con compilación segura.
- [ ] **Prueba en vivo 🎮 pendiente** (slot DEV `CorazonDev_*`, `python3 tools/escenarios.py`, sin partida de producción):
  - **Medir las casillas** de los tres huecos: cuadros en pared visible de `LeahHouse` y libro sobre el escritorio de `ElliottHouse`. Corregir los perfiles (es y en) si hace falta.
  - Leah expone un cuadro terminado: aparece en su pared tras la respuesta y sigue allí al día siguiente y tras guardar y cargar.
  - Elliott expone un poema: aparece el libro y «Leer» abre la carta.
  - El clic izquierdo, la acción y las herramientas no recogen la obra; se abre el menú.
  - Con Leah presente y 4 corazones aparecen «Preguntar» y «Comprarla»; con 9, también «Pedírsela». Al elegir, Leah responde y, si decide `vende`/`regala`, el cuadro llega por CP-417 y desaparece de la pared.
  - `cp_preparar_desinstalacion confirmar` exporta y retira las obras expuestas.

## Limitaciones y siguientes pasos

- **Multijugador:** sin `CP-404` los granjeros remotos no tienen las entradas de `Data/Furniture` de las obras y pueden ver un objeto de error en su lugar. El clic queda protegido, pero el menú solo se abre en el anfitrión.
- La protección suprime la entrada del jugador. Otros mods o eventos que muevan muebles no están cubiertos, aunque la reconciliación diaria repone lo que falte.
- Las casillas son provisionales hasta la medición en vivo.
- Posible ampliación: que el personaje mencione en la escena lo que tiene expuesto (percepción) y que la exposición cuente como episodio saliente cuando el jugador la mira.

## Fuera de alcance

- Sincronización multijugador de cuadros (`CP-404`) y minimodelos de imagen (`CP-416`).
