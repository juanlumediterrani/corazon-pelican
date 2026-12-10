"""Integración de los minimodelos en el taller: diccionario de fichas y GeneradorMinimodelo (sin torch ni onnxruntime)."""

from __future__ import annotations

import numpy as np
import pytest

from taller import generador as gen
from taller.asset import obtener_formato
from taller.generador import GeneradorMinimodelo, GeneradorRejillaLocal, fabricar_obra_visual
from taller.minimodelos.comun import N_COLORES, TOKEN_TRANSPARENTE
from taller.minimodelos.ficha import COLORES, ELEMENTOS
from taller.minimodelos.traductor import (
    ESQUEMA_FICHA,
    estacion_desde_dia,
    ficha_por_diccionario,
    momento_desde_hora,
    prompt_ficha,
)
from taller.paleta import es_color_en_paleta

DECISION = {
    "titulo": "Reflejo en el lago",
    "tema": "el lago bajo el viento de otoño",
    "composicion": "pasarela y árboles a la izquierda, horizonte bajo",
    "paleta": "azul lago, dorado y gris",
    "nota": "desde la pasarela al atardecer",
}


def _dic(texto: str, **kw):
    return ficha_por_diccionario(texto, estacion=kw.get("estacion"), momento=kw.get("momento"), formato="cuadro_mediano")


def test_diccionario_espanol_detecta_elementos_momento_estacion_colores() -> None:
    f = _dic("Pasarela sobre el lago con árboles, al atardecer de otoño, tonos dorados y grises; horizonte bajo a la izquierda")
    assert f["tema"] == "paisaje"
    assert {"lago", "pasarela", "arbol"} <= set(f["elementos"])
    assert f["momento"] == "atardecer" and f["estacion"] == "otono"
    assert "oro_atardecer" in f["colores"] and "gris_niebla" in f["colores"]
    assert f["horizonte"] == "bajo" and f["foco"] == "izquierda"
    assert f["formato"] == "cuadro_mediano"


def test_diccionario_ingles_y_plurales() -> None:
    f = _dic("Boats on the sea under stars, winter night, blue and white flowers")
    assert {"barco", "mar", "estrellas", "flor"} <= set(f["elementos"])
    assert len(f["elementos"]) <= 4
    assert f["momento"] == "noche" and f["estacion"] == "invierno"
    assert f["tema"] == "marina"
    assert "azul_lago" in f["colores"]


def test_diccionario_nombre_exacto_de_paleta() -> None:
    assert "turquesa_reflejo" in _dic("un reflejo en turquesa_reflejo")["colores"]
    assert "azul_profundo" in _dic("azul profundo y noche")["colores"]


def test_diccionario_vacio_cae_a_estacion_y_momento_del_pulso() -> None:
    f = _dic("algo indefinible", estacion="verano", momento="mediodia")
    assert f["estacion"] == "verano" and f["momento"] == "mediodia"
    assert f["elementos"] == [] and f["colores"] == [] and f["tema"] is None


def test_la_salida_del_diccionario_valida_contra_el_esquema() -> None:
    jsonschema = pytest.importorskip("jsonschema")
    for texto in ("", "casa con tejado y farol", "retrato de una mujer"):
        f = {k: v for k, v in _dic(texto, estacion="primavera", momento="manana").items() if v is not None}
        f.pop("formato", None)
        if "tema" not in f:
            f["tema"] = "abstracto"
        for campo in ("horizonte", "foco"):
            f.setdefault(campo, "ninguno" if campo == "horizonte" else "centro")
        jsonschema.validate(f, ESQUEMA_FICHA)


def test_momento_y_estacion_desde_el_pulso() -> None:
    assert [momento_desde_hora(h) for h in (600, 1130, 1200, 1730, 2100, 2500)] == [
        "manana", "manana", "mediodia", "atardecer", "noche", "noche",
    ]
    assert momento_desde_hora(None) is None
    assert [estacion_desde_dia(d) for d in (1, 28, 29, 68, 85, 112, 113)] == [
        "primavera", "primavera", "verano", "otono", "invierno", "invierno", "primavera",
    ]


def test_prompt_ficha_enumera_el_vocabulario() -> None:
    p = prompt_ficha(DECISION, ["más agua"], idioma="es")
    assert "Reflejo en el lago" in p and "más agua" in p
    assert all(e in p for e in ELEMENTOS[:3]) and COLORES[0] in p


class MuestreadorFalso:
    def __init__(self, forma=None):
        self.forma = forma
        self.llamadas: list[tuple] = []

    def pintar(self, ficha, formato, semilla, boceto=None, pasos=None, escala_cfg=None):
        self.llamadas.append((ficha, formato, semilla))
        lw, lh = obtener_formato(formato).tamano_lienzo(enmarcar=True)
        h, w = self.forma or (lh, lw)
        rng = np.random.default_rng(semilla)
        tokens = rng.integers(0, N_COLORES, size=(h, w)).astype(np.int64)
        tokens[0, 0] = TOKEN_TRANSPARENTE
        return tokens


@pytest.mark.parametrize("formato", ["boceto", "cuadro_pequeno", "cuadro_mediano"])
def test_generador_minimodelo_tamano_y_paleta(formato: str) -> None:
    falso = MuestreadorFalso()
    g = GeneradorMinimodelo(muestreador=falso)
    img = g.generar("", formato=formato, semilla=3, decision=DECISION)
    assert img.size == obtener_formato(formato).tamano_lienzo(enmarcar=True)
    arr = np.asarray(img)
    assert all(es_color_en_paleta(tuple(int(c) for c in px)) for px in arr[arr[..., 3] == 255][:, :3])
    # Sin ficha en la decisión se deriva con el diccionario y se pasa el formato.
    ficha, fmt, semilla = falso.llamadas[0]
    assert fmt == formato and semilla == 3 and "arbol" in ficha["elementos"] and "pasarela" in ficha["elementos"]


def test_generador_minimodelo_usa_la_ficha_de_la_decision_y_ajusta_otros_tamanos() -> None:
    falso = MuestreadorFalso(forma=(10, 10))
    ficha = {"tema": "marina", "elementos": ["mar"], "momento": "noche", "estacion": "verano", "colores": [], "horizonte": "medio", "foco": "centro"}
    img = GeneradorMinimodelo(muestreador=falso).generar("", formato="boceto", semilla=1, decision={**DECISION, "ficha_visual": ficha})
    assert falso.llamadas[0][0]["tema"] == "marina"
    assert img.size == obtener_formato("boceto").tamano_lienzo(enmarcar=True)


def test_minimodelo_en_la_cadena_produce_obra_en_paleta() -> None:
    res = fabricar_obra_visual(DECISION, "cuadro_pequeno", generadores=[GeneradorMinimodelo(muestreador=MuestreadorFalso()), GeneradorRejillaLocal()])
    assert res.generador_usado == "minimodelo" and not res.como_boceto
    assert res.sprite.size == obtener_formato("cuadro_pequeno").tamano_sprite


def test_sin_pesos_el_eslabon_se_salta_y_la_cadena_no_cambia(monkeypatch: pytest.MonkeyPatch, tmp_path) -> None:
    monkeypatch.delenv(gen.ENV_RUTA_PINTOR, raising=False)
    monkeypatch.setenv("CORAZON_MINIMODELOS", str(tmp_path))
    assert gen.ruta_pesos_pintor() is None and not gen.minimodelo_disponible()
    cadena = gen.cadena_por_defecto()
    assert [type(g) for g in cadena] == [GeneradorRejillaLocal]
    assert gen.hay_minimodelo(None) is False
    assert fabricar_obra_visual(DECISION, "boceto").generador_usado == "rejilla_local"


def test_con_pesos_y_runtime_el_minimodelo_va_primero(monkeypatch: pytest.MonkeyPatch, tmp_path) -> None:
    import sys
    import types

    onnx = tmp_path / "pintor.onnx"
    onnx.write_bytes(b"x")
    monkeypatch.setenv(gen.ENV_RUTA_PINTOR, str(onnx))
    falso = types.ModuleType("taller.minimodelos.inferencia")
    falso.disponible = lambda: True
    monkeypatch.setitem(sys.modules, "taller.minimodelos.inferencia", falso)
    monkeypatch.setattr("taller.minimodelos.inferencia", falso, raising=False)
    assert [type(g) for g in gen.cadena_por_defecto()] == [GeneradorMinimodelo, GeneradorRejillaLocal]
    falso.disponible = lambda: False
    assert [type(g) for g in gen.cadena_por_defecto()] == [GeneradorRejillaLocal]


def test_generador_sin_pesos_lanza_y_la_cadena_sigue(monkeypatch: pytest.MonkeyPatch, tmp_path) -> None:
    monkeypatch.delenv(gen.ENV_RUTA_PINTOR, raising=False)
    monkeypatch.setenv("CORAZON_MINIMODELOS", str(tmp_path))
    res = fabricar_obra_visual(DECISION, "boceto", generadores=[GeneradorMinimodelo(), GeneradorRejillaLocal()])
    assert res.generador_usado == "rejilla_local"
    assert "minimodelo" in res.metadatos["respaldos_previos_fallidos"][0]
