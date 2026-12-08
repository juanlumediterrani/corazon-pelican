---
id: CP-414
titulo: Continuación y cupo de obras literarias, separación de autocrítica y rotación de escultura en mesa
estado: hecha
fecha: 2026-12-08
prioridad: P1
hito: F4
depende_de: [CP-410, CP-411, CP-217]
tipo: code-heavy
complejidad: media
duracion_min: 180
sensibilidad: public
reglas: [R-10, R-15]
---

## Objetivo

Corregir el ciclo de creación literaria de Elliott y la continuidad de la escultura de Leah en su mesa: evitar duplicados masivos en el portafolio, permitir retomar obras `en_curso`, separar la autocrítica editorial de la sinopsis visible y permitir completar/archivar esculturas terminadas para abrir nuevas piezas.

## Diagnóstico (evidencia AWS 2026-12-08)

1. **40 obras en 4 días y clones repetidos en Elliott:**
   - El portafolio contiene `40` obras, **todas `apunte`** (`120g`), `0` poemas y `0` manuscritos.
   - Hay **8** entradas tituladas `"Primavera en la playa"`, **3** `"Spring's Turning Point"` y **2** `"Spring's Turning Point and Summer's Whisper"`.
   - No existe un campo o ruta para actualizar/terminar una obra ya `en_curso`: cada propuesta válida en `GestorPortafolio.AplicarPropuesta` crea un `obra_id` nuevo (`elliott-0001..0040`).
2. **Obras huérfanas en `en_curso`:** `mente/cliente_motor.py:748` comprueba `and "intentos" not in obra`. Cuando el LLM devuelve `"intentos": 0`, se salta `elaborar_obra_texto` y las obras `elliott-0001` y `elliott-0004` quedan permanentemente en `en_curso`. Además, el modelo intentó responder `obra/decision: 'continuar'` (`7` rechazos locales) al no tener mecanismo para continuar un borrador.
3. **Sobreescritura de `decision.nota` con la meta-autocrítica:** `mente/obras_texto.py:284` hace `decision_final = {**decision, "nota": nota}`, reemplazando la sinopsis creativa original (*"Escribir mientras la luz natural ilumina las páginas"*) por la nota de evaluación (*"El texto refleja fielmente mi voz y mi oficio..."*), que luego acaba expuesta en Discord y en el portafolio.
4. **Escultura en mesa atascada tras `etapa == 2` (`TallaMesa.cs:32`):** en Leah, `talla-ep-685` (`hoja`, `acabado`, `ultimo_dia: 25`) bloquea para siempre `opciones_talla` (`[]`), sin ruta para archivar la pieza terminada ni empezar una nueva escultura en días posteriores. Además, `hechos.pieza_en_mesa` expone el ID interno `talla-ep-685` que Leah acaba memorizando literalmente (`rec-99`).
5. **Desfase con el taller visual de Leah:** aunque el taller de pintura (`CP-401..406`) está en Fase 2/dormido, el motor sigue enviando `formatos_obra: ["boceto", "cuadro_pequeno", "cuadro_mediano"]` en los pulsos de Leah, induciendo intentos fallidos de `dibujar nueva` en bucle.

## Alcance

- **Continuación de obra existente (`obra_id` opcional en propuesta):**
  - Ampliar `schemas/respuesta.schema.json`, `ObraPropuesta` (`CorazonPelican.Core/Contrato/Respuesta.cs`) y `GestorPortafolio.AplicarPropuesta` para aceptar opcionalmente `obra_id` de una obra `en_curso` y actualizarla/terminarla sin duplicar entradas.
  - En `mente/cliente_motor.py:748`, ejecutar `elaborar_obra_texto` siempre que la obra no haya completado revisión (`intentos <= 0` o falta de texto/revisión) y no sea `descartada`.
- **Cupo y variedad de portafolio:**
  - Añadir límite diario en `GestorPortafolio` (p. ej. máx. `1–2` obras nuevas por día de juego, evitando títulos duplicados respecto a obras activas o recién terminadas) y fomentar en `ensamblador.py` el progreso hacia `poema` (`240g`) y `manuscrito` (`420g`) en varias sesiones en vez de spamear `apunte`.
  - Registrar `creado_en` (`TiempoJuego`) en `ObraPortafolio` y `Obra` (`schemas/obra.schema.json`).
- **Separar `autocritica` de `decision.nota`:**
  - Introducir el campo opcional `autocritica` en `Obra` (`schemas/obra.schema.json` y DTOs) para guardar la evaluación del taller de texto/visual, conservando intacta `decision.nota` como nota o intención artística legible.
- **Rotación de `TallaMesa`:**
  - Cuando `pieza.Etapa == 2` (`acabado`) y ha pasado al menos 1 día de exhibición (`dia > pieza.UltimoDia`), ofrecer en `SesionTalla.Opciones` archivar/recoger la pieza terminada (moviéndola a `EsculturasTerminadas` / portafolio de esculturas y liberando la mesa para un nuevo motivo) o mantenerla expuesta.
  - Retirar el ID crudo `talla-ep-NNN` del texto visible en `hechos.pieza_en_mesa` (o sustituirlo por motivo + etapa legibles) y filtrar `formatos_obra` en Leah si no hay generador visual activo en el perfil/configuración.
- **Write-back obligatorio:** actualizar `schemas/obra.schema.json`, `schemas/respuesta.schema.json`, `ADR-0005` y `ADR-0007` al implementar.

## Criterios de aceptación

- [x] `ObraTextoTests` (C#) y `test_obras_texto.py` / `test_contrato.py` (Python): continuar una obra `en_curso` vía `obra_id` la actualiza y pasa a `terminada` sin crear un segundo `obra_id`; proponer más obras del cupo diario o con título duplicado activo se rechaza limpiamente.
- [x] `elaborar_obra_texto` no sobreescribe `decision.nota` y guarda su evaluación en `autocritica`; una propuesta con `"intentos": 0` pasa igualmente por revisión.
- [x] `TallaMesaTests` (C#): tras completar `etapa == 2` y avanzar de día, Leah puede archivar la talla terminada y empezar una nueva escultura (`ola`, `hoja`, `arco`) en la mesa sin bloquearse indefinidamente.
- [x] `dotnet build`, `dotnet test` y `python3 -m pytest -q` pasan al 100 % sin romper esquemas.
