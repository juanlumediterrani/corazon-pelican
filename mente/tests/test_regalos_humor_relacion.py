"""Pruebas de ADR-0008 y CP-413: regalo recibido, humor con valencia e impresión relacional en mente."""

from __future__ import annotations

import json

import httpx

from mente import contrato, idioma
from mente.cliente_motor import AlmacenCursor, CicloMente, ClienteMotor
from mente.ensamblador import cargar_voz, ensamblar_prompt
from mente.modelos import FakeLLM, estrechar_esquema, validar_respuesta_estrechada
from mente.tests.test_mente import EJEMPLOS_VALIDOS, RAIZ, MotorSimulado


def test_esquema_estrechado_y_prompt_incluyen_regalo_y_relaciones() -> None:
    pulso = json.loads((EJEMPLOS_VALIDOS / "pulso--regalo.json").read_text(encoding="utf-8"))
    respuesta = json.loads((EJEMPLOS_VALIDOS / "respuesta--regalo-impresion.json").read_text(encoding="utf-8"))

    esquema = estrechar_esquema(pulso)
    assert esquema["$defs"]["impresionRelacionPropuesta"]["properties"]["con"]["enum"] == ["farmer:1"]
    assert validar_respuesta_estrechada(pulso, respuesta, esquema) == []

    voz_elliott = cargar_voz(RAIZ / "CorazonPelican" / "assets" / "personajes" / "elliott.voz.md")
    prompt = ensamblar_prompt(voz_elliott, pulso)
    assert "## Regalo recibido" in prompt.usuario
    assert "Tinta de calamar" in prompt.usuario
    assert "`encanta`" in prompt.usuario
    assert "## Tu impresión de los demás" in prompt.usuario
    assert "Sabe escuchar en silencio junto al muelle" in prompt.usuario
    assert "valencia positivo" in prompt.usuario


def test_ciclo_mente_procesa_regalo_y_actualiza_relacion_y_humor(tmp_path) -> None:
    pulso = json.loads((EJEMPLOS_VALIDOS / "pulso--regalo.json").read_text(encoding="utf-8"))
    respuesta = json.loads((EJEMPLOS_VALIDOS / "respuesta--regalo-impresion.json").read_text(encoding="utf-8"))

    motor = MotorSimulado(epoca=pulso["epoca"])
    motor.pulsos = [pulso]
    cliente = ClienteMotor(transport=httpx.MockTransport(motor.handler))
    modelo = FakeLLM([respuesta])
    voz_elliott = cargar_voz(RAIZ / "CorazonPelican" / "assets" / "personajes" / "elliott.voz.md")

    ciclo = CicloMente(cliente, modelo, voz_elliott, almacen_cursor=AlmacenCursor(tmp_path / "cursor.json"))
    resultados = ciclo.ejecutar_paso()

    assert len(resultados) == 1
    assert resultados[0].estado == "aceptada"
    enviada = motor.respuestas_recibidas[0]
    assert contrato.errores("respuesta", enviada) == []
    assert enviada["actos"][0]["acto"] == "acepta_regalo"
    assert enviada["relacion"]["con"] == "farmer:1"
    assert enviada["humor"]["valencia"] == "positivo"


def test_prompt_multijugador_destaca_nombre_real_en_es_y_en() -> None:
    pulso = {
        "id": 4,
        "epoca": "ep-mp",
        "personaje": "leah",
        "motivo": "interlocucion",
        "idioma": "en",
        "idioma_interior": "en",
        "tiempo_juego": {"dia": 25, "hora": 1730},
        "escena": "You notice mTx right beside you.",
        "interlocutor": {"ref": "farmer:-1375562964767351794", "nombre": "mTx", "texto": "Hello Leah"},
        "hechos": {
            "energia": "alta",
            "cerca": [{"ref": "farmer:-1375562964767351794", "nombre": "mTx", "corazones": 2, "distancia": 1}],
            "entidades": [{"id": "farmer:-1375562964767351794", "prosa": "mTx"}],
            "regalo_recibido": {
                "de": "farmer:-1375562964767351794",
                "de_nombre": "mTx",
                "objeto": "Smoked Halibut",
                "gusto": "gusta",
            },
        },
        "acciones_disponibles": ["gesto"],
        "lugares": [{"id": "tu_casa", "prosa": "your house"}],
        "bufer": [],
        "huella": {
            "desde_ultimo_pensamiento_min_juego": 8,
            "prosa": "What has held your gaze most is mTx.",
            "entidades": [{"ref": "farmer:-1375562964767351794", "atencion": 0.42}],
        },
        "agenda": [],
        "compromisos_proximos": [
            {
                "id": "comp-1",
                "con": "farmer:-1375562964767351794",
                "nombre": "mTx",
                "prosa": "enseñar boceto",
                "plazo_juego": {"dia": 26, "hora": 1400},
            }
        ],
        "relaciones": [
            {
                "con": "farmer:-1375562964767351794",
                "nombre": "mTx",
                "impresion": "Siempre trae calma al taller.",
                "ultima_vez": {"dia": 23, "hora": 1600},
            }
        ],
    }

    voz_es = cargar_voz(RAIZ / "CorazonPelican" / "assets" / "personajes" / "leah.voz.md")
    prompt_es = ensamblar_prompt(voz_es, pulso)
    assert "Dirígete a cada persona por su nombre propio" in prompt_es.sistema
    assert 'De mTx (`farmer:-1375562964767351794`): "Hello Leah"' in prompt_es.usuario
    assert "- cerca: mTx (`farmer:-1375562964767351794`)" in prompt_es.usuario
    assert "- persona: mTx (`farmer:-1375562964767351794`)" in prompt_es.usuario
    assert "granjero: mTx" not in prompt_es.usuario
    assert "De mTx (`farmer:-1375562964767351794`): «Smoked Halibut»" in prompt_es.usuario
    assert "- mTx (`farmer:-1375562964767351794`) (atención 0.42)" in prompt_es.usuario
    assert "- `comp-1` con mTx (`farmer:-1375562964767351794`)" in prompt_es.usuario
    assert "- mTx (`farmer:-1375562964767351794`) (" in prompt_es.usuario

    voz_en = cargar_voz(RAIZ / "CorazonPelican" / "assets" / "personajes" / "leah.en.voz.md")
    idioma.configurar("en")
    try:
        prompt_en = ensamblar_prompt(voz_en, pulso)
    finally:
        idioma.configurar("es")

    assert "Address each person by their own proper name" in prompt_en.sistema
    assert 'From mTx (`farmer:-1375562964767351794`): "Hello Leah"' in prompt_en.usuario
    assert "- nearby: mTx (`farmer:-1375562964767351794`)" in prompt_en.usuario
    assert "- person: mTx (`farmer:-1375562964767351794`)" in prompt_en.usuario
    assert "- farmer: mTx" not in prompt_en.usuario
    assert "From mTx (`farmer:-1375562964767351794`): “Smoked Halibut”" in prompt_en.usuario
    assert "- mTx (`farmer:-1375562964767351794`) (attention 0.42)" in prompt_en.usuario
    assert "- `comp-1` with mTx (`farmer:-1375562964767351794`)" in prompt_en.usuario
    assert "- mTx (`farmer:-1375562964767351794`) (" in prompt_en.usuario
