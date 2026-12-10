# ADR-0009 · La obra es un proceso con fases, no un producto de un pulso

* **Estado:** Propuesto
* **Fecha:** 2026-12-10
* **Ámbito:** `CorazonPelican.Core/Memoria/GestorPortafolio.cs`, `CorazonPelican.Core/Memoria/TallaMesa.cs`, `mente/obras_texto.py`, `mente/obras_visuales.py`, `mente/ensamblador.py`, `taller/generador.py`, `schemas/{obra,pulso,respuesta}.schema.json`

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
- Enmienda parcialmente el cupo de CP-414 y amplía ADR-0007 (intención por etapa y motivos fuera del catálogo).

Seguimiento: [CP-415](../../backlog/tareas/CP-415-obra-como-proceso-por-fases.md) y [CP-416](../../backlog/tareas/CP-416-minimodelos-visuales-leah.md).
