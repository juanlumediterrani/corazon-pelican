"""Sesiones del proceso de obra literaria (ADR-0009): borrador por partes, revisión con cambios concretos y cierre (P-13, CP-410, CP-415)."""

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
    "title": "Texto de obra",
    "type": "object",
    "properties": {
        "texto": {"type": "string", "minLength": 1},
    },
    "required": ["texto"],
    "additionalProperties": False,
}

ESQUEMA_SESION_BORRADOR: dict[str, Any] = {
    "$schema": "https://json-schema.org/draft/2020-12/schema",
    "title": "Sesión de borrador de obra en texto",
    "type": "object",
    "properties": {
        "texto": {"type": "string", "minLength": 1},
        "nota_proxima_sesion": {"type": "string", "minLength": 1},
    },
    "required": ["texto"],
    "additionalProperties": False,
}

ESQUEMA_CRITICA_REVISION: dict[str, Any] = {
    "$schema": "https://json-schema.org/draft/2020-12/schema",
    "title": "Crítica de revisión de obra en texto",
    "type": "object",
    "properties": {
        "cambios": {"type": "array", "maxItems": 8, "items": {"type": "string", "minLength": 1}},
        "valoracion": {"type": "string", "minLength": 1},
    },
    "required": ["cambios"],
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

    for semilla in hechos.get("cuaderno") or []:
        if isinstance(semilla, dict) and isinstance(semilla.get("texto"), str):
            fragmentos.append(semilla["texto"])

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


def _taller(pulso: dict[str, Any], obra_id: str) -> dict[str, Any]:
    taller = (pulso.get("hechos") or {}).get("obra_en_taller")
    if isinstance(taller, dict) and (not obra_id or taller.get("id") == obra_id):
        return taller
    return {}


def _semillas(pulso: dict[str, Any]) -> list[str]:
    return [
        str(s.get("texto"))
        for s in ((pulso.get("hechos") or {}).get("cuaderno") or [])
        if isinstance(s, dict) and str(s.get("texto") or "").strip()
    ]


def _lineas_plan(plan: list[Any]) -> list[str]:
    return [
        f"- `{p.get('id')}` [{p.get('estado', 'pendiente')}] — {p.get('intencion', '')}"
        for p in plan
        if isinstance(p, dict)
    ]


def _prompt_sesion_borrador(
    voz: str,
    pulso: dict[str, Any],
    obra: dict[str, Any],
    taller: dict[str, Any],
    critica_previa: str | None,
) -> PromptEnsamblado:
    idioma_interior = pulso.get("idioma_interior") or idioma_actual()
    decision = obra.get("decision") or {}
    plan = obra.get("plan") if obra.get("accion") == "abrir" else taller.get("plan")
    parte = str(obra.get("parte") or "") or next(
        (str(p.get("id")) for p in (plan or []) if isinstance(p, dict) and p.get("estado", "pendiente") == "pendiente"),
        "",
    )
    texto_actual = str(taller.get("texto") or "").strip()
    lineas = [
        t("Escena actual: {valor}").format(valor=pulso.get("escena", "")),
        t("Obra ({formato}): «{titulo}» — tema: {tema}").format(
            formato=obra.get("formato", ""), titulo=decision.get("titulo", ""), tema=decision.get("tema", "")
        ),
        t("Composición: {valor}").format(valor=decision.get("composicion", "")),
        t("Tono/paleta: {valor}").format(valor=decision.get("paleta", "")),
        t("Plan de la obra:"),
        *_lineas_plan(plan or []),
        t("Parte de hoy: {valor}").format(valor=parte or "-"),
    ]
    semillas = _semillas(pulso)
    if semillas:
        lineas.append(t("Semillas de tu cuaderno:"))
        lineas.extend(f"- {s}" for s in semillas)
    nota_previa = str(taller.get("nota_proxima_sesion") or "").strip()
    if nota_previa:
        lineas.append(t("Lo que te dejaste anotado la última vez: {valor}").format(valor=nota_previa))
    if texto_actual:
        lineas.extend([t("Texto que llevas escrito:"), texto_actual])
    if critica_previa:
        lineas.append(t("Autocrítica anterior a corregir: {valor}").format(valor=critica_previa))
    lineas.append(
        t("Escribe solo la parte de hoy, sin precipitar el final, y devuelve el texto completo de la obra tal como queda "
          "(lo anterior intacto salvo retoques mínimos más la parte nueva). Deja una nota breve para tu próxima sesión. "
          "Responde exclusivamente con JSON `{ \"texto\": \"...\", \"nota_proxima_sesion\": \"...\" }`.")
    )
    return PromptEnsamblado(sistema=construir_prefijo_sistema(voz, idioma_interior), usuario="\n".join(lineas))


def _prompt_critica_revision(
    voz: str,
    pulso: dict[str, Any],
    obra: dict[str, Any],
    taller: dict[str, Any],
    texto: str,
) -> PromptEnsamblado:
    idioma_interior = pulso.get("idioma_interior") or idioma_actual()
    decision = obra.get("decision") or {}
    lineas = [
        t("Obra ({formato}): «{titulo}» — tema: {tema}").format(
            formato=obra.get("formato", ""), titulo=decision.get("titulo", ""), tema=decision.get("tema", "")
        ),
        t("Plan de la obra:"),
        *_lineas_plan(taller.get("plan") or []),
        t("Vuelves al texto tras dejarlo reposar. Revisión {n} de {max}.").format(
            n=int(taller.get("revisiones") or 0) + 1, max=int(taller.get("max_revisiones") or 3)
        ),
        t("Texto actual:"),
        texto,
        "",
        t("Lee con ojos de editor exigente y con tu voz:"),
        t("1. ¿La imagen central es concreta y nace de algo vivido, no de una abstracción?"),
        t("2. ¿Cada parte cumple su intención del plan y avanza respecto a la anterior?"),
        t("3. ¿Sobra alguna palabra, verso o frase? ¿Hay repeticiones o explicaciones innecesarias?"),
        t("4. ¿El cierre sugiere en lugar de explicar?"),
        t("Enumera solo cambios concretos y aplicables (qué parte, qué cambias y por qué). Si la obra ya está lista, "
          "devuelve `cambios` vacío. Responde con JSON `{ \"cambios\": [\"...\"], \"valoracion\": \"...\" }`."),
    ]
    return PromptEnsamblado(sistema=construir_prefijo_sistema(voz, idioma_interior), usuario="\n".join(lineas))


def _prompt_aplicar_revision(
    voz: str,
    pulso: dict[str, Any],
    obra: dict[str, Any],
    texto: str,
    cambios: list[str],
) -> PromptEnsamblado:
    idioma_interior = pulso.get("idioma_interior") or idioma_actual()
    decision = obra.get("decision") or {}
    lineas = [
        t("Obra ({formato}): «{titulo}» — tema: {tema}").format(
            formato=obra.get("formato", ""), titulo=decision.get("titulo", ""), tema=decision.get("tema", "")
        ),
        t("Texto actual:"),
        texto,
        "",
        t("Cambios decididos en tu revisión:"),
        *(f"- {c}" for c in cambios),
        t("Aplica exactamente esos cambios y nada más. Responde con JSON `{ \"texto\": \"...\" }` con el texto completo revisado."),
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
) -> tuple[dict[str, Any] | None, int]:
    """Ejecuta una sesión del proceso de obra literaria (ADR-0009).

    - `abrir` / `trabajar`: redacta solo la parte de hoy sobre el texto acumulado y deja nota para la próxima sesión.
    - `revisar`: crítica con rúbrica → lista de cambios → aplicación; sin cambios, la obra pasa a `cerrar`.
    - `cerrar` / `abandonar`: pasan sin llamadas, completando el texto desde el taller si falta.

    Devuelve `(obra, llamadas)`; `obra` es `None` si la sesión no produjo nada válido (la respuesta irá sin obra).
    """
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


def _llamar(
    modelo: ModeloMente,
    prompt: PromptEnsamblado,
    esquema: dict[str, Any],
    puede_llamar: Callable[[], bool] | None,
    al_llamar_modelo: Callable[[PromptEnsamblado, dict[str, Any] | str], None] | None,
) -> dict[str, Any] | None:
    if puede_llamar is not None and not puede_llamar():
        return None
    try:
        bruto = modelo.generar(prompt, esquema)
    except (PresupuestoTokensAgotadoError, ErrorModeloError):
        return None
    if al_llamar_modelo is not None:
        al_llamar_modelo(prompt, bruto)
    return _parsear_objeto(bruto) or {}


def _limpiar(obra: dict[str, Any]) -> dict[str, Any]:
    limpia = {k: v for k, v in obra.items() if k != "estado" and v not in (None, "", [])}
    return limpia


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
) -> tuple[dict[str, Any] | None, int]:
    obra = _limpiar(dict(obra_propuesta))
    accion = str(obra.get("accion") or "")
    obra_id = str(obra.get("obra_id") or "").strip()
    taller = _taller(pulso, obra_id)
    decision = dict(obra.get("decision") or {})
    limite = max(1, min(int(max_intentos), MAX_INTENTOS_AUTOCRITICA))
    llamadas = 0

    if accion in {"cerrar", "abandonar"}:
        if accion == "cerrar" and not str(obra.get("texto") or "").strip() and str(taller.get("texto") or "").strip():
            obra["texto"] = str(taller["texto"]).strip()
        return obra, 0

    if accion in {"abrir", "trabajar"}:
        texto_actual = str(taller.get("texto") or "").strip()
        texto_propuesto = str(obra.get("texto") or "").strip()
        critica: str | None = None
        for intento in range(1, limite + 1):
            if not texto_propuesto:
                datos = _llamar(
                    modelo,
                    _prompt_sesion_borrador(voz, pulso, obra, taller, critica),
                    ESQUEMA_SESION_BORRADOR,
                    puede_llamar,
                    al_llamar_modelo,
                )
                if datos is None:
                    break
                llamadas += 1
                texto_propuesto = str(datos.get("texto") or "").strip()
                nota = str(datos.get("nota_proxima_sesion") or "").strip()
                if nota:
                    obra["nota_proxima_sesion"] = nota
            if not texto_propuesto:
                critica = t("el borrador quedó vacío")
                continue
            if texto_actual and len(texto_propuesto) < len(texto_actual) // 2:
                # El modelo devolvió solo la parte nueva: se acumula sobre lo escrito.
                texto_propuesto = f"{texto_actual}\n\n{texto_propuesto}"
            if accion == "abrir" and not tiene_anclaje_en_escena(pulso, decision, texto_propuesto, recuerdos=recuerdos):
                critica = t("cita al menos un detalle concreto de la escena, tus recuerdos o tu cuaderno")
                texto_propuesto = ""
                continue
            obra["texto"] = texto_propuesto
            obra["intentos"] = min(MAX_INTENTOS_AUTOCRITICA, max(1, intento))
            if accion == "trabajar" and not obra.get("parte"):
                pendiente = next(
                    (p.get("id") for p in taller.get("plan") or [] if isinstance(p, dict) and p.get("estado") == "pendiente"),
                    None,
                ) or next((p.get("id") for p in taller.get("plan") or [] if isinstance(p, dict) and p.get("estado") != "revisada"), None)
                if pendiente:
                    obra["parte"] = pendiente
            return obra, llamadas
        return None, llamadas

    if accion == "revisar":
        texto_base = str(taller.get("texto") or obra.get("texto") or "").strip()
        if not texto_base:
            return None, 0
        cambios_previos = [str(c).strip() for c in obra.get("cambios") or [] if str(c).strip()]
        if cambios_previos and str(obra.get("texto") or "").strip() and int(obra.get("intentos") or 0) > 0:
            return obra, 0

        critica = _llamar(
            modelo,
            _prompt_critica_revision(voz, pulso, obra, taller, texto_base),
            ESQUEMA_CRITICA_REVISION,
            puede_llamar,
            al_llamar_modelo,
        )
        if critica is None:
            return None, llamadas
        llamadas += 1
        cambios = [str(c).strip() for c in critica.get("cambios") or [] if str(c).strip()][:8]
        valoracion = str(critica.get("valoracion") or "").strip()
        if valoracion:
            obra["autocritica"] = valoracion
        if not cambios:
            acciones = (pulso.get("hechos") or {}).get("acciones_obra")
            if isinstance(acciones, list) and "cerrar" not in acciones:
                return None, llamadas
            obra.pop("cambios", None)
            obra.update({"accion": "cerrar", "texto": texto_base, "intentos": 1})
            return obra, llamadas

        aplicado = _llamar(
            modelo,
            _prompt_aplicar_revision(voz, pulso, obra, texto_base, cambios),
            ESQUEMA_BORRADOR_TEXTO,
            puede_llamar,
            al_llamar_modelo,
        )
        if aplicado is None:
            return None, llamadas
        llamadas += 1
        texto_revisado = str(aplicado.get("texto") or "").strip()
        if not texto_revisado or texto_revisado == texto_base:
            return None, llamadas
        obra.update({"cambios": cambios, "texto": texto_revisado, "intentos": 2})
        return obra, llamadas

    return None, llamadas
