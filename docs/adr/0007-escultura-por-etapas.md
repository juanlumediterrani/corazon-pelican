# ADR-0007 · Una pieza de escultura continúa entre sesiones de talla

* **Estado:** Aceptado
* **Fecha:** 2026-12-01
* **Ámbito:** `CorazonPelican.Core/Memoria/TallaMesa.cs`, `CorazonPelican/Modules/TallaModule.cs`, `taller/esculturas.py`, `CorazonPelican/assets/esculturas/**`, `schemas/{perfil,pulso,respuesta}.schema.json`

Leah ya dispone de una mesa y de la animación de rutina `leah_sculpt`. Se adelanta una primera entrega de escultura, independiente de Elliott y del taller de cuadros previsto por P-13.

La mente elige una silueta a partir de algo atendido. El humor puede influir en continuar, variar el trabajo o parar. La pieza conserva identidad, motivo y etapa entre días. El anfitrión confirma el trabajo corporal en la mesa antes de avanzar la etapa y registrar el episodio. Una propuesta, una interrupción o una respuesta repetida no deben producir una talla ficticia ni duplicar el avance.

La primera entrega usa un repertorio de tres siluetas y tres estados visibles (bloque, desbaste y acabado), con anclaje común. El objetivo inicial son celdas transparentes de 40 × 40 píxeles. La ocupación en el mapa y la posición sobre la mesa se calibran por separado. Se podrán referenciar recursos disponibles del juego y usar arte original distribuible.

Una segunda vía estudiará un modelo propio condicionado por el sprite anterior, la zona editable y la instrucción de talla. El catálogo seguirá funcionando sin inferencia. El ensayo comparará continuidad de silueta y lectura a escala nativa usando pares de etapas con procedencia registrada. El entrenamiento y la distribución de muebles quedan para entregas posteriores.

Seguimiento: [primera entrega](../../backlog/tareas/CP-411-escultura-mesa.md) y [modelo por pasadas](../../backlog/tareas/CP-412-escultura-modelo.md).

## Contrato de la primera entrega

El perfil identifica la mesa por su id de léxico y enumera los frames de la actividad. El anfitrión ofrece en `hechos.opciones_talla` las siluetas disponibles o la posibilidad de pausar. Si ya hay pieza, `hechos.pieza_en_mesa` conserva su id, motivo y etapa. La respuesta opcional `talla` se valida contra la oferta, el día, la época y la pieza actuales. La ausencia del campo deja la decisión anterior vigente.

La decisión dura como máximo hasta el fin del día y se descarta al recargar. El host confirma un avance cuando observa dos frames distintos de la actividad nativa en la zona de la mesa. Salir de la actividad entre ambos cancela la sesión. Cada día admite un avance y la pieza acabada permanece expuesta durante al menos dos días de juego (`SesionTalla.DiasExhibicionAntesDeArchivar = 2`), tras los cuales el anfitrión ofrece la opción `"archivar"`: aceptarla archiva la pieza en `EstadoPersonaje.EsculturasTerminadas`, despeja `Escultura`, libera la mesa en `modData` y abre el siguiente ciclo de talla (`CP-414`). Pieza y episodio se guardan juntos en el estado del personaje; el checkpoint usa el mismo estado. El dato de ubicación compartido con los clientes contiene únicamente la celda visible del atlas.

## Enmienda de ADR-0009 (CP-415)

La respuesta puede acompañar `talla` con `talla_nota`: la intención de esa sesión (qué busca o corrige Leah). Al confirmarse el avance, la etapa la guarda en `PiezaTallada.Intenciones` (`"<etapa>: <nota>"`). Al empezar una pieza, la semilla más reciente del cuaderno pasa a `PiezaTallada.Inspiracion` y sale del cuaderno. El pulso expone ambas en `hechos.pieza_en_mesa`. Los motivos siguen limitados al catálogo `ola`, `hoja` y `arco` mientras no exista un generador de silueta ([CP-416](../../backlog/tareas/CP-416-minimodelos-visuales-leah.md)).
