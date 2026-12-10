"""Inferencia ligera de los minimodelos: solo ``numpy`` + ``onnxruntime`` (receta §8).

Este módulo es también el **núcleo sin torch** que comparten el entrenamiento y la exportación:

- nombres y orden de las entradas de la red por modo (``entradas_red``);
- codificación de la condición a tensores numpy (``codificar_condicion``) y su versión
  incondicional para *classifier-free guidance* (``incondicional``);
- el bucle de muestreo MaskGIT (``muestrear_maskgit``), genérico sobre cualquier función
  ``red(tokens, t, cond) -> logits``. ``muestreo.py`` lo reutiliza con la red de PyTorch, así que
  PyTorch y ONNX recorren exactamente el mismo algoritmo con la misma semilla.

Contrato de la red (PyTorch y ONNX), con ``N`` = lote:

- ``tokens``: ``(N, H, W) int64`` en ``0..33`` (``33`` = máscara).
- ``t``: ``(N,) float32``, fracción de píxeles editables aún enmascarados (1 = todo por pintar).
- pintor: ``tema, momento, estacion, horizonte, foco, formato`` ``(N,) int64``;
  ``elementos (N, 48) float32``; ``colores (N, 32) float32``; ``boceto (N, H/4, W/4) int64``
  (``33`` = sin boceto).
- tallista: ``formato, motivo, etapa`` ``(N,) int64``; ``previo (N, H, W) int64``;
  ``mascara (N, H, W) float32`` (1 = editable).
- salida ``logits``: ``(N, 33, H, W) float32``.
"""
from __future__ import annotations

import hashlib
import json
import math
from collections.abc import Callable
from pathlib import Path
from typing import Any

import numpy as np

from .comun import FORMATOS_ENTRENAMIENTO, LADO_TALLA, N_CLASES, TAMANOS_PINTOR, TOKEN_MASCARA, TOKEN_TRANSPARENTE
from .ficha import MOTIVOS_TALLA_BASE, VERSION_VOCABULARIO, codificar

MODOS = ("pintor", "tallista")
ETAPAS_TALLA = ("bloque", "desbaste", "acabado")
N_MOTIVOS_MAX = 128
COND_PINTOR = ("tema", "momento", "estacion", "horizonte", "foco", "elementos", "colores", "formato", "boceto")
COND_TALLISTA = ("formato", "motivo", "etapa", "previo", "mascara")
PASOS_DEFECTO = 10
ESCALA_CFG_DEFECTO = 2.0
TEMPERATURA_DEFECTO = 1.0

Red = Callable[[np.ndarray, np.ndarray, dict[str, np.ndarray]], np.ndarray]


def entradas_red(modo: str) -> tuple[str, ...]:
    """Nombres de las entradas de la red en el orden del ONNX."""
    if modo == "pintor":
        return ("tokens", "t", *COND_PINTOR)
    if modo == "tallista":
        return ("tokens", "t", *COND_TALLISTA)
    raise ValueError(f"modo desconocido: {modo}")


def tamano_formato(formato: str) -> tuple[int, int]:
    """``(alto, ancho)`` nativo de un formato."""
    if formato == "talla":
        return LADO_TALLA, LADO_TALLA
    ancho, alto = TAMANOS_PINTOR[formato]
    return alto, ancho


def indice_motivo(nombre: str | None, motivos: tuple[str, ...] | list[str]) -> int:
    """Índice del motivo en el vocabulario de la corrida (0 = desconocido)."""
    if nombre and nombre in motivos:
        return min(list(motivos).index(nombre), N_MOTIVOS_MAX - 1)
    return 0


def codificar_condicion(
    modo: str,
    ficha: dict[str, Any],
    formato: str,
    *,
    boceto: np.ndarray | None = None,
    previo: np.ndarray | None = None,
    mascara: np.ndarray | None = None,
    motivos: tuple[str, ...] | list[str] = MOTIVOS_TALLA_BASE,
) -> dict[str, np.ndarray]:
    """Condición de **una** muestra (sin eje de lote) como arrays numpy listos para la red."""
    alto, ancho = tamano_formato(formato)
    if modo == "pintor":
        cod = codificar({**ficha, "formato": formato})
        if boceto is None:
            bos = np.full((alto // 4, ancho // 4), TOKEN_MASCARA, dtype=np.int64)
        else:
            bos = np.asarray(boceto, dtype=np.int64)
            if bos.shape != (alto // 4, ancho // 4):
                raise ValueError(f"boceto {bos.shape} no es {(alto // 4, ancho // 4)} para {formato}")
            bos = np.where((bos >= 0) & (bos <= TOKEN_MASCARA), bos, TOKEN_MASCARA)
        return {**{k: cod[k] for k in COND_PINTOR if k != "boceto"}, "boceto": bos}
    if modo == "tallista":
        if previo is None:
            previo = np.full((alto, ancho), TOKEN_TRANSPARENTE, dtype=np.int64)
        if mascara is None:
            mascara = np.ones((alto, ancho), dtype=np.float32)
        etapa = ficha.get("etapa")
        return {
            "formato": np.array(FORMATOS_ENTRENAMIENTO.index("talla"), dtype=np.int64),
            "motivo": np.array(indice_motivo(ficha.get("motivo"), motivos), dtype=np.int64),
            "etapa": np.array(ETAPAS_TALLA.index(etapa) + 1 if etapa in ETAPAS_TALLA else 0, dtype=np.int64),
            "previo": np.asarray(previo, dtype=np.int64),
            "mascara": (np.asarray(mascara) > 0).astype(np.float32),
        }
    raise ValueError(f"modo desconocido: {modo}")


def incondicional(modo: str, cond: dict[str, np.ndarray]) -> dict[str, np.ndarray]:
    """Versión «sin ficha» de la condición (la misma que aplica el *dropout* de CFG).

    Se conservan el formato y las entradas estructurales del tallista (previo, máscara, etapa).
    """
    out = dict(cond)
    if modo == "pintor":
        for k in ("tema", "momento", "estacion", "horizonte", "foco"):
            out[k] = np.zeros_like(cond[k])
        out["elementos"] = np.zeros_like(cond["elementos"])
        out["colores"] = np.zeros_like(cond["colores"])
        out["boceto"] = np.full_like(cond["boceto"], TOKEN_MASCARA)
    else:
        out["motivo"] = np.zeros_like(cond["motivo"])
    return out


def apilar(conds: list[dict[str, np.ndarray]]) -> dict[str, np.ndarray]:
    """Lista de condiciones por muestra → lote."""
    return {k: np.stack([c[k] for c in conds]) for k in conds[0]}


def _log_softmax(x: np.ndarray, eje: int) -> np.ndarray:
    m = x.max(axis=eje, keepdims=True)
    z = x - m
    return z - np.log(np.exp(z).sum(axis=eje, keepdims=True))


def muestrear_maskgit(
    red: Red,
    modo: str,
    cond: dict[str, np.ndarray],
    forma: tuple[int, int, int],
    semilla: int,
    *,
    pasos: int = PASOS_DEFECTO,
    escala_cfg: float = ESCALA_CFG_DEFECTO,
    temperatura: float = TEMPERATURA_DEFECTO,
    fijos: np.ndarray | None = None,
    editable: np.ndarray | None = None,
) -> np.ndarray:
    """Muestreo MaskGIT determinista por semilla.

    Parte de todo lo editable enmascarado y, en ``pasos`` pasos, fija los tokens más seguros
    (confianza = log-probabilidad del token muestreado más ruido Gumbel que se apaga con los
    pasos). Lo que queda fuera de ``editable`` vale ``fijos`` y **nunca se escribe**: el
    *inpainting* no altera nada fuera de la máscara por construcción.

    ``forma`` es ``(N, H, W)``; ``cond`` ya viene en lote. Devuelve ``(N, H, W) int64`` en ``0..32``.
    """
    n, alto, ancho = forma
    rng = np.random.default_rng(semilla)
    if editable is None:
        editable = np.ones(forma, dtype=bool)
    editable = np.asarray(editable, dtype=bool)
    if fijos is None:
        fijos = np.full(forma, TOKEN_TRANSPARENTE, dtype=np.int64)
    fijos = np.asarray(fijos, dtype=np.int64)
    tokens = np.where(editable, TOKEN_MASCARA, fijos).astype(np.int64)
    n0 = editable.reshape(n, -1).sum(1)
    pasos = max(1, int(pasos))
    usar_cfg = abs(escala_cfg - 1.0) > 1e-6
    cond_u = incondicional(modo, cond) if usar_cfg else None

    for paso in range(pasos):
        enmasc = tokens == TOKEN_MASCARA
        n_masc = enmasc.reshape(n, -1).sum(1)
        if not n_masc.any():
            break
        t = (n_masc / np.maximum(n0, 1)).astype(np.float32)
        if usar_cfg:
            ambos = {k: np.concatenate([cond[k], cond_u[k]]) for k in cond}
            lg = red(np.concatenate([tokens, tokens]), np.concatenate([t, t]), ambos)
            lc, lu = lg[:n], lg[n:]
            logits = lu + escala_cfg * (lc - lu)
        else:
            logits = red(tokens, t, cond)
        logits = np.moveaxis(np.asarray(logits, dtype=np.float64), 1, -1)  # (N, H, W, C)
        logp = _log_softmax(logits, -1)
        u = rng.random(logits.shape)
        gumbel = -np.log(-np.log(np.clip(u, 1e-20, 1.0 - 1e-12)))
        if temperatura > 0:
            muestreado = np.argmax(logp / temperatura + gumbel, axis=-1)
        else:
            muestreado = np.argmax(logp, axis=-1)
        conf = np.take_along_axis(logp, muestreado[..., None], axis=-1)[..., 0]
        g2 = -np.log(-np.log(np.clip(rng.random(conf.shape), 1e-20, 1.0 - 1e-12)))
        conf = conf + temperatura * (1.0 - (paso + 1) / pasos) * g2
        conf = np.where(enmasc, conf, np.inf)

        nuevo = np.where(enmasc, muestreado, tokens)
        if paso < pasos - 1:
            resto = np.floor(n0 * math.cos(math.pi / 2 * (paso + 1) / pasos)).astype(np.int64)
            resto = np.clip(resto, 0, np.maximum(n_masc - 1, 0))
            plano = nuevo.reshape(n, -1)
            orden = np.argsort(conf.reshape(n, -1), axis=1, kind="stable")
            for b in range(n):
                plano[b, orden[b, : resto[b]]] = TOKEN_MASCARA
            nuevo = plano.reshape(forma)
        tokens = nuevo.astype(np.int64)

    assert not (tokens == TOKEN_MASCARA).any()
    assert np.array_equal(tokens[~editable], fijos[~editable])
    return tokens


def disponible() -> bool:
    """``True`` si ``onnxruntime`` se puede importar."""
    try:
        import onnxruntime  # noqa: F401
    except Exception:
        return False
    return True


def sha256_fichero(ruta: Path) -> str:
    h = hashlib.sha256()
    with open(ruta, "rb") as f:
        for bloque in iter(lambda: f.read(1 << 20), b""):
            h.update(bloque)
    return h.hexdigest()


def _ruta_meta(ruta_onnx: Path) -> Path:
    propia = ruta_onnx.with_name(ruta_onnx.stem + ".meta.json")
    return propia if propia.exists() else ruta_onnx.with_name("meta.json")


class MuestreadorOnnx:
    """Pintor o tallista exportado a ONNX, sin torch."""

    def __init__(self, ruta_onnx: Path, ruta_meta: Path | None = None) -> None:
        import onnxruntime as ort

        self.ruta_onnx = Path(ruta_onnx)
        ruta_meta = Path(ruta_meta) if ruta_meta is not None else _ruta_meta(self.ruta_onnx)
        self.meta: dict[str, Any] = json.loads(ruta_meta.read_text(encoding="utf-8"))
        if self.meta.get("version_vocabulario") != VERSION_VOCABULARIO:
            raise ValueError(
                f"vocabulario {self.meta.get('version_vocabulario')} ≠ {VERSION_VOCABULARIO}: re-exporta o re-entrena"
            )
        self.modo: str = self.meta["modo"]
        if self.modo not in MODOS:
            raise ValueError(f"modo no soportado en inferencia ligera: {self.modo}")
        self.motivos: list[str] = list(self.meta.get("motivos") or MOTIVOS_TALLA_BASE)
        opciones = ort.SessionOptions()
        opciones.intra_op_num_threads = int(self.meta.get("hilos", 0) or 0)
        self._sesion = ort.InferenceSession(str(self.ruta_onnx), opciones, providers=["CPUExecutionProvider"])
        self._nombres = [e.name for e in self._sesion.get_inputs()]
        esperados = list(entradas_red(self.modo))
        if self._nombres != esperados:
            raise ValueError(f"entradas ONNX {self._nombres} ≠ {esperados}")

    def _red(self, tokens: np.ndarray, t: np.ndarray, cond: dict[str, np.ndarray]) -> np.ndarray:
        feed = {"tokens": tokens.astype(np.int64), "t": t.astype(np.float32)}
        for k in self._nombres[2:]:
            v = cond[k]
            feed[k] = v.astype(np.float32 if v.dtype.kind == "f" else np.int64)
        return self._sesion.run(["logits"], feed)[0]

    def pintar(
        self,
        ficha: dict,
        formato: str,
        semilla: int,
        boceto: np.ndarray | None = None,
        pasos: int | None = None,
        escala_cfg: float | None = None,
    ) -> np.ndarray:
        """Pinta el interior de un cuadro: ``(H, W)`` tokens ``int64`` a tamaño nativo."""
        if self.modo != "pintor":
            raise ValueError(f"este ONNX es de {self.modo}, no de pintor")
        if formato not in TAMANOS_PINTOR:
            raise ValueError(f"formato de cuadro desconocido: {formato}")
        alto, ancho = tamano_formato(formato)
        cond = apilar([codificar_condicion("pintor", ficha, formato, boceto=boceto)])
        return muestrear_maskgit(
            self._red,
            "pintor",
            cond,
            (1, alto, ancho),
            semilla,
            pasos=pasos or int(self.meta.get("pasos", PASOS_DEFECTO)),
            escala_cfg=float(self.meta.get("escala_cfg", ESCALA_CFG_DEFECTO) if escala_cfg is None else escala_cfg),
            temperatura=float(self.meta.get("temperatura", TEMPERATURA_DEFECTO)),
        )[0]

    def tallar(
        self,
        previo: np.ndarray,
        mascara: np.ndarray,
        ficha: dict,
        semilla: int,
        pasos: int | None = None,
    ) -> np.ndarray:
        """Siguiente etapa de una talla ``(40, 40)``; fuera de ``mascara`` devuelve ``previo`` intacto."""
        if self.modo != "tallista":
            raise ValueError(f"este ONNX es de {self.modo}, no de tallista")
        previo = np.asarray(previo, dtype=np.int64)
        editable = np.asarray(mascara) > 0
        if previo.shape != (LADO_TALLA, LADO_TALLA) or editable.shape != previo.shape:
            raise ValueError(f"previo y máscara deben ser {LADO_TALLA}×{LADO_TALLA}")
        cond = apilar([codificar_condicion("tallista", ficha, "talla", previo=previo, mascara=editable, motivos=self.motivos)])
        return muestrear_maskgit(
            self._red,
            "tallista",
            cond,
            (1, LADO_TALLA, LADO_TALLA),
            semilla,
            pasos=pasos or int(self.meta.get("pasos", PASOS_DEFECTO)),
            escala_cfg=float(self.meta.get("escala_cfg", 1.0)),
            temperatura=float(self.meta.get("temperatura", TEMPERATURA_DEFECTO)),
            fijos=previo[None],
            editable=editable[None],
        )[0]


__all__ = [
    "COND_PINTOR",
    "COND_TALLISTA",
    "ETAPAS_TALLA",
    "MuestreadorOnnx",
    "N_CLASES",
    "codificar_condicion",
    "disponible",
    "entradas_red",
    "incondicional",
    "muestrear_maskgit",
]
