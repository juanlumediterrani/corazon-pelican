"""Datos de entrenamiento de los minimodelos: manifiesto JSONL, cubos de tamaño y aumentos.

Formato del manifiesto de entrenamiento
=======================================

Un fichero JSONL, **una muestra por línea**::

    {"ruta_tokens": "sintetico/pintor/000001.npy",
     "formato": "cuadro_mediano",
     "ficha": {"tema": "paisaje", "elementos": ["arbol", "sol"], "momento": "atardecer",
               "estacion": "otono", "colores": ["ocre_marco"], "horizonte": "medio", "foco": "izquierda"},
     "boceto": "sintetico/pintor/000001.boceto.npy",
     "previo": "sintetico/talla/000001.previo.npy",
     "mascara": "sintetico/talla/000001.mascara.npy",
     "split": "val"}

- ``ruta_tokens`` (obligatorio): ``.npy`` con el objetivo ``(H, W)`` de tokens enteros (se lee como
  ``int64``): ``0..31`` colores de ``PALETA_VANILLA``, ``32`` transparente. Nunca ``33``.
  Las rutas relativas se resuelven contra ``comun.dir_datos()`` (o la ``raiz`` que se pase);
  también se admiten absolutas.
- ``formato`` (obligatorio): ``boceto`` 24×24, ``cuadro_pequeno`` 12×16 (ancho×alto, es decir
  ``(16, 12)`` en ``(H, W)``), ``cuadro_mediano`` 28×24 (``(24, 28)``) o ``talla`` 40×40. La forma
  del ``.npy`` debe coincidir.
- ``ficha`` (obligatorio, puede ser ``{}``): ficha visual de ``ficha.py`` para el pintor. Para el
  tallista: ``{"motivo": "<nombre>", "etapa": "bloque" | "desbaste" | "acabado"}`` (etapa
  **objetivo**). Los motivos que no estén en ``MOTIVOS_TALLA_BASE`` se añaden al vocabulario de la
  corrida en orden alfabético y se guardan en el checkpoint y en ``meta.json``.
- ``boceto`` (opcional, pintor): ``.npy`` ``(H/4, W/4)`` de tokens; ``33`` = celda sin boceto. Si
  falta, el *dataset* deriva uno del objetivo (moda por bloque 4×4) con probabilidad
  ``p_boceto_auto`` para que la red aprenda a usar el canal.
- ``previo`` (obligatorio en tallista): ``.npy`` ``(40, 40)`` de la etapa anterior.
- ``mascara`` (opcional, tallista): ``.npy`` ``(40, 40)`` bool/uint8, 1 = editable. Si falta, se
  calcula como la diferencia ``previo ≠ objetivo`` dilatada 1 píxel.
- ``split`` (opcional, el de ``datos/manifiesto.py``): ``"train"``, ``"val"`` o ``"eval_estilo"``
  (cuadros vanilla de referencia: ni se entrenan ni se usan en validación). Si falta, ~5 % a
  validación por hash estable de ``ruta_tokens``.
- ``motivo`` / ``etapa`` en el **nivel superior** del registro (como los escribe
  ``datos/talla.py``) equivalen a ponerlos dentro de ``ficha``.

Cualquier otra clave (``fuente``, ``licencia``, ``sha256``…) se ignora aquí: es del manifiesto de
fuentes (receta §5).
"""
from __future__ import annotations

import argparse
import hashlib
import json
import math
from collections import defaultdict
from collections.abc import Iterator
from pathlib import Path
from typing import Any

import numpy as np
import torch
from torch.utils.data import Dataset, Sampler

from .comun import FORMATOS_ENTRENAMIENTO, LADO_TALLA, N_CLASES, TAMANOS_PINTOR, TOKEN_TRANSPARENTE, dir_datos
from .ficha import COLORES, MOTIVOS_TALLA_BASE
from .inferencia import ETAPAS_TALLA, codificar_condicion, incondicional, tamano_formato

_ESPEJO_FOCO = {"izquierda": "derecha", "derecha": "izquierda"}


def leer_manifiesto(ruta: Path) -> list[dict[str, Any]]:
    lineas = []
    with open(ruta, encoding="utf-8") as f:
        for n, linea in enumerate(f, 1):
            linea = linea.strip()
            if not linea:
                continue
            reg = json.loads(linea)
            for clave in ("ruta_tokens", "formato"):
                if clave not in reg:
                    raise ValueError(f"{ruta}:{n}: falta «{clave}»")
            if reg["formato"] not in FORMATOS_ENTRENAMIENTO:
                raise ValueError(f"{ruta}:{n}: formato desconocido {reg['formato']}")
            reg["ficha"] = dict(reg.get("ficha") or {})
            for clave in ("motivo", "etapa"):
                if reg.get(clave) and clave not in reg["ficha"]:
                    reg["ficha"][clave] = reg[clave]
            lineas.append(reg)
    return lineas


def particion(reg: dict[str, Any], frac_val: float = 0.05) -> str:
    """``train``, ``val`` o ``eval_estilo`` (este último no entra ni en entrenamiento ni en validación)."""
    if reg.get("split"):
        return str(reg["split"])
    h = int(hashlib.sha256(reg["ruta_tokens"].encode()).hexdigest()[:8], 16)
    return "val" if h / 0xFFFFFFFF < frac_val else "train"


def es_validacion(reg: dict[str, Any], frac_val: float = 0.05) -> bool:
    return particion(reg, frac_val) == "val"


def motivos_de_manifiesto(lineas: list[dict[str, Any]]) -> list[str]:
    nuevos = sorted({r["ficha"].get("motivo") for r in lineas if r["ficha"].get("motivo")} - set(MOTIVOS_TALLA_BASE))
    return [*MOTIVOS_TALLA_BASE, *nuevos]


def dilatar(m: np.ndarray, pasos: int = 1) -> np.ndarray:
    """Dilatación binaria 3×3 (conectividad 8)."""
    m = np.asarray(m, dtype=bool)
    for _ in range(pasos):
        p = np.pad(m, 1)
        out = np.zeros_like(m)
        for dy in range(3):
            for dx in range(3):
                out |= p[dy : dy + m.shape[0], dx : dx + m.shape[1]]
        m = out
    return m


def boceto_de(tokens: np.ndarray) -> np.ndarray:
    """Rejilla ÷4 por moda de cada bloque 4×4 (empates al token menor)."""
    alto, ancho = tokens.shape
    bloques = tokens.reshape(alto // 4, 4, ancho // 4, 4).transpose(0, 2, 1, 3).reshape(alto // 4, ancho // 4, 16)
    cuentas = np.zeros((alto // 4, ancho // 4, N_CLASES), dtype=np.int64)
    for k in range(16):
        np.add.at(cuentas, (*np.indices((alto // 4, ancho // 4)), bloques[..., k]), 1)
    return cuentas.argmax(-1).astype(np.int64)


def _cargar(raiz: Path, ruta: str) -> np.ndarray:
    p = Path(ruta)
    return np.load(p if p.is_absolute() else raiz / p)


class DatosMinimodelo(Dataset):
    """Muestras del manifiesto, precargadas en memoria (son diminutas).

    Cada elemento es un dict de tensores: ``objetivo (H, W)``, ``editable (H, W) bool`` y las
    entradas de condición de la red (``inferencia.entradas_red``) sin eje de lote.
    """

    def __init__(
        self,
        lineas: list[dict[str, Any]],
        modo: str,
        *,
        raiz: Path | None = None,
        entrenamiento: bool = True,
        p_dropout_cond: float = 0.1,
        p_boceto_auto: float = 0.5,
        motivos: list[str] | None = None,
    ) -> None:
        if modo not in ("pintor", "tallista"):
            raise ValueError(f"modo desconocido: {modo}")
        self.modo = modo
        self.entrenamiento = entrenamiento
        self.p_dropout_cond = p_dropout_cond if entrenamiento else 0.0
        self.p_boceto_auto = p_boceto_auto
        self.motivos = motivos or motivos_de_manifiesto(lineas)
        raiz = Path(raiz) if raiz is not None else dir_datos()
        self.registros: list[dict[str, Any]] = []
        for reg in lineas:
            if (modo == "tallista") != (reg["formato"] == "talla"):
                continue
            obj = _cargar(raiz, reg["ruta_tokens"]).astype(np.int64)
            if obj.shape != tamano_formato(reg["formato"]):
                raise ValueError(f"{reg['ruta_tokens']}: forma {obj.shape} ≠ {tamano_formato(reg['formato'])}")
            if obj.min() < 0 or obj.max() >= N_CLASES:
                raise ValueError(f"{reg['ruta_tokens']}: tokens fuera de 0..{N_CLASES - 1}")
            m: dict[str, Any] = {"objetivo": obj, "formato": reg["formato"], "ficha": reg["ficha"]}
            if reg.get("boceto"):
                m["boceto"] = _cargar(raiz, reg["boceto"]).astype(np.int64)
            if modo == "tallista":
                previo = _cargar(raiz, reg["previo"]).astype(np.int64)
                m["previo"] = previo
                m["mascara"] = (
                    _cargar(raiz, reg["mascara"]).astype(bool) if reg.get("mascara") else dilatar(previo != obj)
                )
            self.registros.append(m)

    def __len__(self) -> int:
        return len(self.registros)

    def forma(self, i: int) -> tuple[int, int]:
        return self.registros[i]["objetivo"].shape

    def __getitem__(self, i: int) -> dict[str, torch.Tensor]:
        m = self.registros[i]
        obj = m["objetivo"]
        ficha = dict(m["ficha"])
        boceto = m.get("boceto")
        if self.modo == "pintor" and boceto is None and self.entrenamiento:
            if torch.rand(()).item() < self.p_boceto_auto:
                boceto = boceto_de(obj)
        previo, mascara = m.get("previo"), m.get("mascara")

        if self.entrenamiento and torch.rand(()).item() < 0.5:  # espejo horizontal (nunca vertical)
            obj = obj[:, ::-1]
            boceto = None if boceto is None else boceto[:, ::-1]
            previo = None if previo is None else previo[:, ::-1]
            mascara = None if mascara is None else mascara[:, ::-1]
            if ficha.get("foco") in _ESPEJO_FOCO:
                ficha["foco"] = _ESPEJO_FOCO[ficha["foco"]]

        cond = codificar_condicion(
            self.modo, ficha, m["formato"], boceto=boceto, previo=previo, mascara=mascara, motivos=self.motivos
        )
        if self.p_dropout_cond > 0 and torch.rand(()).item() < self.p_dropout_cond:
            cond = incondicional(self.modo, cond)
        editable = cond["mascara"] > 0 if self.modo == "tallista" else np.ones(obj.shape, dtype=bool)
        out = {k: torch.from_numpy(np.array(v, order="C")) for k, v in cond.items()}
        out["objetivo"] = torch.from_numpy(np.array(obj, order="C"))
        out["editable"] = torch.from_numpy(np.array(editable, order="C"))
        return out


class LotesPorCubo(Sampler[list[int]]):
    """*Batch sampler* que solo junta muestras del mismo tamaño (cubo por ``(H, W)``)."""

    def __init__(self, datos: DatosMinimodelo, lote: int, *, barajar: bool = True, semilla: int = 0) -> None:
        self.lote = lote
        self.barajar = barajar
        self.semilla = semilla
        self.epoca = 0
        cubos: dict[tuple[int, int], list[int]] = defaultdict(list)
        for i in range(len(datos)):
            cubos[datos.forma(i)].append(i)
        self.cubos = dict(sorted(cubos.items()))

    def set_epoca(self, epoca: int) -> None:
        self.epoca = epoca

    def _lotes(self) -> list[list[int]]:
        rng = np.random.default_rng(self.semilla + 1009 * self.epoca)
        lotes = []
        for idx in self.cubos.values():
            idx = list(rng.permutation(idx)) if self.barajar else list(idx)
            lotes += [[int(j) for j in idx[k : k + self.lote]] for k in range(0, len(idx), self.lote)]
        if self.barajar:
            lotes = [lotes[j] for j in rng.permutation(len(lotes))]
        return lotes

    def __iter__(self) -> Iterator[list[int]]:
        return iter(self._lotes())

    def __len__(self) -> int:
        return sum(math.ceil(len(v) / self.lote) for v in self.cubos.values())


# ---------------------------------------------------------------------------
# Datos sintéticos para humo y tests: formas geométricas con fichas coherentes.
# ---------------------------------------------------------------------------

_T = {c: i for i, c in enumerate(COLORES)}
_CIELO = {"manana": "bruma_azulada", "mediodia": "azul_pizarra", "atardecer": "oro_atardecer", "noche": "pizarra_nocturna"}
_SUELO = {"primavera": "brote_claro", "verano": "verde_hoja", "otono": "ocre_marco", "invierno": "blanco_lienzo"}
_COPA = {"primavera": "verde_bosque", "verano": "verde_bosque", "otono": "terracota", "invierno": "pino_profundo"}
_HORIZONTE = {"alto": 1 / 3, "medio": 1 / 2, "bajo": 2 / 3}
_FOCO = {"izquierda": 0.25, "centro": 0.5, "derecha": 0.75}


def _disco(alto: int, ancho: int, cy: float, cx: float, r: float) -> np.ndarray:
    yy, xx = np.mgrid[0:alto, 0:ancho]
    return (yy + 0.5 - cy) ** 2 + (xx + 0.5 - cx) ** 2 <= r * r


def escena_sintetica(rng: np.random.Generator, formato: str) -> tuple[np.ndarray, dict[str, Any]]:
    """Paisaje de juguete: cielo por momento, suelo por estación, objetos por elementos y foco."""
    alto, ancho = tamano_formato(formato)
    momento = str(rng.choice(list(_CIELO)))
    estacion = str(rng.choice(list(_SUELO)))
    horizonte = str(rng.choice(list(_HORIZONTE)))
    foco = str(rng.choice(list(_FOCO)))
    elementos: list[str] = []
    principal = str(rng.choice(["arbol", "casa", "montana"]))
    elementos.append(principal)
    astro = "luna" if momento == "noche" else "sol"
    if rng.random() < 0.7:
        elementos.append(astro)
    if rng.random() < 0.4:
        elementos.append("agua")
    if momento == "noche" and rng.random() < 0.6:
        elementos.append("estrellas")
    elif momento != "noche" and rng.random() < 0.4:
        elementos.append("nube")

    img = np.full((alto, ancho), _T[_CIELO[momento]], dtype=np.int64)
    hy = int(round(alto * _HORIZONTE[horizonte]))
    img[hy:] = _T[_SUELO[estacion]]
    if "agua" in elementos:
        img[max(hy, alto - max(2, alto // 5)) :] = _T["azul_lago"]
    fx = ancho * _FOCO[foco]
    if "estrellas" in elementos:
        for _ in range(max(2, ancho // 6)):
            y, x = rng.integers(0, max(1, hy - 1)), rng.integers(0, ancho)
            img[y, x] = _T["luz_amarilla"]
    if astro in elementos:
        ax = ancho - fx
        r = max(1.5, alto / 9)
        img[_disco(alto, ancho, alto * 0.18 + r, ax, r)] = _T["luz_amarilla" if astro == "sol" else "nube_fria"]
    if "nube" in elementos:
        cx = rng.uniform(ancho * 0.2, ancho * 0.8)
        y0 = max(1, int(alto * 0.12))
        img[y0 : y0 + max(1, alto // 12), int(cx - ancho / 8) : int(cx + ancho / 8)] = _T["blanco_lienzo"]
    tam = max(3, alto // 3)
    x0 = int(round(fx))
    if principal == "arbol":
        img[max(0, hy - tam // 2) : min(alto, hy + 1), x0 : x0 + 1] = _T["madera_oscura"]
        img[_disco(alto, ancho, hy - tam // 2, x0 + 0.5, tam / 2.4)] = _T[_COPA[estacion]]
    elif principal == "casa":
        lado = max(3, tam)
        img[max(0, hy - lado + 1) : hy + 1, max(0, x0 - lado // 2) : x0 + lado // 2 + 1] = _T["madera_calida"]
        for k in range(lado // 2 + 1):
            y = hy - lado + 1 - k
            if 0 <= y < alto:
                img[y, max(0, x0 - lado // 2 + k) : x0 + lado // 2 + 1 - k] = _T["granate_barro"]
    else:
        alt_m = int(alto * 0.4)
        for k in range(alt_m):
            y = hy - k
            if 0 <= y < alto:
                semi = int((alt_m - k) * 0.9)
                img[y, max(0, x0 - semi) : x0 + semi + 1] = _T["gris_piedra" if estacion != "invierno" else "nube_fria"]
    valores, cuentas = np.unique(img, return_counts=True)
    colores = [COLORES[v] for v in valores[np.argsort(-cuentas, kind="stable")][:3]]
    ficha = {
        "tema": "marina" if "agua" in elementos else "paisaje",
        "elementos": elementos[:4],
        "momento": momento,
        "estacion": estacion,
        "colores": colores,
        "horizonte": horizonte,
        "foco": foco,
    }
    return img, ficha


_MOTIVOS_SINTETICOS = ("luna", "rombo", "pino", "arco")


def _silueta(rng: np.random.Generator, motivo: str) -> np.ndarray:
    n = LADO_TALLA
    r = rng.uniform(8, 13)
    cy, cx = rng.uniform(17, 23), rng.uniform(17, 23)
    yy, xx = np.mgrid[0:n, 0:n] + 0.5
    if motivo == "luna":
        return (_disco(n, n, cy, cx, r)) & ~_disco(n, n, cy - r * 0.3, cx + r * 0.45, r * 0.8)
    if motivo == "rombo":
        return np.abs(yy - cy) + np.abs(xx - cx) * 1.3 <= r
    if motivo == "pino":
        return (yy >= cy - r) & (yy <= cy + r) & (np.abs(xx - cx) <= (yy - (cy - r)) * 0.5)
    d = np.sqrt((yy - cy - r * 0.4) ** 2 + (xx - cx) ** 2)
    return (d <= r) & (d >= r * 0.55) & (yy <= cy + r * 0.4)


def _pintar_madera(m: np.ndarray) -> np.ndarray:
    img = np.full(m.shape, TOKEN_TRANSPARENTE, dtype=np.int64)
    img[m] = _T["roble_dorado"]
    borde = m & ~(np.roll(m, 1, 0) & np.roll(m, -1, 0) & np.roll(m, 1, 1) & np.roll(m, -1, 1))
    sombra = m & ~np.roll(m, -1, 1)
    luz = m & ~np.roll(m, 1, 0)
    img[luz] = _T["ocre_marco"]
    img[sombra] = _T["madera_calida"]
    img[borde & ~luz & ~sombra] = _T["madera_oscura"]
    return img


def etapas_talla(rng: np.random.Generator, motivo: str) -> list[np.ndarray]:
    """``[vacío, bloque, desbaste, acabado]`` de una silueta sintética."""
    sil = _silueta(rng, motivo)
    ys, xs = np.nonzero(sil)
    caja = np.zeros_like(sil)
    caja[ys.min() : ys.max() + 1, xs.min() : xs.max() + 1] = True
    desb = dilatar(sil, 2) & caja
    vacio = np.full(sil.shape, TOKEN_TRANSPARENTE, dtype=np.int64)
    return [vacio, _pintar_madera(caja), _pintar_madera(desb), _pintar_madera(sil)]


def generar_sintetico(
    destino: Path,
    *,
    n_pintor: int = 3000,
    n_tallista: int = 0,
    semilla: int = 0,
    raiz: Path | None = None,
) -> Path:
    """Escribe ``.npy`` y ``manifiesto.jsonl`` en ``destino``; devuelve la ruta del manifiesto.

    Las rutas del manifiesto son relativas a ``raiz`` (por defecto ``dir_datos()``).
    """
    raiz = Path(raiz) if raiz is not None else dir_datos()
    destino = Path(destino)
    destino.mkdir(parents=True, exist_ok=True)
    rng = np.random.default_rng(semilla)
    formatos = list(TAMANOS_PINTOR)
    lineas = []

    def rel(p: Path) -> str:
        try:
            return str(p.resolve().relative_to(raiz.resolve()))
        except ValueError:
            return str(p.resolve())

    for i in range(n_pintor):
        formato = formatos[i % len(formatos)]
        img, ficha = escena_sintetica(rng, formato)
        p = destino / f"pintor_{i:06d}.npy"
        np.save(p, img)
        lineas.append({"ruta_tokens": rel(p), "formato": formato, "ficha": ficha})
    for i in range(n_tallista):
        motivo = _MOTIVOS_SINTETICOS[i % len(_MOTIVOS_SINTETICOS)]
        etapas = etapas_talla(rng, motivo)
        k = int(rng.integers(0, 3))
        previo, obj = etapas[k], etapas[k + 1]
        po, pp = destino / f"talla_{i:06d}.npy", destino / f"talla_{i:06d}.previo.npy"
        np.save(po, obj)
        np.save(pp, previo)
        lineas.append(
            {
                "ruta_tokens": rel(po),
                "formato": "talla",
                "previo": rel(pp),
                "ficha": {"motivo": motivo, "etapa": ETAPAS_TALLA[k]},
            }
        )
    manifiesto = destino / "manifiesto.jsonl"
    manifiesto.write_text("".join(json.dumps(l, ensure_ascii=False) + "\n" for l in lineas), encoding="utf-8")
    return manifiesto


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Genera un dataset sintético de humo para los minimodelos.")
    ap.add_argument("--destino", type=Path, default=dir_datos() / "sintetico")
    ap.add_argument("--n-pintor", type=int, default=3000)
    ap.add_argument("--n-tallista", type=int, default=0)
    ap.add_argument("--semilla", type=int, default=0)
    a = ap.parse_args(argv)
    print(generar_sintetico(a.destino, n_pintor=a.n_pintor, n_tallista=a.n_tallista, semilla=a.semilla))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
