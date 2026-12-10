"""U-Net por tokens de paleta para el pintor y el tallista (receta §3).

Derivada de ``HumanoidUNet16x32`` de *Forja de Pixeles*: bloques residuales con GroupNorm y SiLU,
atención a ÷2 y ÷4, subida con ``Upsample(nearest)`` + ``Conv2d`` y **sin** ``ConvTranspose2d``.
Cambian la entrada (embedding de token), la salida (logits de 33 clases) y el condicionamiento
(ficha visual → suma de embeddings → FiLM en cada bloque).

Tres modos con el mismo cuerpo:

- ``pintor``: tokens + canal opcional ``boceto`` (÷4, ampliado con *nearest*) → logits.
- ``tallista``: tokens + ``previo`` (etapa anterior) + ``mascara`` editable → logits.
- ``continua``: línea base B; RGBA continuo en ``[-1, 1]`` (difusión ε al estilo Forja) con la
  misma condición que el pintor → 4 canales.

Totalmente convolucional: acepta cualquier ``H, W`` múltiplo de 4 (12×16, 24×24, 28×24, 40×40).
"""
from __future__ import annotations

import math
from dataclasses import asdict, dataclass, field
from typing import Any

import torch
import torch.nn as nn
import torch.nn.functional as F

from .comun import N_CLASES, N_TOKENS_ENTRADA
from .ficha import tamanos_vocabulario
from .inferencia import COND_PINTOR, COND_TALLISTA, ETAPAS_TALLA, N_MOTIVOS_MAX

MODOS_MODELO = ("pintor", "tallista", "continua")
_CAMPOS_UNICOS = ("tema", "momento", "estacion", "horizonte", "foco")


@dataclass
class ConfigModelo:
    """Hiperparámetros de la red; se guardan en el checkpoint y en ``receta.json``."""

    modo: str = "pintor"
    canales: tuple[int, int, int] = (48, 96, 192)
    dim_token: int = 48
    dim_cond: int = 192
    grupos: int = 8
    n_motivos: int = N_MOTIVOS_MAX
    extra: dict[str, Any] = field(default_factory=dict)

    def a_dict(self) -> dict[str, Any]:
        d = asdict(self)
        d["canales"] = list(self.canales)
        return d

    @classmethod
    def desde_dict(cls, d: dict[str, Any]) -> "ConfigModelo":
        d = dict(d)
        d["canales"] = tuple(d.get("canales", (48, 96, 192)))
        return cls(**d)


def nombres_condicion(modo: str) -> tuple[str, ...]:
    """Entradas de condición (tras ``tokens`` y ``t``) por modo."""
    return COND_TALLISTA if modo == "tallista" else COND_PINTOR


class EmbeddingTiempo(nn.Module):
    """Sinusoidal de ``t ∈ [0, 1]`` (escalado ×1000) + MLP."""

    def __init__(self, dim: int) -> None:
        super().__init__()
        self.dim_sin = 64
        self.mlp = nn.Sequential(nn.Linear(self.dim_sin, dim), nn.SiLU(), nn.Linear(dim, dim))

    def forward(self, t: torch.Tensor) -> torch.Tensor:
        mitad = self.dim_sin // 2
        frec = torch.exp(-math.log(10000.0) * torch.arange(mitad, dtype=torch.float32, device=t.device) / mitad)
        arg = (t.float() * 1000.0).unsqueeze(1) * frec.unsqueeze(0)
        return self.mlp(torch.cat([torch.sin(arg), torch.cos(arg)], dim=-1))


class BloqueRes(nn.Module):
    """Residual 3×3 + 3×3 con GroupNorm, SiLU y FiLM (escala y desplazamiento) desde la condición."""

    def __init__(self, ent: int, sal: int, dim_cond: int, grupos: int) -> None:
        super().__init__()
        self.norm1 = nn.GroupNorm(grupos, ent)
        self.conv1 = nn.Conv2d(ent, sal, 3, padding=1)
        self.film = nn.Linear(dim_cond, 2 * sal)
        self.norm2 = nn.GroupNorm(grupos, sal)
        self.conv2 = nn.Conv2d(sal, sal, 3, padding=1)
        self.atajo = nn.Conv2d(ent, sal, 1) if ent != sal else nn.Identity()
        nn.init.zeros_(self.film.weight)
        nn.init.zeros_(self.film.bias)

    def forward(self, x: torch.Tensor, cond: torch.Tensor) -> torch.Tensor:
        h = self.conv1(F.silu(self.norm1(x)))
        escala, desp = self.film(F.silu(cond)).unsqueeze(-1).unsqueeze(-1).chunk(2, dim=1)
        h = self.norm2(h) * (1 + escala) + desp
        h = self.conv2(F.silu(h))
        return h + self.atajo(x)


class Atencion2d(nn.Module):
    """Auto-atención espacial de una cabeza (mapas pequeños: ÷2 y ÷4)."""

    def __init__(self, canales: int, grupos: int) -> None:
        super().__init__()
        self.norm = nn.GroupNorm(grupos, canales)
        self.qkv = nn.Conv2d(canales, canales * 3, 1)
        self.proy = nn.Conv2d(canales, canales, 1)
        self.escala = canales**-0.5

    def forward(self, x: torch.Tensor) -> torch.Tensor:
        b, c, h, w = x.shape
        q, k, v = self.qkv(self.norm(x)).flatten(2).chunk(3, dim=1)  # (b, c, hw)
        attn = torch.softmax(torch.bmm(q.transpose(1, 2), k) * self.escala, dim=-1)  # (b, hw, hw)
        out = torch.bmm(v, attn.transpose(1, 2)).reshape(b, c, h, w)
        return x + self.proy(out)


def _subir(ent: int, sal: int) -> nn.Sequential:
    return nn.Sequential(nn.Upsample(scale_factor=2, mode="nearest"), nn.Conv2d(ent, sal, 3, padding=1))


class UNetTokens(nn.Module):
    """U-Net totalmente convolucional por tokens con condicionamiento por ficha (FiLM)."""

    def __init__(self, config: ConfigModelo | None = None) -> None:
        super().__init__()
        self.config = cfg = config or ConfigModelo()
        if cfg.modo not in MODOS_MODELO:
            raise ValueError(f"modo desconocido: {cfg.modo}")
        c1, c2, c3 = cfg.canales
        dc, dt, g = cfg.dim_cond, cfg.dim_token, cfg.grupos
        voc = tamanos_vocabulario()

        # --- Condición: suma de embeddings ---
        self.tiempo = EmbeddingTiempo(dc)
        self.emb_formato = nn.Embedding(voc["formato"], dc)
        if cfg.modo == "tallista":
            self.emb_motivo = nn.Embedding(cfg.n_motivos, dc)
            self.emb_etapa = nn.Embedding(len(ETAPAS_TALLA) + 1, dc)
        else:
            self.emb_campos = nn.ModuleDict({k: nn.Embedding(voc[k], dc) for k in _CAMPOS_UNICOS})
            self.proy_elementos = nn.Linear(voc["elementos"], dc, bias=False)
            self.proy_colores = nn.Linear(voc["colores"], dc, bias=False)
        self.mlp_cond = nn.Sequential(nn.SiLU(), nn.Linear(dc, dc))

        # --- Entrada por píxel ---
        if cfg.modo == "continua":
            self.emb_token = None
            canales_ent = 4
        else:
            self.emb_token = nn.Embedding(N_TOKENS_ENTRADA, dt)
            canales_ent = dt
        if cfg.modo == "tallista":
            self.emb_previo = nn.Embedding(N_TOKENS_ENTRADA, dt)
            canales_ent += dt + 1
        else:
            self.emb_boceto = nn.Embedding(N_TOKENS_ENTRADA, dt)
            canales_ent += dt
        self.conv_ent = nn.Conv2d(canales_ent, c1, 3, padding=1)

        # --- Cuerpo ---
        self.bajo1 = nn.ModuleList([BloqueRes(c1, c1, dc, g), BloqueRes(c1, c1, dc, g)])
        self.reducir1 = nn.Conv2d(c1, c1, 3, stride=2, padding=1)
        self.bajo2 = nn.ModuleList([BloqueRes(c1, c2, dc, g), BloqueRes(c2, c2, dc, g)])
        self.atn_bajo2 = Atencion2d(c2, g)
        self.reducir2 = nn.Conv2d(c2, c2, 3, stride=2, padding=1)
        self.medio = nn.ModuleList([BloqueRes(c2, c3, dc, g), BloqueRes(c3, c3, dc, g)])
        self.atn_medio = Atencion2d(c3, g)
        self.subir2 = _subir(c3, c2)
        self.alto2 = nn.ModuleList([BloqueRes(2 * c2, c2, dc, g), BloqueRes(c2, c2, dc, g)])
        self.atn_alto2 = Atencion2d(c2, g)
        self.subir1 = _subir(c2, c1)
        self.alto1 = nn.ModuleList([BloqueRes(2 * c1, c1, dc, g), BloqueRes(c1, c1, dc, g)])
        self.norm_sal = nn.GroupNorm(g, c1)
        self.conv_sal = nn.Conv2d(c1, 4 if cfg.modo == "continua" else N_CLASES, 3, padding=1)

    @property
    def modo(self) -> str:
        return self.config.modo

    def nombres_condicion(self) -> tuple[str, ...]:
        return nombres_condicion(self.modo)

    def _condicion(self, t: torch.Tensor, cond: dict[str, torch.Tensor]) -> torch.Tensor:
        c = self.tiempo(t) + self.emb_formato(cond["formato"])
        if self.modo == "tallista":
            c = c + self.emb_motivo(cond["motivo"]) + self.emb_etapa(cond["etapa"])
        else:
            for k in _CAMPOS_UNICOS:
                c = c + self.emb_campos[k](cond[k])
            c = c + self.proy_elementos(cond["elementos"]) + self.proy_colores(cond["colores"])
        return self.mlp_cond(c)

    def _emb(self, tabla: nn.Embedding, tokens: torch.Tensor) -> torch.Tensor:
        return tabla(tokens).permute(0, 3, 1, 2)

    def forward(self, x: torch.Tensor, t: torch.Tensor, **cond: torch.Tensor) -> torch.Tensor:
        """``x``: tokens ``(N, H, W)`` (o RGBA ``(N, 4, H, W)`` en ``continua``) → ``(N, C, H, W)``."""
        c = self._condicion(t, cond)
        partes = [x if self.emb_token is None else self._emb(self.emb_token, x)]
        if self.modo == "tallista":
            partes.append(self._emb(self.emb_previo, cond["previo"]))
            partes.append(cond["mascara"].unsqueeze(1).to(partes[0].dtype))
        else:
            bos = self._emb(self.emb_boceto, cond["boceto"])
            partes.append(F.interpolate(bos, scale_factor=4.0, mode="nearest"))
        h = self.conv_ent(torch.cat(partes, dim=1))

        for b in self.bajo1:
            h = b(h, c)
        s1 = h
        h = self.reducir1(h)
        for b in self.bajo2:
            h = b(h, c)
        h = self.atn_bajo2(h)
        s2 = h
        h = self.reducir2(h)
        for b in self.medio:
            h = b(h, c)
        h = self.atn_medio(h)
        h = self.subir2(h)
        h = torch.cat([h, s2], dim=1)
        for b in self.alto2:
            h = b(h, c)
        h = self.atn_alto2(h)
        h = self.subir1(h)
        h = torch.cat([h, s1], dim=1)
        for b in self.alto1:
            h = b(h, c)
        return self.conv_sal(F.silu(self.norm_sal(h)))


class EnvoltorioOnnx(nn.Module):
    """Firma posicional plana para ONNX: ``(tokens, t, *condición)`` → ``logits``."""

    def __init__(self, red: UNetTokens) -> None:
        super().__init__()
        self.red = red
        self.nombres = red.nombres_condicion()

    def forward(self, tokens: torch.Tensor, t: torch.Tensor, *cond: torch.Tensor) -> torch.Tensor:
        return self.red(tokens, t, **dict(zip(self.nombres, cond)))


def contar_parametros(red: nn.Module) -> int:
    return sum(p.numel() for p in red.parameters())


def construir(config: ConfigModelo | dict[str, Any] | None = None) -> UNetTokens:
    if isinstance(config, dict):
        config = ConfigModelo.desde_dict(config)
    return UNetTokens(config)


def cargar_checkpoint(ruta, *, usar_ema: bool = True, dispositivo: str = "cpu") -> tuple[UNetTokens, dict[str, Any]]:
    """Carga un checkpoint de ``entrenar.py`` (pesos EMA por defecto)."""
    ck = torch.load(ruta, map_location=dispositivo, weights_only=False)
    red = construir(ck["config_modelo"])
    red.load_state_dict(ck["ema"] if usar_ema and ck.get("ema") else ck["modelo"])
    red.eval()
    return red.to(dispositivo), ck
