"""Manifiesto de muestras ``dir_datos()/manifiesto.jsonl`` (una línea JSON por muestra).

Claves: ``id, ruta_tokens`` (npy relativo a ``dir_datos()``), ``formato, ficha, fuente, uso``
(``personal``|``cc0``), ``sha256_origen, transformacion, procedencia_ficha``
(``auto``|``llm``|``revisada``), ``split`` (``train``|``val``|``eval_estilo``).
El cargador de entrenamiento lee ``ruta_tokens``, ``formato`` y ``ficha`` (y opcionalmente
``boceto``, ``previo``, ``mascara``).
"""
from __future__ import annotations

import argparse
import hashlib
import json
from collections import Counter
from pathlib import Path
from typing import Any, Iterable

import numpy as np

from ..comun import FORMATOS_ENTRENAMIENTO, dir_datos

USOS = ("personal", "cc0")
PROCEDENCIAS = ("auto", "llm", "revisada")
SPLITS = ("train", "val", "eval_estilo")
PORCENTAJE_VAL = 5
CLAVES = ("id", "ruta_tokens", "formato", "ficha", "fuente", "uso", "sha256_origen",
          "transformacion", "procedencia_ficha", "split")


def ruta_manifiesto() -> Path:
    return dir_datos() / "manifiesto.jsonl"


def sha256_de(datos: bytes | np.ndarray | Path) -> str:
    if isinstance(datos, Path):
        return hashlib.sha256(datos.read_bytes()).hexdigest()
    if isinstance(datos, np.ndarray):
        datos = np.ascontiguousarray(datos).tobytes()
    return hashlib.sha256(datos).hexdigest()


def split_por_hash(id_muestra: str, porcentaje_val: int = PORCENTAJE_VAL) -> str:
    """``val`` para ~``porcentaje_val`` % de ids, de forma determinista (sha256 del id)."""
    h = int(hashlib.sha256(id_muestra.encode("utf-8")).hexdigest()[:8], 16)
    return "val" if h % 100 < porcentaje_val else "train"


def guardar_tokens(tokens: np.ndarray, subdir: str, id_muestra: str, raiz: Path | None = None) -> str:
    """Guarda ``tokens`` como npy int64 y devuelve la ruta relativa a ``dir_datos()``."""
    raiz = raiz or dir_datos()
    rel = f"{subdir}/{id_muestra}.npy"
    destino = raiz / rel
    destino.parent.mkdir(parents=True, exist_ok=True)
    np.save(destino, np.asarray(tokens, dtype=np.int64))
    return rel


def crear_muestra(*, id: str, ruta_tokens: str, formato: str, ficha: dict[str, Any], fuente: str,
                  uso: str, sha256_origen: str, transformacion: str, procedencia_ficha: str,
                  split: str | None = None) -> dict[str, Any]:
    """Construye y valida una entrada; si no hay ``split`` lo decide el hash del id."""
    muestra = {"id": id, "ruta_tokens": ruta_tokens, "formato": formato, "ficha": ficha,
               "fuente": fuente, "uso": uso, "sha256_origen": sha256_origen,
               "transformacion": transformacion, "procedencia_ficha": procedencia_ficha,
               "split": split or split_por_hash(id)}
    validar(muestra)
    return muestra


def validar(m: dict[str, Any]) -> None:
    falta = [k for k in CLAVES if k not in m]
    if falta:
        raise ValueError(f"faltan claves {falta}")
    if m["formato"] not in FORMATOS_ENTRENAMIENTO:
        raise ValueError(f"formato desconocido {m['formato']!r}")
    for clave, valores in (("uso", USOS), ("procedencia_ficha", PROCEDENCIAS), ("split", SPLITS)):
        if m[clave] not in valores:
            raise ValueError(f"{clave} inválido: {m[clave]!r}")


def leer(ruta: Path | None = None) -> list[dict[str, Any]]:
    ruta = ruta or ruta_manifiesto()
    if not ruta.exists():
        return []
    return [json.loads(l) for l in ruta.read_text(encoding="utf-8").splitlines() if l.strip()]


def escribir(muestras: Iterable[dict[str, Any]], ruta: Path | None = None, *, fusionar: bool = True) -> int:
    """Escribe el manifiesto ordenado por id; con ``fusionar`` las nuevas sustituyen a las de igual id."""
    ruta = ruta or ruta_manifiesto()
    por_id = {m["id"]: m for m in leer(ruta)} if fusionar else {}
    for m in muestras:
        validar(m)
        por_id[m["id"]] = m
    ruta.parent.mkdir(parents=True, exist_ok=True)
    with ruta.open("w", encoding="utf-8") as f:
        for i in sorted(por_id):
            f.write(json.dumps(por_id[i], ensure_ascii=False, sort_keys=True) + "\n")
    return len(por_id)


def estadisticas(muestras: list[dict[str, Any]]) -> str:
    """Resumen de texto por formato, split, procedencia, tema y estación."""
    def tabla(titulo: str, cuentas: Counter) -> str:
        filas = ", ".join(f"{k}={v}" for k, v in sorted(cuentas.items(), key=lambda kv: (-kv[1], str(kv[0]))))
        return f"{titulo}: {filas or '-'}"
    return "\n".join([
        f"muestras: {len(muestras)}",
        tabla("formato", Counter(m["formato"] for m in muestras)),
        tabla("split", Counter(m["split"] for m in muestras)),
        tabla("procedencia", Counter(m["procedencia_ficha"] for m in muestras)),
        tabla("tema", Counter(m["ficha"].get("tema") for m in muestras)),
        tabla("estacion", Counter(m["ficha"].get("estacion") for m in muestras)),
        tabla("momento", Counter(m["ficha"].get("momento") for m in muestras)),
        tabla("fuente", Counter(m["fuente"].split("#")[0].split(":")[0] for m in muestras)),
    ])


def main(argv=None) -> None:
    ap = argparse.ArgumentParser(description=__doc__)
    sub = ap.add_subparsers(dest="cmd", required=True)
    sub.add_parser("estadisticas", help="resume el manifiesto por formato/tema/estación")
    args = ap.parse_args(argv)
    if args.cmd == "estadisticas":
        print(estadisticas(leer()))


if __name__ == "__main__":
    main()
