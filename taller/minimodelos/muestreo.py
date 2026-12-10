"""Muestreo con la red de PyTorch (receta §2): MaskGIT para pintor/tallista y DDIM para la línea base B.

El bucle MaskGIT es el de ``inferencia.muestrear_maskgit`` (numpy puro), así que el muestreo en
PyTorch y en ONNX recorre el mismo algoritmo y, con la misma semilla, da el mismo resultado salvo
diferencias de coma flotante en los logits.
"""
from __future__ import annotations

from typing import Any

import numpy as np
import torch

from .comun import N_COLORES, TOKEN_TRANSPARENTE, rgba_a_tokens
from .inferencia import (
    ESCALA_CFG_DEFECTO,
    PASOS_DEFECTO,
    TEMPERATURA_DEFECTO,
    apilar,
    codificar_condicion,
    incondicional,
    muestrear_maskgit,
    tamano_formato,
)
from .modelo import UNetTokens


def red_numpy(red: UNetTokens, dispositivo: str | torch.device | None = None):
    """Adapta la red de PyTorch a la firma ``red(tokens, t, cond) -> logits`` en numpy."""
    disp = torch.device(dispositivo) if dispositivo is not None else next(red.parameters()).device

    @torch.no_grad()
    def _red(tokens: np.ndarray, t: np.ndarray, cond: dict[str, np.ndarray]) -> np.ndarray:
        c = {k: torch.from_numpy(np.ascontiguousarray(v)).to(disp) for k, v in cond.items()}
        out = red(torch.from_numpy(tokens).to(disp), torch.from_numpy(t).to(disp), **c)
        return out.float().cpu().numpy()

    return _red


def pintar(
    red: UNetTokens,
    fichas: list[dict[str, Any]],
    formato: str,
    semilla: int,
    *,
    bocetos: list[np.ndarray | None] | None = None,
    pasos: int = PASOS_DEFECTO,
    escala_cfg: float = ESCALA_CFG_DEFECTO,
    temperatura: float = TEMPERATURA_DEFECTO,
) -> np.ndarray:
    """Lote de cuadros del mismo formato → ``(N, H, W)`` tokens."""
    alto, ancho = tamano_formato(formato)
    bocetos = bocetos or [None] * len(fichas)
    cond = apilar([codificar_condicion("pintor", f, formato, boceto=b) for f, b in zip(fichas, bocetos)])
    red.eval()
    return muestrear_maskgit(
        red_numpy(red), "pintor", cond, (len(fichas), alto, ancho), semilla,
        pasos=pasos, escala_cfg=escala_cfg, temperatura=temperatura,
    )


def tallar(
    red: UNetTokens,
    previos: np.ndarray,
    mascaras: np.ndarray,
    fichas: list[dict[str, Any]],
    semilla: int,
    *,
    motivos: list[str],
    pasos: int = PASOS_DEFECTO,
    escala_cfg: float = 1.0,
    temperatura: float = TEMPERATURA_DEFECTO,
) -> np.ndarray:
    """Lote de tallas: fuera de la máscara se devuelve ``previos`` sin un solo cambio."""
    previos = np.asarray(previos, dtype=np.int64)
    editable = np.asarray(mascaras) > 0
    cond = apilar(
        [
            codificar_condicion("tallista", f, "talla", previo=p, mascara=m, motivos=motivos)
            for f, p, m in zip(fichas, previos, editable)
        ]
    )
    red.eval()
    return muestrear_maskgit(
        red_numpy(red), "tallista", cond, previos.shape, semilla,
        pasos=pasos, escala_cfg=escala_cfg, temperatura=temperatura, fijos=previos, editable=editable,
    )


# ---------------------------------------------------------------------------
# Línea base B: difusión continua RGBA (ε-predicción, horario coseno, DDIM determinista).
# ---------------------------------------------------------------------------

def alfa_barra(t: torch.Tensor) -> torch.Tensor:
    """Horario coseno de Nichol & Dhariwal para ``t ∈ [0, 1]``."""
    s = 0.008
    return (torch.cos((t + s) / (1 + s) * torch.pi / 2) ** 2).clamp(1e-5, 1.0)


@torch.no_grad()
def pintar_continua(
    red: UNetTokens,
    fichas: list[dict[str, Any]],
    formato: str,
    semilla: int,
    *,
    pasos: int = 25,
    escala_cfg: float = ESCALA_CFG_DEFECTO,
) -> np.ndarray:
    """DDIM (η = 0) con CFG y cuantización final a la paleta → ``(N, H, W)`` tokens."""
    disp = next(red.parameters()).device
    alto, ancho = tamano_formato(formato)
    n = len(fichas)
    cond_np = apilar([codificar_condicion("pintor", f, formato) for f in fichas])
    unc_np = incondicional("pintor", cond_np)
    cond = {k: torch.from_numpy(np.concatenate([cond_np[k], unc_np[k]])).to(disp) for k in cond_np}
    gen = torch.Generator(device="cpu").manual_seed(semilla)
    x = torch.randn((n, 4, alto, ancho), generator=gen).to(disp)
    ts = torch.linspace(1.0, 0.0, pasos + 1, device=disp)
    red.eval()
    for i in range(pasos):
        t, t_sig = ts[i], ts[i + 1]
        eps = red(torch.cat([x, x]), t.expand(2 * n), **cond)
        e_c, e_u = eps[:n], eps[n:]
        eps = e_u + escala_cfg * (e_c - e_u)
        ab, ab_sig = alfa_barra(t), alfa_barra(t_sig) if i < pasos - 1 else torch.tensor(1.0, device=disp)
        x0 = ((x - (1 - ab).sqrt() * eps) / ab.sqrt()).clamp(-1, 1)
        x = ab_sig.sqrt() * x0 + (1 - ab_sig).sqrt() * eps
    rgba = ((x.clamp(-1, 1) + 1) * 127.5).round().byte().permute(0, 2, 3, 1).cpu().numpy()
    return np.stack([rgba_a_tokens(r) for r in rgba])


def tokens_a_continua(tokens: torch.Tensor) -> torch.Tensor:
    """Tokens ``(N, H, W)`` → RGBA ``(N, 4, H, W)`` en ``[-1, 1]`` (transparente = alfa −1, RGB 0)."""
    from .comun import _RGB

    tabla = torch.zeros((N_COLORES + 1, 4), dtype=torch.float32)
    tabla[:N_COLORES, :3] = torch.from_numpy(_RGB.astype(np.float32)) / 127.5 - 1
    tabla[:N_COLORES, 3] = 1.0
    tabla[TOKEN_TRANSPARENTE] = torch.tensor([0.0, 0.0, 0.0, -1.0])
    return tabla.to(tokens.device)[tokens].permute(0, 3, 1, 2)
