"""Pruebas de CP-418: la mente solo ve y propone exposiciones que `hechos.exposicion` permite."""

from __future__ import annotations

import copy

from jsonschema import Draft202012Validator

from mente import contrato
from mente.ensamblador import ensamblar_prompt
from mente.modelos import estrechar_esquema
from mente.tests.test_mente import VOZ_LEAH


def _pulso(exposicion: dict | None) -> dict:
    hechos = {"energia": "media", "cerca": [], "formatos_obra": ["boceto", "cuadro_pequeno", "cuadro_mediano"]}
    if exposicion is not None:
        hechos["exposicion"] = exposicion
    return {
        "id": 77,
        "epoca": "ep-cp418",
        "personaje": "leah",
        "motivo": "deriva",
        "tiempo_juego": {"dia": 70, "hora": 1000},
        "escena": "Estás en tu casa junto a la ventana.",
        "hechos": hechos,
        "acciones_disponibles": ["esperar"],
        "lugares": [{"id": "tu_casa", "prosa": "tu casa"}],
        "bufer": [],
        "huella": {"desde_ultimo_pensamiento_min_juego": 15, "prosa": "La luz entra por la ventana.", "entidades": []},
        "agenda": [],
    }


EXPOSICION = {
    "expuestas": [{"hueco": "pared_taller", "obra_id": "leah-0001", "titulo": "Robles"}],
    "huecos_libres": [{"id": "pared_ventana", "prosa": "la pared junto a la ventana", "formatos": ["cuadro_pequeno"]}],
    "exponibles": ["leah-0002"],
}


def _respuesta(exposicion: dict) -> dict:
    return {"pensamiento": "Quiero verlo cada mañana.", "epoca": "ep-cp418", "basada_en": 77, "exposicion": exposicion}


def test_el_pulso_con_exposicion_valida_contra_el_esquema():
    assert contrato.errores("pulso", _pulso(EXPOSICION)) == []


def test_estrecha_obra_hueco_y_accion_a_lo_ofrecido():
    esquema = estrechar_esquema(_pulso(EXPOSICION))
    sub = esquema["properties"]["exposicion"]["properties"]
    assert sub["accion"]["enum"] == ["expone", "retira"]
    assert sub["obra_id"]["enum"] == ["leah-0002", "leah-0001"]
    assert sub["hueco"]["enum"] == ["pared_ventana"]

    validador = Draft202012Validator(esquema)
    assert list(validador.iter_errors(_respuesta({"accion": "expone", "obra_id": "leah-0002", "hueco": "pared_ventana"}))) == []
    assert list(validador.iter_errors(_respuesta({"accion": "expone", "obra_id": "leah-0009", "hueco": "pared_ventana"})))
    assert list(validador.iter_errors(_respuesta({"accion": "expone", "obra_id": "leah-0002"})))


def test_solo_retirar_si_no_hay_hueco_libre_y_nada_sin_hechos():
    solo_retirar = copy.deepcopy(EXPOSICION)
    solo_retirar["huecos_libres"] = []
    sub = estrechar_esquema(_pulso(solo_retirar))["properties"]["exposicion"]
    assert sub["properties"]["accion"]["enum"] == ["retira"]
    assert "hueco" not in sub["properties"]

    assert "exposicion" not in estrechar_esquema(_pulso(None))["properties"]
    vacia = {"expuestas": [], "huecos_libres": EXPOSICION["huecos_libres"], "exponibles": []}
    assert "exposicion" not in estrechar_esquema(_pulso(vacia))["properties"]


def test_el_prompt_explica_la_exposicion_solo_si_hay_algo_que_decidir():
    assert "Obras expuestas en casa" in ensamblar_prompt(VOZ_LEAH, _pulso(EXPOSICION)).usuario
    vacia = {"expuestas": [], "huecos_libres": [], "exponibles": []}
    assert "Obras expuestas en casa" not in ensamblar_prompt(VOZ_LEAH, _pulso(vacia)).usuario
