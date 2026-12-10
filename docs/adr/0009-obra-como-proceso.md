# ADR-0009 · La obra es un proceso con fases, no un producto de un pulso

* **Estado:** Aceptado
* **Fecha:** 2026-12-10
* **Ámbito:** `CorazonPelican.Core/Memoria/{GestorPortafolio,GestorCuaderno,TallaMesa,MigradorEstado}.cs`, `mente/obras_texto.py`, `mente/obras_visuales.py`, `mente/ensamblador.py`, `mente/cliente_motor.py`, `mente/modelos.py`, `schemas/{obra,pulso,respuesta}.schema.json`

## Contexto

Tras CP-410 y CP-414, Elliott produce obras cortas casi a diario: cada obra nace, se redacta y se juzga dentro de un solo pulso; continuar una obra `en_curso` la reescribe sin ver el texto anterior, y la autocrítica solo acepta o rechaza. Leah talla tres motivos fijos con decisiones de continuar o pausar, y su pintura genera el sprite de una sola vez. El resultado no se parece al trabajo de un artista.

## Decisión

1. Cada personaje tiene un **cuaderno** de semillas ancladas a episodios reales. Las semillas no son obras.
2. Una obra mayor es un **proyecto** con intención y plan de partes, que pasa por las fases `borrador → reposo → revision` y termina `terminada` o `descartada` con motivo. El estado público `en_curso` se mantiene; `fase` es interna.
3. Cada personaje tiene como máximo **un proyecto mayor activo** y una sesión de trabajo por proyecto y día. Este cupo sustituye a `MaxObrasNuevasPorDia`.
4. El motor valida las transiciones (`abrir`, `trabajar`, `revisar`, `cerrar`, `abandonar`) y guarda versiones del texto. La mente recibe el texto actual y la nota de la sesión anterior en el pulso.
5. La revisión produce **cambios concretos** que se aplican y se registran, no un juicio binario.
6. En obras visuales, cada etapa produce una `instruccion_visual` estructurada y, cuando existe, un `contexto_etapa` (sprite previo y máscara). El generador es enchufable: los respaldos actuales la materializan hoy y un generador propio (CP-416) podrá hacerlo después sin cambiar el contrato.

## Consecuencias

- Menos obras, más largas y con historia visible (el personaje puede hablar de lo que tiene entre manos).
- El coste por obra terminada sube, pero el coste total baja al desaparecer las obras sueltas diarias.
- Requiere migrar las obras `en_curso` existentes a `fase: borrador`.
- Sustituye el cupo diario de CP-414 por un proyecto activo y amplía ADR-0007 (intención por etapa e inspiración desde el cuaderno; los motivos fuera del catálogo esperan a CP-416).
- Cambio incompatible en `respuesta.obra` (`accion` obligatoria, sin `estado`): motor y mente se despliegan juntos (ADR-0005).

## Contrato implementado (CP-415)

- **Cuaderno:** `respuesta.semillas` (1–2 prosas, máx. 2 por día, cupo total 24). Las semillas se validan como menciones ancladas (R-15) y dejan un episodio breve. El pulso expone las 6 más recientes en `hechos.cuaderno`.
- **Abrir:** exige no tener proyecto activo, al menos 2 semillas en el cuaderno y un `plan` de 1–12 partes con id único. Absorbe hasta 3 semillas. `apunte` ya no se abre como obra (`apunte_en_cuaderno`); los apuntes antiguos siguen siendo vendibles.
- **Trabajar:** fase `borrador`, una sesión por obra y día, una `parte` del plan; en texto envía el `texto` completo acumulado; en cuadro, `instruccion_visual`. Al no quedar partes pendientes, la obra pasa a `reposo` durante 2 días (3 en `manuscrito`).
- **Revisar:** tras el reposo, con `cambios` (1–8) y el texto revisado; marca las partes como revisadas. Máximo 3 revisiones.
- **Cerrar:** tras el reposo. En texto la obra queda `terminada`; en cuadro pasa a fase `cierre` y la mente genera el sprite una sola vez; `POST /obras/{id}/sprite` se rechaza (`obra_sin_cerrar`) antes de esa fase.
- **Abandonar:** `descartada`; título y tema vuelven al cuaderno como semilla.
- El motor publica en `hechos.acciones_obra` los pasos que aceptaría hoy y en `hechos.obra_en_taller` el proyecto activo (plan, fase, texto, instrucciones, nota de la sesión anterior). La mente estrecha `obra.accion` a esa lista.
- La mente (`mente/obras_texto.py`) redacta solo la parte del día sobre el texto acumulado (si el modelo devuelve solo lo nuevo, se acumula) y revisa en dos llamadas: crítica con rúbrica → lista de cambios → aplicación. Si la crítica no encuentra cambios, la sesión se convierte en `cerrar`.
- Cada obra guarda sus últimas 6 versiones.

Ampliación: una obra `terminada` puede exponerse en casa del personaje (`colgada` con `hueco`) y retirarse después ([ADR-0010](0010-obras-expuestas-en-casa.md), CP-418).

Seguimiento: [CP-415](../../backlog/tareas/CP-415-obra-como-proceso-por-fases.md) y [CP-416](../../backlog/tareas/CP-416-minimodelos-visuales-leah.md).
