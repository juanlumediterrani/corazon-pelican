"""Del texto de la obra a la ficha visual cerrada (receta §4 y §10).

Tres niveles, de más a menos fino: la llamada del modelo de la mente con ``ESQUEMA_FICHA``
(la orquesta ``mente/obras_visuales.py``), el diccionario de palabras clave ES/EN de este
módulo y, en último término, la estación y la hora del pulso. La ficha no entra en el contrato
motor ↔ mente.
"""
from __future__ import annotations

import re
import unicodedata
from collections.abc import Callable
from typing import Any

from . import ficha as _ficha
from .ficha import COLORES, ELEMENTOS, ESTACIONES, FOCOS, HORIZONTES, MOMENTOS, TEMAS, normalizar

ESQUEMA_FICHA: dict[str, Any] = _ficha.esquema_ficha()

DIAS_POR_ESTACION = 28  # Stardew Valley: la partida empieza en primavera, 28 días por estación.


# --- Pulso: hora y estación -------------------------------------------------------------------

def momento_desde_hora(hora_hhmm: int | None) -> str | None:
    """``600..2600`` (HHMM del juego) → momento del vocabulario; ``None`` si no hay hora válida."""
    try:
        h = int(hora_hhmm)  # type: ignore[arg-type]
    except (TypeError, ValueError):
        return None
    if h < 0:
        return None
    if h < 1200 and h >= 600:
        return "manana"
    if 1200 <= h < 1600:
        return "mediodia"
    if 1600 <= h < 2000:
        return "atardecer"
    return "noche"


def estacion_desde_dia(dia: int | None) -> str | None:
    """Día de juego (1 = primer día de primavera) → estación del vocabulario."""
    try:
        d = int(dia)  # type: ignore[arg-type]
    except (TypeError, ValueError):
        return None
    if d < 1:
        return None
    return ESTACIONES[((d - 1) // DIAS_POR_ESTACION) % 4]


def contexto_pulso(pulso: dict[str, Any]) -> tuple[str | None, str | None]:
    """``(estación, momento)`` del pulso. El esquema solo trae ``tiempo_juego`` (día y hora);
    si algún día ``hechos``/``mundo`` traen la estación explícita, se respeta."""
    tiempo = pulso.get("tiempo_juego") or {}
    estacion = None
    for origen in (pulso.get("hechos") or {}, pulso.get("mundo") or {}):
        if isinstance(origen, dict):
            candidata = _sin_acentos(str(origen.get("estacion") or origen.get("season") or "")).strip()
            candidata = {"spring": "primavera", "summer": "verano", "fall": "otono", "autumn": "otono", "winter": "invierno"}.get(candidata, candidata)
            if candidata in ESTACIONES:
                estacion = candidata
                break
    return estacion or estacion_desde_dia(tiempo.get("dia")), momento_desde_hora(tiempo.get("hora"))


# --- Diccionario de palabras clave --------------------------------------------------------------

def _sin_acentos(texto: str) -> str:
    base = unicodedata.normalize("NFD", str(texto or "").lower())
    return "".join(c for c in base if unicodedata.category(c) != "Mn")


def _lemas(palabra: str) -> tuple[str, ...]:
    """Lematización trivial de plurales (ES/EN): la palabra, sin ``s``, sin ``es``, ``ies``→``y``."""
    cand = [palabra]
    if palabra.endswith("ies") and len(palabra) > 4:
        cand.append(palabra[:-3] + "y")
    if palabra.endswith("es") and len(palabra) > 3:
        cand.append(palabra[:-2])
    if palabra.endswith("s") and len(palabra) > 2:
        cand.append(palabra[:-1])
    if palabra.endswith("ces") and len(palabra) > 4:
        cand.append(palabra[:-3] + "z")
    return tuple(cand)


def _tabla(pares: dict[str, str]) -> dict[str, str]:
    out: dict[str, str] = {}
    for valor, palabras in pares.items():
        for p in palabras.split():
            out[p] = valor
    return out


_P_ELEMENTOS = _tabla({
    "agua": "agua water", "mar": "mar sea ocean oceano", "lago": "lago lake estanque pond", "rio": "rio river arroyo stream",
    "playa": "playa beach orilla shore", "muelle": "muelle dock pier", "pasarela": "pasarela boardwalk walkway",
    "barco": "barco boat ship velero barca", "puente": "puente bridge",
    "arbol": "arbol tree roble oak pino pine sauce willow", "bosque": "bosque forest woods", "arbusto": "arbusto bush shrub",
    "hierba": "hierba grass pasto", "campo": "campo field prado meadow", "flor": "flor flower amapola poppy",
    "cultivo": "cultivo crop cosecha harvest huerto", "seta": "seta mushroom hongo", "hoja": "hoja leaf",
    "montana": "montana mountain monte cumbre", "roca": "roca rock piedra stone", "cueva": "cueva cave",
    "camino": "camino path road sendero", "valla": "valla fence cerca",
    "cielo": "cielo sky", "sol": "sol sun", "luna": "luna moon", "estrella": "estrella star",
    "nube": "nube cloud", "lluvia": "lluvia rain llovizna", "nieve": "nieve snow", "niebla": "niebla fog mist bruma",
    "casa": "casa house cabana cabin hogar", "tejado": "tejado roof", "ventana": "ventana window",
    "farol": "farol lantern lamp", "torre": "torre tower", "granja": "granja farm", "pueblo": "pueblo town village",
    "persona": "persona person gente people nina girl nino boy mujer woman hombre man figura figure",
    "pajaro": "pajaro bird gaviota gull", "pez": "pez fish", "animal": "animal gato cat perro dog vaca cow gallina chicken",
    "fruta": "fruta fruit manzana apple pera pear", "jarron": "jarron vase", "mesa": "mesa table",
    "libro": "libro book", "vela": "vela candle", "tela": "tela cloth tapiz",
})
_P_ELEMENTOS["peces"] = "pez"
_P_ELEMENTOS["estrellas"] = "estrellas"  # el vocabulario usa el plural
_P_ELEMENTOS["estrella"] = "estrellas"
_P_ELEMENTOS["star"] = "estrellas"
_P_ELEMENTOS["stars"] = "estrellas"

_P_MOMENTOS = _tabla({
    "manana": "manana amanecer alba morning dawn sunrise madrugada",
    "mediodia": "mediodia noon midday",
    "atardecer": "atardecer tarde ocaso crepusculo sunset dusk evening",
    "noche": "noche night nocturno nocturna midnight medianoche",
})
_P_ESTACIONES = _tabla({
    "primavera": "primavera spring", "verano": "verano summer", "otono": "otono autumn fall",
    "invierno": "invierno winter",
})
_P_TEMAS = _tabla({
    "retrato": "retrato portrait", "bodegon": "bodegon stilllife", "marina": "marina seascape",
    "paisaje": "paisaje landscape", "abstracto": "abstracto abstract",
})
_P_HORIZONTE = {"alto": "alto", "bajo": "bajo", "medio": "medio", "high": "alto", "low": "bajo", "middle": "medio", "mid": "medio"}
_P_FOCO = _tabla({
    "izquierda": "izquierda izquierdo left", "derecha": "derecha derecho right",
    "centro": "centro centrado center centre middle",
})
_P_COLORES = _tabla({
    "gris_niebla": "gris gray grey", "oro_atardecer": "dorado dorada oro gold golden", "azul_lago": "azul blue",
    "verde_hoja": "verde green", "carmin_calido": "rojo roja red carmin", "naranja_sol": "naranja orange",
    "luz_amarilla": "amarillo amarilla yellow", "madera_calida": "marron brown", "blanco_lienzo": "blanco blanca white",
    "negro_tinta": "negro negra black", "ocre_marco": "ocre ochre", "turquesa_reflejo": "turquesa turquoise",
    "ciruela_sombra": "violeta morado purple ciruela", "melocoton_piel": "rosa pink melocoton",
    "arena_lino": "beige arena sand", "terracota": "terracota terracotta",
})

_TEMA_POR_ELEMENTO = (
    ("marina", {"mar", "barco", "muelle", "playa"}),
    ("bodegon", {"fruta", "jarron", "mesa", "libro", "vela", "tela"}),
    ("edificio", {"casa", "tejado", "torre", "granja", "pueblo", "ventana"}),
    ("fauna", {"pajaro", "pez", "animal"}),
    ("flora", {"flor", "hoja", "seta", "arbusto"}),
    ("retrato", {"persona"}),
)


def _busca(tabla: dict[str, str], palabras: list[str]) -> list[str]:
    """Valores de ``tabla`` encontrados, en orden de aparición y sin repetir."""
    vistos: list[str] = []
    for p in palabras:
        for lema in _lemas(p):
            v = tabla.get(lema)
            if v is not None:
                if v not in vistos:
                    vistos.append(v)
                break
    return vistos


def ficha_por_diccionario(
    texto: str,
    *,
    estacion: str | None,
    momento: str | None,
    formato: str,
) -> dict[str, Any]:
    """Ficha a partir de palabras clave ES/EN del texto de la decisión.

    Lo que el texto no dice se rellena con ``estacion``/``momento`` (los del pulso). Sin ninguna
    palabra reconocida queda la ficha mínima: solo estación, momento y formato.
    """
    limpio = _sin_acentos(texto)
    palabras = re.findall(r"[a-z0-9]+", limpio.replace("_", " "))
    plano = " ".join(palabras)

    elementos = [e for e in _busca(_P_ELEMENTOS, palabras) if e in ELEMENTOS][:_ficha.MAX_ELEMENTOS]
    # Colores: nombre exacto de paleta («azul lago») primero, luego palabras de color.
    colores = [c for c in COLORES if c.replace("_", " ") in plano]
    colores += [c for c in _busca(_P_COLORES, palabras) if c not in colores]
    colores = colores[:_ficha.MAX_COLORES]

    mom = (_busca(_P_MOMENTOS, palabras) or [momento])[0]
    est = (_busca(_P_ESTACIONES, palabras) or [estacion])[0]
    tema = (_busca(_P_TEMAS, palabras) or [None])[0]
    if tema is None and elementos:
        conjunto = set(elementos)
        tema = next((nombre for nombre, claves in _TEMA_POR_ELEMENTO if conjunto & claves), "paisaje")
        if tema == "retrato" and len(conjunto) > 1:
            tema = "paisaje"

    horizonte = None
    m = re.search(r"\bhorizont\w*\s+(alto|bajo|medio)\b|\b(high|low|middle|mid)\s+horizon\b", plano)
    if m:
        horizonte = _P_HORIZONTE[m.group(1) or m.group(2)]
    elif "horizonte" in palabras or "horizon" in palabras:
        horizonte = "medio"
    foco = (_busca(_P_FOCO, palabras) or [None])[0]

    return normalizar({
        "tema": tema, "elementos": elementos, "momento": mom, "estacion": est,
        "colores": colores, "horizonte": horizonte, "foco": foco, "formato": formato,
    })


def texto_de_decision(decision: dict[str, Any]) -> str:
    return " ".join(str(decision.get(k) or "") for k in ("titulo", "tema", "composicion", "paleta", "nota"))


# --- Llamada de la mente ------------------------------------------------------------------------

def prompt_ficha(
    decision: dict[str, Any],
    instrucciones: list[str],
    *,
    idioma: str | None = None,
    traducir: Callable[[str], str] | None = None,
) -> str:
    """Prompt corto de la llamada que traduce la decisión en prosa a la ficha cerrada.

    ``traducir`` es el ``t()`` de la mente (el taller no importa la mente); ``idioma`` solo se
    anota para el modelo. Todo el vocabulario va enumerado: el esquema lo impone igualmente.
    """
    tr = traducir or (lambda s: s)
    lineas = [
        tr("Traduce la obra a una ficha visual de vocabulario cerrado. Usa solo los valores permitidos."),
        tr("Título: {valor}").format(valor=decision.get("titulo", "")),
        tr("Tema: {valor}").format(valor=decision.get("tema", "")),
        tr("Composición: {valor}").format(valor=decision.get("composicion", "")),
        tr("Paleta: {valor}").format(valor=decision.get("paleta", "")),
    ]
    if instrucciones:
        lineas.append(tr("Últimas instrucciones de estudio: {valor}").format(valor="; ".join(instrucciones[-4:])))
    lineas += [
        f"tema: {', '.join(TEMAS)}",
        f"elementos (max {_ficha.MAX_ELEMENTOS}): {', '.join(ELEMENTOS)}",
        f"momento: {', '.join(MOMENTOS)}",
        f"estacion: {', '.join(ESTACIONES)}",
        f"colores (max {_ficha.MAX_COLORES}): {', '.join(COLORES)}",
        f"horizonte: {', '.join(HORIZONTES)}",
        f"foco: {', '.join(FOCOS)}",
    ]
    if idioma:
        lineas.append(f"idioma: {idioma}")
    return "\n".join(lineas)
