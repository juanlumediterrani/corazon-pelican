"""Ficha visual de las obras (receta §10): llamada aparte con respaldo de diccionario."""

from __future__ import annotations

from mente.modelos import FakeLLM
from mente.obras_visuales import elaborar_obra_visual, obtener_ficha_visual
from mente.tests.test_mente import VOZ_LEAH
from mente.tests.test_obras_visuales import _decision_anclada, _pulso_leah_lago
from taller.generador import GeneradorMinimodelo, GeneradorRejillaLocal
from taller.tests.test_minimodelos_integracion import MuestreadorFalso

FICHA_OK = {
    "tema": "paisaje", "elementos": ["lago", "pasarela"], "momento": "atardecer", "estacion": "otono",
    "colores": ["azul_lago"], "horizonte": "medio", "foco": "izquierda",
}


def _ficha(modelo, **kw):
    return obtener_ficha_visual(_pulso_leah_lago(), VOZ_LEAH, _decision_anclada(), "cuadro_mediano", modelo, **kw)


def test_ficha_por_llamada_del_modelo() -> None:
    modelo = FakeLLM([FICHA_OK])
    ficha, extra = _ficha(modelo)
    assert extra == 1 and len(modelo.llamadas) == 1
    assert ficha["tema"] == "paisaje" and ficha["elementos"] == ["lago", "pasarela"] and ficha["formato"] == "cuadro_mediano"


def test_json_invalido_cae_al_diccionario_pero_cuenta_la_llamada() -> None:
    ficha, extra = _ficha(FakeLLM(["esto no es json"]))
    assert extra == 1
    assert "lago" in ficha["elementos"] and ficha["estacion"] == "otono"  # el texto dice «otoño»
    assert ficha["momento"] == "atardecer"  # la hora del pulso es 17:00


def test_sin_presupuesto_usa_diccionario_y_no_cuenta_llamada() -> None:
    modelo = FakeLLM([FICHA_OK])
    ficha, extra = _ficha(modelo, puede_llamar=lambda: False)
    assert extra == 0 and modelo.llamadas == []
    assert "lago" in ficha["elementos"]


def test_elaborar_con_minimodelo_anade_la_ficha_y_cuenta_la_llamada() -> None:
    modelo = FakeLLM([FICHA_OK, {"aceptada": True, "nota": "me gusta"}])
    obra, res, llamadas = elaborar_obra_visual(
        _pulso_leah_lago(), VOZ_LEAH, {"formato": "cuadro_mediano", "decision": _decision_anclada()}, modelo,
        generadores=[GeneradorMinimodelo(muestreador=MuestreadorFalso()), GeneradorRejillaLocal()],
    )
    assert llamadas == 2 and len(modelo.llamadas) == 2
    assert res is not None and res.generador_usado == "minimodelo"
    assert res.metadatos["ficha_visual"]["tema"] == "paisaje"
    assert obra["ficha_visual"]["elementos"] == ["lago", "pasarela"]
    assert "ficha_visual" not in obra["decision"]  # nunca vuelve al motor (decisionObra es cerrado)


def test_sin_minimodelo_no_hay_llamada_de_ficha() -> None:
    modelo = FakeLLM([{"aceptada": True, "nota": "ok"}])
    obra, res, llamadas = elaborar_obra_visual(
        _pulso_leah_lago(), VOZ_LEAH, {"formato": "cuadro_mediano", "decision": _decision_anclada()}, modelo,
        generadores=[GeneradorRejillaLocal()],
    )
    assert llamadas == 1 and "ficha_visual" not in obra and "ficha_visual" not in res.metadatos
