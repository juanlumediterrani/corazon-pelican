# ADR-0011 · Las obras antiguas se archivan fuera del portafolio activo

* **Estado:** Aceptado
* **Fecha:** 2026-12-11
* **Ámbito:** `CorazonPelican.Core/Dialogo/Actos.cs` (`EstadosObra.Archivada`), `CorazonPelican.Core/Memoria/GestorPortafolio.cs` (`Archivar`, `ProyectarObrasCitables`), `CorazonPelican.Core/Dialogo/ValidadorActos.cs`, `CorazonPelican.Core/Config/CorazonConfig.cs` (`ArchivarObras`), `CorazonPelican/Modules/PersistenciaModule.cs`, `schemas/obra.schema.json`

## Contexto

Antes de la obra por fases (ADR-0009), Elliott acumuló 44 obras terminadas: 39 apuntes y 5 manuscritos, en su mayoría variaciones de las mismas mañanas de primavera en la playa. Ese portafolio llenaba el panel Valley Pulse. Además, la mente recibía en cada pulso un catálogo de obras casi iguales que la invitaba a repetirse. Borrarlas perdería la historia del personaje, y marcarlas `descartada` sería falso, porque son obras terminadas.

## Decisión

1. **Estado `archivada`.** Una obra terminada puede pasar a `archivada`. Sigue en `EstadoPersonaje.Portafolio`, viaja con la partida (ADR-0004) y aparece en `GET /api/v1/memoria/{personaje}` y en `resumen_portafolio`.
2. **Fuera del portafolio activo.** Las archivadas no entran en `obras` del pulso, así que la mente no las ve ni las cita. Tampoco se regalan, venden, enseñan ni exponen, ni admiten que el personaje prometa trabajar sobre ellas. Las menciones a sus títulos siguen ancladas, porque el personaje puede recordarlas.
3. **Solo desde `terminada`.** Una obra en curso, expuesta (`colgada`), regalada, vendida o descartada no se archiva.
4. **Lo decide el dueño, por configuración.** `ArchivarObras` en `config.json` (`{"personaje": ["obra_id", …]}`) se aplica al cargar la partida en el anfitrión. Es idempotente y deja en el registro cuántas se archivaron y cuáles no se encontraron o no se podían archivar. No hay escritura por la API (de solo lectura) ni por consola.
5. **Sin vuelta atrás automática.** Quitar un identificador de la lista no desarchiva la obra. Si hiciera falta, se añadiría un mecanismo explícito.

## Consecuencias

- El contrato cambia de forma retrocompatible: `obra.schema.json` admite `archivada`. El pulso no cambia, porque nunca lleva obras archivadas, y la mente no necesita cambios.
- Los paneles externos muestran el archivo aparte del portafolio activo. Valley Pulse lo agrupa por series.
- La criba de qué se archiva es editorial y queda fuera del motor. La primera, la de Elliott del 2026-12-11, conserva 10 obras y archiva 34.

## Alternativas descartadas

- **Borrarlas:** pierde la historia del personaje y lo que el jugador pudo leer.
- **Marcarlas `descartada`:** mezcla borradores abandonados con obras terminadas.
- **Filtrar solo en el panel:** la mente seguiría viendo las 44 y la criba quedaría escrita a mano en Yuki.
- **Que archive la mente:** no hay criterio estable para que el personaje lo haga solo. Puede llegar más adelante como paso del proceso de obra.

Seguimiento: [CP-420](../../backlog/tareas/CP-420-obras-archivadas.md).
