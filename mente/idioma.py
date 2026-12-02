"""Idioma del mundo interior de la mente (prompts e instrucciones de cadena).

El español es la fuente normativa: cada texto se escribe en español y sirve de clave. Con
`CORAZON_IDIOMA=en` (o `--idioma en`) se carga `mente/i18n/en.json` y `t()` devuelve la traducción;
un texto sin traducir cae al español. No cambia el idioma en que se habla al jugador, que llega en
`pulso.idioma`.
"""

from __future__ import annotations

import json
from pathlib import Path

IDIOMAS_ADMITIDOS = ("es", "en")
_DIR_I18N = Path(__file__).resolve().parent / "i18n"

_idioma = "es"
_tabla: dict[str, str] = {}


def cargar_tabla(idioma: str) -> dict[str, str]:
    """Lee la tabla `español → idioma` (vacía para el español)."""
    idioma = (idioma or "es").strip().lower()
    if idioma == "es":
        return {}
    ruta = _DIR_I18N / f"{idioma}.json"
    datos = json.loads(ruta.read_text(encoding="utf-8"))
    return {str(k): str(v) for k, v in datos.items() if isinstance(v, str) and v.strip()}


def configurar(idioma: str | None) -> str:
    """Activa el idioma de los prompts y devuelve el código efectivo."""
    global _idioma, _tabla
    codigo = (idioma or "es").strip().lower()
    if codigo not in IDIOMAS_ADMITIDOS:
        raise ValueError(f"Idioma no admitido: {idioma!r} (admitidos: {', '.join(IDIOMAS_ADMITIDOS)})")
    _tabla = cargar_tabla(codigo)
    _idioma = codigo
    return _idioma


def idioma_actual() -> str:
    return _idioma


def t(espanol: str) -> str:
    """Traduce un texto fuente en español al idioma activo (o lo devuelve tal cual)."""
    return _tabla.get(espanol, espanol)
