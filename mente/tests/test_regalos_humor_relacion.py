"""Pruebas de ADR-0008 y CP-413: regalo recibido, humor con valencia e impresión relacional en mente."""

from __future__ import annotations

import json

import httpx

from mente import contrato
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
