"""Pruebas de los pares sintéticos de talla (siluetas sintéticas; sin juego ni torch)."""
from __future__ import annotations

import numpy as np
import pytest

from taller.minimodelos import ficha
from taller.minimodelos.comun import LADO_TALLA, N_CLASES, TOKEN_TRANSPARENTE
from taller.minimodelos.datos import manifiesto, talla

L = LADO_TALLA


def _silueta(forma: str) -> np.ndarray:
    m = np.zeros((L, L), dtype=bool)
    if forma == "elipse":
        gy, gx = np.indices((L, L))
        m = ((gx - 20) / 8.0) ** 2 + ((gy - 24) / 8.0) ** 2 <= 1
    elif forma == "ele":
        m[14:33, 14:19] = True
        m[28:33, 14:28] = True
    else:  # estrella aproximada
        m[18:33, 19:22] = True
        m[22:26, 12:28] = True
    return m


@pytest.mark.parametrize("forma", ["elipse", "ele", "cruz"])
def test_etapas_anidadas_y_tokens_validos(forma):
    sil = _silueta(forma)
    bloque, desbaste, acabado = talla.etapas_de(sil)
    assert (acabado <= desbaste).all() and (desbaste <= bloque).all()
    assert bloque.sum() > desbaste.sum() > acabado.sum() - 1
    for t in (talla.pintar(bloque, bloque), talla.pintar(desbaste, bloque), talla.pintar(acabado, bloque)):
        assert t.shape == (L, L) and t.dtype == np.int64
        assert t.min() >= 0 and t.max() < N_CLASES


def test_ocupacion_acabado_desbaste_bloque_en_tokens():
    sil = _silueta("elipse")
    bloque, desbaste, acabado = talla.etapas_de(sil)
    ocup = [(talla.pintar(m, bloque) != TOKEN_TRANSPARENTE) for m in (bloque, desbaste, acabado)]
    # La peana está en las tres; fuera de ella la ocupación se anida.
    assert (ocup[2] <= ocup[1]).all() and (ocup[1] <= ocup[0]).all()
    assert ocup[0].sum() > ocup[1].sum() > ocup[2].sum()


def test_mascara_cubre_exactamente_los_cambios():
    sil = _silueta("ele")
    bloque, desbaste, acabado = talla.etapas_de(sil)
    previo = np.full((L, L), TOKEN_TRANSPARENTE, dtype=np.int64)
    for m in (bloque, desbaste, acabado):
        t = talla.pintar(m, bloque)
        masc = talla.mascara_cambio(previo, t)
        assert masc.shape == (L, L) and masc.dtype == np.uint8
        cambio = previo != t
        assert (masc[cambio] == 1).all()                      # cubre todo cambio
        assert (masc.astype(bool) == talla.dilatar(cambio, 1)).all()  # y es el cambio dilatado 1 px
        assert (previo[masc == 0] == t[masc == 0]).all()      # fuera de la máscara no cambia nada
        previo = t


def test_detalle_interno_marca_bordes_de_color_dentro_de_la_silueta():
    sil = _silueta("elipse")
    rgb = np.zeros((L, L, 3), dtype=np.uint8)
    rgb[sil] = (200, 200, 200)
    rgb[sil & (np.indices((L, L))[1] > 20)] = (20, 20, 20)
    det = talla.detalle_interno(sil, rgb.astype(float))
    assert det.any() and (det <= sil).all()


def test_colocar_escala_y_apoya_en_la_base():
    sprite = np.zeros((16, 16, 4), dtype=np.uint8)
    sprite[3:11, 4:12] = (200, 50, 50, 255)  # 8x8
    mascara, rgb, esc = talla._colocar(sprite)
    assert esc == 2 and mascara.shape == (L, L)
    ys, xs = np.nonzero(mascara)
    assert ys.max() == talla.Y_BASE and ys.max() - ys.min() + 1 == 16
    assert abs((xs.min() + xs.max()) / 2 - talla.X_CENTRO) <= 1
    assert talla._colocar(np.zeros((16, 16, 4), dtype=np.uint8)) is None


def test_atlas_original_reproducido_en_los_tres_motivos():
    atlas = talla.siluetas_atlas()
    assert [s.motivo for s in atlas] == ["ola", "hoja", "arco"]
    for s in atlas:
        assert len(s.atlas) == 3 and all(e.shape == (L, L) for e in s.atlas)


def test_variantes_dentro_de_celda_y_catalogo_coherente():
    sil = talla.Silueta("x", "t", "0", _silueta("elipse"), np.zeros((L, L, 3), np.uint8), "abstracto", ["roca"])
    vistos = set()
    for _nombre, esp, dx in talla.VARIANTES:
        for t in talla.pares_de(sil, esp, dx):
            assert t.shape == (L, L)
        vistos.add((esp, dx))
    assert len(vistos) == 6
    assert talla.MOTIVOS_TALLA[:4] == ficha.MOTIVOS_TALLA_BASE
    assert len(set(talla.MOTIVOS_TALLA)) == len(talla.MOTIVOS_TALLA) >= 40
    for c in talla.CATALOGO:
        assert c["tema"] in ficha.TEMAS and set(c["elementos"]) <= set(ficha.ELEMENTOS)


def test_registro_valido_para_el_manifiesto():
    sil = talla.Silueta("pez_x", "vanilla:t#1", "ab", _silueta("elipse"), np.zeros((L, L, 3), np.uint8), "fauna", ["pez"])
    f = talla.ficha_de(sil)
    m = manifiesto.crear_muestra(id="talla_pez_x_orig_bloque", ruta_tokens="talla/a.npy", formato="talla", ficha=f,
                                 fuente=sil.fuente, uso="personal", sha256_origen="ab", transformacion="talla:bloque",
                                 procedencia_ficha="auto", split=manifiesto.split_por_hash("pez_x_vanilla:t#1"))
    assert m["ficha"]["tema"] == "fauna" and m["ficha"]["elementos"] == ["pez"] and m["formato"] == "talla"
