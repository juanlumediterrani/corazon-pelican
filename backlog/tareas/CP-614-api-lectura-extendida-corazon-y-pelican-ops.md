---
id: CP-614
titulo: Ampliar API de lectura de Corazón Pelican (/memoria, /escena, /resumen, /eventos) y catálogo pelican-ops
estado: hecha
fecha: 2026-12-08
prioridad: P1
hito: F6
depende_de: [CP-203, CP-411, CP-413, CP-509]
tipo: code
complejidad: media
duracion_min: 180
sensibilidad: public
reglas: [R-05, R-10]
---

## Objetivo

Exponer en la API HTTP de solo lectura de **Corazón Pelican** y en el catálogo `LEVEL_READ` de **pelican-ops** toda la información viva del mod que hoy falta para diagnosticar rutinas y articular el menú Canvas de Discord sin consumir tokens de LLM ni tocar el juego.

## Diagnóstico (evidencia AWS 2026-12-08)

Actualmente `pelican_canvas.py` solo dispone de `corazon.salud`, `corazon.memoria` (`InstantaneaMemoria`) y `corazon.escena` (`EscenaActual`), dejando ciegos o rotos varios subsistemas del mod:
- `InstantaneaMemoria` (`ModelosApi.cs:39-46` y `Consolidacion.cs:305-378`) **no incluye `talla`** (motivo por el cual *Sculpture on Table* nunca se muestra en Leah), ni `creado_en`/`autocritica` en `portafolio`, ni `corazones`/`etiqueta`/`ultimo_regalo` en `relaciones`, ni `estado`/`prorroga_pendiente` en `compromisos`.
- `EscenaActual` (`ModelosApi.cs:76-82`) no proyecta la fecha estacional real, el `ScheduleKey` / `AgendaDia`, los cambios propios sobre la rutina, el estado corporal (`rutina` vs `reclamado`, intención activa legible, atención y energía) ni el presupuesto de pulsos consumidos/restantes.
- No existe endpoint ligero de resumen multi-personaje ni acción `pelican-ops` para `/api/v1/eventos`.

## Alcance

- **Ampliación compatible hacia atrás en `CorazonPelican.Core/Api/` (`ModelosApi.cs`, `Consolidacion.cs`, `MotorHabitante.cs`, `ServidorApiMotor.cs`):**
  1. **`GET /api/v1/memoria/{personaje}` (`InstantaneaMemoria`):**
     - `talla`: motivo actual, etapa (`bloque`/`desbaste`/`acabado`), paso (`1..3`), `pasos_totales` (`3`), `ultimo_dia` y contador/historial de piezas terminadas.
     - `portafolio`: añadir `creado_en` (`TiempoJuego`), `autocritica` separada de `decision.nota` y resumen agregado por estado y formato.
     - `compromisos`: incluir `estado` y `prorroga_pendiente` (`CorreoProrrogaModule`).
     - `relaciones`: incluir `corazones`, `etiqueta` y `ultimo_regalo` (con `gusto`).
  2. **`GET /api/v1/escena/{personaje}` y/o `GET /api/v1/estado/{personaje}`:**
     - `fecha`: `estacion`, `dia_estacion`, `anio`, `dia_semana`, `hora`, `night_hold`.
     - `rutina`: `clave_horario` (`ScheduleKey`), lista de hitos de `AgendaDia` con estado (`pendiente`, `en_curso`, `cumplido`, `saltado`, `sustituido`, `movido`) y `cambios_activos` / hitos de catálogo (`CP-910`).
     - `cuerpo`: `reclamado`, `motivo_control`, `actividad_continua`, `intencion_objetivo`, `intencion_porque`, `estado_atencion` (`abierta`/`estrecha`) y `energia`.
     - `presupuesto`: `usados`, `limite`, `restantes`, `despertar_emitido`, `acostarse_emitido`, `mente_activa`, `degradado_motivo`.
     - `apertura`: umbrales públicos del perfil (`3/6/9` corazones para enseñar, encargos, regalar).
  3. **`GET /api/v1/resumen` (o ampliación ligera de `/salud`):**
     - Instantánea consolidada por cada personaje gobernado (`personaje`, `ubicacion`, `control`, `humor_breve`, `pulsos_usados`, `pulsos_limite`, `mente_activa`) para el panel panorámico sin N+1 peticiones.
- **Puente en `pelican-ops` (`pelican_ops/catalog.py`, `actions.py`, `contrato/MANIFEST.json`):**
  - Registrar las nuevas acciones de solo lectura (`LEVEL_READ`) debidamente saneadas con `sanitize_obj`: `corazon.estado`, `corazon.resumen`, `corazon.eventos`.
- **Write-back obligatorio:** documentar los nuevos campos y endpoints en [`docs/contrato-pelican4ever.md`](../../docs/contrato-pelican4ever.md) y actualizar `schemas/` si aplica.

## Criterios de aceptación

- [x] `ApiMotorTests` y `ConsolidacionTests` (C#) verifican que `memoria/{personaje}`, `escena/{personaje}` / `estado/{personaje}` y `resumen` proyectan `talla`, `rutina`, `cuerpo`, `presupuesto`, `apertura` y metadatos de `relaciones`/`compromisos`/`portafolio` sin bloquear el hilo principal (`MainThreadActionQueue`, R-05) ni romper clientes que solo lean campos v1.
- [x] `pelican_ops/tests` cubre `corazon.estado`, `corazon.resumen` y `corazon.eventos` incluyendo saneado de secretos y validación contra `contrato/MANIFEST.json`.
- [x] `docs/contrato-pelican4ever.md` actualizado y `dotnet build`, `dotnet test` y `pytest` en verde.
