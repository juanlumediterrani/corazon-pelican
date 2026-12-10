# ADR-0010 · El personaje expone sus obras en casa como objetos del juego

* **Estado:** Aceptado
* **Fecha:** 2026-12-10
* **Ámbito:** `CorazonPelican.Core/Memoria/GestorExposicion.cs`, `CorazonPelican.Core/Dialogo/OpcionesObraExpuesta.cs`, `CorazonPelican/Modules/{ExposicionModule,ObrasModule}.cs`, `CorazonPelican/assets/personajes/{leah,elliott}*.json`, `mente/{modelos,ensamblador}.py`, `schemas/{comun,perfil,obra,pulso,respuesta}.schema.json`

## Contexto

Con CP-417 el jugador ve una obra cuando el personaje se la enseña y recibe un cuadro cuando se lo regalan o lo compra. Las obras terminadas siguen sin presencia en el mundo: no hay nada en casa de Leah o de Elliott que recuerde lo que han hecho, ni un modo de que el jugador se interese por una obra concreta. El estado `colgada` existía en el vocabulario de obras, pero nada lo producía.

## Decisión

1. **Decide el personaje.** La respuesta lleva un campo raíz opcional `exposicion` (`accion: expone | retira`, `obra_id`, `hueco` al exponer). No es un acto de habla: no tiene destinatario y no pasa por la apertura por corazones. El motor lo valida contra el estado vigente, no contra el pulso. Si la exposición no es válida, rechaza la respuesta entera, como el resto de campos efectivos (ADR-0003).
2. **El pulso dice qué hay.** `hechos.exposicion` lista las obras `expuestas` (hueco, id, título), los `huecos_libres` (con su prosa y formatos) y las obras `exponibles`: terminadas, con texto o sprite, y que caben en algún hueco libre. La mente estrecha `exposicion` a esas listas.
3. **Dónde, como datos.** Los huecos se declaran en el perfil (`huecos_exposicion`: id, ubicación, casilla, formatos admitidos, prosa), como mucho 4. Core no conoce personajes ni mapas. Leah tiene 2 huecos en la pared y Elliott 1 en el escritorio.
4. **Estado.** Exponer deja la obra `colgada` con `hueco`; retirarla la devuelve a `terminada`. Regalar o vender una obra expuesta libera el hueco. Una obra colgada sigue pudiendo enseñarse, regalarse y venderse.
5. **Objeto del juego.** Todo lo expuesto es un mueble, por decisión del usuario: los cuadros son el mueble `CorazonPelican.Obra.<id>` de CP-403 y los textos un mueble decorativo tipo libro, `CorazonPelican.ObraLibro.<id>`, con textura propia. Así colocación, persistencia, protección y desinstalación siguen un solo camino.
6. **El host reconcilia y protege.** El anfitrión coloca y retira los muebles de cada hueco al cargar, al empezar el día y cuando cambia la exposición. Los marca con `modData["CorazonPelican.Expuesta"]`. Un clic o una acción sobre ellos se suprime (nadie los recoge) y abre el menú de la obra.
7. **El menú es bidireccional sin atajos.** «Mirar»/«Leer» abre la obra en local. «Preguntar», «Pedírsela» y «Comprarla» solo emiten un pulso de interlocución con esa petición. Solo se ofrecen con el personaje presente y, para pedir o comprar, con la apertura que permitiría `regala` o `vende`. La transferencia, si la hay, la decide el personaje con sus actos, y la entrega es la de CP-417.

## Consecuencias

- Las obras ganan presencia y dan al jugador motivos para hablar de ellas, sin que el motor regale ni venda por su cuenta.
- Cambio de contrato retrocompatible: todos los campos son opcionales (ADR-0005).
- Las casillas de los huecos son provisionales hasta medirlas en vivo. Si una casilla está ocupada por otro mueble, el host avisa y no expone.
- `cp_preparar_desinstalacion` exporta los textos expuestos y retira los muebles expuestos de las casas en vez de sustituirlos.
- **Multijugador:** los granjeros remotos no reciben las entradas de `Data/Furniture` de las obras (CP-404, dormida), así que pueden ver un objeto de error. Sí se les protege el clic, pero el menú solo se abre en el anfitrión.

## Alternativas descartadas

- **Actos `expone`/`retira`:** los actos son sociales, llevan destinatario y pasan por la apertura. Exponer en casa es una decisión íntima, más parecida a `talla`.
- **Libro en `Data/Objects`:** exigiría otro camino de colocación, protección y desinstalación. El usuario eligió el mueble.
- **Proteger con Harmony:** suprimir la entrada del jugador basta para el caso normal, y la reconciliación diaria repone lo que se pierda.

Seguimiento: [CP-418](../../backlog/tareas/CP-418-obras-expuestas-en-casa.md).
