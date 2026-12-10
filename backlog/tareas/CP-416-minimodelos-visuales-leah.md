---
id: CP-416
titulo: Minimodelos visuales para Leah · pintura y talla por pasadas sobre la interfaz de etapas
estado: en-curso
fecha: 2026-12-10
prioridad: P2
hito: F4
depende_de: [CP-415, CP-013, CP-412]
tipo: analysis
complejidad: alta
duracion_min: 600
sensibilidad: public
---

## Objetivo

Dar a Leah un generador propio, pequeño y local para pintura y escultura que sustituya al SVG/rejilla como generador principal, enchufado sobre la `instruccion_visual` y el `contexto_etapa` que define [`CP-415`](CP-415-obra-como-proceso-por-fases.md). Agrupa el ensayo de talla por pasadas de [`CP-412`](CP-412-escultura-modelo.md) y la vía 1 pendiente de [`CP-013`](CP-013-spike-taller-32px.md).

## Por qué después de CP-415

- CP-415 fija qué recibe el generador en cada etapa (instrucción, sprite previo, máscara, paleta, formato). Ese contrato es justo lo que define los pares de entrenamiento.
- El proceso por fases funciona ya con los respaldos actuales; el minimodelo mejora la calidad, no desbloquea el ciclo.
- Las sesiones de Leah con CP-415 generan instrucciones reales que sirven como prompts de evaluación.

## Receta (2026-12-10)

Diseño en [`docs/receta-minimodelos.md`](../../docs/receta-minimodelos.md). Decisiones del usuario:

- Pesos y datos de **uso personal**, no se distribuyen; el repositorio publica la **receta** (código, configuración, manifiesto con hashes). Build distribuible: placeholder (pesos entrenados solo con fuentes CC0, o la cadena actual).
- Punto de partida: la micro-U-Net de *Forja de Pixeles*, a tamaño nativo de 16–40 px. Se reemplaza la regresión RGBA por **difusión discreta sobre los tokens de `PALETA_VANILLA`** y la etiqueta de clase por una **ficha visual de vocabulario cerrado**.

## Ensayo

- [x] **Datos con procedencia:** manifiesto por fichero (fuente, uso, sha256, ficha). Vanilla y escenas del juego están permitidos para entrenamiento personal; los pesos que salgan de ellos no se distribuyen con el mod.
- [x] **Pintura:** comparar (a) el pintor discreto de la receta, (b) la línea base B, difusión continua al estilo de Forja con la misma ficha, y (c) el respaldo actual. Todo pasa por `taller/asset.py`.
- [x] **Talla:** modelo condicionado por sprite previo + máscara editable + instrucción (pares `bloque→desbaste→acabado`), como en ADR-0007; medir cambios fuera de máscara y continuidad de silueta a 40 × 40.
- [x] **Métricas:** (la revisión a ciegas sigue pendiente) legibilidad a escala ×4 junto a un cuadro vanilla (revisión a ciegas), fidelidad a la instrucción, latencia CPU/GPU, tamaño de pesos y coste.
- [x] **Integración:** (desactivada por defecto; falta pasar el boceto de los estudios) implementación de `GeneradorImagen` con revisión fijada; caída o timeout deja la etapa como boceto, nunca bloquea a Leah.
- [x] Informe en [`docs/verifications/2026-12-10-minimodelos-leah-v1.md`](../../docs/verifications/2026-12-10-minimodelos-leah-v1.md).
- [ ] Decisión (ADR nuevo o enmienda de ADR-0007/0009) antes de activarlo por defecto.

## Resultado v1 (2026-12-10)

- **Tallista v1:** utilizable para motivos del catálogo sintético (111 motivos).
- **Pintor v1:** respeta paleta y ambiente, pero sin boceto no compone sujetos, porque los datos son vistas cenitales del mapa. Con boceto conserva la composición. No se activa por defecto.
- **Pintor v2 (mismo día):**
  - dioramas frontales sintéticos y boceto desde la ficha, conectado al generador;
  - ya compone cuadros reconocibles con cielo, horizonte y sujeto (anexo del informe);
  - desactivado hasta que el usuario decida.
- **Siguiente:**
  - decidir si se activa el pintor v2;
  - integrar el tallista en `TallaMesa`;
  - métrica de fidelidad (CAS) y revisión a ciegas;
  - que el boceto respete `colores`.

## Fuera de alcance

- Distribuir pesos entrenados con assets propietarios del juego.
- Generación de muebles colocables (`CP-015`).
