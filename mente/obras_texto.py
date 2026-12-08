"""Generación y autocrítica acotada de obras literarias en texto (P-13, CP-410)."""

from __future__ import annotations

import json
import re
import unicodedata
from collections.abc import Callable
from typing import Any

from mente.idioma import idioma_actual, para_pulso, t
from mente.ensamblador import PromptEnsamblado, construir_prefijo_sistema
from mente.modelos import ErrorModeloError, ModeloMente, PresupuestoTokensAgotadoError

FORMATOS_TEXTO: frozenset[str] = frozenset({"poema", "manuscrito", "apunte"})

PRECIOS_FIJOS_OBRA: dict[str, int] = {
    "apunte": 120,
    "boceto": 150,
    "poema": 240,
    "cuadro_pequeno": 300,
    "manuscrito": 420,
    "cuadro_mediano": 450,
}

MAX_INTENTOS_AUTOCRITICA = 2

ESQUEMA_BORRADOR_TEXTO: dict[str, Any] = {
    "$schema": "https://json-schema.org/draft/2020-12/schema",
    "title": "Borrador de obra en texto",
    "type": "object",
    "properties": {
        "texto": {"type": "string", "minLength": 1},
    },
    "required": ["texto"],
    "additionalProperties": False,
}

ESQUEMA_AUTOCRITICA: dict[str, Any] = {
    "$schema": "https://json-schema.org/draft/2020-12/schema",
    "title": "Autocrítica de obra en texto",
    "type": "object",
    "properties": {
        "aceptada": {"type": "boolean"},
        "nota": {"type": "string", "minLength": 1},
        "texto_revisado": {"type": "string", "minLength": 1},
    },
    "required": ["aceptada", "nota"],
    "additionalProperties": False,
}

_STOPWORDS_INGLES = frozenset(
    "a an the of to in on at by for from with without into onto over under about after before "
    "and or but if then than so as is are was were be been being am do does did have has had "
    "it its this that these those there here you your yours i me my we our they them their he him "
    "his she her not no very just still also too only more most some any all each every one "
    "can could will would may might must should what which who whom when where why how while "
    "today now again ever never".split()
)
_STOPWORDS_ANCLA: frozenset[str] = frozenset({
    "algo", "alli", "ahora", "antes", "aqui", "asi", "aun", "aunque", "ayer",
    "cada", "casi", "cerca", "como", "con", "cuando", "del", "desde", "despues",
    "donde", "durante", "ella", "ellos", "entre", "era", "esa", "esas", "ese",
    "esos", "esta", "estas", "este", "esto", "estos", "fue", "fui", "hacia",
    "hasta", "hay", "hoy", "invierno", "las", "lejos", "los", "manana", "mas",
    "mientras", "mis", "muy", "nada", "noche", "nos", "nunca", "otono", "otra",
    "otro", "para", "pero", "poco", "por", "porque", "primavera", "puede",
    "puedo", "pues", "que", "queda", "quien", "quiero", "ser", "sin", "sobre",
    "soleado", "solo", "son", "sus", "tal", "tambien", "tampoco", "tan", "tarde",
    "tengo", "tiempo", "toda", "todo", "todos", "tus", "una", "unas", "uno",
    "unos", "verano", "vez", "voy",
}) | _STOPWORDS_INGLES

_RE_TOKEN = re.compile(r"[a-z]{3,}")


def _normalizar_texto(texto: str) -> str:
    descompuesto = unicodedata.normalize("NFD", texto.lower())
    return "".join(c for c in descompuesto if unicodedata.category(c) != "Mn")


def _tokens_significativos(texto: str) -> set[str]:
    norm = _normalizar_texto(texto)
    tokens: set[str] = set()
    for tok in _RE_TOKEN.findall(norm):
        if tok in _STOPWORDS_ANCLA:
            continue
        tokens.add(tok)
        if len(tok) > 4 and tok.endswith("es"):
            tokens.add(tok[:-2])
        elif len(tok) > 3 and tok.endswith("s"):
            tokens.add(tok[:-1])
    return tokens


def _anclas_desde_pulso(pulso: dict[str, Any], recuerdos: list[Any] | None = None) -> set[str]:
    fragmentos: list[str] = []
    escena = pulso.get("escena")
    if isinstance(escena, str):
        fragmentos.append(escena)

    for lugar in pulso.get("lugares") or []:
        if isinstance(lugar, dict):
            if isinstance(lugar.get("prosa"), str):
                fragmentos.append(lugar["prosa"])
            if isinstance(lugar.get("id"), str):
                fragmentos.append(lugar["id"].replace("_", " "))

    hechos = pulso.get("hechos") or {}
    for ent in hechos.get("cerca") or []:
        if isinstance(ent, dict) and isinstance(ent.get("nombre"), str):
            fragmentos.append(ent["nombre"])
    for ent in hechos.get("entidades") or []:
        if isinstance(ent, dict) and isinstance(ent.get("prosa"), str):
            fragmentos.append(ent["prosa"])

    huella = pulso.get("huella") or {}
    if isinstance(huella.get("prosa"), str):
        fragmentos.append(huella["prosa"])

    for rec in recuerdos or pulso.get("recuerdos") or []:
        if isinstance(rec, str):
            fragmentos.append(rec)
        elif isinstance(rec, dict):
            for clave in ("texto", "prosa"):
                if isinstance(rec.get(clave), str):
                    fragmentos.append(rec[clave])

    anclas: set[str] = set()
    for frag in fragmentos:
        anclas.update(_tokens_significativos(frag))
    return anclas


def tiene_anclaje_en_escena(
    pulso: dict[str, Any],
    decision: dict[str, Any],
    texto: str,
    recuerdos: list[Any] | None = None,
) -> bool:
    """Comprueba que la obra cite al menos un elemento real de la escena o memoria."""
    if not str(texto or "").strip():
        return False
    anclas = _anclas_desde_pulso(pulso, recuerdos)
    if not anclas:
        return True

    piezas_obra = [
        str(texto or ""),
        str(decision.get("titulo") or ""),
        str(decision.get("tema") or ""),
        str(decision.get("composicion") or ""),
        str(decision.get("paleta") or ""),
        str(decision.get("nota") or ""),
    ]
    tokens_obra: set[str] = set()
    for pieza in piezas_obra:
        tokens_obra.update(_tokens_significativos(pieza))
    return bool(anclas & tokens_obra)


def _parsear_objeto(bruto: dict[str, Any] | str) -> dict[str, Any] | None:
    if isinstance(bruto, dict):
        return bruto
    if isinstance(bruto, str):
        try:
            datos = json.loads(bruto)
        except json.JSONDecodeError:
            return None
        return datos if isinstance(datos, dict) else None
    return None


def _prompt_redaccion(
    voz: str,
    pulso: dict[str, Any],
    formato: str,
    decision: dict[str, Any],
    critica_previa: str | None,
) -> PromptEnsamblado:
    idioma_interior = pulso.get("idioma_interior") or idioma_actual()
    lineas = [
        t("Escena actual: {valor}").format(valor=pulso.get('escena', '')),
        t("Formato elegido: {valor}").format(valor=formato),
        t("Título: {valor}").format(valor=decision.get('titulo', '')),
        t("Tema: {valor}").format(valor=decision.get('tema', '')),
        t("Composición: {valor}").format(valor=decision.get('composicion', '')),
        t("Tono/paleta: {valor}").format(valor=decision.get('paleta', '')),
    ]
    if critica_previa:
        lineas.append(t("Autocrítica anterior a corregir: {valor}").format(valor=critica_previa))
    lineas.append(
        t("Redacta el texto completo de esta obra manteniendo tu voz, economía verbal y un detalle concreto de la escena. "
          "Responde exclusivamente con JSON `{ \"texto\": \"...\" }`.")
    )
    return PromptEnsamblado(sistema=construir_prefijo_sistema(voz, idioma_interior), usuario="\n".join(lineas))


def _prompt_autocritica(
    voz: str,
    pulso: dict[str, Any],
    formato: str,
    decision: dict[str, Any],
    texto: str,
) -> PromptEnsamblado:
    idioma_interior = pulso.get("idioma_interior") or idioma_actual()
    lineas = [
        t("Escena de origen: {valor}").format(valor=pulso.get('escena', '')),
        t("Obra ({formato}): «{titulo}» — tema: {tema}").format(formato=formato, titulo=decision.get('titulo', ''), tema=decision.get('tema', '')),
        t("Texto redactado:"),
        texto,
        "",
        t("Evalúa con rigor tu propio texto:"),
        t("1. ¿Suena propio de tu voz y oficio sin grandilocuencia vacía?"),
        t("2. ¿Queda anclado a la escena o memoria reales?"),
        t("Devuelve JSON `{ \"aceptada\": bool, \"nota\": \"...\", \"texto_revisado\"?: \"...\" }`."),
    ]
    return PromptEnsamblado(sistema=construir_prefijo_sistema(voz, idioma_interior), usuario="\n".join(lineas))


def elaborar_obra_texto(
    pulso: dict[str, Any],
    voz: str,
    obra_propuesta: dict[str, Any],
    modelo: ModeloMente,
    *,
    recuerdos: list[Any] | None = None,
    max_intentos: int = MAX_INTENTOS_AUTOCRITICA,
    puede_llamar: Callable[[], bool] | None = None,
    al_llamar_modelo: Callable[[PromptEnsamblado, dict[str, Any] | str], None] | None = None,
) -> tuple[dict[str, Any], int]:
    """Ejecuta redacción y autocrítica de obra en texto con tope estricto de 2 intentos."""
    with para_pulso(pulso.get("idioma_interior")):
        return _elaborar_obra_texto_interno(
            pulso,
            voz,
            obra_propuesta,
            modelo,
            recuerdos=recuerdos,
            max_intentos=max_intentos,
            puede_llamar=puede_llamar,
            al_llamar_modelo=al_llamar_modelo,
        )


def _elaborar_obra_texto_interno(
    pulso: dict[str, Any],
    voz: str,
    obra_propuesta: dict[str, Any],
    modelo: ModeloMente,
    *,
    recuerdos: list[Any] | None = None,
    max_intentos: int = MAX_INTENTOS_AUTOCRITICA,
    puede_llamar: Callable[[], bool] | None = None,
    al_llamar_modelo: Callable[[PromptEnsamblado, dict[str, Any] | str], None] | None = None,
) -> tuple[dict[str, Any], int]:
    formato = str(obra_propuesta.get("formato") or "")
    obra_id = str(obra_propuesta.get("obra_id") or "").strip()
    decision = dict(obra_propuesta.get("decision") or {})
    nota_decision_original = str(decision.get("nota") or "").strip()
    limite = max(1, min(int(max_intentos), MAX_INTENTOS_AUTOCRITICA))

    llamadas_extra = 0
    texto_actual = str(obra_propuesta.get("texto") or "").strip()
    critica_previa: str | None = None
    ultima_nota = nota_decision_original or t("borrador pendiente de revisión")
    intentos_realizados = 0

    for intento in range(1, limite + 1):
        if not texto_actual or intento > 1:
            if puede_llamar is not None and not puede_llamar():
                break
            prompt_borrador = _prompt_redaccion(voz, pulso, formato, decision, critica_previa)
            try:
                bruto_borrador = modelo.generar(prompt_borrador, ESQUEMA_BORRADOR_TEXTO)
            except (PresupuestoTokensAgotadoError, ErrorModeloError):
                break
            llamadas_extra += 1
            if al_llamar_modelo is not None:
                al_llamar_modelo(prompt_borrador, bruto_borrador)
            datos_borrador = _parsear_objeto(bruto_borrador) or {}
            texto_actual = str(datos_borrador.get("texto") or "").strip()

        if not texto_actual:
            intentos_realizados = intento
            critica_previa = t("el borrador quedó vacío")
            ultima_nota = critica_previa
            continue

        if puede_llamar is not None and not puede_llamar():
            break

        prompt_critica = _prompt_autocritica(voz, pulso, formato, decision, texto_actual)
        try:
            bruto_critica = modelo.generar(prompt_critica, ESQUEMA_AUTOCRITICA)
        except (PresupuestoTokensAgotadoError, ErrorModeloError):
            break
        llamadas_extra += 1
        if al_llamar_modelo is not None:
            al_llamar_modelo(prompt_critica, bruto_critica)

        intentos_realizados = intento
        critica = _parsear_objeto(bruto_critica) or {}
        aceptada = bool(critica.get("aceptada"))
        nota = str(critica.get("nota") or "").strip() or ultima_nota
        texto_revisado = str(critica.get("texto_revisado") or "").strip()
        texto_candidato = texto_revisado or texto_actual
        ultima_nota = nota

        anclada = tiene_anclaje_en_escena(pulso, decision, texto_candidato, recuerdos=recuerdos)
        if aceptada and texto_candidato and anclada:
            decision_final = {**decision, "nota": nota_decision_original or nota}
            salida: dict[str, Any] = {
                "formato": formato,
                "decision": decision_final,
                "texto": texto_candidato,
                "autocritica": nota,
                "estado": "terminada",
                "intentos": intento,
            }
            if obra_id:
                salida["obra_id"] = obra_id
            return salida, llamadas_extra

        critica_previa = nota if anclada else t("{nota} (cita al menos un detalle concreto de la escena o memoria)").format(nota=nota)
        texto_actual = ""

    if intentos_realizados == 0 and str(obra_propuesta.get("texto") or "").strip():
        intentos_realizados = 1

    decision_descartada = {**decision, "nota": nota_decision_original or ultima_nota}
    salida_descartada: dict[str, Any] = {
        "formato": formato,
        "decision": decision_descartada,
        "autocritica": ultima_nota,
        "estado": "descartada",
        "intentos": min(limite, intentos_realizados),
    }
    if obra_id:
        salida_descartada["obra_id"] = obra_id
    return salida_descartada, llamadas_extra
