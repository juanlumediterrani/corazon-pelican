"""Dioramas frontales para el pintor v2: cielo, horizonte y sujeto con sprites del juego.

El pintor v1 aprendió de recortes **cenitales** del mapa y no compone sujetos (véase
``docs/verifications/2026-12-10-minimodelos-leah-v1.md``). Este compositor fabrica vistas
frontales tipo cuadro a partir de una ficha visual:

- **cielo** por ``momento`` (bandas de paleta; sol, luna, estrellas y nubes);
- **fondo lejano**: montañas, línea de bosque o colinas en silueta, con el horizonte a la altura
  de ``horizonte``;
- **plano medio y suelo**: bandas de hierba/nieve/agua/arena con el color de la estación y el
  detalle de luminancia de texturas reales sacadas de las capturas de escena (``capturas/*.png``);
- **sujetos** con sprites del juego (árboles, frutales, casas, granjas, barco, personas, retratos,
  animales, pájaros, flores, cultivos, setas, frutas, peces y la mesa del bodegón), colocados
  según ``foco``.

La geometría la decide ``boceto.maquetar`` (la misma que usa ``componer_boceto`` en inferencia).
Se compone a ``K``× el tamaño nativo, se reduce con ``box`` y se cuantiza con ``rgba_a_tokens``; el
mismo control de calidad que los recortes (``calidad.evaluar``, ΔE ≤ 30). La ficha es **exacta por
construcción**: elementos, foco y horizonte son lo que se ha pintado y ``colores`` son los tres
tokens dominantes reales.

CLI::

    python3 -m taller.minimodelos.datos.dioramas --n 20000 [--semilla 0] [--contacto 40]

Escribe ``dir_datos()/dioramas/*.npy`` y el manifiesto separado ``dir_datos()/manifiesto_dioramas.jsonl``.
Requiere los sprites de ``python3 -m taller.minimodelos.datos.extraer --dioramas``.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from collections import Counter
from dataclasses import dataclass
from pathlib import Path
from typing import Any

import numpy as np
from PIL import Image

from taller.paleta import PALETA_VANILLA, indice_de_nombre

from ..boceto import (AGUA, ARENA, CAMINO, CAMINO_DEFECTO, CUMBRE, TINTE, VALLA, Maqueta, Sujeto, V,
                      componer_boceto, maquetar, mascara_camino, mascara_nube)
from ..comun import TAMANOS_PINTOR, dir_datos, rgba_a_tokens, tokens_a_rgba
from ..ficha import ESTACIONES, FOCOS, MOMENTOS
from . import manifiesto
from .calidad import Informe, colores_dominantes, evaluar
from .extraer import dir_vanilla

K = 3                       # píxeles de lienzo por píxel nativo
UMBRAL_DELTA_E = 30.0       # el mismo que los recortes de escena (v1)
VERSION_DIORAMAS = 1
PESOS_FORMATO = {"cuadro_mediano": 0.4, "cuadro_pequeno": 0.3, "boceto": 0.3}
PESOS_TEMA = {"paisaje": 0.24, "marina": 0.15, "edificio": 0.14, "flora": 0.12, "fauna": 0.12,
              "retrato": 0.10, "bodegon": 0.13}
LADO_PARCHE = 24
_RGB = np.array([c.rgb for c in PALETA_VANILLA], dtype=np.float64)
_ESTACION_JUEGO = {"spring": "primavera", "summer": "verano", "fall": "otono", "winter": "invierno"}


def rgb(nombre: str) -> np.ndarray:
    return _RGB[indice_de_nombre(nombre)]


def dir_dioramas() -> Path:
    return dir_datos() / "dioramas"


def ruta_manifiesto_dioramas() -> Path:
    return dir_datos() / "manifiesto_dioramas.jsonl"


# --------------------------------------------------------------------------- texturas reales

class Banco:
    """Sprites vanilla (``dir_datos()/vanilla``) y parches de detalle de suelo de las capturas."""

    def __init__(self, raiz: Path | None = None) -> None:
        self.raiz = Path(raiz) if raiz is not None else dir_datos()
        self._texturas: dict[str, np.ndarray] = {}
        self._parches: dict[tuple[str, str], np.ndarray] | None = None

    def textura(self, ruta: str) -> np.ndarray:
        if ruta not in self._texturas:
            p = self.raiz / "vanilla" / f"{ruta}.png"
            if not p.is_file():
                raise FileNotFoundError(f"falta {p}: ejecuta «python3 -m taller.minimodelos.datos.extraer --dioramas»")
            self._texturas[ruta] = np.asarray(Image.open(p).convert("RGBA"))
        return self._texturas[ruta]

    def sprite(self, v: V) -> np.ndarray:
        x, y, w, h = v.caja
        return self.textura(v.ruta)[y:y + h, x:x + w]

    # -- detalle de suelo
    def parches(self) -> dict[tuple[str, str], np.ndarray]:
        """``(clase, estacion) → (N, 24, 24) float32`` de luminancia centrada (caché en ``dioramas/banco_suelos.npz``)."""
        if self._parches is None:
            cache = self.raiz / "dioramas" / "banco_suelos.npz"
            if cache.is_file():
                with np.load(cache) as z:
                    self._parches = {tuple(k.split("__")): z[k] for k in z.files}
            else:
                self._parches = construir_banco_suelos(self.raiz / "capturas")
                if self._parches:
                    cache.parent.mkdir(parents=True, exist_ok=True)
                    np.savez_compressed(cache, **{f"{c}__{e}": v for (c, e), v in self._parches.items()})
        return self._parches

    def parche(self, rng: np.random.Generator, clase: str, estacion: str) -> np.ndarray | None:
        p = self.parches()
        arr = p.get((clase, estacion))
        if arr is None:
            arr = next((v for (c, _), v in sorted(p.items()) if c == clase), None)
        if arr is None or len(arr) == 0:
            return None
        return arr[int(rng.integers(len(arr)))]


def _clase_ventana(v: np.ndarray, lugar: str, estacion: str) -> str | None:
    """Clase de una ventana de captura a mediodía: ``suelo``, ``agua``, ``arena`` o ``None``."""
    v = v.astype(np.float64)
    if (v.sum(-1) < 30).any():
        return None
    lum = v.mean(-1)
    if lum.std() > 26:
        return None
    r, g, b = v.reshape(-1, 3).mean(0)
    if b > r + 30 and b > g - 10:
        return "agua"
    if lugar in ("Beach", "IslandSouth", "IslandWest") and r > 170 and g > 140 and b < r - 30:
        return "arena"
    if estacion in ("primavera", "verano") and g > r + 8 and g > b + 8:
        return "suelo"
    if estacion == "otono" and r > g > b and r - b > 40:
        return "suelo"
    if estacion == "invierno" and min(r, g, b) > 180 and max(r, g, b) - min(r, g, b) < 45:
        return "suelo"
    return None


def construir_banco_suelos(dir_capturas: Path, maximo: int = 400) -> dict[tuple[str, str], np.ndarray]:
    """Recorre las capturas de mediodía y guarda parches de detalle por clase y estación."""
    banco: dict[tuple[str, str], list[np.ndarray]] = {}
    for png in sorted(Path(dir_capturas).glob("*__mediodia__*.png")):
        meta_p = png.with_suffix(".json")
        meta = json.loads(meta_p.read_text(encoding="utf-8")) if meta_p.is_file() else {}
        lugar = meta.get("lugar") or png.name.split("__")[0]
        estacion = _ESTACION_JUEGO.get(meta.get("estacion") or png.name.split("__")[1])
        if estacion is None:
            continue
        img = np.asarray(Image.open(png).convert("RGB"))
        L = LADO_PARCHE
        for y in range(0, img.shape[0] - L + 1, L):
            for x in range(0, img.shape[1] - L + 1, L):
                v = img[y:y + L, x:x + L]
                clase = _clase_ventana(v, lugar, estacion)
                if clase:
                    lum = v.astype(np.float32).mean(-1)
                    banco.setdefault((clase, estacion), []).append(lum - lum.mean())
    salida = {}
    for clave, lista in banco.items():
        idx = np.random.default_rng(0).permutation(len(lista))[:maximo]
        salida[clave] = np.stack([lista[i] for i in sorted(idx)]).astype(np.float32)
    return salida


# --------------------------------------------------------------------------- render

def _escalar(sprite: np.ndarray, ancho: int, alto: int, espejo: bool) -> np.ndarray:
    """Sprite RGBA → ``(alto, ancho)``: box premultiplicado al reducir, vecino más cercano al ampliar."""
    ancho, alto = max(1, ancho), max(1, alto)
    img = Image.fromarray(np.ascontiguousarray(sprite), "RGBA")
    if ancho < img.width or alto < img.height:
        out = img.convert("RGBa").resize((ancho, alto), Image.BOX).convert("RGBA")
    else:
        out = img.resize((ancho, alto), Image.NEAREST)
    a = np.asarray(out)
    return a[:, ::-1] if espejo else a


def _pegar(lienzo: np.ndarray, tierra: np.ndarray, spr: np.ndarray, x0: int, y0: int, tintar: bool = True) -> None:
    H, W = lienzo.shape[:2]
    h, w = spr.shape[:2]
    xa, ya, xb, yb = max(0, x0), max(0, y0), min(W, x0 + w), min(H, y0 + h)
    if xa >= xb or ya >= yb:
        return
    trozo = spr[ya - y0:yb - y0, xa - x0:xb - x0]
    op = trozo[..., 3] >= 128
    lienzo[ya:yb, xa:xb][op] = trozo[..., :3][op]
    if tintar:
        tierra[ya:yb, xa:xb][op] = True


def _rellenar(lienzo: np.ndarray, mascara: np.ndarray, base: np.ndarray, detalle: np.ndarray | None, fuerza: float = 0.6) -> None:
    if not mascara.any():
        return
    if detalle is None:
        lienzo[mascara] = base
        return
    H, W = mascara.shape
    rep = np.tile(detalle, (H // detalle.shape[0] + 1, W // detalle.shape[1] + 1))[:H, :W]
    lienzo[mascara] = np.clip(base[None, :] + fuerza * rep[mascara][:, None], 0, 255)


def _clase_color(nombre: str) -> str:
    return "agua" if nombre in AGUA else "arena" if nombre == ARENA else "suelo"


def _detalle(banco: Banco, rng: np.random.Generator, clase: str, estacion: str) -> np.ndarray | None:
    p = banco.parche(rng, clase, estacion)
    if p is None:
        return None
    return np.tile(p, (2, 2))     # 48×48 para romper la repetición


def renderizar(m: Maqueta, banco: Banco, semilla: int) -> np.ndarray:
    """Pinta la maqueta a ``K``× con sprites y texturas reales; devuelve RGB ``(alto·K, ancho·K, 3)`` uint8."""
    H, W = m.alto * K, m.ancho * K
    rng = np.random.default_rng(semilla ^ 0x5EED)
    lienzo = np.zeros((H, W, 3), dtype=np.float64)
    tierra = np.zeros((H, W), dtype=bool)
    yy, xx = np.mgrid[0:H, 0:W]
    nat_y, nat_x = (yy + 0.5) / K, (xx + 0.5) / K
    if m.y_horizonte is not None:
        y_h = m.y_horizonte * K
        cortes = [c * K for c in m.cortes_cielo] + [y_h]
        for nombre, a, b in zip(m.cielo, cortes[:-1], cortes[1:]):
            lienzo[max(0, a):max(0, b)] = rgb(nombre)
        cielo = yy < y_h
        for x, y, c in m.estrellas:
            lienzo[y * K + 1, x * K + 1] = rgb(c)
            if rng.random() < 0.3:
                lienzo[y * K:y * K + 3, x * K + 1] = rgb(c)
                lienzo[y * K + 1, x * K:x * K + 3] = rgb(c)
        for tipo, cx, cy, r, c in m.astros:
            disco = ((nat_x - cx) ** 2 + (nat_y - cy) ** 2 <= r * r) & cielo
            lienzo[disco] = rgb(c)
            if tipo == "luna" and r * K >= 4:
                sombra = ((nat_x - cx - r * 0.45) ** 2 + (nat_y - cy + r * 0.2) ** 2 <= (r * 0.75) ** 2) & disco
                lienzo[sombra] = rgb(c) * 0.82
        for n in m.nubes:
            nube = _mascara_nube_lienzo(n, H, W) & cielo
            lienzo[nube] = rgb(n[4])
            borde = nube & ~np.roll(nube, -K, axis=0)
            lienzo[borde] = rgb(n[4]) * 0.88
        if m.perfil is not None:
            perfil = np.interp(np.arange(W) / K + 0.5 / K, np.arange(m.ancho) + 0.5, m.perfil) * K
            if m.lejos == "bosque":
                perfil = perfil - np.abs(((np.arange(W) + rng.integers(6)) % 6) - 3) * 1.2
            sil = (yy >= perfil[None, :]) & (yy < y_h)
            base = rgb(m.color_lejos)
            lienzo[sil] = base
            if m.lejos == "montana":
                pend = np.gradient(perfil)
                sombra = sil & (pend[None, :] > 0)
                lienzo[sombra] = base * 0.82
                altura = y_h - perfil
                cumbre = sil & (yy < perfil[None, :] + np.maximum(2, altura * 0.18)[None, :]) & (altura[None, :] > 0.45 * y_h)
                if m.estacion == "invierno" or rng.random() < 0.5:
                    lienzo[cumbre] = rgb(CUMBRE)
            elif m.lejos == "bosque":
                lienzo[sil & ((xx // 3 + yy // 4) % 4 == 0)] = base * 0.8
            tierra |= sil
        for y0, y1, c in m.bandas:
            banda = (yy >= y0 * K) & (yy < y1 * K)
            _rellenar(lienzo, banda, rgb(c), _detalle(banco, rng, _clase_color(c), m.estacion),
                      0.35 if c in AGUA else 0.6)
            tierra |= banda
        if m.camino is not None:
            cam = _mascara_camino_lienzo(m, H, W)
            _rellenar(lienzo, cam, rgb(CAMINO.get(m.estacion, CAMINO_DEFECTO)), _detalle(banco, rng, "arena", "verano"), 0.4)
        if m.valla is not None:
            yv = m.valla * K
            lienzo[yv:yv + 1] = rgb(VALLA)
            lienzo[yv + 2:yv + 3] = rgb(VALLA) * 0.85
            for x in range(int(rng.integers(5)), W, 7):
                lienzo[max(0, yv - 2):min(H, yv + K + 1), x:x + 2] = rgb("madera_oscura")
    else:
        base = rgb(m.color_fondo)
        todo = np.ones((H, W), dtype=bool)
        if m.fondo == "pared":
            lienzo[:] = base
            lienzo[(xx % (K * 4)) == 0] = base * 0.9    # tablas/papel de la pared
        else:
            _rellenar(lienzo, todo, base, _detalle(banco, rng, _clase_color(m.color_fondo) if m.fondo == "agua" else "suelo",
                                                   m.estacion), 0.6)
            tierra[:] = True
    interior = m.fondo == "pared"
    for s in m.sujetos:
        _pintar_sujeto(lienzo, tierra, s, banco, interior)
    if not interior:
        lienzo[tierra] *= np.array(TINTE[m.momento])
    return np.clip(np.rint(lienzo), 0, 255).astype(np.uint8)


def _mascara_nube_lienzo(n: tuple, H: int, W: int) -> np.ndarray:
    """Misma forma de nube que la maqueta, evaluada a resolución de lienzo."""
    cx, cy, sw, sh, c = n
    return mascara_nube(H, W, (cx * K, cy * K, sw * K, sh * K, c))


def _mascara_camino_lienzo(m: Maqueta, H: int, W: int) -> np.ndarray:
    izq, der, arriba = m.camino
    return mascara_camino(H, W, m.y_horizonte * K, (izq * K, der * K, arriba * K))


def _pintar_sujeto(lienzo: np.ndarray, tierra: np.ndarray, s: Sujeto, banco: Banco, interior: bool) -> None:
    x0, y0 = int(round(s.x0 * K)), int(round(s.y0 * K))
    x1, y1 = int(round(s.x1 * K)), int(round(s.y1 * K))
    if s.tipo == "muelle":
        H, W = lienzo.shape[:2]
        xa, xb = max(0, x0), min(W, x1)
        cubierta = y0 + max(2, int((y1 - y0) * 0.45))
        lienzo[y0:cubierta, xa:xb] = rgb("madera_calida")
        lienzo[y0:y0 + 1, xa:xb] = rgb("roble_dorado")
        lienzo[cubierta - 1:cubierta, xa:xb] = rgb("madera_oscura")
        for x in range(xa + 1, xb, 8):
            lienzo[cubierta:min(H, y1), x:x + 2] = rgb("madera_oscura")
        tierra[y0:min(H, y1), xa:xb] |= True
        return
    spr = _escalar(banco.sprite(s.variante), x1 - x0, y1 - y0, s.espejo)
    _pegar(lienzo, tierra, spr, x0, y0, tintar=not interior)


def reducir(lienzo: np.ndarray, ancho: int, alto: int) -> np.ndarray:
    """``K``× RGB → nativo con ``box`` (exacto: múltiplo entero)."""
    return np.asarray(Image.fromarray(lienzo, "RGB").resize((ancho, alto), Image.BOX))


@dataclass
class Diorama:
    tokens: np.ndarray
    ficha: dict[str, Any]
    maqueta: Maqueta
    informe: Informe


def componer_diorama(ficha: dict[str, Any], formato: str, semilla: int, banco: Banco) -> Diorama:
    """Ficha (sin ``colores``) → diorama nativo en tokens con su ficha exacta y el informe de QC."""
    m = maquetar(ficha, formato, semilla)
    lienzo = renderizar(m, banco, semilla)
    ancho, alto = TAMANOS_PINTOR[formato]
    red = reducir(lienzo, ancho, alto)
    rgba = np.dstack([red, np.full(red.shape[:2], 255, np.uint8)])
    tokens = rgba_a_tokens(rgba)
    inf = evaluar(red, tokens, umbral_delta_e=UMBRAL_DELTA_E)
    final = {"tema": m.tema, "elementos": list(m.elementos), "momento": m.momento, "estacion": m.estacion,
             "colores": colores_dominantes(tokens), "horizonte": m.horizonte, "foco": m.foco}
    return Diorama(tokens, final, m, inf)


# --------------------------------------------------------------------------- fichas plausibles

def _elegir(rng: np.random.Generator, opciones: dict[str, float]) -> str:
    claves = list(opciones)
    p = np.array([opciones[k] for k in claves], dtype=np.float64)
    return claves[int(rng.choice(len(claves), p=p / p.sum()))]


def muestrear_ficha(rng: np.random.Generator) -> dict[str, Any]:
    """Ficha plausible y **pintable** (todos sus elementos los dibuja ``maquetar``)."""
    tema = _elegir(rng, PESOS_TEMA)
    momento = MOMENTOS[int(rng.integers(4))]
    estacion = ESTACIONES[int(rng.integers(4))]
    foco = _elegir(rng, {"izquierda": 0.2, "centro": 0.6, "derecha": 0.2} if tema in ("retrato", "bodegon")
                   else {"izquierda": 0.3, "centro": 0.4, "derecha": 0.3})
    horizonte = {
        "paisaje": lambda: _elegir(rng, {"alto": 0.3, "medio": 0.4, "bajo": 0.3}),
        "edificio": lambda: _elegir(rng, {"alto": 0.25, "medio": 0.4, "bajo": 0.35}),
        "marina": lambda: _elegir(rng, {"alto": 0.2, "medio": 0.45, "bajo": 0.35}),
        "flora": lambda: _elegir(rng, {"medio": 0.25, "bajo": 0.35, "ninguno": 0.4}),
        "fauna": lambda: _elegir(rng, {"medio": 0.25, "bajo": 0.35, "ninguno": 0.4}),
        "retrato": lambda: _elegir(rng, {"medio": 0.25, "bajo": 0.35, "ninguno": 0.4}),
        "bodegon": lambda: "ninguno",
    }[tema]()
    cielo = horizonte != "ninguno"
    celestes: list[str] = []
    if cielo:
        if momento == "noche":
            celestes = ["luna", "estrellas", "nube"]
        elif momento == "atardecer":
            celestes = ["sol", "nube", "estrellas"]
        else:
            celestes = ["sol", "nube"]

    def extras(pool: list[str], n: int) -> list[str]:
        pool = [p for p in dict.fromkeys(pool)]
        idx = rng.permutation(len(pool))[:n]
        return [pool[i] for i in sorted(idx)]

    if tema == "paisaje":
        principal = _elegir(rng, {"arbol": 0.4, "casa": 0.12, "montana": 0.2, "persona": 0.1, "animal": 0.1, "granja": 0.08})
        pool = ["bosque" if principal != "montana" and rng.random() < 0.5 else "montana", "lago", "camino", "valla", "flor",
                "pajaro", *celestes, *(["arbol"] if principal != "arbol" else []), *(["nieve"] if estacion == "invierno" else [])]
        pool = [p for p in pool if p != principal]
        elem = [principal, *extras(pool, int(rng.integers(1, 4)))]
    elif tema == "marina":
        principal = _elegir(rng, {"barco": 0.5, "muelle": 0.2, "pajaro": 0.1, "nada": 0.2})
        base = [principal] if principal != "nada" else ([celestes[0]] if celestes else [])
        pool = ["playa", "montana", *celestes, *(["pajaro"] if principal != "pajaro" else [])]
        pool = [p for p in pool if p not in base]
        elem = [*base, "mar", *extras(pool, int(rng.integers(1, 3)))]
    elif tema == "edificio":
        principal = _elegir(rng, {"casa": 0.4, "granja": 0.25, "torre": 0.15, "pueblo": 0.2})
        pool = ["arbol", "valla", "camino", "tejado", "ventana", "persona", *celestes]
        if principal == "torre":
            pool.remove("tejado")
        elem = [principal, *extras(pool, int(rng.integers(1, 4)))]
    elif tema == "flora":
        principal = _elegir(rng, {"flor": 0.45, "cultivo": 0.2, "seta": 0.15, "arbol": 0.2})
        pool = (["hierba"] if estacion != "invierno" else ["nieve"]) + (["campo"] if cielo else []) + celestes
        elem = [principal, *extras(pool, int(rng.integers(0, 3)))]
    elif tema == "fauna":
        principal = _elegir(rng, {"animal": 0.55, "pajaro": 0.3, "pez": 0.15} if not cielo else {"animal": 0.65, "pajaro": 0.35})
        if principal == "pez":
            pool = []
            elem = ["pez", "agua"]
        else:
            pool = (["hierba"] if estacion != "invierno" else ["nieve"]) + (["arbol", "valla", "campo", "flor"] if cielo else [])
            pool += celestes
            elem = [principal, *extras(pool, int(rng.integers(0, 3)))]
    elif tema == "retrato":
        elem = ["persona", *(["flor"] if rng.random() < 0.3 else []), *(extras(celestes, 1) if cielo and rng.random() < 0.4 else [])]
    else:  # bodegon
        objetos = extras(["fruta", "jarron", "flor", "pez", "libro", "seta"], int(rng.integers(1, 4)))
        elem = ["mesa", *objetos]
    elem = list(dict.fromkeys(elem))[:4]
    if cielo and len(elem) < 4 and rng.random() < 0.6:
        elem.append("cielo")
    return {"tema": tema, "elementos": elem, "momento": momento, "estacion": estacion, "horizonte": horizonte, "foco": foco}


# --------------------------------------------------------------------------- lote → manifiesto

def _formato(rng: np.random.Generator) -> str:
    return _elegir(rng, PESOS_FORMATO)


def lleva_boceto(id_muestra: str) -> bool:
    """La mitad de las muestras (por hash del id) llevan el boceto de ``componer_boceto``."""
    return int(hashlib.sha256(f"boceto:{id_muestra}".encode()).hexdigest()[:8], 16) % 2 == 0


def generar(n: int, *, semilla: int = 0, banco: Banco | None = None, raiz: Path | None = None,
            guardar: bool = True, max_intentos: int = 4) -> tuple[list[dict[str, Any]], Counter]:
    """Genera ``n`` dioramas aceptados; devuelve las entradas de manifiesto y el recuento de rechazos."""
    raiz = raiz or dir_datos()
    banco = banco or Banco(raiz)
    muestras: list[dict[str, Any]] = []
    rechazos: Counter = Counter()
    i = 0
    while len(muestras) < n and i < n * max_intentos:
        s = semilla * 10_000_000 + i
        i += 1
        rng = np.random.default_rng(s)
        formato = _formato(rng)
        ficha = muestrear_ficha(rng)
        d = componer_diorama(ficha, formato, s, banco)
        if d.ficha["elementos"] != ficha["elementos"]:
            rechazos["ficha_inexacta"] += 1
            continue
        if not d.informe.ok:
            rechazos[d.informe.motivo] += 1
            continue
        mid = f"diorama_{formato}_{s:09d}"
        origen = manifiesto.sha256_de(json.dumps([VERSION_DIORAMAS, formato, s, ficha], sort_keys=True).encode())
        rel = manifiesto.guardar_tokens(d.tokens, "dioramas", mid, raiz) if guardar else f"dioramas/{mid}.npy"
        reg = manifiesto.crear_muestra(
            id=mid, ruta_tokens=rel, formato=formato, ficha=d.ficha, fuente=f"diorama:{d.ficha['tema']}",
            uso="personal", sha256_origen=origen,
            transformacion=f"diorama v{VERSION_DIORAMAS} K={K}; box→nativo; rgba_a_tokens; "
                           f"dE={d.informe.delta_e:.1f}; aislados={d.informe.aislados:.2f}",
            procedencia_ficha="auto")
        reg["semilla"] = s
        if lleva_boceto(mid):
            bos = componer_boceto(d.ficha, formato, s)
            reg["boceto"] = manifiesto.guardar_tokens(bos, "dioramas", f"{mid}.boceto", raiz) if guardar else f"dioramas/{mid}.boceto.npy"
        muestras.append(reg)
    return muestras, rechazos


def concordancia_boceto(muestras: list[dict[str, Any]], banco: Banco, n: int = 300) -> float:
    """Fracción de celdas fijadas por ``componer_boceto`` que coinciden con la moda 4×4 del diorama."""
    from ..boceto import moda_4x4
    from ..comun import TOKEN_MASCARA
    ok = tot = 0
    for reg in muestras[:n]:
        d = componer_diorama(reg["ficha"], reg["formato"], reg["semilla"], banco)
        bos = componer_boceto(reg["ficha"], reg["formato"], reg["semilla"])
        real = moda_4x4(d.tokens)
        fij = bos != TOKEN_MASCARA
        ok += int((bos[fij] == real[fij]).sum())
        tot += int(fij.sum())
    return ok / max(1, tot)


# --------------------------------------------------------------------------- hoja de contacto

def hoja_contacto(muestras: list[dict[str, Any]], ruta: Path, raiz: Path | None = None, columnas: int = 5) -> Path:
    """PNG ×4 de cada muestra con su boceto ×16 al lado y la ficha debajo."""
    from PIL import ImageDraw
    raiz = raiz or dir_datos()
    celda_w, celda_h = 28 * 4 + 7 * 16 + 20, 24 * 4 + 44
    filas = (len(muestras) + columnas - 1) // columnas
    hoja = Image.new("RGBA", (columnas * celda_w, filas * celda_h), (48, 48, 48, 255))
    dib = ImageDraw.Draw(hoja)
    for k, reg in enumerate(muestras):
        x, y = (k % columnas) * celda_w + 4, (k // columnas) * celda_h + 4
        t = np.load(raiz / reg["ruta_tokens"])
        img = Image.fromarray(tokens_a_rgba(t), "RGBA").resize((t.shape[1] * 4, t.shape[0] * 4), Image.NEAREST)
        hoja.alpha_composite(img, (x, y))
        bos = componer_boceto(reg["ficha"], reg["formato"], reg["semilla"])
        bi = Image.fromarray(tokens_a_rgba(bos), "RGBA").resize((bos.shape[1] * 16, bos.shape[0] * 16), Image.NEAREST)
        hoja.alpha_composite(bi, (x + img.width + 8, y))
        f = reg["ficha"]
        texto = (f"{f['tema']} {f['momento']} {f['estacion']}\n{','.join(f['elementos'])}\n"
                 f"h={f['horizonte']} foco={f['foco']}")
        dib.multiline_text((x, y + 24 * 4 + 2), texto, fill=(230, 230, 230, 255), spacing=1)
    ruta.parent.mkdir(parents=True, exist_ok=True)
    hoja.save(ruta)
    return ruta


def main(argv=None) -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--n", type=int, default=20000, help="muestras aceptadas")
    ap.add_argument("--semilla", type=int, default=0)
    ap.add_argument("--contacto", type=int, default=40, help="muestras en la hoja de contacto (0 = ninguna)")
    ap.add_argument("--sin-guardar", action="store_true", help="solo cuenta (no escribe npy ni manifiesto)")
    args = ap.parse_args(argv)
    banco = Banco()
    muestras, rechazos = generar(args.n, semilla=args.semilla, banco=banco, guardar=not args.sin_guardar)
    print(f"aceptadas {len(muestras)}; rechazos {dict(rechazos)}")
    if not args.sin_guardar:
        n = manifiesto.escribir(muestras, ruta_manifiesto_dioramas(), fusionar=False)
        print(f"manifiesto {ruta_manifiesto_dioramas()} con {n} muestras")
        print(manifiesto.estadisticas(muestras))
        print(f"con boceto: {sum('boceto' in m for m in muestras)}")
        if args.contacto:
            idx = np.random.default_rng(args.semilla).permutation(len(muestras))[:args.contacto]
            print(hoja_contacto([muestras[i] for i in sorted(idx)], dir_dioramas() / "contacto.png"))
    print(f"concordancia boceto/moda 4×4: {concordancia_boceto(muestras, banco):.1%}")


if __name__ == "__main__":
    main()
