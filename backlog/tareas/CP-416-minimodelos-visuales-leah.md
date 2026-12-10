---
id: CP-416
titulo: Minimodelos visuales para Leah · pintura y talla por pasadas sobre la interfaz de etapas
estado: pendiente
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

## Ensayo

- [ ] **Datos con procedencia:** dataset de piezas originales, CC0 o autorizadas, con licencia por fichero. Los assets vanilla se usan solo como referencia de paleta y como comparación en evaluación; unos pesos entrenados con ellos no se distribuyen con el mod.
- [ ] **Pintura:** comparar (a) LoRA pequeña sobre un modelo base con licencia compatible, (b) modelo de difusión diminuto entrenado a 32 × 32 en espacio de paleta, (c) respaldo actual. Todo pasa por `taller/asset.py`.
- [ ] **Talla:** modelo condicionado por sprite previo + máscara editable + instrucción (pares `bloque→desbaste→acabado`), como en ADR-0007; medir cambios fuera de máscara y continuidad de silueta a 40 × 40.
- [ ] **Métricas:** legibilidad a escala ×4 junto a un cuadro vanilla (revisión a ciegas), fidelidad a la instrucción, latencia CPU/GPU, tamaño de pesos y coste.
- [ ] **Integración:** implementación de `GeneradorImagen` con revisión fijada; caída o timeout deja la etapa como boceto, nunca bloquea a Leah.
- [ ] Informe en `docs/verifications/` y decisión (ADR nuevo o enmienda de ADR-0007/0009) antes de activarlo por defecto.

## Fuera de alcance

- Distribuir pesos entrenados con assets propietarios del juego.
- Generación de muebles colocables (`CP-015`).
