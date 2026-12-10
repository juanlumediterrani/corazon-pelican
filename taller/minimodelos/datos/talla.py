"""Pares sintéticos de etapas de talla para entrenar el tallista (receta §5.2).

Parte de siluetas de objetos del juego (texturas ya extraídas en ``dir_datos()/vanilla/``) y de
las tres originales de ``taller/esculturas.py``. Cada silueta se escala (×2 o ×1, nearest), se
centra y se apoya en la base como en el atlas, y se recolorea a la paleta de madera con el mismo
sombreado por luz (borde inferior/derecho en sombra, superior/izquierdo iluminado, veta).

Etapas:

* ``bloque``: caja que envuelve la silueta (con el chaflán superior del atlas);
* ``desbaste``: ~50 % entre la caja y la silueta (dilatación de la silueta hasta la mitad de la
  distancia máxima a ella, dentro de la caja);
* ``acabado``: la silueta con detalle interno (bordes de color del sprite original, en tono oscuro).

Pares: (vacío → bloque), (bloque → desbaste), (desbaste → acabado). ``mascara`` es la diferencia
de tokens entre etapas dilatada 1 px. Aumentos: espejo horizontal y desplazamiento de ±1 px.

Solo numpy y PIL. Los PNG del juego son propietarios: salen a ``dir_datos()/talla/``, nunca al repo.
Uso: ``python3 -m taller.minimodelos.datos.talla``.
"""
from __future__ import annotations

import argparse
import hashlib
from dataclasses import dataclass
from pathlib import Path
from typing import Any

import numpy as np
from PIL import Image, ImageDraw

from taller import esculturas
from taller.paleta import indice_de_nombre

from .. import ficha as _ficha
from ..comun import LADO_TALLA, TOKEN_TRANSPARENTE, dir_datos, rgba_a_tokens
from .manifiesto import crear_muestra, escribir, sha256_de, split_por_hash

L = LADO_TALLA
ETAPAS = ("bloque", "desbaste", "acabado")
# Mismas dimensiones que el atlas: la silueta descansa en y=32 y la peana ocupa y=33..36.
Y_BASE = 32
X_CENTRO = 20
MAX_ANCHO = 26
MAX_ALTO = 27
FRACCION_DESBASTE = 0.5
UMBRAL_DETALLE = 45.0
MAX_DETALLE = 0.2   # fracción máxima de la silueta con detalle

T = {n: indice_de_nombre(n) for n in
     ("sepia_sombra", "arena_lino", "madera_oscura", "roble_dorado", "ocre_marco")}

# --- Catálogo -----------------------------------------------------------------------------------
# (hoja, índice, motivo, tema, elementos). ``springobjects``: 24 columnas de 16x16, índice = ID del
# objeto. ``furniture``: 32 columnas de 16 px, con alto/ancho en celdas de la tercera columna de
# ``Data/Furniture``. Etiquetado verificado a ojo sobre la hoja de contacto.
_PEZ = (129, "anchoa"), (130, "atun"), (131, "sardina"), (132, "brema"), (136, "perca_negra"), \
    (137, "lubina"), (138, "trucha_arcoiris"), (139, "salmon"), (140, "lucioperca"), (141, "perca"), \
    (142, "carpa"), (143, "siluro"), (144, "lucio"), (145, "pez_sol"), (146, "salmonete"), \
    (147, "arenque"), (150, "pargo"), (159, "pez_carmesi"), (161, "pez_hielo"), (164, "pez_arena"), \
    (165, "carpa_escorpion"), (698, "esturion"), (699, "trucha_tigre"), (700, "pez_toro"), \
    (701, "tilapia"), (702, "locha"), (704, "dorado"), (705, "albacora"), (707, "lingcod"), (708, "halibut")
_ANIMALES = (148, "anguila"), (149, "pulpo"), (151, "calamar"), (162, "anguila_lava"), \
    (715, "langosta"), (716, "cangrejo_rio"), (717, "cangrejo"), (720, "gamba"), (721, "caracol")
_CONCHAS = (372, "almeja"), (392, "nautilo"), (393, "coral"), (394, "concha_arcoiris"), \
    (397, "erizo_mar"), (723, "ostra")
_SETAS = (257, "colmenilla"), (281, "rebozuelo"), (404, "seta_comun"), (420, "seta_roja"), \
    (422, "seta_morada")
_FLORES = (18, "narciso"), (22, "diente_leon"), (376, "amapola"), (402, "guisante_dulce"), \
    (418, "azafran"), (421, "girasol"), (591, "tulipan"), (593, "aleli"), (595, "rosa_hada"), \
    (597, "azul_jazz")
_HOJAS = (250, "col_rizada"), (259, "helecho"), (20, "puerro")
_FRUTAS = (88, "coco"), (90, "fruto_cactus"), (91, "platano"), (254, "melon"), (256, "tomate"), \
    (258, "arandano"), (260, "guindilla"), (613, "manzana"), (634, "albaricoque"), \
    (635, "naranja"), (636, "melocoton"), (637, "granada"), (638, "cereza"), (398, "uva"), \
    (400, "fresa"), (410, "mora"), (296, "frambuesa")
_HORTALIZAS = (24, "chirivia"), (190, "coliflor"), (192, "patata"), (264, "rabano"), \
    (266, "repollo_rojo"), (272, "berenjena"), (276, "calabaza"), (284, "remolacha")
_GEMAS = (60, "esmeralda"), (62, "aguamarina"), (64, "rubi"), (66, "amatista"), (68, "topacio"), \
    (70, "jade"), (72, "diamante"), (74, "prismatica"), (84, "lagrima_helada")
_OBJETOS = (93, "antorcha", "bodegon", ("vela",)), (94, "punta_flecha", "abstracto", ()), \
    (388, "madera", "abstracto", ("arbol",)), (736, "espada_oxidada", "abstracto", ())

CATALOGO: list[dict[str, Any]] = []


def _anadir(hoja: str, filas, tema: str, elementos: tuple[str, ...], tam: tuple[int, int] = (1, 1)) -> None:
    for idx, motivo in filas:
        CATALOGO.append({"hoja": hoja, "indice": idx, "motivo": motivo, "tema": tema,
                         "elementos": list(elementos), "tam": tam})


_anadir("springobjects", _PEZ, "fauna", ("pez",))
_anadir("springobjects", _ANIMALES, "fauna", ("animal",))
_anadir("springobjects", _CONCHAS, "marina", ("playa",))
_anadir("springobjects", _SETAS, "flora", ("seta",))
_anadir("springobjects", _FLORES, "flora", ("flor",))
_anadir("springobjects", _HOJAS, "flora", ("hoja",))
_anadir("springobjects", _FRUTAS, "bodegon", ("fruta",))
_anadir("springobjects", _HORTALIZAS, "flora", ("cultivo",))
_anadir("springobjects", _GEMAS, "abstracto", ("roca",))
for _i, _m, _t, _e in _OBJETOS:
    _anadir("springobjects", [(_i, _m)], _t, _e)
# Muebles/figuras (hoja furniture; tam = celdas de ancho x alto).
for _i, _m, _t, _e, _tam in (
        (1305, "estatua_gallina", "fauna", ("animal",), (1, 2)),
        (1306, "escultura_leah", "abstracto", (), (1, 2)),
        (1299, "jarron_obsidiana", "bodegon", ("jarron",), (1, 2)),
        (1365, "oso_futan", "fauna", ("animal",), (1, 1)),
        (1369, "farol_decorativo", "edificio", ("farol",), (1, 1)),
        (1362, "planta_pequena", "flora", ("arbusto",), (1, 1)),
        (1364, "cuenco_decorativo", "bodegon", ("jarron",), (1, 1)),
        (1376, "planta_casa", "flora", ("arbusto",), (1, 2)),
        (1380, "planta_casa_alta", "flora", ("hoja",), (1, 2)),
        (1375, "estatua_serpiente", "fauna", ("animal",), (1, 3)),
        (1373, "estatua_bobo", "abstracto", (), (2, 3)),
        (1371, "estatua_wumbus", "abstracto", (), (2, 3))):
    _anadir("furniture", [(_i, _m)], _t, _e, _tam)

# Motivos originales del atlas: ficha por defecto.
_FICHA_ATLAS = {"ola": ("marina", ["mar"]), "hoja": ("flora", ["hoja"]), "arco": ("edificio", ["puente"])}

# La lista del tallista: la base de ``ficha`` y los motivos nuevos, en orden estable.
MOTIVOS_TALLA: tuple[str, ...] = (*_ficha.MOTIVOS_TALLA_BASE,
                                  *dict.fromkeys(c["motivo"] for c in CATALOGO if c["motivo"] not in _ficha.MOTIVOS_TALLA_BASE))

_HOJAS_PNG = {"springobjects": "Maps/springobjects.png", "furniture": "TileSheets/furniture.png"}
_COLUMNAS = {"springobjects": 24, "furniture": 32}


@dataclass
class Silueta:
    """Silueta ya colocada en la celda de 40x40 (máscara y color original para el detalle)."""
    motivo: str
    fuente: str
    sha256: str
    mascara: np.ndarray  # (40, 40) bool
    rgb: np.ndarray      # (40, 40, 3) uint8
    tema: str
    elementos: list[str]
    atlas: tuple[np.ndarray, ...] | None = None  # etapas exactas del atlas (solo motivos originales)


# --- Utilidades morfológicas (numpy) -------------------------------------------------------------
def dilatar(m: np.ndarray, radio: int = 1) -> np.ndarray:
    """Dilatación cuadrada de ``radio`` píxeles."""
    p = np.pad(m, radio)
    out = np.zeros_like(m, dtype=bool)
    for dy in range(2 * radio + 1):
        for dx in range(2 * radio + 1):
            out |= p[dy:dy + m.shape[0], dx:dx + m.shape[1]]
    return out


def rellenar_huecos(m: np.ndarray) -> np.ndarray:
    """Rellena los huecos interiores (todo lo no alcanzable desde el borde)."""
    exterior = np.zeros_like(m, dtype=bool)
    exterior[0, :] = exterior[-1, :] = exterior[:, 0] = exterior[:, -1] = True
    exterior &= ~m
    while True:
        p = np.pad(exterior, 1)
        nuevo = (p[:-2, 1:-1] | p[2:, 1:-1] | p[1:-1, :-2] | p[1:-1, 2:] | exterior) & ~m
        if (nuevo == exterior).all():
            return ~exterior
        exterior = nuevo


def distancia(m: np.ndarray) -> np.ndarray:
    """Distancia euclídea de cada píxel al píxel verdadero más cercano."""
    ys, xs = np.nonzero(m)
    gy, gx = np.indices(m.shape)
    d = (gy[..., None] - ys) ** 2 + (gx[..., None] - xs) ** 2
    return np.sqrt(d.min(-1))


# --- Etapas --------------------------------------------------------------------------------------
def caja(sil: np.ndarray) -> np.ndarray:
    """Bloque: bbox de la silueta + 1 px de margen (apoyado en la base), con chaflán superior."""
    ys, xs = np.nonzero(sil)
    x0, x1, y0, y1 = max(xs.min() - 1, 0), min(xs.max() + 1, L - 1), max(ys.min() - 1, 0), ys.max()
    b = np.zeros_like(sil, dtype=bool)
    b[y0:y1 + 1, x0:x1 + 1] = True
    c = min(3, (x1 - x0) // 3, (y1 - y0) // 3)
    for i in range(c):
        for j in range(c - i):
            b[y0 + j, x0 + i] = b[y0 + j, x1 - i] = False
    return b | sil


def etapas_de(sil: np.ndarray) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Máscaras ``(bloque, desbaste, acabado)`` con acabado ⊂ desbaste ⊂ bloque."""
    bloque = caja(sil)
    d = distancia(sil)
    radio = FRACCION_DESBASTE * d[bloque].max()
    desbaste = ((d <= radio) & bloque) | sil
    return bloque, desbaste, sil


def detalle_interno(sil: np.ndarray, rgb: np.ndarray) -> np.ndarray:
    """Píxeles (el lado más oscuro) donde el sprite original cambia mucho de color."""
    lum = rgb @ np.array([0.3, 0.59, 0.11])
    puntos = np.zeros(sil.shape)
    for a, b in ((np.s_[:, 1:], np.s_[:, :-1]), (np.s_[1:, :], np.s_[:-1, :])):
        valido = sil[a] & sil[b]
        dif = np.where(valido, np.abs(lum[a] - lum[b]), 0.0)
        oscuro_a = lum[a] < lum[b]
        for sel, ok in ((a, oscuro_a), (b, ~oscuro_a)):
            sub = puntos[sel]
            np.maximum(sub, np.where(ok, dif, 0.0), out=sub)
    puntos[~sil] = 0
    marcados = puntos > UMBRAL_DETALLE
    maximo = int(MAX_DETALLE * sil.sum())
    if marcados.sum() > maximo > 0:
        marcados = puntos >= np.sort(puntos[marcados])[-maximo]
    return marcados


def pintar(mascara: np.ndarray, caja_ref: np.ndarray, detalle: np.ndarray | None = None) -> np.ndarray:
    """Tokens ``(40, 40)`` de una etapa con el sombreado del atlas (+ peana)."""
    t = np.full((L, L), TOKEN_TRANSPARENTE, dtype=np.int64)
    p = np.pad(mascara, 1)
    der, aba = p[1:-1, 2:], p[2:, 1:-1]
    izq, arr = p[1:-1, :-2], p[:-2, 1:-1]
    xs_caja = np.nonzero(caja_ref.any(0))[0]
    x_sombra = xs_caja.min() + round(0.64 * (xs_caja.max() - xs_caja.min()))
    gy, gx = np.indices((L, L))
    sombra = (gx > x_sombra) | ((gx + gy // 5) % 12 == 0)
    color = np.where(~der | ~aba, T["sepia_sombra"],
            np.where(~izq | ~arr, T["arena_lino"],
            np.where(sombra, T["madera_oscura"], T["roble_dorado"])))
    if detalle is not None:
        interior = (der & aba & izq & arr)
        color = np.where(detalle & interior & (color == T["roble_dorado"]), T["madera_oscura"], color)
        color = np.where(detalle & interior & (color == T["madera_oscura"]) & sombra, T["sepia_sombra"], color)
    t[mascara] = color[mascara]
    t[33:37, 6:34] = T["sepia_sombra"]
    t[33, 7:33] = T["ocre_marco"]
    return t


def mascara_cambio(antes: np.ndarray, despues: np.ndarray) -> np.ndarray:
    """Diferencia de tokens entre etapas dilatada 1 px (uint8 40x40)."""
    return dilatar(antes != despues, 1).astype(np.uint8)


# --- Fuentes -------------------------------------------------------------------------------------
def _hoja(nombre: str) -> np.ndarray:
    ruta = dir_datos() / "vanilla" / _HOJAS_PNG[nombre]
    return np.asarray(Image.open(ruta).convert("RGBA"))


def _colocar(recorte: np.ndarray) -> tuple[np.ndarray, np.ndarray, int] | None:
    """Recorta al bbox, rellena huecos, escala ×2/×1 y coloca en la celda; None si no cabe."""
    alfa = recorte[..., 3] >= 128
    if alfa.sum() < 12:
        return None
    ys, xs = np.nonzero(alfa)
    sub = recorte[ys.min():ys.max() + 1, xs.min():xs.max() + 1, :3]
    m = rellenar_huecos(alfa[ys.min():ys.max() + 1, xs.min():xs.max() + 1])
    h, w = m.shape
    esc = 2 if (2 * w <= MAX_ANCHO and 2 * h <= MAX_ALTO) else 1 if (w <= MAX_ANCHO and h <= MAX_ALTO) else 0
    if not esc:
        return None
    m = np.kron(m, np.ones((esc, esc), dtype=bool))
    sub = np.kron(sub, np.ones((esc, esc, 1), dtype=np.uint8))
    h, w = m.shape
    x0, y0 = X_CENTRO - w // 2, Y_BASE + 1 - h
    mascara = np.zeros((L, L), dtype=bool)
    rgb = np.zeros((L, L, 3), dtype=np.uint8)
    mascara[y0:y0 + h, x0:x0 + w] = m
    rgb[y0:y0 + h, x0:x0 + w] = sub
    return mascara, rgb, esc


def siluetas_vanilla() -> list[Silueta]:
    hojas: dict[str, np.ndarray] = {}
    out = []
    for c in CATALOGO:
        hoja = hojas.setdefault(c["hoja"], _hoja(c["hoja"]))
        cols = _COLUMNAS[c["hoja"]]
        x, y = (c["indice"] % cols) * 16, (c["indice"] // cols) * 16
        ancho, alto = c["tam"][0] * 16, c["tam"][1] * 16
        recorte = hoja[y:y + alto, x:x + ancho]
        colocada = _colocar(recorte)
        if colocada is None:
            continue
        mascara, rgb, _ = colocada
        out.append(Silueta(c["motivo"], f"vanilla:{_HOJAS_PNG[c['hoja']]}#{c['indice']}",
                           sha256_de(np.ascontiguousarray(recorte)), mascara, rgb, c["tema"], c["elementos"]))
    return out


def siluetas_atlas() -> list[Silueta]:
    """Las tres originales: silueta = acabado del atlas; guarda además las etapas exactas."""
    atlas = np.asarray(esculturas.crear_atlas())
    out = []
    for fila, motivo in enumerate(esculturas.MOTIVOS):
        celdas = [atlas[fila * L:(fila + 1) * L, e * L:(e + 1) * L] for e in range(3)]
        tema, elementos = _FICHA_ATLAS[motivo]
        mascara = celdas[2][..., 3] > 0
        mascara[Y_BASE + 1:] = False
        out.append(Silueta(motivo, f"atlas:esculturas#{motivo}", sha256_de(np.ascontiguousarray(atlas[fila * L:(fila + 1) * L])),
                           mascara, np.zeros((L, L, 3), np.uint8), tema, elementos,
                           tuple(rgba_a_tokens(c) for c in celdas)))
    return out


# --- Variantes y registros -----------------------------------------------------------------------
VARIANTES = tuple((f"{'espejo' if e else 'orig'}_dx{dx:+d}".replace("+", "p").replace("-", "m"), e, dx)
                  for e in (False, True) for dx in (0, 1, -1))


def _variante(s: Silueta, espejo: bool, dx: int) -> tuple[np.ndarray, np.ndarray]:
    m, rgb = s.mascara, s.rgb
    if espejo:
        m, rgb = m[:, ::-1], rgb[:, ::-1]
    return np.roll(m, dx, 1), np.roll(rgb, dx, 1)


def pares_de(s: Silueta, espejo: bool, dx: int) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Tokens ``(bloque, desbaste, acabado)`` de una variante de la silueta."""
    m, rgb = _variante(s, espejo, dx)
    bloque, desbaste, acabado = etapas_de(m)
    det = detalle_interno(m, rgb.astype(float)) if rgb.any() else None
    return (pintar(bloque, bloque), pintar(desbaste, bloque), pintar(acabado, bloque, det))


def ficha_de(s: Silueta) -> dict[str, Any]:
    return _ficha.normalizar({"formato": "talla", "tema": s.tema, "elementos": s.elementos})


def generar(destino: Path | None = None) -> list[dict[str, Any]]:
    """Escribe tokens y máscaras en ``dir_datos()/talla/`` y devuelve los registros del manifiesto."""
    raiz = dir_datos()
    sub = raiz / "talla"
    sub.mkdir(parents=True, exist_ok=True)

    def guardar(nombre: str, arr: np.ndarray) -> str:
        np.save(sub / f"{nombre}.npy", arr)
        return f"talla/{nombre}.npy"

    vacio = guardar("vacio", np.full((L, L), TOKEN_TRANSPARENTE, dtype=np.int64))
    vacio_t = np.full((L, L), TOKEN_TRANSPARENTE, dtype=np.int64)
    registros: list[dict[str, Any]] = []
    for s in (*siluetas_atlas(), *siluetas_vanilla()):
        vistos: set[str] = set()
        trabajos = [("atlas", s.atlas)] if s.atlas else []
        for nombre, esp, dx in VARIANTES:
            trabajos.append((nombre, pares_de(s, esp, dx)))
        for nombre, etapas in trabajos:
            clave = sha256_de(np.stack(etapas))
            if clave in vistos:
                continue
            vistos.add(clave)
            rutas, base_id = {}, f"talla_{s.motivo}_{nombre}"
            for etapa, tokens in zip(ETAPAS, etapas):
                rutas[etapa] = guardar(f"{base_id}_{etapa}", tokens.astype(np.int64))
            anterior, previo_t = vacio, vacio_t
            for etapa, tokens in zip(ETAPAS, etapas):
                mascara = guardar(f"{base_id}_{etapa}_m", mascara_cambio(previo_t, tokens))
                m = crear_muestra(id=f"{base_id}_{etapa}", ruta_tokens=rutas[etapa], formato="talla",
                                  ficha=ficha_de(s), fuente=s.fuente, uso="personal",
                                  sha256_origen=s.sha256, transformacion=f"talla:{etapa};variante={nombre}",
                                  procedencia_ficha="auto", split=split_por_hash(f"{s.motivo}_{s.fuente}"))
                m.update(motivo=s.motivo, etapa=etapa, previo=anterior, mascara=mascara)
                registros.append(m)
                anterior, previo_t = rutas[etapa], tokens
    return registros


# --- Hoja de contacto ----------------------------------------------------------------------------
def hoja_contacto(motivos: list[str] | None = None, escala: int = 4, columnas: int = 2,
                  ruta: Path | None = None) -> Path:
    """PNG de control: una fila por motivo con sus 3 etapas (RGBA sobre gris), ``columnas`` bloques."""
    from ..comun import tokens_a_rgba
    todas = {s.motivo: s for s in (*siluetas_atlas(), *siluetas_vanilla())}
    if motivos is None:
        paso = max(1, len(todas) // 20)
        motivos = list(todas)[::paso][:20]
    filas = -(-len(motivos) // columnas)
    ancho, alto = L * escala, L * escala
    lienzo = Image.new("RGBA", (columnas * 3 * ancho, filas * (alto + 12)), (70, 90, 70, 255))
    dib = ImageDraw.Draw(lienzo)
    for i, mot in enumerate(motivos):
        c, f = divmod(i, filas)
        for e, tokens in enumerate(pares_de(todas[mot], False, 0)):
            im = Image.fromarray(tokens_a_rgba(tokens), "RGBA").resize((ancho, alto), Image.NEAREST)
            lienzo.alpha_composite(im, ((c * 3 + e) * ancho, f * (alto + 12) + 12))
        dib.text((c * 3 * ancho + 2, f * (alto + 12)), mot, fill="white")
    ruta = ruta or (dir_datos() / "talla" / "contacto.png")
    ruta.parent.mkdir(parents=True, exist_ok=True)
    lienzo.save(ruta)
    return ruta


def main(argv=None) -> None:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--solo-contacto", action="store_true", help="solo regenera la hoja de contacto")
    ap.add_argument("--motivo", action="append", help="motivo para la hoja de contacto (repetible)")
    args = ap.parse_args(argv)
    if not args.solo_contacto:
        regs = generar()
        n = escribir(regs, dir_datos() / "manifiesto_talla.jsonl", fusionar=False)
        print(f"{n} registros en manifiesto_talla.jsonl; {len({r['motivo'] for r in regs})} motivos")
    print(hoja_contacto(args.motivo))


if __name__ == "__main__":
    main()
