"""Ficha visual de vocabulario cerrado (receta §4) y su codificación para el modelo.

La mente traduce la decisión en prosa a esta ficha; el modelo solo ve la ficha. El vocabulario
es parte de la receta: cambiarlo obliga a re-entrenar (``VERSION_VOCABULARIO``).
"""
from __future__ import annotations

from typing import Any

import numpy as np

from taller.paleta import PALETA_VANILLA

from .comun import FORMATOS_ENTRENAMIENTO

VERSION_VOCABULARIO = 1

TEMAS = ("paisaje", "marina", "bodegon", "retrato", "flora", "fauna", "edificio", "abstracto")
ELEMENTOS = (
    "agua", "mar", "lago", "rio", "playa", "muelle", "pasarela", "barco", "puente",
    "arbol", "bosque", "arbusto", "hierba", "campo", "flor", "cultivo", "seta", "hoja",
    "montana", "roca", "cueva", "camino", "valla",
    "cielo", "sol", "luna", "estrellas", "nube", "lluvia", "nieve", "niebla",
    "casa", "tejado", "ventana", "farol", "torre", "granja", "pueblo",
    "persona", "pajaro", "pez", "animal",
    "fruta", "jarron", "mesa", "libro", "vela", "tela",
)
MOMENTOS = ("manana", "mediodia", "atardecer", "noche")
ESTACIONES = ("primavera", "verano", "otono", "invierno")
HORIZONTES = ("alto", "medio", "bajo", "ninguno")
FOCOS = ("izquierda", "centro", "derecha")
COLORES = tuple(c.nombre for c in PALETA_VANILLA)
MAX_ELEMENTOS = 4
MAX_COLORES = 3

# Motivos del tallista: los tres originales más los de las siluetas sintéticas (§5.2).
# Se amplía al generar pares; el índice 0 queda reservado a «desconocido».
MOTIVOS_TALLA_BASE = ("desconocido", "ola", "hoja", "arco")

_CAMPOS_UNICOS = {
    "tema": TEMAS,
    "momento": MOMENTOS,
    "estacion": ESTACIONES,
    "horizonte": HORIZONTES,
    "foco": FOCOS,
}


def esquema_ficha() -> dict[str, Any]:
    """JSON Schema estricto de la ficha (para la llamada de la mente y para validar datos)."""
    return {
        "type": "object",
        "additionalProperties": False,
        "required": ["tema", "elementos", "momento", "estacion", "colores", "horizonte", "foco"],
        "properties": {
            "formato": {"enum": list(FORMATOS_ENTRENAMIENTO)},
            "tema": {"enum": list(TEMAS)},
            "elementos": {"type": "array", "items": {"enum": list(ELEMENTOS)}, "maxItems": MAX_ELEMENTOS, "uniqueItems": True},
            "momento": {"enum": list(MOMENTOS)},
            "estacion": {"enum": list(ESTACIONES)},
            "colores": {"type": "array", "items": {"enum": list(COLORES)}, "maxItems": MAX_COLORES, "uniqueItems": True},
            "horizonte": {"enum": list(HORIZONTES)},
            "foco": {"enum": list(FOCOS)},
        },
    }


def normalizar(ficha: dict[str, Any]) -> dict[str, Any]:
    """Devuelve una ficha válida: descarta valores fuera de vocabulario y rellena por defecto."""
    out: dict[str, Any] = {}
    for campo, vocab in _CAMPOS_UNICOS.items():
        valor = ficha.get(campo)
        out[campo] = valor if valor in vocab else None
    out["elementos"] = [e for e in dict.fromkeys(ficha.get("elementos") or []) if e in ELEMENTOS][:MAX_ELEMENTOS]
    out["colores"] = [c for c in dict.fromkeys(ficha.get("colores") or []) if c in COLORES][:MAX_COLORES]
    if ficha.get("formato") in FORMATOS_ENTRENAMIENTO:
        out["formato"] = ficha["formato"]
    return out


def codificar(ficha: dict[str, Any]) -> dict[str, np.ndarray]:
    """Ficha → índices para el modelo.

    Campos únicos: índice ``1..N`` (0 = «sin dato», que también usa el *dropout* de CFG).
    Multi-etiqueta: vector multi-hot.
    """
    f = normalizar(ficha)
    cod: dict[str, np.ndarray] = {}
    for campo, vocab in _CAMPOS_UNICOS.items():
        cod[campo] = np.array(0 if f[campo] is None else vocab.index(f[campo]) + 1, dtype=np.int64)
    elem = np.zeros(len(ELEMENTOS), dtype=np.float32)
    for e in f["elementos"]:
        elem[ELEMENTOS.index(e)] = 1.0
    col = np.zeros(len(COLORES), dtype=np.float32)
    for c in f["colores"]:
        col[COLORES.index(c)] = 1.0
    cod["elementos"] = elem
    cod["colores"] = col
    cod["formato"] = np.array(FORMATOS_ENTRENAMIENTO.index(f.get("formato", "boceto")), dtype=np.int64)
    return cod


def tamanos_vocabulario() -> dict[str, int]:
    """Tamaño de cada embedding (incluido el 0 de «sin dato» en los campos únicos)."""
    return {
        **{campo: len(vocab) + 1 for campo, vocab in _CAMPOS_UNICOS.items()},
        "elementos": len(ELEMENTOS),
        "colores": len(COLORES),
        "formato": len(FORMATOS_ENTRENAMIENTO),
    }
