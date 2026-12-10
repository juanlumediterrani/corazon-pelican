"""Lanzador del mod de desarrollo `tools/capturaescenas` (CP-416, receta de minimodelos §10).

Subcomandos:
  compilar  Compila el mod (sin desplegar ni generar zip).
  preparar  Crea la carpeta de mods aislada y clona el slot DEV a CorazonDevCaptura_<id>.
  lanzar    Arranca SMAPI en segundo plano con --mods-path aislado (no carga los mods del jugador).
  estado    Cuenta las capturas hechas y muestra el resumen del último cierre.

El mod nunca guarda la partida y solo toca la copia `CorazonDevCaptura_*`.
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
from pathlib import Path
from typing import Any

RAIZ = Path(__file__).resolve().parent.parent
PROYECTO_MOD = RAIZ / "tools" / "capturaescenas"
NOMBRE_MOD = "CapturaEscenas"
SLOT_ORIGEN = "CorazonDev_454975123"
PREFIJO_CAPTURA = "CorazonDevCaptura"
# Ficheros del slot que no hacen falta en la copia (emparejamiento de red del mod real).
IGNORAR_EN_SLOT = {"pelican4ever_pairing.json"}


class ErrorCaptura(RuntimeError):
    """Error operativo del lanzador de capturas."""


def dir_juego() -> Path:
    crudo = os.environ.get("CORAZON_PELICAN_JUEGO")
    if crudo:
        return Path(crudo).expanduser()
    return Path.home() / ".steam" / "debian-installation" / "steamapps" / "common" / "Stardew Valley"


def dir_saves() -> Path:
    crudo = os.environ.get("CORAZON_PELICAN_SAVES")
    if crudo:
        return Path(crudo).expanduser()
    return Path.home() / ".config" / "StardewValley" / "Saves"


def dir_base() -> Path:
    crudo = os.environ.get("CORAZON_PELICAN_MINIMODELOS")
    if crudo:
        return Path(crudo).expanduser()
    return Path.home() / ".local" / "share" / "corazon-pelican" / "minimodelos"


def dir_mods_captura(base: Path | None = None) -> Path:
    return (base or dir_base()) / "mods-captura"


def dir_capturas(base: Path | None = None) -> Path:
    return (base or dir_base()) / "capturas"


def dir_logs(base: Path | None = None) -> Path:
    return (base or dir_base()) / "logs"


def nombre_slot_captura(slot_origen: str) -> str:
    """`CorazonDev_454975123` -> `CorazonDevCaptura_454975123` (mismo id numérico)."""
    prefijo, sep, ident = slot_origen.partition("_")
    if not sep or not prefijo.startswith("CorazonDev") or not ident.isdigit():
        raise ErrorCaptura(f"El slot origen debe ser CorazonDev*_<id numérico>; recibido {slot_origen!r}.")
    return f"{PREFIJO_CAPTURA}_{ident}"


def clonar_slot(origen: str, *, saves: Path | None = None, destino: str | None = None, sobrescribir: bool = True) -> Path:
    """Clona un slot DEV a su copia de captura renombrando coherentemente carpeta y ficheros de guardado."""
    saves = (saves or dir_saves()).expanduser()
    destino = destino or nombre_slot_captura(origen)
    if not destino.startswith(PREFIJO_CAPTURA):
        raise ErrorCaptura(f"Destino rechazado {destino!r}: debe empezar por {PREFIJO_CAPTURA}.")
    if destino == origen:
        raise ErrorCaptura("Origen y destino son el mismo slot.")
    ruta_origen = saves / origen
    if not ruta_origen.is_dir():
        raise ErrorCaptura(f"No existe el slot origen: {ruta_origen}")
    if not (ruta_origen / origen).is_file():
        raise ErrorCaptura(f"El slot origen no contiene el fichero de guardado {origen!r}.")

    ruta_destino = saves / destino
    if ruta_destino.exists():
        if not sobrescribir:
            raise ErrorCaptura(f"Ya existe {ruta_destino}.")
        shutil.rmtree(ruta_destino)

    ruta_destino.mkdir(parents=True)
    try:
        for fichero in sorted(ruta_origen.iterdir()):
            if not fichero.is_file() or fichero.name in IGNORAR_EN_SLOT:
                continue
            nombre = fichero.name
            if nombre == origen:
                nombre = destino
            elif nombre == f"{origen}_old":
                nombre = f"{destino}_old"
            shutil.copy2(fichero, ruta_destino / nombre)
    except BaseException:
        shutil.rmtree(ruta_destino, ignore_errors=True)
        raise
    return ruta_destino


def copiar_mod(destino_mods: Path, *, salida_build: Path | None = None, juego: Path | None = None) -> list[str]:
    """Copia la build del mod (y ConsoleCommands) a una carpeta de mods aislada."""
    salida_build = salida_build or (PROYECTO_MOD / "bin" / "Debug" / "net6.0")
    juego = juego or dir_juego()
    dll = salida_build / f"{NOMBRE_MOD}.dll"
    if not dll.is_file():
        raise ErrorCaptura(f"No hay build en {salida_build}; ejecuta primero: tools/capturar_escenas.py compilar")
    if destino_mods.exists():
        # Solo se limpia lo que este lanzador creó: la carpeta es de uso exclusivo de las capturas.
        for hijo in destino_mods.iterdir():
            if hijo.is_dir():
                shutil.rmtree(hijo)
            else:
                hijo.unlink()
    destino_mods.mkdir(parents=True, exist_ok=True)

    copiados: list[str] = []
    mod_dir = destino_mods / NOMBRE_MOD
    mod_dir.mkdir()
    for nombre in (f"{NOMBRE_MOD}.dll", f"{NOMBRE_MOD}.pdb", f"{NOMBRE_MOD}.deps.json", "manifest.json"):
        origen = salida_build / nombre
        if origen.is_file():
            shutil.copy2(origen, mod_dir / nombre)
            copiados.append(f"{NOMBRE_MOD}/{nombre}")
    consola = juego / "Mods" / "ConsoleCommands"
    if consola.is_dir():
        shutil.copytree(consola, destino_mods / "ConsoleCommands")
        copiados.append("ConsoleCommands/")
    return copiados


def contar_capturas(carpeta: Path) -> dict[str, Any]:
    pngs = sorted(carpeta.glob("*.png")) if carpeta.is_dir() else []
    jsons = [p for p in (sorted(carpeta.glob("*.json")) if carpeta.is_dir() else []) if p.name != "resumen.json"]
    emparejadas = {p.stem for p in pngs} & {p.stem for p in jsons}
    resumen: dict[str, Any] | None = None
    ruta_resumen = carpeta / "resumen.json"
    if ruta_resumen.is_file():
        try:
            resumen = json.loads(ruta_resumen.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            resumen = None
    return {
        "carpeta": str(carpeta),
        "png": len(pngs),
        "json": len(jsons),
        "completas": len(emparejadas),
        "resumen": resumen,
    }


def construir_entorno(args: argparse.Namespace, *, base: Path, slot: str) -> dict[str, str]:
    env = dict(os.environ)
    env["CAPTURA_PARTIDA"] = slot
    env["CAPTURA_SALIDA"] = str(dir_capturas(base))
    for clave, valor in (
        ("CAPTURA_LUGARES", getattr(args, "lugares", None)),
        ("CAPTURA_ESTACIONES", getattr(args, "estaciones", None)),
        ("CAPTURA_MOMENTOS", getattr(args, "momentos", None)),
        ("CAPTURA_CLIMAS", getattr(args, "climas", None)),
        ("CAPTURA_LIMITE", getattr(args, "limite", None)),
    ):
        if valor not in (None, ""):
            env[clave] = str(valor)
    if getattr(args, "no_reanudar", False):
        env["CAPTURA_REANUDAR"] = "0"
    return env


def _cmd_compilar(_: argparse.Namespace) -> int:
    cmd = ["dotnet", "build", str(PROYECTO_MOD), "-p:EnableModDeploy=false", "-p:EnableModZip=false"]
    print("$", " ".join(cmd))
    return subprocess.call(cmd, cwd=RAIZ)


def _cmd_preparar(args: argparse.Namespace) -> int:
    base = dir_base()
    copiados = copiar_mod(dir_mods_captura(base))
    slot = clonar_slot(args.slot_origen)
    dir_capturas(base).mkdir(parents=True, exist_ok=True)
    dir_logs(base).mkdir(parents=True, exist_ok=True)
    print(f"Mods aislados : {dir_mods_captura(base)} ({', '.join(copiados)})")
    print(f"Slot clonado  : {slot}")
    print(f"Capturas en   : {dir_capturas(base)}")
    return 0


def _cmd_lanzar(args: argparse.Namespace) -> int:
    base = dir_base()
    mods = dir_mods_captura(base)
    if not (mods / NOMBRE_MOD / f"{NOMBRE_MOD}.dll").is_file():
        raise ErrorCaptura("La carpeta de mods aislada no está preparada: ejecuta `preparar`.")
    slot = nombre_slot_captura(args.slot_origen)
    if not (dir_saves() / slot).is_dir():
        raise ErrorCaptura(f"Falta el slot {slot}: ejecuta `preparar`.")
    juego = dir_juego()
    smapi = juego / "StardewModdingAPI"
    if not smapi.is_file():
        raise ErrorCaptura(f"No se encuentra SMAPI en {smapi}.")
    dir_logs(base).mkdir(parents=True, exist_ok=True)
    log = dir_logs(base) / "captura-smapi.log"
    if args.dry_run:
        print(f"[dry-run] {smapi} --no-terminal --mods-path {mods}  (log {log})")
        return 0
    with log.open("wb") as salida:
        proceso = subprocess.Popen(
            [str(smapi), "--no-terminal", "--mods-path", str(mods)],
            cwd=juego,
            env=construir_entorno(args, base=base, slot=slot),
            stdout=salida,
            stderr=subprocess.STDOUT,
            stdin=subprocess.DEVNULL,
            start_new_session=True,
        )
    print(f"PID: {proceso.pid}")
    print(f"Log: {log}")
    print(f"Capturas: {dir_capturas(base)}  (usa `estado` para seguir el avance)")
    return 0


def _cmd_estado(_: argparse.Namespace) -> int:
    info = contar_capturas(dir_capturas())
    print(f"Carpeta   : {info['carpeta']}")
    print(f"PNG       : {info['png']}")
    print(f"JSON      : {info['json']}")
    print(f"Completas : {info['completas']}")
    if info["resumen"]:
        r = info["resumen"]
        print(
            f"Resumen   : cierre={r.get('motivo_cierre')} ok={r.get('capturas_ok')} "
            f"fallos={len(r.get('fallos', []))} omitidos={r.get('omitidos')} segundos={r.get('segundos')}"
        )
    return 0


def _parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = p.add_subparsers(dest="cmd", required=True)
    sub.add_parser("compilar", help="Compila el mod sin desplegar").set_defaults(fn=_cmd_compilar)
    for nombre, fn, ayuda in (
        ("preparar", _cmd_preparar, "Carpeta de mods aislada + clonado del slot"),
        ("lanzar", _cmd_lanzar, "Arranca SMAPI en segundo plano"),
    ):
        sp = sub.add_parser(nombre, help=ayuda)
        sp.add_argument("--slot-origen", default=SLOT_ORIGEN)
        sp.set_defaults(fn=fn)
        if nombre == "lanzar":
            sp.add_argument("--lugares", help="Lista separada por comas (p. ej. Farm,Town)")
            sp.add_argument("--estaciones", help="spring,summer,fall,winter")
            sp.add_argument("--momentos", help="manana,mediodia,atardecer,noche")
            sp.add_argument("--climas", help="soleado,lluvia,nieve")
            sp.add_argument("--limite", type=int, help="Máximo de capturas (prueba de humo)")
            sp.add_argument("--no-reanudar", action="store_true", help="Recaptura aunque ya existan")
            sp.add_argument("--dry-run", action="store_true", help="Muestra el comando sin lanzar")
    sub.add_parser("estado", help="Cuenta las capturas").set_defaults(fn=_cmd_estado)
    return p


def main(argv: list[str] | None = None) -> int:
    args = _parser().parse_args(argv)
    try:
        return int(args.fn(args))
    except ErrorCaptura as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
