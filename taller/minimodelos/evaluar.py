"""Evaluación del pintor ONNX frente a los cuadros vanilla (receta §7).

Para cada ficha del conjunto ``eval_estilo`` genera varias semillas con cada configuración de
muestreo y mide: paleta válida, píxeles aislados (ruido), diversidad entre semillas (Hamming)
y adherencia de color (fracción de píxeles en los colores pedidos por la ficha, frente a la
misma fracción en el cuadro original). Escribe un JSON de métricas y una hoja de contacto ×4.

Solo numpy + onnxruntime + PIL::

    python -m taller.minimodelos.evaluar --onnx <dir_datos>/onnx/pintor.onnx --salida <dir>
"""
from __future__ import annotations

import argparse
import itertools
import json
import time
from pathlib import Path

import numpy as np
from PIL import Image

from taller.paleta import PALETA_VANILLA

from .comun import N_COLORES, dir_datos, tokens_a_rgba
from .datos import manifiesto
from .boceto import componer_boceto, moda_4x4
from .datos.calidad import fraccion_aislados
from .inferencia import MuestreadorOnnx

# ``boceto``: None (sin boceto), "ficha" (``componer_boceto`` desde la ficha, lo que usa el
# generador en el juego) u "oraculo" (moda 4×4 del propio cuadro vanilla: cota superior).
CONFIGURACIONES = {
    "sin_boceto": {"temperatura": 1.0, "escala_cfg": 2.0, "boceto": None},
    "boceto_ficha": {"temperatura": 1.0, "escala_cfg": 1.5, "boceto": "ficha"},
    "boceto_ficha_t1.4": {"temperatura": 1.4, "escala_cfg": 1.5, "boceto": "ficha"},
    "boceto_oraculo": {"temperatura": 1.0, "escala_cfg": 1.5, "boceto": "oraculo"},
}
_NOMBRES = [c.nombre for c in PALETA_VANILLA]


def adherencia_color(tokens: np.ndarray, colores: list[str]) -> float:
    """Fracción de píxeles opacos cuyo token es uno de los colores de la ficha."""
    if not colores:
        return float("nan")
    idx = [_NOMBRES.index(c) for c in colores if c in _NOMBRES]
    opacos = tokens < N_COLORES
    return float(np.isin(tokens[opacos], idx).mean()) if opacos.any() else 0.0


def hamming_medio(muestras: list[np.ndarray]) -> float:
    pares = list(itertools.combinations(muestras, 2))
    return float(np.mean([(a != b).mean() for a, b in pares])) if pares else 0.0


def evaluar(onnx: Path, salida: Path, semillas: int = 4) -> dict:
    muestreador = MuestreadorOnnx(onnx)
    referencia = [m for m in manifiesto.leer() if m.get("split") == "eval_estilo"]
    if not referencia:
        raise SystemExit("no hay muestras eval_estilo en el manifiesto")
    raiz = dir_datos()
    vanilla = {m["id"]: np.load(raiz / m["ruta_tokens"]) for m in referencia}
    informe: dict = {
        "onnx": str(onnx),
        "n_fichas": len(referencia),
        "semillas": semillas,
        "vanilla": {
            "aislados": float(np.mean([fraccion_aislados(t) for t in vanilla.values()])),
            "adherencia_color": float(np.nanmean([adherencia_color(vanilla[m["id"]], m["ficha"].get("colores", []))
                                                  for m in referencia])),
        },
        "configuraciones": {},
    }
    filas: dict[str, list[list[np.ndarray]]] = {}
    for nombre, cfg in CONFIGURACIONES.items():
        muestreador.meta["temperatura"] = cfg["temperatura"]
        aislados, diversidad, adherencia, latencias, fuera, iguales = [], [], [], [], 0, []
        filas[nombre] = []
        for m in referencia:
            ficha = {**m["ficha"], "formato": m["formato"]}
            generadas = []
            for s in range(semillas):
                if cfg["boceto"] == "ficha":
                    boceto = componer_boceto(ficha, m["formato"], s)
                elif cfg["boceto"] == "oraculo":
                    boceto = moda_4x4(vanilla[m["id"]])
                else:
                    boceto = None
                t0 = time.perf_counter()
                tok = muestreador.pintar(ficha, m["formato"], semilla=s, boceto=boceto, escala_cfg=cfg["escala_cfg"])
                latencias.append((time.perf_counter() - t0) * 1000)
                fuera += int((tok > N_COLORES).sum())
                generadas.append(tok)
                aislados.append(fraccion_aislados(tok))
                adherencia.append(adherencia_color(tok, ficha.get("colores", [])))
                iguales.append(float((tok == vanilla[m["id"]]).mean()))
            diversidad.append(hamming_medio(generadas))
            filas[nombre].append(generadas)
        informe["configuraciones"][nombre] = {
            **cfg,
            "paleta_valida": fuera == 0,
            "aislados": float(np.mean(aislados)),
            "diversidad_hamming": float(np.mean(diversidad)),
            "adherencia_color": float(np.nanmean(adherencia)),
            "coincidencia_vanilla": float(np.mean(iguales)),
            "latencia_ms_media": float(np.mean(latencias)),
        }
    salida.mkdir(parents=True, exist_ok=True)
    (salida / "metricas.json").write_text(json.dumps(informe, indent=2, ensure_ascii=False))
    for nombre in CONFIGURACIONES:
        _hoja(referencia, vanilla, filas[nombre]).save(salida / f"contacto_{nombre}.png")
    return informe


def _hoja(referencia, vanilla, filas, escala: int = 4, cols: int = 4) -> Image.Image:
    """Por ficha: el cuadro vanilla y ``cols - 1`` muestras; dos fichas por fila de hoja."""
    celda_w, celda_h = 28 * escala + 4, 24 * escala + 4
    por_fila = 2
    n = len(referencia)
    hoja = Image.new("RGBA", (por_fila * cols * celda_w + 12, ((n + 1) // por_fila) * celda_h), (38, 38, 38, 255))
    for i, m in enumerate(referencia):
        imgs = [vanilla[m["id"]]] + filas[i][: cols - 1]
        x0 = (i % por_fila) * (cols * celda_w + 12)
        y0 = (i // por_fila) * celda_h
        for j, tok in enumerate(imgs):
            im = Image.fromarray(tokens_a_rgba(tok))
            im = im.resize((im.width * escala, im.height * escala), Image.NEAREST)
            hoja.paste(im, (x0 + j * celda_w, y0), im)
    return hoja


def main(argv=None) -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--onnx", type=Path, default=dir_datos() / "onnx" / "pintor.onnx")
    ap.add_argument("--salida", type=Path, default=dir_datos() / "evaluacion" / "pintor")
    ap.add_argument("--semillas", type=int, default=4)
    args = ap.parse_args(argv)
    informe = evaluar(args.onnx, args.salida, args.semillas)
    print(json.dumps({"vanilla": informe["vanilla"], **informe["configuraciones"]}, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
