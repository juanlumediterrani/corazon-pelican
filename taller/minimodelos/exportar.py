"""Exporta un checkpoint del pintor o del tallista a ONNX (opset 17) con su ``meta.json`` (receta §8).

Un solo ONNX con ejes dinámicos de lote, alto y ancho (la red es totalmente convolucional). Tras
exportar se comprueba la paridad PyTorch ↔ onnxruntime (``atol`` 1e-4) en **todos** los tamaños
del modo; si falla en alguno, se cae a un ONNX por tamaño (``<modo>_<H>x<W>.onnx``).

Uso::

    python -m taller.minimodelos.exportar \\
        --checkpoint ~/.local/share/corazon-pelican/minimodelos/corridas/humo-pintor/best.pt \\
        --salida ~/.local/share/corazon-pelican/minimodelos/onnx

Escribe ``<salida>/<modo>.onnx`` y ``<salida>/<modo>.meta.json`` (que ``MuestreadorOnnx`` encuentra
solo). La línea base B (``continua``) no se exporta: es solo de comparación.
"""
from __future__ import annotations

import argparse
import json
import time
import warnings
from pathlib import Path
from typing import Any

import numpy as np
import torch

from .comun import LADO_TALLA, N_TOKENS_ENTRADA, TAMANOS_PINTOR, dir_datos
from .ficha import VERSION_VOCABULARIO, tamanos_vocabulario
from .inferencia import ESCALA_CFG_DEFECTO, PASOS_DEFECTO, TEMPERATURA_DEFECTO, entradas_red, sha256_fichero
from .modelo import EnvoltorioOnnx, UNetTokens, cargar_checkpoint, contar_parametros

OPSET = 17
ATOL = 1e-4


def tamanos_modo(modo: str) -> list[tuple[int, int]]:
    """``(H, W)`` de los formatos de un modo."""
    if modo == "tallista":
        return [(LADO_TALLA, LADO_TALLA)]
    return [(alto, ancho) for ancho, alto in TAMANOS_PINTOR.values()]


def entradas_ejemplo(modo: str, n: int, alto: int, ancho: int, semilla: int = 0) -> tuple[torch.Tensor, ...]:
    """Entradas aleatorias válidas en el orden de ``entradas_red(modo)``."""
    g = torch.Generator().manual_seed(semilla)
    voc = tamanos_vocabulario()

    def ent(maximo: int, *forma: int) -> torch.Tensor:
        return torch.randint(0, maximo, forma, generator=g, dtype=torch.long)

    out: dict[str, torch.Tensor] = {"tokens": ent(N_TOKENS_ENTRADA, n, alto, ancho), "t": torch.rand(n, generator=g)}
    if modo == "tallista":
        out.update(
            formato=ent(voc["formato"], n), motivo=ent(8, n), etapa=ent(4, n),
            previo=ent(N_TOKENS_ENTRADA - 1, n, alto, ancho),
            mascara=(torch.rand(n, alto, ancho, generator=g) > 0.5).float(),
        )
    else:
        out.update({k: ent(voc[k], n) for k in ("tema", "momento", "estacion", "horizonte", "foco", "formato")})
        out["elementos"] = (torch.rand(n, voc["elementos"], generator=g) > 0.9).float()
        out["colores"] = (torch.rand(n, voc["colores"], generator=g) > 0.9).float()
        out["boceto"] = ent(N_TOKENS_ENTRADA, n, alto // 4, ancho // 4)
    return tuple(out[k] for k in entradas_red(modo))


def _exportar(red: UNetTokens, ruta: Path, alto: int, ancho: int, dinamico: bool) -> None:
    modo = red.modo
    nombres = list(entradas_red(modo))
    ejes: dict[str, dict[int, str]] = {"logits": {0: "N", 2: "H", 3: "W"}}
    for k in nombres:
        if k in ("tokens", "previo", "mascara"):
            ejes[k] = {0: "N", 1: "H", 2: "W"}
        elif k == "boceto":
            ejes[k] = {0: "N", 1: "H4", 2: "W4"}
        else:
            ejes[k] = {0: "N"}
    if not dinamico:
        ejes = {k: {0: "N"} for k in ejes}
    with warnings.catch_warnings():
        warnings.simplefilter("ignore")
        torch.onnx.export(
            EnvoltorioOnnx(red).eval(),
            entradas_ejemplo(modo, 2, alto, ancho),
            str(ruta),
            input_names=nombres,
            output_names=["logits"],
            dynamic_axes=ejes,
            opset_version=OPSET,
            dynamo=False,
            do_constant_folding=True,
        )


def paridad(red: UNetTokens, ruta: Path, tamanos: list[tuple[int, int]], atol: float = ATOL) -> dict[str, float]:
    """Máxima diferencia absoluta de logits PyTorch vs onnxruntime por tamaño (lanza si supera ``atol``)."""
    import onnxruntime as ort

    sesion = ort.InferenceSession(str(ruta), providers=["CPUExecutionProvider"])
    nombres = list(entradas_red(red.modo))
    red = red.cpu().eval()
    out = {}
    for alto, ancho in tamanos:
        ent = entradas_ejemplo(red.modo, 3, alto, ancho, semilla=alto * 100 + ancho)
        with torch.no_grad():
            ref = EnvoltorioOnnx(red)(*ent).numpy()
        got = sesion.run(["logits"], {k: v.numpy() for k, v in zip(nombres, ent)})[0]
        dif = float(np.abs(ref - got).max())
        out[f"{alto}x{ancho}"] = dif
        if got.shape != ref.shape or not np.allclose(ref, got, atol=atol, rtol=0):
            raise AssertionError(f"paridad ONNX fallida en {alto}x{ancho}: max|Δ|={dif:.3g}")
    return out


def latencia_cpu(ruta_onnx: Path, ruta_meta: Path, repeticiones: int = 5) -> dict[str, float]:
    """Milisegundos por muestra (mediana) con ``MuestreadorOnnx`` en CPU, por formato."""
    from .inferencia import MuestreadorOnnx

    m = MuestreadorOnnx(ruta_onnx, ruta_meta)
    out = {}
    if m.modo == "pintor":
        ficha = {"tema": "paisaje", "elementos": ["arbol", "sol"], "momento": "atardecer", "estacion": "otono",
                 "colores": [], "horizonte": "medio", "foco": "izquierda"}
        for formato in TAMANOS_PINTOR:
            m.pintar(ficha, formato, 0)
            tiempos = []
            for s in range(repeticiones):
                t0 = time.perf_counter()
                m.pintar(ficha, formato, s)
                tiempos.append((time.perf_counter() - t0) * 1000)
            out[formato] = float(np.median(tiempos))
    else:
        previo = np.full((LADO_TALLA, LADO_TALLA), 32, dtype=np.int64)
        mascara = np.ones_like(previo, dtype=bool)
        m.tallar(previo, mascara, {"etapa": "bloque"}, 0)
        tiempos = []
        for s in range(repeticiones):
            t0 = time.perf_counter()
            m.tallar(previo, mascara, {"etapa": "bloque"}, s)
            tiempos.append((time.perf_counter() - t0) * 1000)
        out["talla"] = float(np.median(tiempos))
    return out


def exportar(
    checkpoint: Path | None = None,
    salida: Path | None = None,
    *,
    red: UNetTokens | None = None,
    ck: dict[str, Any] | None = None,
    nombre: str | None = None,
    por_tamano: bool = False,
    medir: bool = True,
) -> dict[str, Any]:
    """Exporta y verifica; devuelve el contenido de ``meta.json``."""
    if red is None:
        red, ck = cargar_checkpoint(checkpoint, usar_ema=True)
    ck = ck or {}
    red = red.cpu().eval()
    if red.modo not in ("pintor", "tallista"):
        raise SystemExit(f"modo {red.modo} no exportable (la línea base B es solo de comparación)")
    salida = Path(salida) if salida is not None else dir_datos() / "onnx"
    salida.mkdir(parents=True, exist_ok=True)
    nombre = nombre or red.modo
    tamanos = tamanos_modo(red.modo)

    ficheros: dict[str, dict[str, Any]] = {}
    if not por_tamano:
        ruta = salida / f"{nombre}.onnx"
        alto, ancho = tamanos[-1]
        _exportar(red, ruta, alto, ancho, dinamico=True)
        try:
            ficheros[ruta.name] = {"tamanos": [list(t) for t in tamanos], "paridad": paridad(red, ruta, tamanos)}
        except AssertionError as e:
            print(f"[exportar] {e}: exporto un ONNX por tamaño")
            ruta.unlink(missing_ok=True)
            por_tamano = True
    if por_tamano:
        for alto, ancho in tamanos:
            ruta = salida / f"{nombre}_{alto}x{ancho}.onnx"
            _exportar(red, ruta, alto, ancho, dinamico=False)
            ficheros[ruta.name] = {"tamanos": [[alto, ancho]], "paridad": paridad(red, ruta, [(alto, ancho)])}
    for nombre_f, info in ficheros.items():
        ruta_f = salida / nombre_f
        info["sha256"] = sha256_fichero(ruta_f)
        info["bytes"] = ruta_f.stat().st_size

    meta: dict[str, Any] = {
        "modo": red.modo,
        "version_vocabulario": VERSION_VOCABULARIO,
        "opset": OPSET,
        "entradas": list(entradas_red(red.modo)),
        "salida": "logits (N, 33, H, W)",
        "ejes_dinamicos": not por_tamano,
        "tamanos": {"pintor": {k: list(v) for k, v in TAMANOS_PINTOR.items()}} if red.modo == "pintor" else {"talla": [LADO_TALLA, LADO_TALLA]},
        "pasos": int(ck.get("pasos_defecto", PASOS_DEFECTO)),
        "escala_cfg": float(ck.get("escala_cfg", ESCALA_CFG_DEFECTO)) if red.modo == "pintor" else 1.0,
        "temperatura": TEMPERATURA_DEFECTO,
        "motivos": list(ck.get("motivos") or []),
        "parametros": contar_parametros(red),
        "config_modelo": red.config.a_dict(),
        "checkpoint": {"ruta": str(checkpoint) if checkpoint else None, "epoca": ck.get("epoca"), "metricas": ck.get("metricas")},
        "ficheros": ficheros,
        "atol_paridad": ATOL,
    }
    if len(ficheros) == 1:
        meta["sha256"] = next(iter(ficheros.values()))["sha256"]
    for nombre_f in ficheros:
        (salida / (Path(nombre_f).stem + ".meta.json")).write_text(json.dumps(meta, indent=2, ensure_ascii=False), encoding="utf-8")
    if medir and not por_tamano:
        ruta = salida / f"{nombre}.onnx"
        meta["latencia_cpu_ms"] = latencia_cpu(ruta, salida / f"{nombre}.meta.json")
        (salida / f"{nombre}.meta.json").write_text(json.dumps(meta, indent=2, ensure_ascii=False), encoding="utf-8")
    return meta


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Exporta pintor/tallista a ONNX con test de paridad.")
    ap.add_argument("--checkpoint", type=Path, required=True)
    ap.add_argument("--salida", type=Path, default=dir_datos() / "onnx")
    ap.add_argument("--nombre", type=str, default=None)
    ap.add_argument("--por-tamano", action="store_true", help="un ONNX por tamaño en vez de ejes dinámicos")
    ap.add_argument("--sin-latencia", action="store_true")
    a = ap.parse_args(argv)
    meta = exportar(a.checkpoint, a.salida, nombre=a.nombre, por_tamano=a.por_tamano, medir=not a.sin_latencia)
    print(json.dumps({k: meta[k] for k in ("modo", "ficheros", "pasos", "escala_cfg") } | {"latencia_cpu_ms": meta.get("latencia_cpu_ms")}, indent=2, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
