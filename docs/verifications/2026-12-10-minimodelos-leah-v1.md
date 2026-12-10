# Minimodelos de Leah v1: datos, entrenamiento y evaluación (CP-416)

- **Fecha:** 2026-12-10
- **Rama:** `feat/minimodelos-leah` (sobre `docs/obra-como-proceso`, PR #6)
- **Receta:** [`docs/receta-minimodelos.md`](../receta-minimodelos.md)
- **Uso:** personal. Pesos, capturas y datos viven en `~/.local/share/corazon-pelican/minimodelos/` y no se versionan ni se distribuyen.

## Resumen

| Pieza | Estado |
|---|---|
| Difusión discreta sobre tokens de paleta (pintor y tallista), ONNX e inferencia sin torch | ✅ |
| Captura de escenas en partida DEV (mod de desarrollo aislado) | ✅ 184 mapas, 0 fallos |
| Pares sintéticos del tallista | ✅ 111 motivos, 1965 pares |
| **Tallista v1** | ✅ **utilizable**: reproduce bloque → desbaste → acabado de motivos del catálogo |
| **Pintor v1** | ⚠️ **no apto como generador principal sin boceto**: respeta paleta y ambiente, pero sin boceto no compone sujetos |
| Ficha visual (llamada aparte + diccionario) y `GeneradorMinimodelo` | ✅ integrado, **desactivado** salvo que existan pesos en la ruta configurada |

## Datos

- **Cuadros vanilla:** 30 de 98 piezas `painting` de `Data/Furniture` (18 medianos, 10 pequeños y 2 bocetos), con ficha revisada a ojo. Solo se usan para evaluar (`eval_estilo`).
- **Escenas:**
  - Captura con `tools/capturaescenas`: 16 lugares de exterior × estaciones × 4 momentos, clima soleado, sobre una copia del slot `CorazonDev`. La copia no se guarda y se carga con una carpeta de mods aislada.
  - Resultado: 184 mapas completos a 1 px de juego (186 MB) en ~4 min. Los 81 omitidos son interiores, o desierto e isla fuera de verano.
  - Correcciones necesarias en vivo:
    - sin pausa al perder el foco;
    - fundido a negro forzado tras `warpFarmer`, como hace el propio juego al despertar;
    - reintento del warp si se pierde la petición.
- **Recortes:**
  - Ventanas de 10–20 casillas (escalas 6, 8 y 10), reducción `box`, cuantización a los 32 colores y QC.
  - **El umbral ΔE de cuantización se subió de 12 a 30.** La paleta sale de cuadros y retratos y no cubre bien los colores de escena: la mediana diurna es ΔE ≈ 22. A ojo, el recorte cuantizado se lee como un cuadro con la paleta de Leah, con verdes y azules más apagados.
  - Resultado: 21.794 muestras (14.082 pequeños, 4.160 bocetos y 3.552 medianos), 4.047 de ellas nocturnas.
- **Tallista:** siluetas de `springobjects` y `furniture` recoloreadas a madera con etapas sintéticas. Los nombres de motivo salen del ID del objeto y no están contrastados con `Data/Objects`.

## Entrenamiento (RTX 3060 12 GB, AMP)

| Corrida | Épocas | Tiempo | Validación | Aislados generados / datos |
|---|---|---|---|---|
| tallista-v1 | 150 | 8,5 min | mejor en época 46: pérdida 0,19, acierto 92,8 %; después sobreajusta | 4,7 % / 3,5 % |
| pintor-v1 | 120 | 22 min | pérdida 1,05, acierto 63 % (tarea ambigua por naturaleza) | 4,2 % / 11,2 % |
| línea base B (continua) | 60 | 13 min | MSE ε 0,065 | 19,0 % / 11,2 % |

**Discreto frente a continuo:** con la misma red, la misma ficha y los mismos datos, la línea base B deja un 19 % de píxeles aislados, frente al 4 % del discreto. Es el ruido de color que tenía *Forja*. El cambio a tokens compensa.

## Evaluación del pintor (`python -m taller.minimodelos.evaluar`)

30 fichas de los cuadros vanilla × 4 semillas, en CPU:

| Muestreo | Paleta válida | Aislados | Diversidad (Hamming) | Adherencia de color | Latencia |
|---|---|---|---|---|---|
| Cuadros vanilla (referencia) | — | 5,7 % | — | 81 % | — |
| T 1,0 · CFG 2,0 (por defecto) | 100 % | 4,6 % | 0,45 | 53 % | 73 ms |
| T 1,0 · CFG 1,0 | 100 % | 3,3 % | 0,47 | 55 % | 46 ms |
| T 1,4 · CFG 1,5 | 100 % | 6,3 % | 0,53 | 53 % | 71 ms |
| T 2,0 · CFG 1,5 | 100 % | 12,9 % | 0,67 | 47 % | 71 ms |

**Con boceto** (rejilla ÷4 sacada del propio cuadro vanilla, como la que producirían los estudios de Leah; T 1,0 · CFG 1,5):
- 5,5 % de píxeles aislados y 53 % de coincidencia exacta de píxel con el original.
- Se conservan la composición y el sujeto: barco, silueta de castillo, sol poniente, colina.

**Lectura a ojo (×4 junto al cuadro vanilla):**
- **Sin boceto:** manchas con la paleta y el ambiente pedidos (otoño ocre, noche granate, mar turquesa), pero sin sujeto ni composición de cuadro.
- **Con boceto:** la composición se sostiene; el detalle sigue pareciendo textura de mapa (madera, tejas, hierba).

**Causa:** las capturas son el mapa en vista cenital, mientras que los cuadros son vistas frontales con sujeto, cielo y horizonte. El campo `horizonte` de la ficha apenas tiene señal en estos datos.

## Tallista ONNX

- 12,8 MB y 144 ms por etapa en CPU.
- La rejilla de control a época 150 reproduce las tres etapas de los motivos de validación.
- Se exporta el checkpoint de la época 46, el de mejor validación.

## Decisiones y siguientes pasos

1. **No activar el pintor por defecto.** `GeneradorMinimodelo` busca `<dir_datos>/pintor.onnx` o `CORAZON_MINIMODELO_PINTOR`. Los pesos exportados están en `<dir_datos>/onnx/`, así que la cadena actual (rejilla → boceto) sigue mandando.
2. **Pintor v2:**
   - **Condicionar siempre con boceto:** conectar la rejilla de los estudios (ADR-0009) con el canal `boceto` en `GeneradorMinimodelo`; hoy no se pasa.
   - **Añadir vistas frontales:** dioramas compuestos desde los tilesheets (cielo + horizonte + sujetos de `springobjects` y `furniture`), CC0, o capturas de eventos y cinemáticas.
3. **Tallista:** integrar en `TallaMesa` para motivos fuera del catálogo `ola`/`hoja`/`arco` (ADR-0007).
4. Tamaño ONNX 12,8 MB en fp32: cuantizar a fp16 si importa.
