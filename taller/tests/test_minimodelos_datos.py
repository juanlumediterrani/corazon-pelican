"""Pruebas de las herramientas de datos del pintor (imágenes sintéticas; sin juego ni torch)."""
from __future__ import annotations

import numpy as np
import pytest
from PIL import Image

from taller.minimodelos.comun import N_COLORES, TAMANOS_PINTOR, TOKEN_TRANSPARENTE, rgba_a_tokens
from taller.minimodelos.datos import calidad, cuadros, manifiesto, recortes
from taller.minimodelos.ficha import ELEMENTOS, esquema_ficha
from taller.paleta import PALETA_VANILLA, indice_de_nombre

META = {"lugar": "Beach", "estacion": "summer", "momento": "mediodia", "clima": "rain"}


def _escena(alto=192, ancho=288, semilla=0) -> np.ndarray:
    """Cielo azul claro arriba, mar y arena abajo, con bloques de paleta (cuantiza limpio)."""
    rgb = np.zeros((alto, ancho, 3), dtype=np.uint8)
    rgb[: alto // 3] = PALETA_VANILLA[indice_de_nombre("bruma_azulada")].rgb
    rgb[alto // 3: 2 * alto // 3] = PALETA_VANILLA[indice_de_nombre("azul_lago")].rgb
    rgb[2 * alto // 3:] = PALETA_VANILLA[indice_de_nombre("arena_lino")].rgb
    rng = np.random.default_rng(semilla)
    for _ in range(40):  # manchas de 6x6 para que no sea uniforme
        y, x = rng.integers(0, alto - 6), rng.integers(0, ancho - 6)
        rgb[y:y + 6, x:x + 6] = PALETA_VANILLA[rng.integers(0, N_COLORES)].rgb
    return rgb


def test_delta_e_cero_para_colores_de_paleta():
    t = np.full((4, 4), indice_de_nombre("verde_hoja"), dtype=np.int64)
    rgb = np.zeros((4, 4, 3), dtype=np.uint8) + np.array(PALETA_VANILLA[t[0, 0]].rgb, dtype=np.uint8)
    assert calidad.delta_e_medio(rgb, t) == pytest.approx(0.0, abs=1e-6)


def test_aislados_y_uniforme():
    t = np.zeros((8, 8), dtype=np.int64)
    assert calidad.fraccion_aislados(t) == 0.0
    t[4, 4] = 5
    assert calidad.fraccion_aislados(t) == pytest.approx(1 / 64)
    ruido = np.indices((8, 8)).sum(0) % 2  # tablero: todos aislados
    assert calidad.fraccion_aislados(ruido.astype(np.int64)) == 1.0
    assert calidad.fraccion_dominante(t) > 0.9


def test_evaluar_descarta_uniforme_negro_y_ruido():
    rgb = _escena()[:16, :12]
    tokens = rgba_a_tokens(np.dstack([rgb, np.full(rgb.shape[:2], 255, np.uint8)]))
    assert calidad.evaluar(rgb, np.zeros((16, 12), np.int64)).motivo == "uniforme"
    assert calidad.evaluar(rgb, tokens, negro_fuera=0.5).motivo == "fuera_de_mapa"
    tablero = (np.indices((16, 12)).sum(0) % 2).astype(np.int64) * 7
    assert calidad.evaluar(rgb, tablero).motivo in {"aislados", "delta_e"}
    assert calidad.evaluar(rgb, np.full((16, 12), TOKEN_TRANSPARENTE)).motivo == "transparente"


def test_ficha_automatica_por_lugar_y_clima():
    f = recortes.ficha_automatica(META)
    assert f["tema"] == "marina" and "mar" in f["elementos"] and "lluvia" in f["elementos"]
    assert f["estacion"] == "verano" and f["momento"] == "mediodia"
    assert len(f["elementos"]) <= 4 and set(f["elementos"]) <= set(ELEMENTOS)
    assert recortes.ficha_automatica({"lugar": "Inventado"})["tema"] == "paisaje"
    assert recortes.ficha_automatica({"lugar": "Forest", "estacion": "fall"})["estacion"] == "otono"


def test_ficha_con_tokens_colores_y_horizonte():
    captura = _escena()
    r = recortes.recortar(captura, META, escalas=(4,), formatos=("boceto",), pixel_juego=1)
    assert r, "debería haber recortes aceptados"
    f = r[0].ficha
    assert 1 <= len(f["colores"]) <= 3 and f["horizonte"] in {"alto", "medio", "bajo", "ninguno"}
    esq = esquema_ficha()["properties"]
    assert f["tema"] in esq["tema"]["enum"] and f["foco"] in esq["foco"]["enum"]


def test_recortes_formatos_tamanos_y_aceptacion():
    r = recortes.recortar(_escena(), META, escalas=(3,), pixel_juego=1)
    assert {x.formato for x in r} == set(recortes.FORMATOS_ESCENA)
    for x in r:
        assert x.tokens.shape == (TAMANOS_PINTOR[x.formato][1], TAMANOS_PINTOR[x.formato][0])
        assert x.informe.ok
    assert recortes.recortar(_escena(8, 8), META) == []   # captura menor que cualquier ventana


def test_recortes_descartan_uniformes_y_fuera_de_mapa():
    uniforme = np.full((192, 288, 3), 120, dtype=np.uint8)
    assert recortes.recortar(uniforme, META, escalas=(3,)) == []
    negro = np.zeros((192, 288, 3), dtype=np.uint8)
    assert recortes.recortar(negro, META, escalas=(3,)) == []
    mixto = _escena()
    mixto[:, :144] = 0   # mitad fuera de mapa
    for x in recortes.recortar(mixto, META, escalas=(3,)):
        assert x.caja[0] >= 144 - 1 or x.informe.ok


def test_recortes_deterministas():
    a = recortes.recortar(_escena(), META, escalas=(2, 4))
    b = recortes.recortar(_escena(), META, escalas=(2, 4))
    assert [x.caja for x in a] == [x.caja for x in b]
    assert all(np.array_equal(x.tokens, y.tokens) for x, y in zip(a, b))


def test_aumento_estacional_cambia_verdes_y_estacion():
    verde = indice_de_nombre("verde_hoja")
    t = np.full((4, 4), verde, dtype=np.int64)
    t[0, 0] = indice_de_nombre("azul_lago")
    n, f = recortes.aumento_estacional(t, {"estacion": "verano", "tema": "paisaje"}, "otono")
    assert f["estacion"] == "otono" and n[1, 1] == indice_de_nombre("roble_dorado")
    assert n[0, 0] == t[0, 0] and t[1, 1] == verde   # no muta la entrada
    n2, _ = recortes.aumento_estacional(t, {"estacion": None}, "invierno")
    assert n2[1, 1] == indice_de_nombre("gris_niebla")
    with pytest.raises(ValueError):
        recortes.aumento_estacional(t, {"estacion": "otono"}, "invierno")


def test_split_determinista_y_proporcion():
    assert manifiesto.split_por_hash("x") == manifiesto.split_por_hash("x")
    val = sum(manifiesto.split_por_hash(f"id{i}") == "val" for i in range(4000))
    assert 0.03 < val / 4000 < 0.07


def test_manifiesto_ida_y_vuelta_y_estadisticas(tmp_path, monkeypatch):
    monkeypatch.setenv("CORAZON_MINIMODELOS", str(tmp_path))
    png = tmp_path / "cap.png"
    Image.fromarray(_escena()).save(png)
    ms = recortes.procesar_captura(png, META, maximo=10, escalas=(3,))
    assert 0 < len(ms) <= 10
    manifiesto.escribir(ms)
    leidas = manifiesto.leer()
    assert len(leidas) == len(ms)
    m = leidas[0]
    assert set(manifiesto.CLAVES) <= set(m)
    npy = np.load(tmp_path / m["ruta_tokens"])
    assert npy.dtype == np.int64 and npy.shape[::-1] == TAMANOS_PINTOR[m["formato"]]
    assert m["procedencia_ficha"] == "auto" and m["uso"] == "personal" and len(m["sha256_origen"]) == 64
    assert manifiesto.escribir([], fusionar=True) == len(ms)   # idempotente
    texto = manifiesto.estadisticas(leidas)
    assert f"muestras: {len(ms)}" in texto and "marina" in texto and "verano" in texto


def test_manifiesto_valida():
    base = dict(id="a", ruta_tokens="a.npy", formato="boceto", ficha={}, fuente="f", uso="personal",
                sha256_origen="0" * 64, transformacion="t", procedencia_ficha="auto")
    assert manifiesto.crear_muestra(**base)["split"] in manifiesto.SPLITS
    with pytest.raises(ValueError):
        manifiesto.crear_muestra(**{**base, "formato": "gigante"})
    with pytest.raises(ValueError):
        manifiesto.crear_muestra(**{**base, "uso": "comercial"})


def test_cuadros_interior_y_formato():
    hoja = np.zeros((64, 512, 4), dtype=np.uint8)
    hoja[0:32, 0:32] = (100, 60, 30, 255)            # marco
    hoja[3:29, 3:29] = (30, 80, 200, 255)            # interior 26x26
    dentro = cuadros.interior(hoja, 0, 32, 32)
    assert dentro.shape[:2] == (26, 26) and (dentro[..., 2] == 200).all()
    assert cuadros.interior(np.zeros((64, 512, 4), np.uint8), 0, 32, 32) is None
    assert cuadros.formato_mas_cercano(26, 26) == "boceto"
    assert cuadros.formato_mas_cercano(11, 17) == "cuadro_pequeno"
    rgba, _ = cuadros.ajustar(dentro, "boceto")
    assert rgba.shape[:2] == (24, 24)
    assert cuadros.ajustar(np.zeros((10, 80, 4), np.uint8), "cuadro_mediano") is None   # demasiado ancho
