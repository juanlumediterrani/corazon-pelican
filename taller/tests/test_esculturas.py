from pathlib import Path

from PIL import Image, ImageChops

from taller.esculturas import crear_atlas, LADO, MOTIVOS


def test_catalogo_distribuido_y_continuidad_de_la_talla():
    generado = crear_atlas()
    ruta = Path(__file__).resolve().parents[2] / "CorazonPelican/assets/esculturas/tallas.png"
    with Image.open(ruta) as atlas:
        assert atlas.mode == "RGBA" and atlas.size == (120, 120)
        assert atlas.tobytes() == generado.tobytes()
    acabados = set()
    for fila in range(len(MOTIVOS)):
        y = fila * LADO
        etapas = [generado.crop((x, y, x + LADO, y + LADO)).getchannel("A")
                  for x in range(0, generado.width, LADO)]
        for anterior, actual in zip(etapas, etapas[1:]):
            assert ImageChops.subtract(actual, anterior).getbbox() is None
            assert ImageChops.subtract(anterior, actual).getbbox() is not None
            assert actual.getpixel((20, 36)) == 255
        acabados.add(etapas[-1].tobytes())
    assert len(acabados) == 3
