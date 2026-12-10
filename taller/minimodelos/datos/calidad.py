"""Control de calidad de recortes cuantizados (receta §5.1) y utilidades de color."""
from __future__ import annotations

from dataclasses import dataclass

import numpy as np

from taller.paleta import PALETA_VANILLA

from ..comun import N_COLORES, TOKEN_TRANSPARENTE, _RGB

UMBRAL_DELTA_E = 12.0        # ΔE76 medio máximo entre el recorte reducido y su cuantización
UMBRAL_AISLADOS = 0.20       # fracción máxima de píxeles sin ningún vecino (4-conexo) del mismo token
UMBRAL_UNIFORME = 0.92       # fracción máxima del token dominante
UMBRAL_NEGRO_FUERA = 0.05    # fracción máxima de negro puro (fuera de mapa) en el recorte original
UMBRAL_TRANSPARENTE = 0.10   # fracción máxima de transparencia en un recorte de escena

_M = np.array([[0.4124564, 0.3575761, 0.1804375],
               [0.2126729, 0.7151522, 0.0721750],
               [0.0193339, 0.1191920, 0.9503041]])
_BLANCO = np.array([0.95047, 1.0, 1.08883])


def rgb_a_lab(rgb: np.ndarray) -> np.ndarray:
    """``(..., 3) uint8`` → Lab (D65)."""
    c = np.asarray(rgb, dtype=np.float64) / 255.0
    lin = np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
    xyz = lin @ _M.T / _BLANCO
    f = np.where(xyz > 216 / 24389, np.cbrt(xyz), (24389 / 27 * xyz + 16) / 116)
    return np.stack([116 * f[..., 1] - 16, 500 * (f[..., 0] - f[..., 1]), 200 * (f[..., 1] - f[..., 2])], axis=-1)


def delta_e_medio(rgb: np.ndarray, tokens: np.ndarray) -> float:
    """ΔE76 medio entre ``rgb (H,W,3)`` y la paleta asignada, ignorando píxeles transparentes."""
    validos = tokens < N_COLORES
    if not validos.any():
        return float("inf")
    a = rgb_a_lab(rgb[validos])
    b = rgb_a_lab(_RGB[tokens[validos]])
    return float(np.sqrt(((a - b) ** 2).sum(-1)).mean())


def fraccion_aislados(tokens: np.ndarray) -> float:
    """Fracción de píxeles sin ningún vecino 4-conexo con su mismo token (ruido)."""
    t = np.pad(tokens, 1, mode="constant", constant_values=-1)
    c = t[1:-1, 1:-1]
    igual = ((t[:-2, 1:-1] == c) | (t[2:, 1:-1] == c) | (t[1:-1, :-2] == c) | (t[1:-1, 2:] == c))
    return float((~igual).mean())


def fraccion_dominante(tokens: np.ndarray) -> float:
    return float(np.bincount(tokens.ravel()).max() / tokens.size)


def colores_dominantes(tokens: np.ndarray, n: int = 3) -> list[str]:
    """Nombres de paleta de los ``n`` tokens de color más frecuentes (determinista)."""
    cuentas = np.bincount(tokens.ravel(), minlength=N_COLORES + 1)[:N_COLORES]
    orden = sorted(range(N_COLORES), key=lambda i: (-cuentas[i], i))
    return [PALETA_VANILLA[i].nombre for i in orden[:n] if cuentas[i] > 0]


@dataclass(frozen=True)
class Informe:
    ok: bool
    motivo: str
    delta_e: float
    aislados: float
    dominante: float


def evaluar(rgb_reducido: np.ndarray, tokens: np.ndarray, *, negro_fuera: float = 0.0,
            umbral_delta_e: float = UMBRAL_DELTA_E, umbral_aislados: float = UMBRAL_AISLADOS) -> Informe:
    """Aplica el control de calidad a un recorte ya reducido y cuantizado."""
    de = delta_e_medio(rgb_reducido, tokens)
    ai = fraccion_aislados(tokens)
    do = fraccion_dominante(tokens)
    motivo = ""
    if (tokens == TOKEN_TRANSPARENTE).mean() > UMBRAL_TRANSPARENTE:
        motivo = "transparente"
    elif negro_fuera > UMBRAL_NEGRO_FUERA:
        motivo = "fuera_de_mapa"
    elif do > UMBRAL_UNIFORME:
        motivo = "uniforme"
    elif de > umbral_delta_e:
        motivo = "delta_e"
    elif ai > umbral_aislados:
        motivo = "aislados"
    return Informe(not motivo, motivo, de, ai, do)
