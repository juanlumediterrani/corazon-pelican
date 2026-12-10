# Receta de los minimodelos visuales de Leah

> **Estado:** v1 implementada y entrenada (2026-12-10): ver [informe](verifications/2026-12-10-minimodelos-leah-v1.md). Código en `taller/minimodelos/` y `tools/capturaescenas/`.
> **Distribución:** los pesos y los datos son de **uso personal** y no se publican. El repositorio publica la **receta**: código, configuración y manifiesto de fuentes con sus hashes. Una build distribuible lleva un **placeholder** (ver §8).
> **Antecedente:** *Forja de Pixeles* (`Archivo/Forja de Pixeles`): micro-U-Net de difusión en espacio de píxeles RGBA, condicionada por clase, entrenada desde cero en una RTX 3060 y exportada a ONNX. Funcionó para armas de 16×16 y humanoides de 16×32: siluetas legibles en unas 150 épocas y menos de 2 MB de pesos. Pero dejaba **ruido de color y píxeles sueltos**, y su condicionamiento se limitaba a una etiqueta de clase.

## 1. Qué tienen que producir

| Modelo | Salida | Tamaño nativo | Se usa en |
|---|---|---|---|
| **Pintor** | contenido del lienzo de un cuadro (sin marco) | `boceto` 24×24 · `cuadro_pequeno` 12×16 · `cuadro_mediano` 28×24 | `cerrar` un cuadro (ADR-0009), vía `GeneradorImagen` |
| **Tallista** | siguiente etapa de una escultura a partir de la anterior | celda de 40×40 | `TallaMesa`, al confirmar una etapa (ADR-0007) |

El marco, la composición en el sprite de `Data/Furniture` y la vista ×4 siguen a cargo de `taller/asset.py`. El modelo solo pinta el interior **a tamaño nativo**: sin reducción ni reescalado.

Todos los tamaños son múltiplos de 4. Así una U-Net totalmente convolucional con dos bajadas (÷4) sirve para todos sin rellenos.

## 2. Decisión central: difusión discreta sobre la paleta

En lugar de regresión RGBA continua (Forja), cada píxel es un **token de paleta**: los 32 colores de `taller/paleta.py::PALETA_VANILLA` más `transparente` (33 clases).

- **Entrenamiento:** difusión discreta de estado absorbente (D3PM con máscara, al estilo MaskGIT). Se enmascara al azar una fracción de píxeles según un horario coseno y la red predice el token original de cada píxel enmascarado con `CrossEntropy`.
- **Muestreo:** se parte de todo enmascarado y, en 8–12 pasos, se fijan los tokens más seguros (orden por confianza, con temperatura). El resultado es determinista para una semilla dada, que es lo que espera `GeneradorImagen(semilla=…)`.
- **Ventajas frente a Forja:**
  - Desaparecen los colores intermedios y las semitransparencias: la salida está en paleta por construcción, sin cuantizar después.
  - El *inpainting* es nativo: basta con dejar fijos los tokens que no se tocan. Con eso, la talla por pasadas no altera nada fuera de la máscara, por construcción.
  - Muestrear es barato: 8–12 pases de la red frente a 25–50 pasos DDIM.
- **Referencia:** se mantiene la difusión continua de Forja como **línea base B** del ensayo, para medir si el cambio compensa.

## 3. Arquitectura

Partimos de `HumanoidUNet16x32` de Forja (bloques residuales con GroupNorm y SiLU, atención en los niveles bajos, `Upsample(nearest)` + `Conv2d`, sin `ConvTranspose2d`) y cambiamos la entrada, la salida y el condicionamiento.

- **Entrada:** embedding de token (34 = 33 colores + `[MASK]`, dimensión 48) por píxel.
  - **Tallista**, canales añadidos: tokens de la etapa previa (embedding aparte), máscara editable (1 canal) y posición de la mesa.
- **Cuerpo:** canales (48, 96, 192), dos bloques por nivel y atención a ÷2 y ÷4. Unos 3–5 M de parámetros, pocos MB en ONNX.
- **Salida:** logits de 33 clases por píxel.
- **Condicionamiento** (§4): suma de embeddings más FiLM en cada bloque, como el `cond_proj` de Forja. Se entrena con *dropout* del 10 % para poder usar *classifier-free guidance* (escala 1,5–3).
- **Tamaño variable:** se entrena por cubos de tamaño (24×24, 12×16, 28×24 y 40×40) con el formato como embedding. Un solo pintor cubre los tres formatos de cuadro.

## 4. Condicionamiento: una ficha cerrada, no texto libre

Un codificador de texto (CLIP o similar) es pesado y pide muchos datos. Siguiendo el principio del proyecto «pensar en prosa, decidir en léxico» (P-11), la mente traduce la `decision` en prosa a una **ficha visual de vocabulario cerrado**, validada con JSON Schema. El modelo solo ve la ficha.

```json
{
  "formato": "cuadro_mediano",
  "tema": "paisaje",
  "elementos": ["agua", "pasarela", "arbol"],
  "momento": "atardecer",
  "estacion": "otono",
  "colores": ["azul_lago", "ocre_madera", "gris_niebla"],
  "horizonte": "medio",
  "foco": "izquierda",
  "boceto": [[12, 12, 7, 7, 7, 7], [12, 4, 4, 4, 30, 30], "…"]
}
```

| Campo | Vocabulario (borrador) |
|---|---|
| `tema` | paisaje, marina, bodegón, retrato, flora, fauna, edificio, abstracto |
| `elementos` (multi-hot, ≤ 4) | ~48 términos: agua, mar, lago, río, árbol, bosque, montaña, cielo, sol, luna, estrellas, nube, lluvia, nieve, flor, campo, hierba, roca, casa, pasarela, muelle, barco, pez, pájaro, persona, fruta, jarrón, mesa… |
| `momento` | mañana, mediodía, atardecer, noche |
| `estacion` | primavera, verano, otoño, invierno |
| `colores` (≤ 3) | nombres de `PALETA_VANILLA` |
| `horizonte` / `foco` | alto, medio, bajo, ninguno / izquierda, centro, derecha |
| `boceto` (opcional) | rejilla gruesa de índices de paleta (aprox. lienzo ÷4) |

**Enlace con el proceso por fases (ADR-0009):** en cada `trabajar`, los estudios de Leah pueden producir la rejilla gruesa `boceto` mediante la vía «rejilla directa» del taller, la del LLM. Al `cerrar`, el pintor la recibe como canal extra, con sus propios tokens a resolución reducida que se amplían con `nearest`, y la detalla. Así lo estudiado durante días condiciona de verdad el cuadro final.

Prompt-to-ficha: llamada aparte de la mente con esquema estricto, con un diccionario de palabras clave como respaldo (ver §10).

## 5. Datos (uso personal)

Todo pasa por un **manifiesto** `taller/minimodelos/datos/manifiesto.jsonl`, que sí se versiona:
- `fuente`, `licencia` / `uso`, `sha256` del original, el recorte y la transformación aplicada;
- la ficha, con su procedencia (`auto`, `llm` o `revisada`).

Las imágenes viven fuera del repositorio (`~/…/corazon-datos/`, en `.gitignore`).

### 5.1 Pintor

1. **Cuadros vanilla** (`TileSheets/furniture`): unas 40–60 piezas. Ficha revisada a mano. Son el conjunto de **estilo** y la referencia de evaluación.
2. **Escenas del propio juego**: la mayor fuente de volumen.
   - Capturas en una partida DEV aislada (`CorazonDev_*`): ubicaciones × estaciones × horas (decisión en §10).
   - Recortes de proporción 3:4, 7:6 y 1:1, reducidos con `box` al tamaño nativo y cuantizados con `taller.asset`.
   - Etiquetado **automático** desde la ubicación (lago, playa, bosque, pueblo…), la estación y la hora.
   - Objetivo: 5.000–20.000 muestras.
3. **Pixel art CC0 / OpenGameArt** de paisajes y bodegones: variedad fuera del estilo vanilla. Va con su licencia en el manifiesto.
4. **Etiquetado asistido:** un LLM con visión propone la ficha de lo que no sea automático. Se revisa a mano una muestra del 10 %.

**Control de calidad:** se descarta toda muestra cuya cuantización a `PALETA_VANILLA` supere un error ΔE medio umbral, o que tenga más de un X % de píxeles aislados. El objetivo es que el modelo aprenda pixel art limpio, no reducciones sucias.

**Aumentos pixel-safe** (heredados de Forja FDP-003):
- espejo horizontal (nunca vertical);
- desplazamiento del recorte de ±1–2 píxeles;
- **reasignación estacional de paleta** dentro de grupos (`taller.paleta.grupo`): verde → ocre para otoño y → blanco/gris para invierno; actualiza `estacion` en la ficha.

Prohibido interpolar o rotar en ángulos libres.

### 5.2 Tallista

Pares **sintéticos** de etapas, generados desde siluetas:
- **Siluetas fuente:** objetos, peces, cultivos, muebles y artefactos de las hojas del juego (16–32 px), centrados en la celda de 40×40. También las tres siluetas originales de `taller/esculturas.py`.
- **Recoloreado** a la paleta de madera de las tallas actuales, con sombreado por la luz de la mesa.
- **Etapas:**
  - `bloque`: casco convexo o caja de la silueta;
  - `desbaste`: interpolación morfológica del 50 % entre el casco y la silueta;
  - `acabado`: la silueta con detalle.
- **Máscara editable:** la diferencia entre etapas dilatada 1 píxel.
- **Motivo:** la clase de la silueta. Esto amplía el catálogo `ola`/`hoja`/`arco` a decenas de motivos (pez, pájaro, concha, gato, luna, seta…) y desbloquea los motivos del cuaderno que ADR-0007 deja para después.

## 6. Entrenamiento

- **Hardware:** RTX 3060 de 12 GB, la de Forja. Un pintor de unos 4 M de parámetros con 10–20 k muestras de ≤ 28×24 debería entrenar en **minutos u horas**, no en días.
- **Configuración inicial:**
  - AdamW, lr 3e-4 con coseno a 1e-5, weight decay 1e-4;
  - batch 256, EMA 0,999;
  - 150–300 épocas;
  - semilla fija y `metrics.jsonl` por época.
- **Muestras de control** cada N épocas: una rejilla fija de fichas × semillas, a ×4 junto a un cuadro vanilla.
- **Reproducibilidad:** `receta.yaml` con hashes del manifiesto, versión del código y configuración. Re-entrenar desde la receta debe dar métricas equivalentes.

## 7. Evaluación (decide si se activa)

| Métrica | Pintor | Tallista |
|---|---|---|
| Paleta válida | 100 % (por construcción) | 100 % |
| Píxeles aislados (ruido) | ≤ el de los cuadros vanilla | ≤ el del atlas actual |
| Fidelidad a la ficha | precisión de un clasificador pequeño, entrenado aparte con las mismas fichas, sobre muestras generadas (CAS) | IoU de la silueta con la etapa objetivo |
| Cambios fuera de máscara | — | 0 (por construcción) |
| Diversidad | distancia de Hamming media entre semillas para la misma ficha | — |
| Lectura | revisión a ciegas a ×4 junto a cuadros vanilla (criterio de CP-013) | lectura del motivo a escala nativa |
| Coste | latencia en CPU por muestra (objetivo < 200 ms) y tamaño ONNX | ídem |

La **línea base B** (difusión continua de Forja con la misma ficha) pasa por las mismas métricas.

## 8. Integración y placeholder

- Exportar a **ONNX** (opset 17), con un test de paridad contra PyTorch como en Forja FDP-007. La inferencia solo usa `onnxruntime` + `numpy` + `pillow`.
- `taller/generador.py`: nuevo `GeneradorMinimodelo` como primer eslabón de la cadena. Si no existen los pesos configurados (`taller.minimodelo.ruta_pesos`), **se salta en silencio** y la cadena sigue: SVG → rejilla → boceto.
- La talla consulta el tallista solo para motivos fuera del catálogo. El atlas actual sigue siendo el respaldo.
- **Placeholder distribuible:** ninguna build pública lleva pesos entrenados con assets del juego. Si algún día se quiere distribuir un generador, se entrena la misma receta **solo con la fuente CC0 (§5.1.3)** y se publica ese peso como placeholder. Si no, la build usa la cadena actual.
- Ni `.onnx`, ni `.pt`, ni datos van en el repositorio (`.gitignore`), igual que `*.xnb` según AGENTS.md.

## 9. Orden del ensayo

1. Herramientas de datos: extractor de cuadros vanilla, capturador de escenas en DEV, manifiesto y control de calidad.
2. Pintor discreto con ficha sin `boceto` → evaluación §7 frente a la línea base B.
3. Añadir el canal `boceto` y conectarlo con los estudios de ADR-0009.
4. Tallista con pares sintéticos.
5. ONNX, `GeneradorMinimodelo` y prueba en partida DEV 🎮.
6. Informe en `docs/verifications/` y ADR de activación.

## 10. Decisiones (2026-12-10)

- **Paleta:** se queda en los 32 colores de `PALETA_VANILLA`. Las escenas que pierdan demasiado al cuantizar se descartan en el control de calidad (§5.1), con umbral ΔE 30 tras calibrar con capturas reales; no se amplía la paleta.
- **Origen de las escenas:** **captura en la partida DEV** (`CorazonDev_*`), con un comando que solo existe en la build de desarrollo:
  - recorre lugares de exterior × estación × momento (unas 640 capturas);
  - oculta granjero e interfaz;
  - usa la captura de mapa completo del juego;
  - etiqueta cada recorte con los parámetros de la captura.

  Requiere 🎮 autorizado, una vez o cada vez que se regeneren los datos. La captura en vivo es la única que incluye árboles, agua, luz y clima, que es lo que define un paisaje. El renderizado offline de `Content/Maps` queda solo como complemento opcional para interiores y bodegones.
- **Origen de la ficha visual:** **llamada aparte** dentro de `elaborar_obra_visual`, antes de generar:
  - prompt corto con la decisión y las últimas instrucciones de estudio, y esquema estricto todo enumerado;
  - cuenta contra el presupuesto `puede_llamar`, como la autocrítica;
  - la ficha queda guardada con la obra para poder regenerar y auditar.

  Respaldo si falla o no queda presupuesto: un **diccionario de palabras clave** español/inglés y, en último término, la estación y la hora del pulso. Así la ficha **no entra en el contrato motor ↔ mente** (ni `respuesta.schema.json` ni ADR-0005).
