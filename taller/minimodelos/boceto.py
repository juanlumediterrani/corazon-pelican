"""Boceto ÷4 desde la ficha visual: la maquetación que comparten los dioramas y la inferencia.

El pintor v1 solo compone sujetos cuando recibe un boceto (rejilla ``(H/4, W/4)`` de tokens).
Este módulo lo construye **a partir de la ficha** y de una semilla, sin texturas del juego:

1. :func:`maquetar` interpreta la ficha (tema, elementos, momento, estación, horizonte, foco) y
   decide la geometría en píxeles nativos: bandas de cielo, horizonte, silueta lejana (montaña,
   bosque o colinas), bandas de suelo/agua/arena, astros y nubes, y las cajas de los sujetos con
   su variante de sprite (catálogo :data:`CATALOGO`). Es determinista para ``(ficha, formato,
   semilla)`` e ignora ``colores`` y ``formato`` de la ficha.
2. :func:`pintar_maqueta` rellena esa geometría con un token representativo por capa (los de los
   sprites están medidos sobre el sprite reducido y cuantizado).
3. :func:`componer_boceto` reduce esa maqueta plana por moda 4×4, igual que hace el *dataset* con
   los objetivos (``dataset.boceto_de``).

Los dioramas de entrenamiento (``datos/dioramas.py``) pintan **la misma maqueta** con sprites y
texturas reales, de modo que el boceto de inferencia se parece al boceto (moda 4×4) de los datos.
Donde la maqueta no sabe qué color saldrá (copas desnudas, tema ``abstracto``) pone
``TOKEN_MASCARA`` (33) y el pintor decide.
"""
from __future__ import annotations

import hashlib
import json
from dataclasses import dataclass, field
from typing import Any, NamedTuple

import numpy as np

from taller.paleta import PALETA_VANILLA, indice_de_nombre

from .comun import N_COLORES, TAMANOS_PINTOR, TOKEN_MASCARA
from .ficha import FOCOS, HORIZONTES, MOMENTOS, TEMAS, normalizar


class V(NamedTuple):
    """Variante de sprite: textura (relativa a ``dir_datos()/vanilla``, sin ``.png``) y caja recortada.

    ``sup``/``inf``: token representativo (nombre de paleta) de la parte superior/inferior del
    sprite reducido, partido a la fracción ``corte`` de su alto; ``None`` = sin color claro.
    """

    tipo: str
    ruta: str | None
    caja: tuple[int, int, int, int]
    estaciones: tuple[str, ...] | None
    corte: float
    sup: str | None
    inf: str | None

    @property
    def aspecto(self) -> float:
        return self.caja[2] / self.caja[3]


# Medido con un script de un solo uso sobre los sprites vanilla reducidos ÷5 (box) y cuantizados.
CATALOGO: tuple[V, ...] = (
    V('arbol', 'TerrainFeatures/tree1_spring', (0, 4, 48, 80), ('primavera',), 0.72, 'verde_bosque', None),
    V('arbol', 'TerrainFeatures/tree1_summer', (0, 4, 48, 80), ('verano',), 0.72, 'pino_profundo', None),
    V('arbol', 'TerrainFeatures/tree1_fall', (0, 4, 48, 80), ('otono',), 0.72, 'granate_barro', None),
    V('arbol', 'TerrainFeatures/tree1_winter', (1, 1, 45, 83), ('invierno',), 0.72, 'gris_niebla', None),
    V('arbol', 'TerrainFeatures/tree2_spring', (0, 6, 47, 76), ('primavera',), 0.72, 'sepia_sombra', None),
    V('arbol', 'TerrainFeatures/tree2_summer', (0, 6, 47, 76), ('verano',), 0.72, 'verde_bosque', None),
    V('arbol', 'TerrainFeatures/tree2_fall', (0, 6, 47, 76), ('otono',), 0.72, 'ciruela_sombra', None),
    V('arbol', 'TerrainFeatures/tree2_winter', (4, 0, 41, 84), ('invierno',), 0.72, 'gris_niebla', None),
    V('arbol', 'TerrainFeatures/tree3_spring', (0, 5, 48, 82), ('primavera',), 0.8, 'pino_profundo', None),
    V('arbol', 'TerrainFeatures/tree3_spring', (0, 5, 48, 82), ('verano',), 0.8, 'pino_profundo', None),
    V('arbol', 'TerrainFeatures/tree3_fall', (0, 5, 48, 82), ('otono',), 0.8, 'sepia_sombra', None),
    V('arbol', 'TerrainFeatures/tree3_winter', (0, 5, 48, 82), ('invierno',), 0.8, 'azul_profundo', None),
    V('arbol', 'TerrainFeatures/tree_palm', (1, 23, 45, 60), ('verano',), 0.5, 'verde_hoja', 'madera_oscura'),
    V('frutal', 'TileSheets/fruitTrees', (192, 0, 48, 80), ('primavera',), 0.6, 'gris_piedra', 'madera_oscura'),
    V('frutal', 'TileSheets/fruitTrees', (240, 0, 48, 79), ('verano',), 0.6, 'sepia_sombra', None),
    V('frutal', 'TileSheets/fruitTrees', (288, 0, 48, 80), ('otono',), 0.6, 'negro_tinta', 'madera_oscura'),
    V('frutal', 'TileSheets/fruitTrees', (338, 2, 46, 77), ('invierno',), 0.6, 'madera_oscura', None),
    V('frutal', 'TileSheets/fruitTrees', (192, 80, 48, 78), ('primavera',), 0.6, 'sepia_sombra', None),
    V('frutal', 'TileSheets/fruitTrees', (240, 80, 48, 78), ('verano',), 0.6, 'sepia_sombra', None),
    V('frutal', 'TileSheets/fruitTrees', (288, 80, 48, 78), ('otono',), 0.6, 'madera_oscura', None),
    V('frutal', 'TileSheets/fruitTrees', (338, 81, 46, 77), ('invierno',), 0.6, 'madera_oscura', None),
    V('frutal', 'TileSheets/fruitTrees', (193, 160, 47, 79), ('primavera',), 0.6, 'pino_profundo', None),
    V('frutal', 'TileSheets/fruitTrees', (241, 160, 47, 79), ('verano',), 0.6, 'pino_profundo', None),
    V('frutal', 'TileSheets/fruitTrees', (289, 160, 47, 79), ('otono',), 0.6, 'madera_oscura', None),
    V('frutal', 'TileSheets/fruitTrees', (338, 162, 46, 77), ('invierno',), 0.6, 'madera_oscura', None),
    V('frutal', 'TileSheets/fruitTrees', (192, 242, 45, 77), ('primavera',), 0.6, 'verde_bosque', 'madera_oscura'),
    V('frutal', 'TileSheets/fruitTrees', (240, 242, 45, 77), ('verano',), 0.6, 'verde_hoja', 'madera_oscura'),
    V('frutal', 'TileSheets/fruitTrees', (288, 242, 45, 77), ('otono',), 0.6, 'granate_barro', 'madera_oscura'),
    V('frutal', 'TileSheets/fruitTrees', (338, 241, 46, 78), ('invierno',), 0.6, 'madera_oscura', None),
    V('frutal', 'TileSheets/fruitTrees', (192, 321, 48, 77), ('primavera',), 0.6, 'pino_profundo', None),
    V('frutal', 'TileSheets/fruitTrees', (240, 321, 48, 77), ('verano',), 0.6, 'sepia_sombra', None),
    V('frutal', 'TileSheets/fruitTrees', (288, 321, 48, 77), ('otono',), 0.6, 'madera_oscura', 'madera_oscura'),
    V('frutal', 'TileSheets/fruitTrees', (338, 322, 46, 76), ('invierno',), 0.6, 'madera_oscura', None),
    V('frutal', 'TileSheets/fruitTrees', (192, 400, 48, 80), ('primavera',), 0.6, 'sepia_sombra', None),
    V('frutal', 'TileSheets/fruitTrees', (240, 400, 48, 80), ('verano',), 0.6, 'sepia_sombra', None),
    V('frutal', 'TileSheets/fruitTrees', (288, 400, 48, 80), ('otono',), 0.6, 'sepia_sombra', None),
    V('frutal', 'TileSheets/fruitTrees', (338, 402, 46, 78), ('invierno',), 0.6, 'madera_oscura', 'madera_oscura'),
    V('frutal', 'TileSheets/fruitTrees', (192, 560, 48, 77), ('primavera',), 0.6, 'verde_bosque', None),
    V('frutal', 'TileSheets/fruitTrees', (240, 560, 48, 77), ('verano',), 0.6, 'verde_bosque', None),
    V('frutal', 'TileSheets/fruitTrees', (288, 560, 48, 77), ('otono',), 0.6, 'verde_bosque', None),
    V('frutal', 'TileSheets/fruitTrees', (192, 640, 48, 79), ('primavera',), 0.6, 'verde_hoja', None),
    V('frutal', 'TileSheets/fruitTrees', (240, 640, 48, 79), ('verano',), 0.6, 'verde_hoja', None),
    V('frutal', 'TileSheets/fruitTrees', (288, 640, 48, 79), ('otono',), 0.6, 'verde_hoja', None),
    V('frutal', 'TileSheets/fruitTrees', (338, 640, 46, 79), ('invierno',), 0.6, 'madera_oscura', None),
    V('casa', 'Buildings/Log Cabin', (0, 5, 80, 107), None, 0.45, 'madera_oscura', 'madera_oscura'),
    V('casa', 'Buildings/Stone Cabin', (0, 1, 80, 111), None, 0.45, 'madera_oscura', 'sepia_sombra'),
    V('casa', 'Buildings/Plank Cabin', (0, 0, 80, 112), None, 0.45, 'verde_bosque', 'roble_dorado'),
    V('granja', 'Buildings/Barn', (0, 5, 96, 107), None, 0.45, 'madera_oscura', 'madera_oscura'),
    V('granja', 'Buildings/Coop', (0, 3, 80, 109), None, 0.45, 'madera_oscura', 'madera_oscura'),
    V('granja', 'Buildings/Shed', (0, 3, 112, 125), None, 0.45, 'granate_barro', 'granate_barro'),
    V('torre', 'Buildings/Silo', (0, 0, 48, 128), None, 0.25, 'granate_barro', 'granate_barro'),
    V('torre', 'Buildings/Mill', (0, 0, 64, 128), None, 0.4, 'madera_calida', 'madera_oscura'),
    V('persona', 'Characters/Leah', (1, 6, 14, 26), None, 0.4, 'madera_calida', 'sepia_sombra'),
    V('retrato', 'Portraits/Leah', (6, 6, 53, 58), None, 0.5, 'carmin_calido', 'carmin_calido'),
    V('persona', 'Characters/Elliott', (1, 3, 13, 29), None, 0.4, 'madera_calida', 'granate_barro'),
    V('retrato', 'Portraits/Elliott', (0, 0, 64, 64), None, 0.5, 'roble_dorado', 'granate_barro'),
    V('persona', 'Characters/Haley', (0, 6, 16, 26), None, 0.4, 'terracota', 'carmin_calido'),
    V('retrato', 'Portraits/Haley', (1, 3, 61, 61), None, 0.5, 'oro_atardecer', 'terracota'),
    V('persona', 'Characters/Abigail', (1, 5, 14, 27), None, 0.4, 'azul_profundo', 'azul_profundo'),
    V('retrato', 'Portraits/Abigail', (4, 7, 53, 57), None, 0.5, 'azul_profundo', 'azul_profundo'),
    V('persona', 'Characters/Emily', (1, 4, 15, 28), None, 0.4, 'azul_profundo', 'ciruela_sombra'),
    V('retrato', 'Portraits/Emily', (4, 3, 55, 61), None, 0.5, 'azul_profundo', 'carmin_calido'),
    V('persona', 'Characters/Penny', (1, 7, 15, 25), None, 0.4, 'granate_barro', 'madera_calida'),
    V('retrato', 'Portraits/Penny', (12, 0, 41, 64), None, 0.5, 'carmin_calido', 'oro_atardecer'),
    V('persona', 'Characters/Lewis', (1, 3, 14, 29), None, 0.4, 'gris_piedra', 'sepia_sombra'),
    V('retrato', 'Portraits/Lewis', (0, 4, 64, 60), None, 0.5, 'madera_calida', 'verde_hoja'),
    V('persona', 'Characters/Willy', (1, 2, 14, 30), None, 0.4, 'gris_piedra', 'sepia_sombra'),
    V('retrato', 'Portraits/Willy', (1, 3, 63, 61), None, 0.5, 'madera_oscura', 'granate_barro'),
    V('persona', 'Characters/Robin', (1, 4, 14, 28), None, 0.4, 'roble_dorado', 'roble_dorado'),
    V('retrato', 'Portraits/Robin', (3, 1, 59, 63), None, 0.5, 'carmin_calido', 'roble_dorado'),
    V('persona', 'Characters/Linus', (1, 7, 14, 25), None, 0.4, 'gris_niebla', 'roble_dorado'),
    V('retrato', 'Portraits/Linus', (0, 1, 64, 63), None, 0.5, 'gris_niebla', 'gris_niebla'),
    V('persona', 'Characters/Marnie', (0, 6, 15, 26), None, 0.4, 'madera_oscura', 'sepia_sombra'),
    V('retrato', 'Portraits/Marnie', (2, 5, 57, 59), None, 0.5, 'granate_barro', 'granate_barro'),
    V('persona', 'Characters/Sam', (1, 0, 14, 32), None, 0.4, 'roble_dorado', 'gris_piedra'),
    V('retrato', 'Portraits/Sam', (1, 1, 63, 63), None, 0.5, 'oro_atardecer', 'melocoton_piel'),
    V('persona', 'Characters/Sebastian', (2, 4, 13, 28), None, 0.4, 'pizarra_nocturna', 'madera_oscura'),
    V('retrato', 'Portraits/Sebastian', (0, 0, 64, 64), None, 0.5, 'pizarra_nocturna', 'pizarra_nocturna'),
    V('persona', 'Characters/Harvey', (1, 1, 14, 31), None, 0.4, 'madera_oscura', 'pizarra_media'),
    V('retrato', 'Portraits/Harvey', (0, 1, 64, 63), None, 0.5, 'ciruela_sombra', 'pino_profundo'),
    V('persona', 'Characters/Maru', (1, 6, 14, 26), None, 0.4, 'madera_calida', 'pizarra_media'),
    V('retrato', 'Portraits/Maru', (1, 0, 63, 64), None, 0.5, 'ciruela_sombra', 'azul_profundo'),
    V('animal', 'Animals/White Cow', (2, 41, 30, 22), None, 0.5, 'arena_lino', 'roble_dorado'),
    V('animal', 'Animals/Brown Cow', (2, 41, 30, 22), None, 0.5, 'madera_calida', 'madera_oscura'),
    V('animal', 'Animals/Sheep', (4, 41, 27, 22), None, 0.5, 'arena_lino', 'gris_niebla'),
    V('animal', 'Animals/Pig', (1, 42, 31, 21), None, 0.5, 'carmin_calido', 'carmin_calido'),
    V('animal', 'Animals/Goat', (4, 39, 28, 24), None, 0.5, 'oliva_sauce', 'roble_dorado'),
    V('animal', 'Animals/White Chicken', (0, 16, 16, 16), None, 0.5, 'roble_dorado', 'roble_dorado'),
    V('animal', 'Animals/Brown Chicken', (0, 16, 16, 16), None, 0.5, 'roble_dorado', 'madera_calida'),
    V('animal', 'Animals/Duck', (0, 17, 16, 15), None, 0.5, 'verde_hoja', 'madera_calida'),
    V('animal', 'Animals/Rabbit', (0, 16, 16, 16), None, 0.5, 'roble_dorado', 'madera_calida'),
    V('pajaro', 'LooseSprites/birds', (4, 6, 11, 9), None, 0.5, 'oliva_sauce', 'roble_dorado'),
    V('pajaro', 'LooseSprites/birds', (5, 19, 11, 12), None, 0.5, 'pizarra_nocturna', 'azul_lago'),
    V('pajaro', 'LooseSprites/birds', (4, 38, 11, 9), None, 0.5, 'pizarra_media', 'gris_niebla'),
    V('pajaro', 'LooseSprites/birds', (4, 54, 11, 9), None, 0.5, 'madera_oscura', 'madera_calida'),
    V('barco', 'LooseSprites/WillysBoat', (4, 0, 156, 118), None, 0.45, 'madera_oscura', 'gris_piedra'),
    V('flor', 'Maps/springobjects', (243, 384, 11, 16), None, 0.5, 'madera_oscura', 'pino_profundo'),
    V('flor', 'Maps/springobjects', (340, 384, 9, 16), None, 0.5, 'azul_profundo', None),
    V('flor', 'Maps/springobjects', (275, 384, 11, 16), None, 0.5, 'terracota', 'verde_bosque'),
    V('flor', 'Maps/springobjects', (306, 384, 12, 16), None, 0.5, 'azul_profundo', 'azul_profundo'),
    V('flor', 'Maps/springobjects', (258, 240, 13, 15), None, 0.5, 'roble_dorado', 'sepia_sombra'),
    V('flor', 'Maps/springobjects', (210, 272, 12, 16), None, 0.5, 'ocre_marco', 'verde_hoja'),
    V('flor', 'Maps/springobjects', (288, 257, 14, 14), None, 0.5, 'pizarra_media', 'verde_bosque'),
    V('flor', 'Maps/springobjects', (161, 273, 15, 14), None, 0.5, 'azul_profundo', None),
    V('fruta', 'Maps/springobjects', (210, 403, 11, 12), None, 0.5, 'granate_barro', 'ciruela_sombra'),
    V('fruta', 'Maps/springobjects', (178, 417, 13, 15), None, 0.5, 'sepia_sombra', 'ocre_marco'),
    V('fruta', 'Maps/springobjects', (196, 420, 12, 12), None, 0.5, 'gris_niebla', 'carmin_calido'),
    V('fruta', 'Maps/springobjects', (211, 422, 10, 10), None, 0.5, 'ciruela_sombra', 'ciruela_sombra'),
    V('fruta', 'Maps/springobjects', (226, 417, 12, 15), None, 0.5, 'verde_bosque', 'ciruela_sombra'),
    V('fruta', 'Maps/springobjects', (256, 256, 16, 16), None, 0.5, 'verde_bosque', None),
    V('fruta', 'Maps/springobjects', (224, 160, 15, 15), None, 0.5, 'sepia_sombra', 'carmin_calido'),
    V('fruta', 'Maps/springobjects', (225, 256, 15, 16), None, 0.5, 'sepia_sombra', 'pizarra_nocturna'),
    V('fruta', 'Maps/springobjects', (291, 180, 12, 12), None, 0.5, 'sepia_sombra', 'ciruela_sombra'),
    V('fruta', 'Maps/springobjects', (64, 177, 16, 15), None, 0.5, 'terracota', 'terracota'),
    V('fruta', 'Maps/springobjects', (257, 49, 14, 14), None, 0.5, 'madera_oscura', 'madera_oscura'),
    V('seta', 'Maps/springobjects', (322, 259, 12, 12), None, 0.5, 'madera_oscura', None),
    V('seta', 'Maps/springobjects', (276, 161, 9, 15), None, 0.5, 'roble_dorado', 'madera_oscura'),
    V('seta', 'Maps/springobjects', (273, 178, 14, 14), None, 0.5, 'roble_dorado', None),
    V('seta', 'Maps/springobjects', (194, 273, 12, 14), None, 0.5, 'granate_barro', 'gris_niebla'),
    V('seta', 'Maps/springobjects', (225, 274, 14, 14), None, 0.5, 'azul_profundo', None),
    V('pez', 'Maps/springobjects', (128, 80, 16, 16), None, 0.5, 'ocre_marco', None),
    V('pez', 'Maps/springobjects', (160, 80, 16, 16), None, 0.5, 'bruma_azulada', None),
    V('pez', 'Maps/springobjects', (176, 83, 14, 13), None, 0.5, 'azul_lago', None),
    V('pez', 'Maps/springobjects', (192, 81, 15, 15), None, 0.5, 'azul_lago', None),
    V('pez', 'Maps/springobjects', (256, 80, 16, 16), None, 0.5, 'verde_hoja', None),
    V('pez', 'Maps/springobjects', (288, 80, 15, 16), None, 0.5, 'ocre_marco', None),
    V('pez', 'Maps/springobjects', (304, 80, 15, 16), None, 0.5, 'gris_niebla', None),
    V('pez', 'Maps/springobjects', (352, 80, 16, 16), None, 0.5, 'roble_dorado', None),
    V('pez', 'Maps/springobjects', (0, 96, 16, 16), None, 0.5, 'roble_dorado', None),
    V('pez', 'Maps/springobjects', (16, 97, 15, 15), None, 0.5, 'roble_dorado', None),
    V('jarron', 'Maps/springobjects', (67, 481, 12, 15), None, 0.5, 'ocre_marco', 'madera_calida'),
    V('jarron', 'Maps/springobjects', (131, 226, 10, 13), None, 0.5, 'madera_oscura', 'sepia_sombra'),
    V('jarron', 'Maps/springobjects', (193, 224, 15, 15), None, 0.5, None, None),
    V('libro', 'Maps/springobjects', (96, 64, 16, 16), None, 0.5, 'azul_profundo', 'pizarra_media'),
    V('cultivo', 'TileSheets/crops', (81, 13, 15, 15), None, 0.5, 'verde_bosque', None),
    V('cultivo', 'TileSheets/crops', (83, 110, 10, 12), None, 0.5, 'pino_profundo', 'sepia_sombra'),
    V('cultivo', 'TileSheets/crops', (98, 135, 13, 21), None, 0.5, 'madera_oscura', 'sepia_sombra'),
    V('cultivo', 'TileSheets/crops', (225, 133, 15, 22), None, 0.5, 'pino_profundo', 'pino_profundo'),
    V('cultivo', 'TileSheets/crops', (225, 205, 15, 18), None, 0.5, 'sepia_sombra', 'verde_bosque'),
    V('cultivo', 'TileSheets/crops', (227, 225, 12, 27), None, 0.5, 'verde_bosque', 'pino_profundo'),
    V('cultivo', 'TileSheets/crops', (82, 297, 14, 20), None, 0.5, 'verde_bosque', 'verde_hoja'),
    V('cultivo', 'TileSheets/crops', (225, 105, 15, 19), None, 0.5, 'pino_profundo', 'gris_piedra'),
    V('mesa', 'TileSheets/furniture', (0, 569, 32, 39), None, 0.5, 'roble_dorado', 'roble_dorado'),
    V('mesa', 'TileSheets/furniture', (32, 569, 32, 39), None, 0.5, 'madera_oscura', 'sepia_sombra'),
    V('mesa', 'TileSheets/furniture', (64, 569, 32, 39), None, 0.5, 'melocoton_piel', 'melocoton_piel'),
    V('mesa', 'TileSheets/furniture', (96, 569, 32, 39), None, 0.5, 'roble_dorado', 'roble_dorado'),
    V('mesa', 'TileSheets/furniture', (128, 569, 32, 39), None, 0.5, 'roble_dorado', 'roble_dorado'),
    V('mesa', 'TileSheets/furniture', (160, 570, 32, 38), None, 0.5, 'roble_dorado', 'roble_dorado'),
    V('mesa', 'TileSheets/furniture', (192, 570, 32, 38), None, 0.5, 'azul_pizarra', 'pizarra_nocturna'),
    V('mesa', 'TileSheets/furniture', (224, 570, 32, 38), None, 0.5, 'roble_dorado', 'roble_dorado'),
    V('mesa', 'TileSheets/furniture', (256, 571, 31, 37), None, 0.5, 'roble_dorado', 'madera_calida'),
    V('mesa', 'TileSheets/furniture', (288, 572, 32, 36), None, 0.5, 'carmin_calido', 'granate_barro'),
    V('mesa', 'TileSheets/furniture', (321, 576, 31, 32), None, 0.5, 'azul_pizarra', 'pizarra_media'),
    V('mesa', 'TileSheets/furniture', (352, 571, 32, 37), None, 0.5, 'ocre_marco', 'azul_pizarra'),
    V('mesa', 'TileSheets/furniture', (384, 570, 32, 38), None, 0.5, 'nube_fria', 'nube_fria'),
    V('mesa', 'TileSheets/furniture', (416, 570, 32, 38), None, 0.5, 'terracota', 'terracota'),
    V('mesa', 'TileSheets/furniture', (448, 570, 32, 38), None, 0.5, 'verde_hoja', 'verde_bosque'),
    V('mesa', 'TileSheets/furniture', (480, 571, 32, 37), None, 0.5, 'pizarra_media', 'pizarra_nocturna'),
    V("muelle", None, (0, 0, 6, 1), None, 0.45, "madera_calida", None),
)

POR_TIPO: dict[str, tuple[V, ...]] = {}
for _v in CATALOGO:
    POR_TIPO[_v.tipo] = (*POR_TIPO.get(_v.tipo, ()), _v)

# --------------------------------------------------------------------------- colores por capa

CIELOS: dict[str, tuple[tuple[str, ...], ...]] = {
    "manana": (("bruma_azulada", "nube_fria", "crema_piel"), ("azul_pizarra", "bruma_azulada", "nube_fria"),
               ("bruma_azulada", "bruma_azulada", "melocoton_piel")),
    "mediodia": (("azul_pizarra", "bruma_azulada"), ("azul_lago", "bruma_azulada", "nube_fria"),
                 ("azul_pizarra", "azul_pizarra", "bruma_azulada")),
    "atardecer": (("ciruela_sombra", "carmin_calido", "terracota", "oro_atardecer"),
                  ("azul_pizarra", "carmin_calido", "naranja_sol", "luz_amarilla"),
                  ("granate_barro", "naranja_sol", "oro_atardecer")),
    "noche": (("negro_tinta", "pizarra_nocturna", "azul_profundo"), ("pizarra_nocturna", "pizarra_nocturna", "azul_profundo"),
              ("pizarra_nocturna", "azul_profundo")),
}
SOL = {"manana": "luz_amarilla", "mediodia": "luz_amarilla", "atardecer": "naranja_sol"}
LUNA = ("nube_fria", "luz_amarilla", "blanco_lienzo")
NUBE = {"manana": ("blanco_lienzo", "nube_fria"), "mediodia": ("blanco_lienzo", "nube_fria"),
        "atardecer": ("melocoton_piel", "oro_atardecer"), "noche": ("pizarra_media", "azul_pizarra")}
ESTRELLA = ("luz_amarilla", "blanco_lienzo")
SUELO = {"primavera": ("oliva_sauce", "verde_hoja"), "verano": ("verde_hoja", "verde_bosque"),
         "otono": ("ocre_marco", "roble_dorado"), "invierno": ("nube_fria", "blanco_lienzo")}   # (lejos, cerca)
COLINAS = {"primavera": "verde_bosque", "verano": "pino_profundo", "otono": "madera_calida", "invierno": "gris_niebla"}
BOSQUE = {"primavera": "pino_profundo", "verano": "pino_profundo", "otono": "granate_barro", "invierno": "pizarra_media"}
MONTANA = ("azul_pizarra", "gris_piedra", "pizarra_media")
CUMBRE = "blanco_lienzo"
AGUA = ("azul_lago", "turquesa_reflejo")      # (lejos, cerca)
ARENA = "arena_lino"
CAMINO = {"invierno": "gris_niebla"}
CAMINO_DEFECTO = "arena_lino"
VALLA = "madera_calida"
PAREDES = ("madera_oscura", "sepia_sombra", "pizarra_media", "azul_pizarra", "granate_barro", "pino_profundo",
           "arena_lino", "bruma_azulada")
# Luz del momento sobre tierra y sprites (multiplicativa, RGB); el cielo lleva su propia paleta.
TINTE = {"manana": (0.97, 1.0, 1.06), "mediodia": (1.0, 1.0, 1.0), "atardecer": (1.06, 0.86, 0.74),
         "noche": (0.55, 0.62, 0.88)}
TERCIOS = {"izquierda": 1 / 6, "centro": 1 / 2, "derecha": 5 / 6}
TIPOS_CIELO = ("sol", "luna", "estrellas", "nube", "cielo")

_RGB = np.array([c.rgb for c in PALETA_VANILLA], dtype=np.float64)


def tinte_rgb(rgb: np.ndarray, momento: str) -> np.ndarray:
    """Aplica la luz del momento a un RGB ``(..., 3)`` (float o uint8) y devuelve float en 0..255."""
    return np.clip(np.asarray(rgb, dtype=np.float64) * np.array(TINTE.get(momento, (1, 1, 1))), 0, 255)


def _redmean(rgb: np.ndarray) -> int:
    """Índice de paleta más cercano (redmean, como ``taller.paleta``)."""
    d = _RGB - rgb
    rm = (_RGB[:, 0] + rgb[0]) / 2
    dist = (2 + rm / 256) * d[:, 0] ** 2 + 4 * d[:, 1] ** 2 + (2 + (255 - rm) / 256) * d[:, 2] ** 2
    return int(dist.argmin())


def token(nombre: str | None, momento: str | None = None) -> int:
    """Token de un nombre de paleta, con la luz del ``momento`` si se da; ``None`` → máscara."""
    if nombre is None:
        return TOKEN_MASCARA
    i = indice_de_nombre(nombre)
    if momento in (None, "mediodia"):
        return i
    return _redmean(tinte_rgb(_RGB[i], momento))


# --------------------------------------------------------------------------- maqueta

@dataclass
class Sujeto:
    """Sujeto en coordenadas nativas (``x1``/``y1`` exclusivos, pueden salirse del lienzo)."""

    tipo: str
    variante: V
    x0: float
    y0: float
    x1: float
    y1: float
    espejo: bool = False
    principal: bool = False

    @property
    def cx(self) -> float:
        return (self.x0 + self.x1) / 2


@dataclass
class Maqueta:
    alto: int
    ancho: int
    tema: str
    momento: str
    estacion: str
    horizonte: str
    foco: str
    abstracto: bool = False
    y_horizonte: int | None = None
    fondo: str = "cielo"                    # cielo | pared | suelo | agua
    color_fondo: str | None = None          # pared / suelo / agua cuando no hay cielo
    cielo: tuple[str, ...] = ()
    cortes_cielo: tuple[int, ...] = ()      # filas donde empieza cada banda de cielo
    lejos: str | None = None                # montana | bosque | colinas
    color_lejos: str | None = None
    perfil: np.ndarray | None = None        # (ancho,) fila superior de la silueta lejana
    bandas: list[tuple[int, int, str]] = field(default_factory=list)  # (y0, y1, nombre de paleta)
    camino: tuple[float, float, float] | None = None   # (x izquierda abajo, x derecha abajo, x arriba)
    valla: int | None = None
    astros: list[tuple[str, float, float, float, str]] = field(default_factory=list)  # (tipo, cx, cy, r, color)
    estrellas: list[tuple[int, int, str]] = field(default_factory=list)
    nubes: list[tuple[float, float, float, float, str]] = field(default_factory=list)  # (cx, cy, semiancho, semialto, color)
    sujetos: list[Sujeto] = field(default_factory=list)
    elementos: list[str] = field(default_factory=list)

    @property
    def principal(self) -> Sujeto | None:
        return next((s for s in self.sujetos if s.principal), None)


def _semilla(f: dict[str, Any], formato: str, semilla: int) -> int:
    clave = json.dumps([int(semilla), formato, f.get("tema"), f.get("elementos"), f.get("momento"),
                        f.get("estacion"), f.get("horizonte"), f.get("foco")], ensure_ascii=True)
    return int(hashlib.sha256(clave.encode()).hexdigest()[:16], 16)


def tema_de(elementos: list[str]) -> str:
    """Tema por defecto cuando la ficha no lo trae."""
    e = set(elementos)
    for tema, claves in (("bodegon", {"mesa", "jarron", "fruta", "libro", "vela"}), ("marina", {"mar", "barco", "muelle", "playa"}),
                         ("retrato", {"persona"}), ("edificio", {"casa", "granja", "torre", "pueblo", "tejado"}),
                         ("fauna", {"animal", "pajaro", "pez"}), ("flora", {"flor", "cultivo", "seta"})):
        if e & claves:
            return tema
    return "paisaje"


def _variante(rng: np.random.Generator, tipo: str, estacion: str) -> V:
    opciones = [v for v in POR_TIPO[tipo] if v.estaciones is None or estacion in v.estaciones]
    return opciones[int(rng.integers(len(opciones)))]


def _x_foco(rng: np.random.Generator, foco: str, ancho: int) -> float:
    return ancho * TERCIOS[foco] + rng.uniform(-ancho / 14, ancho / 14)


def _otro_tercio(rng: np.random.Generator, foco: str, ancho: int, usados: list[str]) -> tuple[str, float]:
    libres = [f for f in FOCOS if f != foco and f not in usados] or [f for f in FOCOS if f != foco]
    t = libres[int(rng.integers(len(libres)))]
    return t, _x_foco(rng, t, ancho)


def _caja(tipo: str, v: V, cx: float, base: float, alto: float) -> tuple[float, float, float, float]:
    ancho = alto * v.aspecto
    return cx - ancho / 2, base - alto, cx + ancho / 2, base


def _perfil(rng: np.random.Generator, tipo: str, ancho: int, y_h: int, alto_cielo: int, x_pico: float | None) -> np.ndarray:
    """Fila superior (float) de la silueta lejana por columna."""
    xs = np.arange(ancho) + 0.5
    if tipo == "montana":
        n = int(rng.integers(1, 4))
        picos = [x_pico if x_pico is not None else rng.uniform(0, ancho)] + list(rng.uniform(0, ancho, n - 1))
        alturas = [alto_cielo * rng.uniform(0.55, 0.8)] + list(alto_cielo * rng.uniform(0.25, 0.5, n - 1))
        h = np.zeros(ancho)
        for p, a in zip(picos, alturas):
            pend = a / max(2.0, ancho * rng.uniform(0.25, 0.45))
            h = np.maximum(h, a - np.abs(xs - p) * pend)
        h = np.maximum(h, alto_cielo * 0.08)
    elif tipo == "bosque":
        base = alto_cielo * rng.uniform(0.15, 0.28)
        h = base + np.abs(np.sin(xs * rng.uniform(0.9, 1.6) + rng.uniform(0, 6))) * base * 0.6
    else:  # colinas
        base = alto_cielo * rng.uniform(0.08, 0.2)
        h = base * (1 + 0.6 * np.sin(xs / ancho * np.pi * rng.uniform(1, 2.5) + rng.uniform(0, 6)))
    return y_h - np.maximum(h, 1.0)


def maquetar(ficha: dict[str, Any], formato: str, semilla: int) -> Maqueta:
    """Interpreta la ficha y decide la composición (determinista; ignora ``colores`` y ``formato``)."""
    if formato not in TAMANOS_PINTOR:
        raise ValueError(f"formato de cuadro desconocido: {formato}")
    ancho, alto = TAMANOS_PINTOR[formato]
    f = normalizar(ficha)
    rng = np.random.default_rng(_semilla(f, formato, semilla))
    elem = list(f["elementos"])
    tema = f["tema"] or tema_de(elem)
    momento = f["momento"] or MOMENTOS[int(rng.integers(4))]
    estacion = f["estacion"] or ("primavera", "verano", "otono", "invierno")[int(rng.integers(4))]
    foco = f["foco"] or "centro"
    horizonte = f["horizonte"] or {"bodegon": "ninguno", "retrato": "ninguno"}.get(tema, "medio")
    m = Maqueta(alto, ancho, tema, momento, estacion, horizonte, foco)
    if tema == "abstracto":
        m.abstracto = True
        return m
    e = set(elem)
    pintados: set[str] = set()

    # --- fondo: cielo + horizonte, o fondo liso
    if horizonte in ("alto", "medio", "bajo"):
        frac = {"alto": (0.28, 0.38), "medio": (0.44, 0.54), "bajo": (0.62, 0.72)}[horizonte]
        y_h = int(round(alto * rng.uniform(*frac)))
        y_h = min(max(y_h, 2), alto - 2)
        m.y_horizonte = y_h
        m.cielo = CIELOS[momento][int(rng.integers(len(CIELOS[momento])))]
        n = len(m.cielo)
        cortes = np.linspace(0, y_h, n + 1)[:-1] + np.r_[0, rng.uniform(-0.6, 0.6, n - 1)]
        m.cortes_cielo = tuple(int(round(c)) for c in cortes)
        pintados.add("cielo")
    else:
        m.horizonte = "ninguno"
        if tema in ("bodegon", "retrato"):
            m.fondo, m.color_fondo = "pared", PAREDES[int(rng.integers(len(PAREDES)))]
        elif "pez" in e and tema == "fauna":
            m.fondo, m.color_fondo = "agua", AGUA[int(rng.integers(2))]
            pintados.add("agua")
        else:
            m.fondo, m.color_fondo = "suelo", SUELO[estacion][1]
            pintados.add("hierba" if estacion != "invierno" else "nieve")
    y_h = m.y_horizonte
    hay_cielo = y_h is not None
    suelo_h = alto - y_h if hay_cielo else alto

    # --- sujetos principales (dependen del tema) y foco
    cx = _x_foco(rng, foco, ancho)
    usados: list[str] = [foco]
    ancho_max = ancho * (0.55 if foco != "centro" else 1.0)

    def colocar(tipo: str, cx_: float, base: float, alto_: float, principal: bool = False) -> Sujeto:
        v = _variante(rng, tipo, estacion)
        alto_ = min(alto_, ancho_max / v.aspecto) if principal else alto_
        x0, y0, x1, y1 = _caja(tipo, v, cx_, base, alto_)
        s = Sujeto(tipo, v, x0, y0, x1, y1, bool(rng.random() < 0.5), principal)
        m.sujetos.append(s)
        return s

    def base_suelo(lo: float, hi: float) -> float:
        if not hay_cielo:
            return alto * rng.uniform(lo, hi)
        return y_h + suelo_h * rng.uniform(lo, hi)

    # agua/bandas de suelo
    if hay_cielo:
        lejos_c, cerca_c = SUELO[estacion]
        if tema == "marina" or "mar" in e:
            y_p = alto
            if "playa" in e:
                y_p = alto - max(1, int(round(suelo_h * rng.uniform(0.25, 0.45))))
                pintados.add("playa")
            mitad = y_h + max(1, (y_p - y_h) // 2)
            m.bandas += [(y_h, mitad, AGUA[0]), (mitad, y_p, AGUA[1])]
            if y_p < alto:
                m.bandas.append((y_p, alto, ARENA))
            pintados.add("mar")
        else:
            y_l = y_h + max(1, int(round(suelo_h * rng.uniform(0.2, 0.35))))
            m.bandas += [(y_h, y_l, lejos_c), (y_l, alto, cerca_c)]
            agua = next((a for a in ("lago", "rio", "agua") if a in e), None)
            if agua:
                y_a = y_h + (1 if suelo_h > 4 else 0)
                g = max(1, int(round(suelo_h * rng.uniform(0.15, 0.25))))
                m.bandas.append((y_a, min(alto, y_a + g), AGUA[0]))
                pintados.add(agua)
            if "camino" in e:
                xb = cx if tema in ("edificio",) else ancho * rng.uniform(0.3, 0.7)
                semi = ancho * rng.uniform(0.08, 0.14)
                m.camino = (xb - semi, xb + semi, xb + rng.uniform(-ancho / 8, ancho / 8))
                pintados.add("camino")
            if "valla" in e:
                m.valla = alto - max(1, int(round(suelo_h * rng.uniform(0.12, 0.25))))
                pintados.add("valla")
        if estacion == "invierno" and "nieve" in e:
            pintados.add("nieve")
        if "hierba" in e and estacion != "invierno":
            pintados.add("hierba")
        if "campo" in e:
            pintados.add("campo")
        # silueta lejana
        lejos = "montana" if "montana" in e else "bosque" if "bosque" in e else None
        if lejos is None and tema not in ("marina",) and rng.random() < 0.6:
            lejos = "colinas"
        if lejos:
            x_pico = cx if (lejos == "montana" and tema == "paisaje" and elem[:1] == ["montana"]) else None
            m.lejos = lejos
            m.color_lejos = {"montana": MONTANA[int(rng.integers(len(MONTANA)))], "bosque": BOSQUE[estacion],
                             "colinas": COLINAS[estacion]}[lejos]
            m.perfil = _perfil(rng, lejos, ancho, y_h, y_h, x_pico)
            if lejos in ("montana", "bosque"):
                pintados.add(lejos)
        # astros y nubes
        if "sol" in e and momento != "noche":
            r = max(1.2, alto * rng.uniform(0.07, 0.12))
            xs = cx if elem[:1] == ["sol"] else _otro_tercio(rng, foco, ancho, usados)[1]
            cy = y_h - r * 0.4 if momento == "atardecer" else y_h * rng.uniform(0.2, 0.45)
            m.astros.append(("sol", xs, cy, r, SOL[momento]))
            pintados.add("sol")
        if "luna" in e:
            r = max(1.0, alto * rng.uniform(0.05, 0.09))
            xs = cx if elem[:1] == ["luna"] else _otro_tercio(rng, foco, ancho, usados)[1]
            m.astros.append(("luna", xs, y_h * rng.uniform(0.2, 0.45), r, LUNA[int(rng.integers(len(LUNA)))]))
            pintados.add("luna")
        if "estrellas" in e and momento in ("noche", "atardecer"):
            n = max(3, int(ancho * y_h / 22))
            for _ in range(n):
                m.estrellas.append((int(rng.integers(ancho)), int(rng.integers(max(1, int(y_h * 0.75)))),
                                    ESTRELLA[int(rng.integers(2))]))
            pintados.add("estrellas")
        if "nube" in e:
            for _ in range(int(rng.integers(1, 4))):
                sw = ancho * rng.uniform(0.12, 0.25)
                m.nubes.append((rng.uniform(0, ancho), y_h * rng.uniform(0.15, 0.6), sw, max(0.8, sw * rng.uniform(0.3, 0.45)),
                                NUBE[momento][int(rng.integers(2))]))
            pintados.add("nube")

    # --- sujetos por tema
    if tema == "bodegon":
        mesa = colocar("mesa", ancho / 2 + rng.uniform(-ancho / 10, ancho / 10), alto + alto * rng.uniform(0.0, 0.15),
                       alto * rng.uniform(0.55, 0.7), principal=True)
        ancho_mesa = mesa.x1 - mesa.x0
        if ancho_mesa < ancho * 0.6:
            mesa.x0, mesa.x1 = mesa.cx - ancho * 0.35, mesa.cx + ancho * 0.35
        pintados.add("mesa")
        sobre = mesa.y0 + (mesa.y1 - mesa.y0) * 0.35
        objetos = [o for o in ("jarron", "fruta", "flor", "pez", "libro", "seta") if o in e] or ["fruta"]
        for k, o in enumerate(objetos):
            x = cx if k == 0 else _otro_tercio(rng, foco, ancho, usados)[1]
            a = alto * (rng.uniform(0.38, 0.5) if k == 0 else rng.uniform(0.25, 0.35))
            colocar(o, x, sobre, a, principal=k == 0)
            pintados.add(o)
        mesa.principal = False
    elif tema == "retrato":
        alto_r = alto * rng.uniform(0.75, 0.95)
        colocar("retrato", cx, alto + alto * rng.uniform(0.0, 0.08), alto_r, principal=True)
        pintados.add("persona")
        if "flor" in e:
            t, x = _otro_tercio(rng, foco, ancho, usados)
            colocar("flor", x, alto, alto * rng.uniform(0.25, 0.35))
            pintados.add("flor")
    else:
        prioridad = {
            "paisaje": ("arbol", "casa", "persona", "animal", "montana", "granja", "flor", "pajaro"),
            "marina": ("barco", "muelle", "pajaro", "casa", "persona"),
            "edificio": ("torre", "granja", "casa", "pueblo", "arbol", "persona"),
            "flora": ("flor", "cultivo", "seta", "arbol"),
            "fauna": ("animal", "pajaro", "pez", "arbol", "flor"),
        }[tema]
        cand = [t for t in prioridad if t in e]
        primero = True
        for t in cand:
            if primero:
                x, tercio = cx, foco
            else:
                tercio, x = _otro_tercio(rng, foco, ancho, usados)
                usados.append(tercio)
            escala = 1.0 if primero else rng.uniform(0.45, 0.65)
            if t == "montana":
                primero = False   # la montaña ya está centrada en el foco por el perfil
                continue
            if t == "arbol":
                tipo = "frutal" if (tema == "flora" or rng.random() < 0.3) else "arbol"
                if tema == "marina" or (estacion == "verano" and rng.random() < 0.1):
                    tipo = "arbol"
                colocar(tipo, x, base_suelo(0.6, 1.05) if hay_cielo else alto, alto * rng.uniform(0.75, 1.0) * escala, primero)
            elif t in ("casa", "granja", "torre", "pueblo"):
                tipo = "casa" if t == "pueblo" else t
                alt = alto * (rng.uniform(0.65, 0.9) if t == "torre" else rng.uniform(0.5, 0.75)) * escala
                base = base_suelo(0.35, 0.8) if hay_cielo else alto
                s = colocar(tipo, x, base, alt, primero)
                if t == "pueblo":
                    for d in (-1, 1):
                        colocar("casa", s.cx + d * (s.x1 - s.x0) * rng.uniform(0.8, 1.0), base - alt * 0.1, alt * 0.7)
                    pintados.add("casa")
                if t in ("casa", "pueblo"):
                    pintados.update(("tejado",) if "tejado" in e else ())
                    pintados.update(("ventana",) if "ventana" in e else ())
            elif t == "persona":
                colocar("persona", x, base_suelo(0.7, 1.05), alto * rng.uniform(0.55, 0.8) * escala, primero)
            elif t == "animal":
                v_alto = alto * (rng.uniform(0.5, 0.7) if tema == "fauna" else rng.uniform(0.35, 0.5)) * escala
                colocar("animal", x, base_suelo(0.6, 1.0), v_alto, primero)
            elif t == "pajaro":
                if tema == "fauna" and primero:
                    colocar("pajaro", x, base_suelo(0.7, 1.0), alto * rng.uniform(0.5, 0.7), True)
                else:
                    y = y_h * rng.uniform(0.3, 0.7) if hay_cielo else alto * 0.4
                    colocar("pajaro", x, y, alto * rng.uniform(0.12, 0.18), primero)
            elif t == "pez":
                colocar("pez", x, alto * rng.uniform(0.75, 0.9), alto * rng.uniform(0.55, 0.75) * escala, primero)
            elif t == "barco":
                agua_y0, agua_y1 = (y_h if y_h is not None else 0), next((b[0] for b in m.bandas if b[2] == ARENA), alto)
                base = agua_y0 + (agua_y1 - agua_y0) * rng.uniform(0.35, 0.8)
                ancho_b = ancho * rng.uniform(0.55, 0.8) * escala
                colocar("barco", x, base, ancho_b / POR_TIPO["barco"][0].aspecto, primero)
            elif t == "muelle":
                lado = -1 if (foco == "izquierda" or (foco == "centro" and rng.random() < 0.5)) else 1
                y0 = (y_h if y_h is not None else 0) + suelo_h * rng.uniform(0.3, 0.55)
                largo = ancho * rng.uniform(0.45, 0.6)
                x0, x1 = (0.0, largo) if lado < 0 else (ancho - largo, float(ancho))
                if foco == "centro":
                    x0, x1 = ancho / 2 - largo / 2, ancho / 2 + largo / 2
                m.sujetos.append(Sujeto("muelle", POR_TIPO["muelle"][0], x0, y0, x1, min(alto, y0 + suelo_h * 0.3) + 0.0,
                                        False, primero))
            elif t in ("flor", "cultivo", "seta"):
                if tema == "flora" and primero:
                    colocar(t, x, alto, alto * rng.uniform(0.65, 0.9), True)
                    for _ in range(int(rng.integers(0, 3))):
                        tercio2, x2 = _otro_tercio(rng, foco, ancho, [])
                        colocar(t, x2, alto + alto * 0.05, alto * rng.uniform(0.25, 0.4))
                else:
                    for _ in range(int(rng.integers(2, 5))):
                        colocar(t, rng.uniform(0, ancho), alto + alto * 0.02, alto * rng.uniform(0.12, 0.2))
            pintados.add(t)
            primero = False
        if not any(s.principal for s in m.sujetos) and m.sujetos:
            m.sujetos[0].principal = True
    if "tejado" in e and any(s.tipo in ("casa", "granja") for s in m.sujetos):
        pintados.add("tejado")
    if "ventana" in e and any(s.tipo in ("casa", "granja", "torre") for s in m.sujetos):
        pintados.add("ventana")
    # Orden de dibujo: de lejos a cerca (base más alta primero); los objetos de bodegón, sobre la mesa.
    m.sujetos.sort(key=lambda s: (s.tipo not in ("mesa",), s.y1))
    m.elementos = [x for x in elem if x in pintados]
    return m


# --------------------------------------------------------------------------- pintado plano

def _disco(alto: int, ancho: int, cx: float, cy: float, rx: float, ry: float | None = None) -> np.ndarray:
    ry = rx if ry is None else ry
    yy, xx = np.mgrid[0:alto, 0:ancho]
    return ((xx + 0.5 - cx) / max(rx, 1e-6)) ** 2 + ((yy + 0.5 - cy) / max(ry, 1e-6)) ** 2 <= 1.0


def mascara_nube(alto: int, ancho: int, nube: tuple[float, float, float, float, str]) -> np.ndarray:
    cx, cy, sw, sh = nube[:4]
    m = _disco(alto, ancho, cx, cy, sw, sh)
    m |= _disco(alto, ancho, cx - sw * 0.45, cy + sh * 0.3, sw * 0.6, sh * 0.8)
    m |= _disco(alto, ancho, cx + sw * 0.4, cy + sh * 0.25, sw * 0.55, sh * 0.75)
    return m


def mascara_camino(alto: int, ancho: int, y_h: int, camino: tuple[float, float, float]) -> np.ndarray:
    izq, der, arriba = camino
    yy, xx = np.mgrid[0:alto, 0:ancho]
    # Empieza un poco por debajo del horizonte con un ancho mínimo: un camino, no un pico.
    t = np.clip((yy + 0.5 - y_h) / max(1, alto - y_h), 0, 1)
    semi_min = (der - izq) * 0.15
    xi = arriba - semi_min + (izq - arriba + semi_min) * t
    xd = arriba + semi_min + (der - arriba - semi_min) * t
    return (yy >= y_h + (alto - y_h) * 0.15) & (xx + 0.5 >= xi) & (xx + 0.5 <= xd)


def pintar_maqueta(m: Maqueta) -> np.ndarray:
    """Maqueta → ``(alto, ancho)`` tokens planos (un token por capa; 33 donde no se sabe)."""
    H, W, mo = m.alto, m.ancho, m.momento
    t = np.full((H, W), TOKEN_MASCARA, dtype=np.int64)
    if m.abstracto:
        return t
    if m.y_horizonte is not None:
        cortes = list(m.cortes_cielo) + [m.y_horizonte]
        for nombre, a, b in zip(m.cielo, cortes[:-1], cortes[1:]):
            t[max(0, a):max(0, b)] = token(nombre)
        for x, y, c in m.estrellas:
            t[y, x] = token(c)
        for tipo, cx, cy, r, c in m.astros:
            t[_disco(H, W, cx, cy, r) & (np.arange(H)[:, None] < m.y_horizonte)] = token(c)
        for n in m.nubes:
            t[mascara_nube(H, W, n) & (np.arange(H)[:, None] < m.y_horizonte)] = token(n[4])
        if m.perfil is not None:
            yy = np.arange(H)[:, None]
            t[(yy + 0.5 >= m.perfil[None, :]) & (yy < m.y_horizonte)] = token(m.color_lejos, mo)
        for y0, y1, c in m.bandas:
            t[y0:y1] = token(c, mo)
        if m.camino is not None:
            t[mascara_camino(H, W, m.y_horizonte, m.camino)] = token(CAMINO.get(m.estacion, CAMINO_DEFECTO), mo)
        if m.valla is not None:
            t[m.valla] = token(VALLA, mo)
    else:
        t[:] = token(m.color_fondo, None if m.fondo == "pared" else mo)
    luz = None if m.fondo == "pared" else mo     # interiores: sin luz del momento
    for s in m.sujetos:
        _pintar_sujeto_plano(t, s, luz)
    return t


def _pintar_sujeto_plano(t: np.ndarray, s: Sujeto, momento: str | None) -> None:
    H, W = t.shape
    yy, xx = np.mgrid[0:H, 0:W]
    dentro = (xx + 0.5 >= s.x0) & (xx + 0.5 < s.x1) & (yy + 0.5 >= s.y0) & (yy + 0.5 < s.y1)
    corte = s.y0 + (s.y1 - s.y0) * s.variante.corte
    sup = dentro & (yy + 0.5 < corte)
    inf = dentro & (yy + 0.5 >= corte)
    if s.tipo in ("arbol", "frutal"):
        cy = (s.y0 + corte) / 2
        sup = _disco(H, W, s.cx, cy, (s.x1 - s.x0) / 2, (corte - s.y0) / 2 + 0.3)
        semi = max(0.5, (s.x1 - s.x0) * 0.12)
        inf = inf & (np.abs(xx + 0.5 - s.cx) <= semi)
    elif s.tipo in ("flor", "fruta", "seta", "pajaro", "pez", "animal"):
        elipse = _disco(H, W, s.cx, (s.y0 + s.y1) / 2, (s.x1 - s.x0) / 2, (s.y1 - s.y0) / 2)
        sup &= elipse
        inf &= elipse
    elif s.tipo == "muelle":
        inf = np.zeros_like(inf)   # pilotes finos: el agua manda en la moda
    t[sup] = token(s.variante.sup, momento)
    t[inf] = token(s.variante.inf, momento)


def moda_4x4(tokens: np.ndarray) -> np.ndarray:
    """Rejilla ÷4 por moda de cada bloque 4×4 (empates al token menor); igual que ``dataset.boceto_de``."""
    alto, ancho = tokens.shape
    b = tokens.reshape(alto // 4, 4, ancho // 4, 4).transpose(0, 2, 1, 3).reshape(alto // 4, ancho // 4, 16)
    cuentas = np.zeros((alto // 4, ancho // 4, TOKEN_MASCARA + 1), dtype=np.int64)
    ii, jj = np.indices((alto // 4, ancho // 4))
    for k in range(16):
        np.add.at(cuentas, (ii, jj, b[..., k]), 1)
    return cuentas.argmax(-1).astype(np.int64)


def componer_boceto(ficha: dict, formato: str, semilla: int) -> np.ndarray:
    """Boceto ``(H/4, W/4)`` int64 de tokens (0..31 colores, 33 = libre) desde la ficha.

    Determinista para ``(ficha, formato, semilla)``; usa la misma maqueta que los dioramas de
    entrenamiento, así que con la semilla de un diorama reproduce su composición.
    """
    return moda_4x4(pintar_maqueta(maquetar(ficha, formato, semilla)))


__all__ = ["CATALOGO", "Maqueta", "Sujeto", "V", "componer_boceto", "maquetar", "moda_4x4", "pintar_maqueta",
           "tema_de", "token", "tinte_rgb", "HORIZONTES", "TEMAS", "N_COLORES"]
