"""Tests de los minimodelos de difusión discreta (CP-416). Se saltan sin torch / onnxruntime."""
from __future__ import annotations

import json

import numpy as np
import pytest

torch = pytest.importorskip("torch")

from taller.minimodelos.comun import LADO_TALLA, N_CLASES, TOKEN_MASCARA, TOKEN_TRANSPARENTE  # noqa: E402
from taller.minimodelos.dataset import (  # noqa: E402
    DatosMinimodelo,
    LotesPorCubo,
    boceto_de,
    etapas_talla,
    generar_sintetico,
    leer_manifiesto,
)
from taller.minimodelos.entrenar import enmascarar, perdida_discreta  # noqa: E402
from taller.minimodelos.exportar import entradas_ejemplo  # noqa: E402
from taller.minimodelos.inferencia import entradas_red, tamano_formato  # noqa: E402
from taller.minimodelos.modelo import ConfigModelo, EnvoltorioOnnx, construir  # noqa: E402
from taller.minimodelos.muestreo import pintar, tallar  # noqa: E402

TAMANOS = [(16, 12), (24, 24), (24, 28), (40, 40)]
PEQUENA = {"canales": (16, 32, 64), "dim_token": 16, "dim_cond": 64}
FICHA = {
    "tema": "paisaje", "elementos": ["arbol", "sol"], "momento": "atardecer", "estacion": "otono",
    "colores": ["ocre_marco"], "horizonte": "medio", "foco": "izquierda",
}


def _red(modo: str, **kw):
    torch.manual_seed(0)
    return construir(ConfigModelo(modo=modo, **{**PEQUENA, **kw})).eval()


@pytest.mark.parametrize("modo", ["pintor", "tallista", "continua"])
@pytest.mark.parametrize("alto,ancho", TAMANOS)
def test_formas_de_salida(modo, alto, ancho):
    red = _red(modo)
    ent = entradas_ejemplo("tallista" if modo == "tallista" else "pintor", 2, alto, ancho)
    if modo == "continua":
        ent = (torch.randn(2, 4, alto, ancho), *ent[1:])
    with torch.no_grad():
        out = EnvoltorioOnnx(red)(*ent)
    assert out.shape == (2, 4 if modo == "continua" else N_CLASES, alto, ancho)


def test_configuracion_por_defecto_en_rango_de_la_receta():
    red = construir(ConfigModelo())
    n = sum(p.numel() for p in red.parameters())
    assert 2_500_000 < n < 5_500_000


@pytest.mark.parametrize("modo", ["pintor", "tallista", "continua"])
def test_sin_conv_transpose(modo):
    red = construir(ConfigModelo(modo=modo))
    assert not any(isinstance(m, torch.nn.ConvTranspose2d) for m in red.modules())
    assert any(isinstance(m, torch.nn.Upsample) and m.mode == "nearest" for m in red.modules())


def test_enmascarar_respeta_editable_y_horario():
    gen = torch.Generator().manual_seed(1)
    obj = torch.randint(0, N_CLASES, (8, 24, 24))
    editable = torch.zeros(8, 24, 24, dtype=torch.bool)
    editable[:, 4:20, 4:20] = True
    tokens, enmasc, t = enmascarar(obj, editable, gen)
    assert not (enmasc & ~editable).any()
    assert torch.equal(tokens[~enmasc], obj[~enmasc])
    assert (tokens[enmasc] == TOKEN_MASCARA).all()
    assert torch.allclose(t, enmasc.flatten(1).sum(1).float() / 256)
    assert (enmasc.flatten(1).sum(1) >= 1).all()


def test_pintar_determinista_por_semilla():
    red = _red("pintor")
    a = pintar(red, [FICHA], "cuadro_mediano", 7, pasos=6)
    b = pintar(red, [FICHA], "cuadro_mediano", 7, pasos=6)
    c = pintar(red, [FICHA], "cuadro_mediano", 8, pasos=6)
    assert a.shape == (1, 24, 28)
    assert np.array_equal(a, b)
    assert not np.array_equal(a, c)
    assert a.min() >= 0 and a.max() < N_CLASES


def test_pintar_con_boceto_y_cfg():
    red = _red("pintor")
    boceto = np.full((4, 3), 11, dtype=np.int64)
    out = pintar(red, [FICHA], "cuadro_pequeno", 0, bocetos=[boceto], pasos=4, escala_cfg=2.5)
    assert out.shape == (1, 16, 12)


def test_inpainting_no_toca_fuera_de_mascara():
    red = _red("tallista")
    rng = np.random.default_rng(0)
    previo = rng.integers(0, N_CLASES, (2, LADO_TALLA, LADO_TALLA))
    mascara = np.zeros_like(previo, dtype=bool)
    mascara[:, 10:25, 8:30] = True
    out = tallar(red, previo, mascara, [{"motivo": "ola", "etapa": "desbaste"}] * 2, 3, motivos=["desconocido", "ola"], pasos=5)
    assert np.array_equal(out[~mascara], previo[~mascara])
    assert out.min() >= 0 and out.max() < N_CLASES


def _manifiesto(tmp_path, n_pintor=48, n_tallista=24):
    return generar_sintetico(tmp_path / "sint", n_pintor=n_pintor, n_tallista=n_tallista, semilla=0, raiz=tmp_path)


def test_dataset_cubos_y_espejo(tmp_path):
    lineas = leer_manifiesto(_manifiesto(tmp_path))
    datos = DatosMinimodelo(lineas, "pintor", raiz=tmp_path, p_dropout_cond=0.0)
    assert len(datos) == 48
    for lote in LotesPorCubo(datos, 5, semilla=1):
        assert len({datos.forma(i) for i in lote}) == 1
    ejemplo = datos[0]
    assert set(entradas_red("pintor")[2:]) <= set(ejemplo)
    assert ejemplo["objetivo"].shape == tamano_formato(lineas[0]["formato"])
    talla = DatosMinimodelo(lineas, "tallista", raiz=tmp_path)
    assert len(talla) == 24 and "luna" in talla.motivos
    m = talla[0]
    assert m["previo"].shape == (LADO_TALLA, LADO_TALLA) and m["mascara"].sum() > 0


def test_boceto_de_es_moda_por_bloque():
    t = np.full((16, 12), 5, dtype=np.int64)
    t[:4, :4] = 9
    t[0, 0] = 1
    b = boceto_de(t)
    assert b.shape == (4, 3) and b[0, 0] == 9 and b[1, 1] == 5


def test_etapas_talla_coherentes():
    etapas = etapas_talla(np.random.default_rng(0), "pino")
    opacos = [int((e != TOKEN_TRANSPARENTE).sum()) for e in etapas]
    assert opacos[0] == 0 and opacos[1] >= opacos[2] >= opacos[3] > 0


def test_mini_entrenamiento_baja_la_perdida(tmp_path):
    torch.manual_seed(0)
    lineas = leer_manifiesto(_manifiesto(tmp_path, n_pintor=64, n_tallista=0))
    lineas = [l for l in lineas if l["formato"] == "cuadro_pequeno"]
    datos = DatosMinimodelo(lineas, "pintor", raiz=tmp_path)
    red = _red("pintor").train()
    opt = torch.optim.AdamW(red.parameters(), lr=2e-3)
    gen = torch.Generator().manual_seed(0)
    perdidas = []
    for _ in range(40):
        lote = torch.utils.data.default_collate([datos[i] for i in range(len(datos))])
        p, _, _ = perdida_discreta(red, lote, gen)
        opt.zero_grad()
        p.backward()
        opt.step()
        perdidas.append(float(p.detach()))
    assert np.mean(perdidas[-5:]) < 0.6 * np.mean(perdidas[:5])


# --- ONNX ---------------------------------------------------------------------------------------


@pytest.fixture(scope="module")
def onnx_exportados(tmp_path_factory):
    pytest.importorskip("onnx")
    pytest.importorskip("onnxruntime")
    from taller.minimodelos.exportar import exportar

    dir_ = tmp_path_factory.mktemp("onnx")
    metas = {}
    for modo in ("pintor", "tallista"):
        metas[modo] = exportar(red=_red(modo), ck={"motivos": ["desconocido", "ola", "pez"]}, salida=dir_, medir=False)
    return dir_, metas


def test_paridad_onnx_en_todos_los_tamanos(onnx_exportados):
    _, metas = onnx_exportados
    pintor = metas["pintor"]["ficheros"]["pintor.onnx"]["paridad"]
    assert set(pintor) == {"16x12", "24x24", "24x28"}
    assert max(pintor.values()) < 1e-4
    assert metas["tallista"]["ficheros"]["tallista.onnx"]["paridad"]["40x40"] < 1e-4
    assert metas["pintor"]["ejes_dinamicos"] is True


def test_muestreador_onnx_pintor(onnx_exportados):
    from taller.minimodelos.inferencia import MuestreadorOnnx, disponible

    assert disponible()
    dir_, _ = onnx_exportados
    m = MuestreadorOnnx(dir_ / "pintor.onnx")
    a = m.pintar(FICHA, "cuadro_mediano", semilla=3, pasos=6)
    assert a.shape == (24, 28) and a.dtype == np.int64
    assert np.array_equal(a, m.pintar(FICHA, "cuadro_mediano", semilla=3, pasos=6))
    assert m.pintar(FICHA, "cuadro_pequeno", semilla=0, boceto=np.zeros((4, 3), dtype=np.int64)).shape == (16, 12)
    # mismo algoritmo y semilla que PyTorch → mismo resultado (salvo empates de coma flotante)
    assert (a == pintar(_red("pintor"), [FICHA], "cuadro_mediano", 3, pasos=6)[0]).mean() > 0.99
    with pytest.raises(ValueError):
        m.tallar(np.zeros((40, 40), dtype=np.int64), np.ones((40, 40)), {}, 0)


def test_muestreador_onnx_tallista(onnx_exportados):
    from taller.minimodelos.inferencia import MuestreadorOnnx

    dir_, _ = onnx_exportados
    m = MuestreadorOnnx(dir_ / "tallista.onnx")
    meta = json.loads((dir_ / "tallista.meta.json").read_text())
    assert meta["motivos"] == ["desconocido", "ola", "pez"]
    previo = np.random.default_rng(1).integers(0, N_CLASES, (40, 40))
    mascara = np.zeros((40, 40), dtype=bool)
    mascara[12:28, 12:28] = True
    out = m.tallar(previo, mascara, {"motivo": "pez", "etapa": "acabado"}, semilla=0, pasos=5)
    assert out.shape == (40, 40)
    assert np.array_equal(out[~mascara], previo[~mascara])
    with pytest.raises(ValueError):
        m.pintar(FICHA, "boceto", 0)
