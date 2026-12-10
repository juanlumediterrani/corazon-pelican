"""Dioramas frontales y boceto desde la ficha (pintor v2), sin torch ni texturas del juego."""

from __future__ import annotations

import numpy as np
import pytest

from taller.generador import GeneradorMinimodelo
from taller.minimodelos.boceto import componer_boceto, maquetar, moda_4x4, pintar_maqueta
from taller.minimodelos.comun import N_COLORES, TAMANOS_PINTOR, TOKEN_MASCARA
from taller.minimodelos.datos import dioramas as dio
from taller.minimodelos.datos import manifiesto
from taller.minimodelos.datos.calidad import colores_dominantes
from taller.minimodelos.ficha import normalizar
from taller.paleta import PALETA_VANILLA, indice_de_nombre

FORMATOS = tuple(TAMANOS_PINTOR)
CARMIN = indice_de_nombre("carmin_calido")
FICHA = {"tema": "paisaje", "elementos": ["arbol", "montana", "sol", "cielo"], "momento": "atardecer",
         "estacion": "otono", "horizonte": "medio", "foco": "izquierda"}


class BancoFalso(dio.Banco):
    """Sprites lisos de carmín y parches de detalle nulos: no necesita ``dir_datos()/vanilla``."""

    def __init__(self) -> None:
        super().__init__()

    def sprite(self, v):
        x, y, w, h = v.caja
        s = np.zeros((h, w, 4), dtype=np.uint8)
        s[...] = (*PALETA_VANILLA[CARMIN].rgb, 255)
        return s

    def parches(self):
        return {("suelo", "verano"): np.zeros((1, 24, 24), np.float32)}


def _lum(tokens: np.ndarray) -> np.ndarray:
    rgb = np.array([c.rgb for c in PALETA_VANILLA], dtype=float)[np.minimum(tokens, N_COLORES - 1)]
    return rgb @ np.array([0.299, 0.587, 0.114])


# --------------------------------------------------------------------------- boceto

@pytest.mark.parametrize("formato", FORMATOS)
def test_boceto_forma_tokens_y_determinismo(formato: str) -> None:
    ancho, alto = TAMANOS_PINTOR[formato]
    b = componer_boceto(FICHA, formato, 5)
    assert b.shape == (alto // 4, ancho // 4) and b.dtype == np.int64
    assert np.all((b < N_COLORES) | (b == TOKEN_MASCARA))
    assert np.array_equal(b, componer_boceto(FICHA, formato, 5))
    # los colores de la ficha no cambian la maqueta
    assert np.array_equal(b, componer_boceto({**FICHA, "colores": ["azul_lago"], "formato": formato}, formato, 5))
    distintos = {componer_boceto(FICHA, formato, s).tobytes() for s in range(8)}
    assert len(distintos) > 1


def test_boceto_es_la_moda_de_la_maqueta_plana() -> None:
    m = maquetar(FICHA, "cuadro_mediano", 3)
    assert np.array_equal(componer_boceto(FICHA, "cuadro_mediano", 3), moda_4x4(pintar_maqueta(m)))


def test_boceto_abstracto_deja_todo_libre_y_ficha_vacia_no_falla() -> None:
    assert np.all(componer_boceto({"tema": "abstracto"}, "boceto", 1) == TOKEN_MASCARA)
    b = componer_boceto({}, "cuadro_pequeno", 1)
    assert b.shape == (4, 3)
    with pytest.raises(ValueError):
        componer_boceto(FICHA, "talla", 1)


@pytest.mark.parametrize("foco,tercio", [("izquierda", 0), ("centro", 1), ("derecha", 2)])
@pytest.mark.parametrize("formato", FORMATOS)
def test_el_sujeto_principal_cae_en_el_tercio_del_foco(formato: str, foco: str, tercio: int) -> None:
    for s in range(10):
        m = maquetar({**FICHA, "foco": foco}, formato, s)
        assert m.principal is not None and m.principal.tipo in ("arbol", "frutal")
        assert int(m.principal.cx // (m.ancho / 3)) == tercio


@pytest.mark.parametrize("horizonte,rango", [("alto", (0.2, 0.4)), ("medio", (0.4, 0.6)), ("bajo", (0.55, 0.8))])
def test_horizonte_de_la_maqueta(horizonte: str, rango: tuple[float, float]) -> None:
    for s in range(10):
        m = maquetar({**FICHA, "horizonte": horizonte}, "cuadro_mediano", s)
        assert rango[0] <= m.y_horizonte / m.alto <= rango[1]
    assert maquetar({**FICHA, "tema": "bodegon", "elementos": ["mesa", "fruta"], "horizonte": "ninguno"},
                    "boceto", 1).y_horizonte is None


def test_noche_cielo_oscuro_en_boceto() -> None:
    ficha = {"tema": "marina", "elementos": ["barco", "mar", "cielo"], "momento": "noche", "estacion": "verano",
             "horizonte": "bajo", "foco": "centro"}
    for s in range(6):
        b = componer_boceto(ficha, "cuadro_mediano", s)
        assert np.median(_lum(b[0])) < 60


# --------------------------------------------------------------------------- dioramas

@pytest.mark.parametrize("formato", FORMATOS)
def test_diorama_forma_tokens_y_ficha_exacta(formato: str) -> None:
    banco = BancoFalso()
    d = dio.componer_diorama(FICHA, formato, 9, banco)
    ancho, alto = TAMANOS_PINTOR[formato]
    assert d.tokens.shape == (alto, ancho) and d.tokens.dtype == np.int64
    assert d.tokens.min() >= 0 and d.tokens.max() < N_COLORES
    assert normalizar(d.ficha) == d.ficha
    assert d.ficha["elementos"] == FICHA["elementos"]
    assert d.ficha["colores"] == colores_dominantes(d.tokens)
    assert {k: d.ficha[k] for k in ("tema", "momento", "estacion", "horizonte", "foco")} == \
        {k: FICHA[k] for k in ("tema", "momento", "estacion", "horizonte", "foco")}
    d2 = dio.componer_diorama(FICHA, formato, 9, banco)
    assert np.array_equal(d.tokens, d2.tokens)


@pytest.mark.parametrize("foco,tercio", [("izquierda", 0), ("centro", 1), ("derecha", 2)])
def test_diorama_pinta_el_sujeto_en_el_tercio_del_foco(foco: str, tercio: int) -> None:
    ficha = {"tema": "paisaje", "elementos": ["arbol", "cielo"], "momento": "mediodia", "estacion": "verano",
             "horizonte": "medio", "foco": foco}
    d = dio.componer_diorama(ficha, "cuadro_mediano", 4, BancoFalso())
    ys, xs = np.nonzero(d.tokens == CARMIN)
    assert xs.size > 10
    assert int(xs.mean() // (28 / 3)) == tercio


def test_diorama_de_noche_tiene_cielo_oscuro() -> None:
    ficha = {"tema": "paisaje", "elementos": ["arbol", "cielo"], "momento": "noche", "estacion": "verano",
             "horizonte": "bajo", "foco": "derecha"}
    for s in range(4):
        d = dio.componer_diorama(ficha, "boceto", s, BancoFalso())
        assert np.median(_lum(d.tokens[0])) < 60
    dia = dio.componer_diorama({**ficha, "momento": "mediodia"}, "boceto", 0, BancoFalso())
    assert np.median(_lum(dia.tokens[0])) > 90


def test_las_fichas_muestreadas_son_pintables_y_variadas() -> None:
    temas, horizontes = set(), set()
    for s in range(300):
        rng = np.random.default_rng(s)
        f = dio.muestrear_ficha(rng)
        assert normalizar(f) == {**f, "colores": []}
        assert 1 <= len(f["elementos"]) <= 4
        assert maquetar(f, "cuadro_mediano", s).elementos == f["elementos"]
        temas.add(f["tema"])
        horizontes.add(f["horizonte"])
    assert temas == set(dio.PESOS_TEMA) and horizontes == {"alto", "medio", "bajo", "ninguno"}


def test_generar_escribe_registros_validos_con_boceto(tmp_path) -> None:
    muestras, rechazos = dio.generar(30, semilla=2, banco=BancoFalso(), raiz=tmp_path)
    assert len(muestras) == 30
    con_boceto = 0
    for reg in muestras:
        manifiesto.validar(reg)
        assert reg["procedencia_ficha"] == "auto" and reg["fuente"].startswith("diorama:")
        t = np.load(tmp_path / reg["ruta_tokens"])
        ancho, alto = TAMANOS_PINTOR[reg["formato"]]
        assert t.shape == (alto, ancho) and t.max() < N_COLORES
        if "boceto" in reg:
            con_boceto += 1
            b = np.load(tmp_path / reg["boceto"])
            assert b.shape == (alto // 4, ancho // 4)
            assert np.array_equal(b, componer_boceto(reg["ficha"], reg["formato"], reg["semilla"]))
    assert 0 < con_boceto < 30
    ruta = tmp_path / "manifiesto_dioramas.jsonl"
    assert manifiesto.escribir(muestras, ruta, fusionar=False) == 30
    assert {m["id"] for m in manifiesto.leer(ruta)} == {m["id"] for m in muestras}


# --------------------------------------------------------------------------- integración

class MuestreadorConBoceto:
    def __init__(self) -> None:
        self.bocetos: list = []

    def pintar(self, ficha, formato, semilla, boceto=None, pasos=None, escala_cfg=None):
        self.bocetos.append(boceto)
        ancho, alto = TAMANOS_PINTOR[formato]
        return np.zeros((alto, ancho), dtype=np.int64)


@pytest.mark.parametrize("formato", FORMATOS)
def test_generador_minimodelo_pasa_el_boceto_de_la_ficha(formato: str) -> None:
    falso = MuestreadorConBoceto()
    decision = {"titulo": "x", "ficha_visual": FICHA}
    GeneradorMinimodelo(muestreador=falso).generar("", formato=formato, semilla=7, decision=decision)
    ancho, alto = TAMANOS_PINTOR[formato]
    b = falso.bocetos[0]
    assert b is not None and b.shape == (alto // 4, ancho // 4)
    assert np.array_equal(b, componer_boceto(FICHA, formato, 7))


def test_generador_minimodelo_sin_boceto_si_se_desactiva() -> None:
    falso = MuestreadorConBoceto()
    GeneradorMinimodelo(muestreador=falso, usar_boceto=False).generar(
        "", formato="boceto", semilla=1, decision={"ficha_visual": FICHA})
    assert falso.bocetos == [None]


def test_componer_boceto_sin_horizonte_con_barco_y_muelle():
    """Regresión: fichas de cuadros vanilla con ``horizonte: ninguno`` y agua no deben romper."""
    from taller.minimodelos.boceto import componer_boceto

    for elementos in (["barco", "agua"], ["muelle", "mar"]):
        for formato in ("boceto", "cuadro_pequeno", "cuadro_mediano"):
            ficha = {"tema": "marina", "elementos": elementos, "horizonte": "ninguno",
                     "foco": "centro", "momento": None, "estacion": None}
            b = componer_boceto(ficha, formato, 0)
            assert b.ndim == 2
