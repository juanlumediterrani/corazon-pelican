---
id: CP-415
titulo: La obra como proceso · cuaderno, proyecto por fases, reposo y revisión para Elliott y Leah
estado: pendiente
fecha: 2026-12-10
prioridad: P1
hito: F4
depende_de: [CP-414, CP-411, CP-402]
tipo: code-heavy
complejidad: alta
duracion_min: 480
sensibilidad: public
reglas: [R-10, R-15]
---

## Objetivo

Que Elliott y Leah creen como artistas y no como generadores diarios: anotar semillas, abrir **un** proyecto con intención y plan, trabajarlo por partes durante varios días, dejarlo reposar, revisarlo con correcciones concretas y cerrarlo (o abandonarlo con motivo). La obra terminada es menos frecuente, más larga y está pulida.

La parte visual de Leah se articula aquí **sin depender de un generador nuevo**. Cada etapa produce una *instrucción visual* estructurada y el generador actual (`taller/generador.py`: SVG validado → rejilla → boceto, y catálogo de talla) la materializa. Los minimodelos de difusión ([`CP-416`](CP-416-minimodelos-visuales-leah.md)) se enchufan después sobre esa misma interfaz.

Decisión: [`ADR-0009`](../../docs/adr/0009-obra-como-proceso.md) (propuesto).

## Diagnóstico (código en `main`, 2026-12-10)

1. **Una obra = un pulso.** `_elaborar_obra_texto_interno` (`mente/obras_texto.py:246`) redacta, critica y redacta de nuevo dentro del mismo pulso (máx. 2) y sale `terminada` o `descartada`. No hay sesión siguiente.
2. **Continuar es reescribir a ciegas.** `_prompt_redaccion` (`mente/obras_texto.py:174`) no recibe el texto existente; el pulso solo expone `"formato: título"` (`GestorPortafolio.ProyectarObrasCitables`, `GestorPortafolio.cs:301`); `AplicarPropuesta` sustituye `Texto` entero sin versiones.
3. **Cupo de producción diaria.** `MaxObrasNuevasPorDia = 2` permite unas 60 obras al mes, y el ensamblador (`mente/ensamblador.py:296-303`) invita a alternar formatos: el `apunte` barato gana siempre.
4. **Autocrítica binaria.** `ESQUEMA_AUTOCRITICA` devuelve `aceptada` + nota; nunca una lista de cambios aplicables.
5. **Talla mecánica.** Tres motivos fijos (`TallaMesa.cs:25`), decisión por etapa reducida a continuar/pausar, sin intención ni corrección registrada. La pintura llama al generador una sola vez sin estudios previos (`mente/obras_visuales.py:77`).

## Fases del proyecto

| Fase (`fase`) | Qué ocurre | Transición |
|---|---|---|
| `cuaderno` | 0–2 semillas al día derivadas de episodios salientes (frase o imagen, anclada). No crean obra. | ≥ 3 semillas afines o un hito con saliencia alta habilitan `abrir`. |
| `borrador` | Cada sesión de rutina trabaja **una parte** del plan con el texto actual, la nota de la sesión anterior y las semillas nuevas. Deja `nota_proxima_sesion`. | Todas las partes con borrador → `reposo`. |
| `reposo` | Sin tocar la obra durante `reposo_hasta` (1–2 días de juego). | Pasado el plazo → `revision`. |
| `revision` | Crítica con rúbrica → lista de cambios concretos → aplicación. 1–3 pasadas. | `cerrar` o `abandonar`. |
| cierre | `terminada` (título final, carta/Discord/portafolio) o `descartada` con motivo; lo abandonado devuelve semillas al cuaderno. | — |

Envergadura por formato:
- `apunte`: deja de ser obra de portafolio; vive en el cuaderno (puede enseñarse, no se vende).
- `poema`: 2–4 sesiones de borrador + 1–2 revisiones.
- `manuscrito`: plan de partes, 2–4 semanas de juego.
- Leah · `boceto`: estudio de un proyecto de cuadro (1 sesión). `cuadro_pequeno` / `cuadro_mediano`: 1–2 estudios → composición → cuadro; el sprite final se genera **una vez**, al cerrar.
- Leah · talla: motivo nacido del cuaderno; cada etapa (`bloque`, `desbaste`, `acabado`) registra la intención y qué corrige respecto a la anterior.

Cupo: **un proyecto mayor activo por personaje** (sustituye a `MaxObrasNuevasPorDia`), una sesión por proyecto y día. Sin semillas nuevas, el personaje puede no trabajar.

## Alcance

- **Contrato (`ADR-0005`, write-back):**
  - `schemas/obra.schema.json` y DTOs: `fase`, `plan` (partes con id, intención y estado), `versiones` (últimas N con día), `nota_proxima_sesion`, `reposo_hasta`, `sesiones`, `estudios` (ids de obra) y, en visual, `instruccion_visual` por etapa.
  - `schemas/respuesta.schema.json`: `obra.accion` ∈ `abrir | trabajar | revisar | cerrar | abandonar`, `parte` opcional; semillas en un campo `cuaderno` opcional.
  - `schemas/pulso.schema.json`: bloque `obra_en_taller` (fase, plan, nota previa, texto o resumen por presupuesto) y `semillas` recientes.
- **Core (`GestorPortafolio`, nuevo `CuadernoArtista`):** validar transiciones (no `abrir` con proyecto activo, no `revisar`/`cerrar` antes de `reposo_hasta`, una sesión diaria), versionar texto, migración de obras `en_curso` existentes a `fase: borrador` (`MigradorEstado`).
- **Mente:** dividir `elaborar_obra_texto` en `sesion_borrador` y `sesion_revision` (crítica → lista de cambios → aplicación). Reescribir la guía de `ensamblador.py` para que el proyecto activo y su nota de sesión guíen la mañana de escritura.
- **Leah:** `elaborar_obra_visual` recibe la `instruccion_visual` de la etapa y los estudios; `TallaMesa` acepta motivo del cuaderno con fallback al catálogo de 3 siluetas e intención por etapa. El generador se invoca a través de `GeneradorImagen` sin cambiar su firma más allá de un `contexto_etapa` opcional (sprite previo + máscara), preparado para `CP-416`.
- **Visibilidad:** Discord y carta solo al cerrar; en diálogo puede mencionar fase y enseñar un borrador marcado como tal.

## Criterios de aceptación

- [ ] `ObraTextoTests` / `test_obras_texto.py`: un poema recorre `borrador` (≥ 2 sesiones en días distintos) → `reposo` → `revision` → `terminada` con un solo `obra_id`, texto acumulado y al menos dos versiones.
- [ ] El motor rechaza `abrir` con proyecto activo, `cerrar` antes de `reposo_hasta` y una segunda sesión el mismo día.
- [ ] La sesión de borrador recibe en el prompt el texto existente y la nota previa (test de ensamblado).
- [ ] La revisión produce y aplica una lista de cambios; un texto sin cambios aplicables no se marca revisado.
- [ ] Simulación de 28 días con Elliott: ≤ 4 obras terminadas, 0 títulos duplicados, apuntes solo en cuaderno.
- [ ] Leah: un `cuadro_pequeno` con 1 estudio previo cierra con un único sprite; una talla con motivo del cuaderno registra intención en las tres etapas (`TallaMesaTests`).
- [ ] Migración: un estado guardado con obras `en_curso` de CP-414 carga sin pérdida.
- [ ] `dotnet build`, `dotnet test` y `python3 -m pytest -q` en verde; `docs/contrato-pelican4ever.md` / ADR-0005 / ADR-0007 actualizados en el mismo commit.

## Fuera de alcance

- Entrenamiento o integración de minimodelos de imagen ([`CP-416`](CP-416-minimodelos-visuales-leah.md)).
- Muebles colocables y sincronización multijugador de cuadros (`CP-015`, `CP-403`, `CP-404`).
