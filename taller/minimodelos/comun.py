"""Constantes compartidas: tokens de paleta, tamaños nativos y rutas fuera del repositorio."""
from __future__ import annotations

import os
from pathlib import Path

import numpy as np

from taller.paleta import PALETA_VANILLA, cuantizar_rgba

# Tokens: 0..31 colores de PALETA_VANILLA, 32 transparente, 33 máscara (solo entrada del modelo).
N_COLORES = len(PALETA_VANILLA)
TOKEN_TRANSPARENTE = N_COLORES
N_CLASES = N_COLORES + 1
TOKEN_MASCARA = N_CLASES
N_TOKENS_ENTRADA = N_CLASES + 1

# Tamaños nativos (ancho, alto) del interior que pinta el modelo; el marco lo pone taller/asset.py.
TAMANOS_PINTOR: dict[str, tuple[int, int]] = {
    "boceto": (24, 24),
    "cuadro_pequeno": (12, 16),
    "cuadro_mediano": (28, 24),
}
LADO_TALLA = 40
FORMATOS_ENTRENAMIENTO = (*TAMANOS_PINTOR, "talla")

_RGB = np.array([c.rgb for c in PALETA_VANILLA], dtype=np.uint8)


def dir_datos() -> Path:
    """Raíz de datos, capturas, checkpoints y ONNX. Nunca dentro del repositorio."""
    crudo = os.environ.get("CORAZON_MINIMODELOS")
    base = Path(crudo).expanduser() if crudo else Path.home() / ".local" / "share" / "corazon-pelican" / "minimodelos"
    return base


def rgba_a_tokens(rgba: np.ndarray, umbral_alfa: int = 128) -> np.ndarray:
    """``(H, W, 4) uint8`` → ``(H, W) int64`` de tokens, cuantizando a la paleta (redmean)."""
    cuant = cuantizar_rgba(np.asarray(rgba, dtype=np.uint8), umbral_alfa=umbral_alfa)
    rgb = cuant[..., :3].astype(np.int32)
    dif = np.abs(rgb[..., None, :] - _RGB[None, None].astype(np.int32)).sum(-1)
    tokens = dif.argmin(-1).astype(np.int64)
    tokens[cuant[..., 3] == 0] = TOKEN_TRANSPARENTE
    return tokens


def tokens_a_rgba(tokens: np.ndarray) -> np.ndarray:
    """``(H, W)`` tokens → ``(H, W, 4) uint8``; transparente y máscara salen con alfa 0."""
    t = np.asarray(tokens)
    out = np.zeros((*t.shape, 4), dtype=np.uint8)
    validos = t < N_COLORES
    out[validos, :3] = _RGB[t[validos]]
    out[validos, 3] = 255
    return out

