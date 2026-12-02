"""Variante inglesa del mundo interior de la mente (`CORAZON_IDIOMA=en`)."""

from __future__ import annotations

import ast
import json
import re
from pathlib import Path

import pytest

from mente import idioma
from mente.ensamblador import ensamblar_prompt
from mente.servicio import cargar_config, resolver_ruta_voz

RAIZ = Path(__file__).resolve().parents[2]
_LLAVES = re.compile(r"\{[^{}]*\}")


def _claves_fuente() -> list[str]:
    claves: list[str] = []
    for ruta in sorted((RAIZ / "mente").glob("*.py")):
        arbol = ast.parse(ruta.read_text(encoding="utf-8"))
        for nodo in ast.walk(arbol):
            if isinstance(nodo, ast.Call):
                fn = nodo.func
                nombre = fn.id if isinstance(fn, ast.Name) else getattr(fn, "attr", None)
                if nombre == "t" and nodo.args and isinstance(nodo.args[0], ast.Constant):
                    claves.append(nodo.args[0].value)
                if nombre == "PasoCadena" and len(nodo.args) >= 2 and isinstance(nodo.args[1], ast.Constant):
                    claves.append(nodo.args[1].value)
            if isinstance(nodo, ast.Assign) and any(getattr(t, "id", None) == "REGLAS_SISTEMA" for t in nodo.targets):
                claves.append(nodo.value.value)
    return claves


@pytest.fixture()
def en_ingles():
    idioma.configurar("en")
    try:
        yield
    finally:
        idioma.configurar("es")


def test_tabla_inglesa_cubre_todos_los_textos_con_sus_placeholders() -> None:
    tabla = json.loads((RAIZ / "mente" / "i18n" / "en.json").read_text(encoding="utf-8"))
    faltan = [c for c in _claves_fuente() if not str(tabla.get(c) or "").strip()]
    assert faltan == []
    for clave, valor in tabla.items():
        assert sorted(_LLAVES.findall(clave)) == sorted(_LLAVES.findall(valor)), clave[:80]
        assert clave.count("`") == valor.count("`"), clave[:80]


def test_por_defecto_el_prompt_sigue_en_espanol() -> None:
    assert idioma.idioma_actual() == "es"
    prompt = ensamblar_prompt("voz", {"id": 1, "motivo": "rutina", "escena": "Estás en el lago."})
    assert "## Escena" in prompt.usuario
    assert prompt.sistema.startswith("Habitas el valle")


def test_en_ingles_el_prompt_y_las_reglas_salen_en_ingles(en_ingles) -> None:
    prompt = ensamblar_prompt(
        "voice",
        {"id": 1, "motivo": "rutina", "escena": "You are by the lake.", "tiempo_juego": {"dia": 3, "hora": 930}},
        instruccion_paso="Paso 1/2 (Situación): Pondera lo que ocurre ahora, dónde estás y qué recuerdos se conectan con este hito.",
    )
    assert "## Escena" not in prompt.usuario
    assert "## Búfer" not in prompt.usuario
    assert "Habitas el valle" not in prompt.sistema
    assert "Paso 1/2" not in prompt.usuario
    assert "09:30" in prompt.usuario


def test_idioma_no_admitido_falla() -> None:
    with pytest.raises(ValueError):
        idioma.configurar("fr")


def test_servicio_lee_idioma_y_prefiere_la_voz_derivada(tmp_path) -> None:
    assert cargar_config([], env={}).idioma == "es"
    assert cargar_config([], env={"CORAZON_IDIOMA": "en"}).idioma == "en"
    personajes = tmp_path / "personajes"
    personajes.mkdir()
    (personajes / "leah.voz.md").write_text("es", encoding="utf-8")
    assert resolver_ruta_voz("leah", assets_dir=tmp_path, idioma="en").name == "leah.voz.md"
    (personajes / "leah.en.voz.md").write_text("en", encoding="utf-8")
    assert resolver_ruta_voz("leah", assets_dir=tmp_path, idioma="en").name == "leah.en.voz.md"
    assert resolver_ruta_voz("leah", assets_dir=tmp_path, idioma="es").name == "leah.voz.md"
    assert resolver_ruta_voz("leah", raiz_repo=RAIZ, idioma="en").name == "leah.en.voz.md"
