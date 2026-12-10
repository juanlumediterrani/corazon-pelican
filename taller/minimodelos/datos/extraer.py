"""Extracción de texturas y datos del juego a ``dir_datos()/vanilla/`` (nunca al repositorio).

Usa ``tools/xnbdump`` (``dotnet``). Los PNG/``.xnb`` del juego son contenido propietario: no se versionan.
"""
from __future__ import annotations

import argparse
import os
import subprocess
from pathlib import Path

from ..comun import dir_datos

RAIZ_REPO = Path(__file__).resolve().parents[3]
JUEGO_DEFECTO = Path.home() / ".steam" / "debian-installation" / "steamapps" / "common" / "Stardew Valley"
TEXTURAS_DEFECTO = ("TileSheets/furniture", "Maps/springobjects", "TileSheets/Craftables")
DATOS_DEFECTO = ("Data/Furniture",)


def dir_vanilla() -> Path:
    return dir_datos() / "vanilla"


def extraer(juego: Path = JUEGO_DEFECTO, texturas=TEXTURAS_DEFECTO, datos=DATOS_DEFECTO) -> Path:
    """Vuelca las texturas a PNG y los diccionarios de datos a ``Data_*.txt``; devuelve el directorio."""
    destino = dir_vanilla()
    destino.mkdir(parents=True, exist_ok=True)
    proyecto = str(RAIZ_REPO / "tools" / "xnbdump")
    env = {**os.environ, "DOTNET_NOLOGO": "1"}
    subprocess.run(["dotnet", "run", "--project", proyecto, "--", "--textures", str(juego), str(destino), *texturas],
                   check=True, env=env)
    for asset in datos:
        salida = subprocess.run(["dotnet", "run", "--project", proyecto, "--", str(juego), asset],
                                check=True, env=env, capture_output=True, text=True).stdout
        (destino / (asset.replace("/", "_") + ".txt")).write_text(salida, encoding="utf-8")
    return destino


def main(argv=None) -> None:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--juego", type=Path, default=JUEGO_DEFECTO)
    ap.add_argument("--textura", action="append", help="asset extra (repetible), p. ej. TileSheets/crops")
    args = ap.parse_args(argv)
    print(extraer(args.juego, (*TEXTURAS_DEFECTO, *(args.textura or ()))))


if __name__ == "__main__":
    main()
