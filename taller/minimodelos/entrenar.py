"""Entrenamiento de los minimodelos (receta §6).

Difusión discreta absorbente (D3PM con máscara, estilo MaskGIT): en cada paso se enmascara una
fracción ``cos(π/2 · u)``, ``u ~ U(0, 1)``, de los píxeles **editables** y la red predice el token
original; ``CrossEntropy`` solo en los píxeles enmascarados. En el tallista solo es editable la
máscara de la muestra, igual que en la inferencia.

``--base-continua`` entrena la **línea base B** (receta §2): difusión continua RGBA con
ε-predicción y horario coseno, misma red y misma condición que el pintor, muestreo DDIM y
cuantización final a la paleta.

Uso::

    python -m taller.minimodelos.entrenar --modo pintor \\
        --manifiesto ~/.local/share/corazon-pelican/minimodelos/sintetico/manifiesto.jsonl \\
        --salida humo-pintor --epocas 40 --batch 256

Todo lo que escribe (``last.pt``, ``best.pt``, ``metrics.jsonl``, ``muestras/``, ``receta.json``)
va bajo ``dir_datos()/corridas/<salida>`` salvo que ``--salida`` sea absoluta.
"""
from __future__ import annotations

import argparse
import copy
import hashlib
import json
import math
import subprocess
import time
from pathlib import Path
from typing import Any

import numpy as np
import torch
import torch.nn.functional as F
from torch.utils.data import DataLoader

from .comun import LADO_TALLA, TOKEN_MASCARA, TOKEN_TRANSPARENTE, dir_datos, tokens_a_rgba
from .dataset import DatosMinimodelo, LotesPorCubo, leer_manifiesto, motivos_de_manifiesto, particion
from .ficha import VERSION_VOCABULARIO
from .modelo import ConfigModelo, UNetTokens, contar_parametros, construir
from .muestreo import alfa_barra, pintar, pintar_continua, tallar, tokens_a_continua

_FICHEROS_CODIGO = ("comun.py", "ficha.py", "modelo.py", "dataset.py", "entrenar.py", "muestreo.py", "inferencia.py")


# ---------------------------------------------------------------------------
# Pérdidas
# ---------------------------------------------------------------------------

def enmascarar(
    objetivo: torch.Tensor, editable: torch.Tensor, gen: torch.Generator | None = None
) -> tuple[torch.Tensor, torch.Tensor, torch.Tensor]:
    """Horario coseno absorbente → ``(tokens_entrada, enmascarados, t)``.

    Se enmascaran exactamente ``ceil(cos(π/2·u) · n_editables)`` píxeles editables (mínimo 1).
    """
    n = objetivo.shape[0]
    disp = objetivo.device
    u = torch.rand(n, generator=gen, device="cpu").to(disp)
    plano_ed = editable.flatten(1)
    n_ed = plano_ed.sum(1)
    k = torch.ceil(torch.cos(u * math.pi / 2) * n_ed).clamp(min=1)
    k = torch.minimum(k, n_ed.float()).long()
    puntos = torch.rand(plano_ed.shape, generator=gen, device="cpu").to(disp)
    puntos = puntos.masked_fill(~plano_ed, 2.0)
    rangos = puntos.argsort(1).argsort(1)
    enmasc = (rangos < k[:, None]).reshape(objetivo.shape)
    tokens = objetivo.masked_fill(enmasc, TOKEN_MASCARA)
    t = k.float() / n_ed.clamp(min=1).float()
    return tokens, enmasc, t


def _cond(lote: dict[str, torch.Tensor], nombres: tuple[str, ...]) -> dict[str, torch.Tensor]:
    return {k: lote[k] for k in nombres}


def perdida_discreta(
    red: UNetTokens, lote: dict[str, torch.Tensor], gen: torch.Generator | None = None
) -> tuple[torch.Tensor, torch.Tensor, torch.Tensor]:
    """CrossEntropy media en los píxeles enmascarados → ``(pérdida, aciertos, n_enmascarados)``."""
    obj = lote["objetivo"]
    tokens, enmasc, t = enmascarar(obj, lote["editable"], gen)
    logits = red(tokens, t, **_cond(lote, red.nombres_condicion()))
    ce = F.cross_entropy(logits.float(), obj, reduction="none")
    n = enmasc.sum().clamp(min=1)
    perdida = (ce * enmasc).sum() / n
    aciertos = ((logits.argmax(1) == obj) & enmasc).sum()
    return perdida, aciertos, enmasc.sum()


def perdida_continua(
    red: UNetTokens, lote: dict[str, torch.Tensor], gen: torch.Generator | None = None
) -> tuple[torch.Tensor, torch.Tensor, torch.Tensor]:
    """MSE de ε (línea base B)."""
    obj = lote["objetivo"]
    x0 = tokens_a_continua(obj)
    n = obj.shape[0]
    t = torch.rand(n, generator=gen, device="cpu").to(obj.device)
    ruido = torch.randn(x0.shape, generator=gen, device="cpu").to(obj.device)
    ab = alfa_barra(t)[:, None, None, None]
    xt = ab.sqrt() * x0 + (1 - ab).sqrt() * ruido
    eps = red(xt, t, **_cond(lote, red.nombres_condicion()))
    perdida = F.mse_loss(eps.float(), ruido)
    return perdida, torch.zeros((), device=obj.device), torch.ones((), device=obj.device)


# ---------------------------------------------------------------------------
# Utilidades
# ---------------------------------------------------------------------------

def sha256_de(ruta: Path) -> str:
    return hashlib.sha256(Path(ruta).read_bytes()).hexdigest()


def _commit() -> str | None:
    try:
        raiz = Path(__file__).resolve().parents[2]
        rev = subprocess.run(["git", "rev-parse", "HEAD"], cwd=raiz, capture_output=True, text=True, check=True)
        sucio = subprocess.run(["git", "status", "--porcelain", "--", "taller/minimodelos"], cwd=raiz, capture_output=True, text=True)
        return rev.stdout.strip() + ("+sucio" if sucio.stdout.strip() else "")
    except Exception:
        return None


def resolver_salida(salida: str | Path) -> Path:
    p = Path(salida).expanduser()
    return p if p.is_absolute() else dir_datos() / "corridas" / p


def fraccion_aislados(tokens: np.ndarray) -> float:
    """Fracción de píxeles opacos sin ningún vecino-4 del mismo token (ruido, receta §7)."""
    t = np.asarray(tokens)
    p = np.pad(t, ((0, 0), (1, 1), (1, 1)), constant_values=-1) if t.ndim == 3 else np.pad(t, 1, constant_values=-1)
    c = p[..., 1:-1, 1:-1]
    igual = (p[..., :-2, 1:-1] == c) | (p[..., 2:, 1:-1] == c) | (p[..., 1:-1, :-2] == c) | (p[..., 1:-1, 2:] == c)
    opaco = c != TOKEN_TRANSPARENTE
    return float((~igual & opaco).sum() / max(1, opaco.sum()))


def _a_lote(lote: dict[str, torch.Tensor], disp: torch.device) -> dict[str, torch.Tensor]:
    return {k: v.to(disp, non_blocking=True) for k, v in lote.items()}


@torch.no_grad()
def actualizar_ema(ema: torch.nn.Module, red: torch.nn.Module, decaimiento: float) -> None:
    for pe, p in zip(ema.parameters(), red.parameters()):
        pe.lerp_(p, 1 - decaimiento)
    for be, b in zip(ema.buffers(), red.buffers()):
        be.copy_(b)


@torch.no_grad()
def evaluar(red: UNetTokens, datos: DatosMinimodelo, lote: int, disp: torch.device, continua: bool) -> dict[str, float]:
    """Pérdida y acierto en validación con máscaras fijas (semilla 0)."""
    if len(datos) == 0:
        return {}
    red.eval()
    gen = torch.Generator().manual_seed(0)
    fn = perdida_continua if continua else perdida_discreta
    suma, n_lotes, aciertos, n_masc = 0.0, 0, 0, 0
    for idx in LotesPorCubo(datos, lote, barajar=False):
        b = _a_lote(torch.utils.data.default_collate([datos[i] for i in idx]), disp)
        p, a, m = fn(red, b, gen)
        suma += float(p) * len(idx)
        n_lotes += len(idx)
        aciertos += int(a)
        n_masc += int(m)
    out = {"val_perdida": suma / max(1, n_lotes)}
    if not continua:
        out["val_acierto"] = aciertos / max(1, n_masc)
    return out


def _celda(tokens: np.ndarray, lado: int, escala: int = 4) -> np.ndarray:
    rgba = tokens_a_rgba(tokens)
    fondo = np.zeros((lado, lado, 4), dtype=np.uint8)
    fondo[..., :3] = 40
    fondo[..., 3] = 255
    h, w = tokens.shape
    y0, x0 = (lado - h) // 2, (lado - w) // 2
    a = rgba[..., 3:4].astype(np.float32) / 255
    fondo[y0 : y0 + h, x0 : x0 + w, :3] = (rgba[..., :3] * a + fondo[y0 : y0 + h, x0 : x0 + w, :3] * (1 - a)).astype(np.uint8)
    return fondo.repeat(escala, 0).repeat(escala, 1)


def guardar_rejilla(filas: list[list[np.ndarray]], ruta: Path, lado: int) -> None:
    """Rejilla ×4: cada fila es una lista de tokens ``(H, W)`` centrados en celdas ``lado×lado``."""
    from PIL import Image

    sep = 4
    celdas = [[_celda(t, lado) for t in fila] for fila in filas]
    ancho = max(len(f) for f in celdas) * (lado * 4 + sep) + sep
    alto = len(celdas) * (lado * 4 + sep) + sep
    lienzo = np.full((alto, ancho, 4), 255, dtype=np.uint8)
    for i, fila in enumerate(celdas):
        for j, c in enumerate(fila):
            y, x = sep + i * (lado * 4 + sep), sep + j * (lado * 4 + sep)
            lienzo[y : y + c.shape[0], x : x + c.shape[1]] = c
    ruta.parent.mkdir(parents=True, exist_ok=True)
    Image.fromarray(lienzo, "RGBA").save(ruta)


def muestras_control(
    red: UNetTokens, datos: DatosMinimodelo, indices: list[int], semillas: tuple[int, ...], args: argparse.Namespace
) -> tuple[list[list[np.ndarray]], float]:
    """Rejilla fija fichas × semillas; devuelve las filas y la fracción de aislados de lo generado."""
    filas, generados = [], []
    for i in indices:
        reg = datos.registros[i]
        fila: list[np.ndarray] = []
        if datos.modo == "tallista":
            fila += [reg["previo"], reg["objetivo"]]
            for s in semillas:
                g = tallar(red, reg["previo"][None], reg["mascara"][None], [reg["ficha"]], s,
                           motivos=datos.motivos, pasos=args.pasos_muestra)[0]
                fila.append(g)
                generados.append(g)
        else:
            fila.append(reg["objetivo"])
            for s in semillas:
                if red.modo == "continua":
                    g = pintar_continua(red, [reg["ficha"]], reg["formato"], s, escala_cfg=args.escala_cfg)[0]
                else:
                    g = pintar(red, [reg["ficha"]], reg["formato"], s, pasos=args.pasos_muestra, escala_cfg=args.escala_cfg)[0]
                fila.append(g)
                generados.append(g)
        filas.append(fila)
    ruido = float(np.mean([fraccion_aislados(g) for g in generados])) if generados else 0.0
    return filas, ruido


def _indices_control(datos: DatosMinimodelo, n: int) -> list[int]:
    """Hasta ``n`` muestras repartidas entre los cubos de tamaño."""
    por_forma: dict[tuple[int, int], list[int]] = {}
    for i in range(len(datos)):
        por_forma.setdefault(datos.forma(i), []).append(i)
    out: list[int] = []
    k = 0
    while len(out) < min(n, len(datos)):
        for idx in por_forma.values():
            if k < len(idx) and len(out) < n:
                out.append(idx[k])
        k += 1
    return out


# ---------------------------------------------------------------------------
# Bucle
# ---------------------------------------------------------------------------

def entrenar(args: argparse.Namespace) -> dict[str, Any]:
    torch.manual_seed(args.semilla)
    np.random.seed(args.semilla)
    disp = torch.device(args.dispositivo or ("cuda" if torch.cuda.is_available() else "cpu"))
    torch.backends.cuda.matmul.allow_tf32 = True
    torch.backends.cudnn.allow_tf32 = True
    continua = bool(args.base_continua)
    if continua and args.modo != "pintor":
        raise SystemExit("--base-continua solo existe para el pintor")

    manifiesto = Path(args.manifiesto).expanduser()
    lineas = leer_manifiesto(manifiesto)
    motivos = motivos_de_manifiesto(lineas)
    raiz = Path(args.raiz).expanduser() if args.raiz else None
    kw = {"raiz": raiz, "motivos": motivos, "p_dropout_cond": args.p_dropout_cond, "p_boceto_auto": args.p_boceto_auto}
    tren = DatosMinimodelo([l for l in lineas if particion(l) == "train"], args.modo, entrenamiento=True, **kw)
    val = DatosMinimodelo([l for l in lineas if particion(l) == "val"], args.modo, entrenamiento=False, **kw)
    if len(tren) == 0:
        raise SystemExit(f"sin muestras de {args.modo} en {manifiesto}")

    salida = resolver_salida(args.salida)
    salida.mkdir(parents=True, exist_ok=True)
    config = ConfigModelo(modo="continua" if continua else args.modo)
    red = construir(config).to(disp)
    ema = copy.deepcopy(red).eval()
    for p in ema.parameters():
        p.requires_grad_(False)

    muestreador = LotesPorCubo(tren, args.batch, barajar=True, semilla=args.semilla)
    cargador = DataLoader(tren, batch_sampler=muestreador, num_workers=args.workers, persistent_workers=args.workers > 0)
    total = args.epocas * len(muestreador)
    calentamiento = min(200, max(1, total // 20))
    opt = torch.optim.AdamW(red.parameters(), lr=args.lr, weight_decay=args.wd)

    def factor_lr(paso: int) -> float:
        if paso < calentamiento:
            return (paso + 1) / calentamiento
        prog = min(1.0, (paso - calentamiento) / max(1, total - calentamiento))
        return (args.lr_min + 0.5 * (args.lr - args.lr_min) * (1 + math.cos(math.pi * prog))) / args.lr

    sched = torch.optim.lr_scheduler.LambdaLR(opt, factor_lr)
    fn_perdida = perdida_continua if continua else perdida_discreta
    amp = args.amp and disp.type == "cuda"

    receta = {
        "version_receta": 1,
        "modo": config.modo,
        "version_vocabulario": VERSION_VOCABULARIO,
        "config_modelo": config.a_dict(),
        "parametros": contar_parametros(red),
        "args": {k: (str(v) if isinstance(v, Path) else v) for k, v in vars(args).items()},
        "manifiesto": {"ruta": str(manifiesto), "sha256": sha256_de(manifiesto), "lineas": len(lineas)},
        "muestras": {"entrenamiento": len(tren), "validacion": len(val)},
        "cubos": {f"{h}x{w}": len(v) for (h, w), v in muestreador.cubos.items()},
        "motivos": motivos,
        "codigo": {
            "commit": _commit(),
            "sha256": {f: sha256_de(Path(__file__).with_name(f)) for f in _FICHEROS_CODIGO},
        },
        "torch": torch.__version__,
        "inicio": time.strftime("%Y-%m-%dT%H:%M:%S"),
    }
    (salida / "receta.json").write_text(json.dumps(receta, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"[entrenar] {config.modo}: {receta['parametros']:,} parámetros, {len(tren)} tren / {len(val)} val, "
          f"{len(muestreador)} lotes/época → {salida}", flush=True)

    ctrl_datos = val if len(val) else tren
    ctrl_idx = _indices_control(ctrl_datos, args.n_control)
    lado = LADO_TALLA if args.modo == "tallista" else 28
    mejor = math.inf
    paso = 0
    t0 = time.time()
    metricas = open(salida / "metrics.jsonl", "a", encoding="utf-8")
    try:
        for epoca in range(1, args.epocas + 1):
            red.train()
            muestreador.set_epoca(epoca)
            suma, n_ej, aciertos, n_masc = 0.0, 0, 0, 0
            te = time.time()
            for lote in cargador:
                lote = _a_lote(lote, disp)
                with torch.autocast(disp.type, dtype=torch.bfloat16, enabled=amp):
                    perdida, a, m = fn_perdida(red, lote)
                opt.zero_grad(set_to_none=True)
                perdida.backward()
                torch.nn.utils.clip_grad_norm_(red.parameters(), 1.0)
                opt.step()
                sched.step()
                actualizar_ema(ema, red, min(args.ema, (1 + paso) / (10 + paso)))
                paso += 1
                n = lote["objetivo"].shape[0]
                suma += float(perdida.detach()) * n
                n_ej += n
                aciertos += int(a)
                n_masc += int(m)
            reg: dict[str, Any] = {
                "epoca": epoca,
                "paso": paso,
                "perdida": suma / max(1, n_ej),
                "lr": sched.get_last_lr()[0],
                "s_epoca": round(time.time() - te, 2),
                "s_total": round(time.time() - t0, 1),
            }
            if not continua:
                reg["acierto"] = aciertos / max(1, n_masc)
            reg.update(evaluar(ema, val, args.batch, disp, continua))
            ultima = epoca == args.epocas or (args.max_minutos and time.time() - t0 > args.max_minutos * 60)
            if args.cada_muestras and (epoca % args.cada_muestras == 0 or ultima):
                filas, ruido = muestras_control(ema, ctrl_datos, ctrl_idx, (0, 1, 2), args)
                guardar_rejilla(filas, salida / "muestras" / f"epoca_{epoca:04d}.png", lado)
                reg["aislados_generados"] = ruido
                reg["aislados_objetivo"] = float(
                    np.mean([fraccion_aislados(ctrl_datos.registros[i]["objetivo"]) for i in ctrl_idx])
                )
            metricas.write(json.dumps(reg, ensure_ascii=False) + "\n")
            metricas.flush()
            print("[entrenar] " + " ".join(f"{k}={v:.4g}" if isinstance(v, float) else f"{k}={v}" for k, v in reg.items()), flush=True)

            ck = {
                "config_modelo": config.a_dict(),
                "modelo": red.state_dict(),
                "ema": ema.state_dict(),
                "epoca": epoca,
                "motivos": motivos,
                "version_vocabulario": VERSION_VOCABULARIO,
                "metricas": reg,
                "pasos_defecto": args.pasos_muestra,
                "escala_cfg": args.escala_cfg,
            }
            torch.save(ck, salida / "last.pt")
            criterio = reg.get("val_perdida", reg["perdida"])
            if criterio < mejor:
                mejor = criterio
                torch.save(ck, salida / "best.pt")
            if ultima:
                break
    finally:
        metricas.close()
    return {"salida": str(salida), "mejor": mejor, "epocas": epoca, "pasos": paso}


def construir_parser() -> argparse.ArgumentParser:
    ap = argparse.ArgumentParser(description="Entrena el pintor o el tallista (difusión discreta) o la línea base B.")
    ap.add_argument("--modo", choices=("pintor", "tallista"), required=True)
    ap.add_argument("--manifiesto", type=Path, required=True)
    ap.add_argument("--salida", type=str, required=True, help="relativa a dir_datos()/corridas/ o absoluta")
    ap.add_argument("--raiz", type=Path, default=None, help="raíz de las rutas del manifiesto (por defecto dir_datos())")
    ap.add_argument("--epocas", type=int, default=150)
    ap.add_argument("--batch", type=int, default=256)
    ap.add_argument("--lr", type=float, default=3e-4)
    ap.add_argument("--lr-min", type=float, default=1e-5)
    ap.add_argument("--wd", type=float, default=1e-4)
    ap.add_argument("--ema", type=float, default=0.999)
    ap.add_argument("--semilla", type=int, default=0)
    ap.add_argument("--p-dropout-cond", type=float, default=0.1)
    ap.add_argument("--p-boceto-auto", type=float, default=0.5)
    ap.add_argument("--cada-muestras", type=int, default=10, help="rejilla de control cada N épocas (0 = nunca)")
    ap.add_argument("--n-control", type=int, default=8)
    ap.add_argument("--pasos-muestra", type=int, default=10)
    ap.add_argument("--escala-cfg", type=float, default=2.0)
    ap.add_argument("--max-minutos", type=float, default=0.0, help="corta tras la época que supere el tiempo")
    ap.add_argument("--workers", type=int, default=2)
    ap.add_argument("--dispositivo", type=str, default=None)
    ap.add_argument("--amp", action="store_true", help="autocast bf16 en GPU")
    ap.add_argument("--base-continua", action="store_true", help="línea base B: difusión continua RGBA")
    return ap


def main(argv: list[str] | None = None) -> int:
    res = entrenar(construir_parser().parse_args(argv))
    print(json.dumps(res, ensure_ascii=False))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
