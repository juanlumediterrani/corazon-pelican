---
id: CP-112
titulo: Coherencia temporal, ambiental y de prosa en el sensorio (estación, noche, energía y ruido)
estado: hecha
fecha: 2026-12-08
prioridad: P1
hito: F1
depende_de: [CP-101, CP-104, CP-106, CP-608]
tipo: code
complejidad: media
duracion_min: 180
sensibilidad: public
reglas: [R-01, R-02, R-03]
---

## Objetivo

Corregir las incoherencias temporales, lumínicas, energéticas, de filtrado y de idioma detectadas en la auditoría del runtime AWS (`2026-12-08`) para que la escena observada por cada personaje refleje fielmente el calendario real de Stardew Valley, la noche en interiores/NightHold, el cansancio del día y su diario sin ruido ni texto mixto.

## Diagnóstico (evidencia AWS 2026-12-08)

1. **Desfase 0-based de `Game1.Date.TotalDays`:** en el día real de **Summer 1** (`TotalDays == 28`), `TryLoadSchedule()` de Elliott ya cargó `summer:800..2400`, pero `PlantillasProsa.EstacionDe(28)` (`((dia - 1) / 28) % 4`) calculó **`spring` día 28**, provocando escenas de primavera durante todo el primer día de verano.
2. **NightHold (`2550`) y luz interior nocturna:** `PlantillasProsa.ClaveFranja` asigna `hora >= 2400` a `"madrugada"` (traducida como *"Dawn is only just beginning..."*), y `LuzAmbiental.Calcular` devuelve siempre `LuzInterior = 0.85` (`clara`) en interiores sin importar la hora. A la `01:50 AM` (`hora = 2550`), tanto Leah como Elliott leen que amanece con luz clara para trabajar.
3. **Energía fija en `alta` (`1.0`) 24/7:** `EstadoAtencion.Energia` no decae con la hora ni el esfuerzo; a las `21:50` (`Mon:2200`) Leah seguía reportando `"energia": "alta"` y decidió salir de noche hasta el claro del bosque (`Forest@{33,25}`).
4. **Saturación del diario por micro-observaciones:** el diario de Leah alcanzó `921` entradas en 4 días, inundado de entradas repetitivas (`An object catches your attention: Weeds.`, `Stone.`) durante esperas o trayectos cortos.
5. **Fugas de idioma y referencias rígidas:**
   - `GeneradorAccion.cs:39` interpola `paso.Tipo` crudo (*"You make a courteous gesture of pensativa"*).
   - `GeneradorAccion.cs:157` devuelve `"un instante"` en español aunque `IdiomaJuego` sea `en`.
   - `GestorPortafolio.cs:205` deja en español `"Has empezado a preparar «...»."`.
   - `leah.en.json` describe `claro_del_bosque` como *"the forest clearing where you draw in spring"* también en verano o de noche.

## Alcance

- **Calendario estacional real:** desacoplar la estación/día del mes mostrado en `PlantillasProsa` respecto a `TotalDays` 0-based (pasando estación/día del mes reales desde `ObservadorJuego` usando `Game1.currentSeason` / `Game1.dayOfMonth` / `Game1.year`, o unificando la convención sin romper `LastGiftDate.TotalDays` ni migración de partidas guardadas en esquema v2).
- **Franja nocturna tardía y luz interior modulada:** separar la franja de madrugada/trasnoche (`2400..2550` / `NightHold`) de la del amanecer (`500..659`) en `PlantillasProsa.ClaveFranja` y en los ficheros `*.plantillas.json` (`es` / `en`); modular `LuzAmbiental.Calcular` en interiores según la hora (lámpara/penumbra tras el ocaso, oscura en descanso tardío) respetando los invariantes de lectura nocturna en escena.
- **Curva circadiana de energía:** derivar `EstadoAtencion.Energia` en función de la franja horaria (alta por la mañana, media por la tarde, baja al final de la noche `>= 2130` / fatiga acumulada) para que la mente perciba cansancio real antes de acostarse.
- **Deduplicación/umbral de objetos triviales:** agrupar o elevar histéresis de micro-objetos repetidos (`Weeds`, `Stone`, `Twig`) en `ObservadorJuego` / `Bufer` / `Consolidacion` para preservar capacidad y saliencia en el diario.
- **Saneado de traducción y léxico:** localizar `paso.Tipo`, `"un instante"` (`TextosMotor.T`) y `"Has empezado a preparar «{0}»."` (`TextosMotor.F`), y neutralizar las descripciones estacionales fijas en `leah.json` / `leah.en.json` (y revisar `elliott.*`).

## Criterios de aceptación

- [x] Con `TotalDays = 28` (`Summer 1`), `EscenaDeterministaTests` y `ObservadorJuego` producen estación `verano`/`summer` día `1`, alineada con el `ScheduleKey` de Stardew Valley.
- [x] En interiores a las `22:30` y en `NightHold` (`2550`), `LuzAmbiental` y `GeneradorEscena` no narran amanecer ni luz diurna plena, y `Energia` desciende a `media`/`baja` en horario nocturno.
- [x] Cero literales en español filtrados cuando `TextosMotor` opera en `en` (`paso.Tipo`, `FormatearTiempo`, `GestorPortafolio`), verificado por pruebas en `CorazonPelican.Tests`.
- [x] Una estancia prolongada en `Forest` con `Weeds`/`Stone` alrededor no multiplica entradas idénticas por objeto en `Diario`.
- [x] `dotnet build`, `dotnet test` y `python3 -m pytest -q` al 100 % sin regresiones en escenas doradas (`EscenasDoradas`).
