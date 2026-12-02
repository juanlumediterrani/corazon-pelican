"""Pruebas de CP-401: generador enchufable, paleta vanilla, determinismo, seguridad SVG y respaldo boceto."""

from __future__ import annotations

import numpy as np
import pytest
from PIL import Image

from taller.asset import FORMATOS
from taller.generador import (
    MAX_ELEMENTOS_SVG,
    GeneradorError,
    GeneradorRejillaLocal,
    SvgInvalidoError,
    construir_prompt_imagen,
    fabricar_obra_visual,
    validar_svg_seguro,
)
from taller.paleta import es_color_en_paleta


def _decision_ejemplo() -> dict[str, str]:
    return {
        "titulo": "Lago al caer la tarde",
        "tema": "el lago de la montaña con Ana en la orilla",
        "composicion": "horizonte medio, pasarela en primer plano",
        "paleta": "azul lago, madera y oro",
        "nota": "pintada junto al agua",
    }


def test_salida_usa_solo_colores_de_paleta_y_mide_exactamente_el_formato() -> None:
    for formato, spec in FORMATOS.items():
        res = fabricar_obra_visual(_decision_ejemplo(), formato, semilla=7)
        assert not res.como_boceto
        assert res.sprite.size == spec.tamano_sprite
        arr = np.asarray(res.sprite)
        opacos = arr[arr[:, :, 3] == 255][:, :3]
        assert len(opacos) > 0
        assert all(es_color_en_paleta((int(r), int(g), int(b))) for r, g, b in opacos)


def test_misma_decision_y_semilla_producen_mismo_hash() -> None:
    dec = _decision_ejemplo()
    a = fabricar_obra_visual(dec, "cuadro_mediano", semilla=42)
    b = fabricar_obra_visual(dec, "cuadro_mediano", semilla=42)
    c = fabricar_obra_visual(dec, "cuadro_mediano", semilla=43)

    assert a.sha256 == b.sha256
    assert a.png_bytes == b.png_bytes
    assert a.sha256 != c.sha256


def test_svg_con_exceso_de_elementos_o_script_se_rechaza_antes_de_rasterizar() -> None:
    rects = "".join(f'<rect x="{i % 10}" y="{i // 10}" width="1" height="1" />' for i in range(MAX_ELEMENTOS_SVG + 5))
    svg_excesivo = f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32">{rects}</svg>'
    with pytest.raises(SvgInvalidoError):
        validar_svg_seguro(svg_excesivo)

    svg_script = '<svg xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script></svg>'
    with pytest.raises(SvgInvalidoError):
        validar_svg_seguro(svg_script)


def test_generador_caido_usa_respaldo_y_sin_respaldos_queda_como_boceto() -> None:
    class GeneradorCaido:
        nombre = "hf_caido"

        def generar(self, prompt: str, *, formato: str, semilla: int, decision: dict) -> Image.Image:
            _ = (prompt, formato, semilla, decision)
            raise GeneradorError("503 Service Unavailable")

    con_respaldo = fabricar_obra_visual(
        _decision_ejemplo(),
        "cuadro_pequeno",
        generadores=[GeneradorCaido(), GeneradorRejillaLocal()],
        semilla=3,
    )
    assert not con_respaldo.como_boceto
    assert con_respaldo.generador_usado == "rejilla_local"
    assert con_respaldo.sprite.size == FORMATOS["cuadro_pequeno"].tamano_sprite

    sin_respaldo = fabricar_obra_visual(
        _decision_ejemplo(),
        "cuadro_mediano",
        generadores=[GeneradorCaido()],
        semilla=3,
    )
    assert sin_respaldo.como_boceto
    assert sin_respaldo.formato == "boceto"
    assert sin_respaldo.sprite.size == FORMATOS["boceto"].tamano_sprite


def test_prompt_enviado_al_generador_no_contiene_nombres_de_jugadores() -> None:
    prompt = construir_prompt_imagen(
        _decision_ejemplo(),
        "cuadro_mediano",
        nombres_jugadores=["Ana", "Mateo"],
    )
    assert "Ana" not in prompt
    assert "Mateo" not in prompt
    assert "alguien del valle" in prompt
