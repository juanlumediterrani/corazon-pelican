"""Reproduce el atlas original de talla. Filas: motivos; columnas: etapas."""
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw

from taller.paleta import PALETA_VANILLA

LADO = 40
ETAPAS = ("bloque", "desbaste", "acabado")
# Contornos originales a resolución nativa; la cara inferior se apoya en (20, 36).
BLOQUE = [(6, 32), (6, 9), (10, 5), (30, 5), (33, 9), (33, 32)]
MOTIVOS = {
    "ola": (
        [(7,32),(7,22),(11,18),(14,10),(21,6),(28,7),(33,13),(26,14),(25,19),(31,25),(33,32)],
        [(7,32),(8,24),(12,20),(15,12),(21,8),(27,8),(31,11),(25,11),(21,15),(21,19),(25,24),(32,28),(32,32)],
    ),
    "hoja": (
        [(9,32),(8,19),(12,12),(21,10),(31,5),(31,18),(27,26),(19,31)],
        [(11,32),(10,22),(12,16),(15,13),(22,12),(30,7),(29,18),(26,24),(20,28),(15,29),(13,32)],
    ),
    "arco": (
        [(7,32),(7,16),(11,9),(16,6),(25,6),(31,12),(33,20),(33,32),(24,32),(24,20),(21,16),(17,18),(16,32)],
        [(8,32),(8,17),(12,11),(17,7),(24,7),(30,13),(32,21),(32,32),(26,32),(26,20),(22,14),(18,14),(14,19),(13,32)],
    ),
}
COLORES = {c.nombre: c.rgb for c in PALETA_VANILLA}


def crear_atlas() -> Image.Image:
    atlas = Image.new("RGBA", (LADO * len(ETAPAS), LADO * len(MOTIVOS)))
    for fila, contornos in enumerate(MOTIVOS.values()):
        anterior = Image.new("L", (LADO, LADO), 255)
        for etapa, contorno in enumerate((BLOQUE, *contornos)):
            mascara = Image.new("L", (LADO, LADO))
            ImageDraw.Draw(mascara).polygon(contorno, fill=255)
            mascara = ImageChops.darker(mascara, anterior)
            anterior = mascara
            sprite = Image.new("RGBA", mascara.size)
            for y in range(LADO):
                for x in range(LADO):
                    if not mascara.getpixel((x, y)):
                        continue
                    if not mascara.getpixel((x+1, y)) or not mascara.getpixel((x, y+1)):
                        color = "sepia_sombra"
                    elif not mascara.getpixel((x-1, y)) or not mascara.getpixel((x, y-1)):
                        color = "arena_lino"
                    elif x > 24 or (x + y // 5) % 12 == 0:
                        color = "madera_oscura"
                    else:
                        color = "roble_dorado"
                    sprite.putpixel((x, y), (*COLORES[color], 255))
            base = ImageDraw.Draw(sprite)
            base.rectangle((6,33,33,36), fill=COLORES["sepia_sombra"])
            base.line((7,33,32,33), fill=COLORES["ocre_marco"])
            atlas.paste(sprite, (etapa * LADO, fila * LADO))
    return atlas


if __name__ == "__main__":
    destino = Path(__file__).resolve().parents[1] / "CorazonPelican/assets/esculturas/tallas.png"
    crear_atlas().save(destino)
