"""Recortes de capturas de escena → muestras del pintor con ficha automática (receta §5.1.2).

Una captura PNG grande + metadatos ``{"lugar", "estacion", "momento", "clima"}`` produce recortes
de proporción 3:4 (12x16), 7:6 (28x24) y 1:1 (24x24) en varias escalas enteras; cada recorte se
reduce con ``box`` al tamaño nativo, se cuantiza con ``rgba_a_tokens`` y pasa el control de
calidad (``calidad.evaluar``). Sin interpolación ni rotaciones.

CLI::

    python3 -m taller.minimodelos.datos.recortes captura.png --lugar Beach --estacion verano \\
        --momento mediodia --clima sol [--max 200] [--pixel-juego 1]
"""
from __future__ import annotations

import argparse
import hashlib
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Iterator

import numpy as np
from PIL import Image

from taller.paleta import PALETA_VANILLA, indice_de_nombre

from ..comun import N_COLORES, TAMANOS_PINTOR, TOKEN_TRANSPARENTE, dir_datos, rgba_a_tokens
from ..ficha import ESTACIONES, MOMENTOS, normalizar
from . import manifiesto
from .calidad import Informe, colores_dominantes, evaluar, rgb_a_lab

FORMATOS_ESCENA = ("cuadro_pequeno", "cuadro_mediano", "boceto")   # 3:4, 7:6, 1:1
ESCALAS_DEFECTO = (2, 3, 4, 6)   # píxeles de captura por píxel nativo (enteros → box exacto)

# lugar de Stardew → (tema, elementos, horizonte típico). Los lugares desconocidos caen en «paisaje».
TABLA_LUGARES: dict[str, tuple[str, tuple[str, ...], str]] = {
    "Beach": ("marina", ("mar", "playa", "cielo"), "medio"),
    "Forest": ("paisaje", ("bosque", "arbol", "rio"), "ninguno"),
    "Town": ("edificio", ("pueblo", "casa", "camino"), "ninguno"),
    "Mountain": ("paisaje", ("montana", "lago", "roca"), "alto"),
    "Farm": ("paisaje", ("granja", "campo", "hierba"), "ninguno"),
    "BusStop": ("paisaje", ("camino", "hierba", "roca"), "ninguno"),
    "Backwoods": ("paisaje", ("bosque", "arbol", "montana"), "alto"),
    "Railroad": ("paisaje", ("camino", "montana", "roca"), "alto"),
    "Desert": ("paisaje", ("roca", "cielo", "montana"), "medio"),
    "IslandSouth": ("marina", ("mar", "playa", "arbol"), "medio"),
    "IslandWest": ("paisaje", ("playa", "arbol", "hierba"), "ninguno"),
    "IslandNorth": ("paisaje", ("arbol", "montana", "roca"), "ninguno"),
    "IslandEast": ("paisaje", ("arbol", "hierba", "agua"), "ninguno"),
    "Woods": ("paisaje", ("bosque", "arbol", "hierba"), "ninguno"),
    "Beach_Pier": ("marina", ("muelle", "mar", "cielo"), "medio"),
    "Sewer": ("abstracto", ("agua", "roca"), "ninguno"),
}
ELEMENTO_POR_CLIMA = {"lluvia": "lluvia", "tormenta": "lluvia", "nieve": "nieve", "niebla": "niebla",
                      "rain": "lluvia", "storm": "lluvia", "snow": "nieve", "fog": "niebla"}
SINONIMOS_MOMENTO = {"morning": "manana", "mañana": "manana", "noon": "mediodia", "midday": "mediodia",
                     "evening": "atardecer", "sunset": "atardecer", "night": "noche"}
SINONIMOS_ESTACION = {"spring": "primavera", "summer": "verano", "fall": "otono", "autumn": "otono",
                      "otoño": "otono", "winter": "invierno"}


@dataclass
class Recorte:
    tokens: np.ndarray
    formato: str
    ficha: dict[str, Any]
    informe: Informe
    caja: tuple[int, int, int, int]   # x, y, ancho, alto en píxeles de la captura
    escala: int


# --------------------------------------------------------------------------- ficha automática

def _heuristica_horizonte(tokens: np.ndarray) -> str:
    """Fila con mayor salto de color medio entre filas contiguas: tercio superior=alto, medio, bajo."""
    h = tokens.shape[0]
    if h < 6:
        return "ninguno"
    rgb = np.array([c.rgb for c in PALETA_VANILLA], dtype=np.uint8)
    lab = rgb_a_lab(rgb[np.minimum(tokens, N_COLORES - 1)])
    filas = lab.mean(axis=1)                              # (H, 3)
    salto = np.sqrt(((filas[1:] - filas[:-1]) ** 2).sum(-1))
    margen = max(1, h // 8)
    salto[:margen - 1] = 0
    salto[len(salto) - margen + 1:] = 0
    i = int(salto.argmax())
    if salto[i] < 18:       # sin corte horizontal claro
        return "ninguno"
    pos = (i + 1) / h
    return "alto" if pos < 0.40 else "medio" if pos < 0.65 else "bajo"


def _heuristica_foco(tokens: np.ndarray) -> str:
    """Tercio con más «detalle» (píxeles con vecino de otro token); empate o poca diferencia → centro."""
    t = tokens
    cambio = np.zeros(t.shape, dtype=np.float64)
    cambio[:, 1:] += t[:, 1:] != t[:, :-1]
    cambio[1:, :] += t[1:, :] != t[:-1, :]
    w = t.shape[1]
    tercios = [cambio[:, : w // 3].sum(), cambio[:, w // 3: 2 * w // 3].sum(), cambio[:, 2 * w // 3:].sum()]
    total = sum(tercios)
    if total == 0:
        return "centro"
    mejor = int(np.argmax(tercios))
    return ("izquierda", "centro", "derecha")[mejor] if tercios[mejor] / total > 0.45 else "centro"


def normalizar_meta(meta: dict[str, Any]) -> dict[str, str | None]:
    estacion = str(meta.get("estacion") or "").lower()
    momento = str(meta.get("momento") or "").lower()
    clima = str(meta.get("clima") or "").lower()
    return {
        "lugar": str(meta.get("lugar") or ""),
        "estacion": SINONIMOS_ESTACION.get(estacion, estacion) if SINONIMOS_ESTACION.get(estacion, estacion) in ESTACIONES else None,
        "momento": SINONIMOS_MOMENTO.get(momento, momento) if SINONIMOS_MOMENTO.get(momento, momento) in MOMENTOS else None,
        "clima": clima or None,
    }


def ficha_automatica(meta: dict[str, Any], tokens: np.ndarray | None = None) -> dict[str, Any]:
    """Ficha desde los metadatos de captura; con ``tokens``, colores dominantes y horizonte/foco heurísticos."""
    m = normalizar_meta(meta)
    tema, elementos, horizonte = TABLA_LUGARES.get(m["lugar"], ("paisaje", (), "ninguno"))
    elementos = list(elementos)
    extra = ELEMENTO_POR_CLIMA.get(m["clima"] or "")
    if extra and extra not in elementos:
        elementos = elementos[:3] + [extra]
    ficha: dict[str, Any] = {"tema": tema, "elementos": elementos, "momento": m["momento"],
                             "estacion": m["estacion"], "horizonte": horizonte, "foco": "centro"}
    if tokens is not None:
        ficha["colores"] = colores_dominantes(tokens)
        ficha["horizonte"] = _heuristica_horizonte(tokens)
        ficha["foco"] = _heuristica_foco(tokens)
    return normalizar(ficha)


# --------------------------------------------------------------------------- recorte y calidad

def _ventanas(ancho: int, alto: int, ventana: tuple[int, int], solape: float = 0.5) -> Iterator[tuple[int, int]]:
    vw, vh = ventana
    if vw > ancho or vh > alto:
        return
    pw, ph = max(1, int(vw * (1 - solape))), max(1, int(vh * (1 - solape)))
    for y in range(0, alto - vh + 1, ph):
        for x in range(0, ancho - vw + 1, pw):
            yield x, y


def fraccion_negro(rgb: np.ndarray) -> float:
    """Fracción de píxeles casi negros puros (fuera de mapa en las capturas del juego)."""
    return float((rgb.astype(np.int32).sum(-1) < 12).mean())


def recortar(captura: np.ndarray, meta: dict[str, Any], *, escalas=ESCALAS_DEFECTO, formatos=FORMATOS_ESCENA,
             pixel_juego: int = 1, solape: float = 0.5, descartar: bool = True,
             **umbrales) -> list[Recorte]:
    """Todos los recortes de una captura ``(H, W, 3|4)``; con ``descartar`` solo los que pasan el QC.

    ``pixel_juego``: píxeles de captura por píxel del juego (p. ej. 4 si se capturó a zoom 4);
    el tamaño de ventana es ``nativo × escala × pixel_juego``.
    """
    if captura.shape[2] == 3:
        captura = np.dstack([captura, np.full(captura.shape[:2], 255, dtype=np.uint8)])
    alto, ancho = captura.shape[:2]
    salida: list[Recorte] = []
    for formato in formatos:
        fw, fh = TAMANOS_PINTOR[formato]
        for k in escalas:
            vw, vh = fw * k * pixel_juego, fh * k * pixel_juego
            for x, y in _ventanas(ancho, alto, (vw, vh), solape):
                trozo = np.ascontiguousarray(captura[y:y + vh, x:x + vw])
                negro = fraccion_negro(trozo[..., :3])
                if negro > 0.5:
                    continue
                reducido = np.asarray(Image.fromarray(trozo).resize((fw, fh), Image.BOX))
                tokens = rgba_a_tokens(reducido)
                inf = evaluar(reducido[..., :3], tokens, negro_fuera=negro, **umbrales)
                if descartar and not inf.ok:
                    continue
                salida.append(Recorte(tokens, formato, ficha_automatica(meta, tokens), inf, (x, y, vw, vh), k))
    return salida


# --------------------------------------------------------------------------- aumento estacional

_DESTINO_ESTACIONAL = {
    # verdes (oscuro→claro) a ocres de otoño o a grises/blancos de invierno
    "otono": ("madera_oscura", "madera_calida", "roble_dorado", "ocre_marco", "oro_atardecer"),
    "invierno": ("pizarra_media", "gris_piedra", "gris_niebla", "nube_fria", "blanco_lienzo"),
}


def aumento_estacional(tokens: np.ndarray, ficha: dict[str, Any], destino: str) -> tuple[np.ndarray, dict[str, Any]]:
    """Reasigna los verdes (grupo ``verde``) a la paleta de ``destino`` (``otono``|``invierno``).

    Solo parte de fichas de primavera/verano (o sin estación). Conserva el orden de luminosidad
    del grupo y actualiza ``estacion``. Devuelve copias.
    """
    if destino not in _DESTINO_ESTACIONAL:
        raise ValueError(f"destino estacional no soportado: {destino!r}")
    if ficha.get("estacion") not in (None, "primavera", "verano"):
        raise ValueError("el aumento estacional parte de primavera/verano")
    verdes = [i for i, c in enumerate(PALETA_VANILLA) if c.grupo == "verde"]
    mapa = np.arange(max(N_COLORES, TOKEN_TRANSPARENTE) + 1)
    for origen, nombre in zip(verdes, _DESTINO_ESTACIONAL[destino]):
        mapa[origen] = indice_de_nombre(nombre)
    nuevos = mapa[tokens]
    nueva = {**ficha, "estacion": destino}
    nueva["colores"] = colores_dominantes(nuevos)
    return nuevos, normalizar(nueva)


# --------------------------------------------------------------------------- captura → manifiesto

def procesar_captura(ruta: Path, meta: dict[str, Any], *, maximo: int | None = None, raiz: Path | None = None,
                     **opciones) -> list[dict[str, Any]]:
    """Recorta una captura, guarda tokens ``.npy`` y devuelve las entradas de manifiesto."""
    raiz = raiz or dir_datos()
    sha = manifiesto.sha256_de(ruta)
    captura = np.asarray(Image.open(ruta).convert("RGBA"))
    recortes = recortar(captura, meta, **opciones)
    if maximo is not None and len(recortes) > maximo:      # submuestreo determinista por hash
        recortes.sort(key=lambda r: hashlib.sha256(f"{sha}{r.caja}{r.formato}".encode()).hexdigest())
        recortes = recortes[:maximo]
    lugar = normalizar_meta(meta)["lugar"] or "escena"
    muestras = []
    for r in recortes:
        x, y, w, h = r.caja
        mid = f"escena_{lugar}_{sha[:8]}_{r.formato}_{x}_{y}_{w}x{h}"
        rel = manifiesto.guardar_tokens(r.tokens, "escenas", mid, raiz)
        muestras.append(manifiesto.crear_muestra(
            id=mid, ruta_tokens=rel, formato=r.formato, ficha=r.ficha,
            fuente=f"captura:{lugar}:{ruta.name}", uso="personal", sha256_origen=sha,
            transformacion=f"recorte {w}x{h}@({x},{y}) escala {r.escala}; box→nativo; rgba_a_tokens; "
                           f"dE={r.informe.delta_e:.1f}; aislados={r.informe.aislados:.2f}",
            procedencia_ficha="auto"))
    return muestras


def main(argv=None) -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("captura", type=Path)
    ap.add_argument("--lugar", required=True)
    ap.add_argument("--estacion")
    ap.add_argument("--momento")
    ap.add_argument("--clima")
    ap.add_argument("--max", type=int, default=None, help="máximo de recortes por captura")
    ap.add_argument("--pixel-juego", type=int, default=1)
    args = ap.parse_args(argv)
    meta = {"lugar": args.lugar, "estacion": args.estacion, "momento": args.momento, "clima": args.clima}
    muestras = procesar_captura(args.captura, meta, maximo=args.max, pixel_juego=args.pixel_juego)
    n = manifiesto.escribir(muestras)
    print(f"{len(muestras)} recortes aceptados; manifiesto con {n} muestras")


if __name__ == "__main__":
    main()
