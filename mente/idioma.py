"""Idioma del mundo interior de la mente (prompts e instrucciones de cadena).

El idioma interior llega en `pulso.idioma_interior`. Los catálogos traducen los textos
fuente de los prompts al idioma solicitado cuando hay una traducción disponible.
"""

from __future__ import annotations

import json
from collections.abc import Iterator
from contextlib import contextmanager
from contextvars import ContextVar
from functools import lru_cache
from pathlib import Path

IDIOMAS_ADMITIDOS = ("es", "en")
_DIR_I18N = Path(__file__).resolve().parent / "i18n"

_idioma: ContextVar[str] = ContextVar("idioma_mente", default="es")

_NOMBRES = {
    "en": "English", "es": "español", "de": "Deutsch", "fr": "français", "hu": "magyar",
    "it": "italiano", "ja": "日本語", "ko": "한국어", "pt": "português", "ru": "русский",
    "tr": "Türkçe", "zh": "中文",
}


def nombre(idioma: str) -> str:
    return _NOMBRES.get(idioma.split("-", 1)[0], idioma)


@lru_cache(maxsize=len(IDIOMAS_ADMITIDOS))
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
    codigo = (idioma or "es").strip().lower()
    if codigo not in IDIOMAS_ADMITIDOS:
        raise ValueError(f"Idioma no admitido: {idioma!r} (admitidos: {', '.join(IDIOMAS_ADMITIDOS)})")
    cargar_tabla(codigo)
    _idioma.set(codigo)
    return codigo


@contextmanager
def para_pulso(idioma: str | None) -> Iterator[None]:
    token = _idioma.set((idioma or idioma_actual()).strip().lower())
    try:
        yield
    finally:
        _idioma.reset(token)


def idioma_actual() -> str:
    return _idioma.get()


def t(espanol: str) -> str:
    """Traduce un texto fuente en español al idioma activo (o lo devuelve tal cual)."""
    codigo = idioma_actual().split("-", 1)[0]
    return cargar_tabla(codigo).get(espanol, espanol) if codigo in IDIOMAS_ADMITIDOS else espanol
