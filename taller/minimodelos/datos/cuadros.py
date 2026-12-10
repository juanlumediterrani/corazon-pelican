"""Cuadros vanilla (``TileSheets/furniture``): interior sin marco → tokens a tamaño nativo.

Son el conjunto de estilo y evaluación (``split: eval_estilo``). El PNG del juego se lee de
``dir_datos()/vanilla`` (ver ``extraer``); aquí solo se escriben tokens ``.npy`` y PNG de control.
"""
from __future__ import annotations

import argparse
import math
import re
from pathlib import Path
from typing import Any

import numpy as np
from PIL import Image

from ..comun import TAMANOS_PINTOR, dir_datos, rgba_a_tokens, tokens_a_rgba
from ..ficha import normalizar
from . import manifiesto
from .calidad import colores_dominantes, fraccion_aislados
from .extraer import dir_vanilla

ANCHO_HOJA = 512
# Piezas de tipo painting que no son un cuadro enmarcado (paneles de madera, tablones, rótulo con texto).
EXCLUIDOS = frozenset({2633, 2635, 2636, 1609, 1630})
# Marco más grueso que el estándar (3 px; 2 px en piezas pequeñas), medido a ojo.
INSET_MARCO = {2419: 4, 2421: 4, 2423: 4, 2329: 4, 2730: 4, 1802: 2}
MIN_LADO_INTERIOR = 11
MIN_AREA_CONSERVADA = 0.5   # el recorte centrado al aspecto del formato conserva ≥ 50 % del interior
MAX_ESCALA = 1.6            # reducción/ampliación `box` máxima admitida al tamaño nativo

# Fichas propuestas a ojo (procedencia ``revisada``). Clave: id de Data/Furniture.
def _f(tema, elementos=(), momento=None, horizonte="ninguno", foco="centro", estacion=None):
    return {"tema": tema, "elementos": list(elementos), "momento": momento, "estacion": estacion,
            "horizonte": horizonte, "foco": foco}


FICHAS: dict[int, dict[str, Any]] = {
    1539: _f("abstracto", ["estrellas", "nube"], "noche"),
    1541: _f("paisaje", ["montana", "estrellas", "cielo"], "noche", "medio"),
    1543: _f("abstracto", ["casa", "ventana"]),
    1547: _f("marina", ["barco", "mar", "cielo"], "mediodia", "medio"),
    1550: _f("marina", ["playa", "casa", "mar"], "manana", "medio", "izquierda"),
    1552: _f("abstracto"),
    1554: _f("paisaje", ["bosque", "arbol", "montana", "cielo"], "mediodia", "alto"),
    1557: _f("abstracto", ["sol"], "atardecer", "medio"),
    1561: _f("edificio", ["torre", "cielo", "ventana"], "noche", "bajo"),
    1563: _f("abstracto", ["cielo", "estrellas"], "noche", "bajo"),
    1565: _f("paisaje", ["roca", "cueva"], "atardecer", "medio", "derecha"),
    1567: _f("flora", ["flor"]),
    1606: _f("flora", ["hierba"]),
    1607: _f("abstracto"),
    1612: _f("abstracto", ["cielo"], "atardecer"),
    1676: _f("abstracto", ["agua", "montana"]),
    1802: _f("retrato", ["persona"]),
    1952: _f("retrato", ["persona", "flor"]),
    1953: _f("abstracto"),
    1954: _f("abstracto", ["casa"]),
    1955: _f("fauna", ["animal"]),
    1956: _f("retrato", ["persona"]),
    1957: _f("edificio", ["casa", "cielo"], "noche", "medio"),
    1958: _f("paisaje", ["sol", "cielo"], "atardecer", "medio"),
    1959: _f("abstracto", ["lluvia"]),
    2329: _f("paisaje", ["montana", "cielo", "roca"], "atardecer", "medio"),
    2419: _f("flora", ["hoja", "arbusto"], "noche"),
    2421: _f("marina", ["barco", "agua"], None, "ninguno"),
    2730: _f("abstracto", ["agua"], None, "medio"),
    2732: _f("abstracto", ["sol"], "atardecer"),
}


def leer_pinturas(ruta_datos: Path | None = None) -> list[tuple[int, str, int, int]]:
    """``[(id, nombre, ancho_px, alto_px)]`` de las piezas ``painting`` de ``Data/Furniture``."""
    ruta = ruta_datos or dir_vanilla() / "Data_Furniture.txt"
    salida = []
    for linea in ruta.read_text(encoding="utf-8").splitlines():
        m = re.match(r"(\d+) => (.*)", linea.strip())
        campos = m.group(2).split("/") if m else []
        if len(campos) > 2 and campos[1] == "painting":
            w, h = (2, 2) if campos[2] == "-1" else map(int, campos[2].split())
            salida.append((int(m.group(1)), campos[0].strip("'"), w * 16, h * 16))
    return salida


def interior(hoja: np.ndarray, id_: int, ancho: int, alto: int) -> np.ndarray | None:
    """Interior RGBA (sin marco ni sombra) de una pieza enmarcada, o ``None`` si no lo es."""
    x, y = id_ * 16 % ANCHO_HOJA, id_ * 16 // ANCHO_HOJA * 16
    celda = hoja[y:y + alto, x:x + ancho]
    opaco = celda[..., 3] == 255
    if not opaco.any():
        return None
    ys, xs = np.where(opaco)
    y0, y1, x0, x1 = ys.min(), ys.max() + 1, xs.min(), xs.max() + 1
    if opaco[y0:y1, x0:x1].mean() < 0.95:
        return None
    t = INSET_MARCO.get(id_, 3 if min(y1 - y0, x1 - x0) >= 22 else 2)
    dentro = celda[y0 + t:y1 - t, x0 + t:x1 - t]
    if min(dentro.shape[:2]) < MIN_LADO_INTERIOR:
        return None
    return dentro


def formato_mas_cercano(ancho: int, alto: int) -> str:
    """Formato de ``TAMANOS_PINTOR`` más cercano en proporción y tamaño."""
    def coste(f: str) -> float:
        fw, fh = TAMANOS_PINTOR[f]
        return (math.log(ancho / fw) ** 2 + math.log(alto / fh) ** 2) + 2 * math.log((ancho / alto) / (fw / fh)) ** 2
    return min(TAMANOS_PINTOR, key=coste)


def ajustar(rgba: np.ndarray, formato: str) -> tuple[np.ndarray, str] | None:
    """Recorte central al aspecto del formato y reducción ``box`` al tamaño nativo (si hace falta)."""
    fw, fh = TAMANOS_PINTOR[formato]
    h, w = rgba.shape[:2]
    cw, ch = w, h
    if w / h > fw / fh:
        cw = max(1, round(h * fw / fh))
    else:
        ch = max(1, round(w * fh / fw))
    if cw * ch < MIN_AREA_CONSERVADA * w * h:
        return None
    if max(cw / fw, fw / cw, ch / fh, fh / ch) > MAX_ESCALA:
        return None
    x0, y0 = (w - cw) // 2, (h - ch) // 2
    recorte = rgba[y0:y0 + ch, x0:x0 + cw]
    desc = f"interior {w}x{h}"
    if (cw, ch) != (w, h):
        desc += f"; recorte centrado {cw}x{ch}"
    if (cw, ch) != (fw, fh):
        recorte = np.asarray(Image.fromarray(np.ascontiguousarray(recorte)).resize((fw, fh), Image.BOX))
        desc += f"; box→{fw}x{fh}"
    return recorte, desc


def png_control(tokens: np.ndarray, destino: Path, escala: int = 4) -> None:
    img = Image.fromarray(tokens_a_rgba(tokens))
    destino.parent.mkdir(parents=True, exist_ok=True)
    img.resize((img.width * escala, img.height * escala), Image.NEAREST).save(destino)


def procesar(raiz: Path | None = None, *, guardar_png: bool = True) -> list[dict[str, Any]]:
    """Genera tokens, PNG de control y entradas de manifiesto de todos los cuadros aceptados."""
    raiz = raiz or dir_datos()
    ruta_hoja = raiz / "vanilla" / "TileSheets" / "furniture.png"
    hoja = np.asarray(Image.open(ruta_hoja).convert("RGBA"))
    sha = manifiesto.sha256_de(ruta_hoja)
    muestras = []
    for id_, nombre, ancho, alto in leer_pinturas(raiz / "vanilla" / "Data_Furniture.txt"):
        if id_ in EXCLUIDOS:
            continue
        dentro = interior(hoja, id_, ancho, alto)
        if dentro is None:
            continue
        formato = formato_mas_cercano(dentro.shape[1], dentro.shape[0])
        ajuste = ajustar(dentro, formato)
        if ajuste is None:
            continue
        rgba, desc = ajuste
        tokens = rgba_a_tokens(rgba)
        mid = f"vanilla_{id_}"
        rel = manifiesto.guardar_tokens(tokens, "cuadros", mid, raiz)
        if guardar_png:
            png_control(tokens, raiz / "cuadros" / f"{mid}.x4.png")
        ficha = normalizar({**FICHAS.get(id_, {"tema": "abstracto"}), "colores": colores_dominantes(tokens)})
        muestras.append(manifiesto.crear_muestra(
            id=mid, ruta_tokens=rel, formato=formato, ficha=ficha,
            fuente=f"TileSheets/furniture#{id_} ({nombre})", uso="personal", sha256_origen=sha,
            transformacion=f"{desc}; rgba_a_tokens", procedencia_ficha="revisada", split="eval_estilo"))
    return muestras


def main(argv=None) -> None:
    argparse.ArgumentParser(description=__doc__).parse_args(argv)
    muestras = procesar()
    n = manifiesto.escribir(muestras)
    for m in muestras:
        print(m["id"], m["formato"], m["fuente"])
    print(f"{len(muestras)} cuadros vanilla; manifiesto con {n} muestras")


if __name__ == "__main__":
    main()
