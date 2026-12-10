"""Decisión y autocrítica acotada de obras visuales en el taller (CP-402, GSS §6.1, ADS §7)."""

from __future__ import annotations

import base64
import json
from collections.abc import Callable, Sequence
from typing import Any

from mente.idioma import idioma_actual, para_pulso, t
from mente.ensamblador import PromptEnsamblado, construir_prefijo_sistema
from mente.modelos import ErrorModeloError, ModeloMente, PresupuestoTokensAgotadoError
from mente.obras_texto import MAX_INTENTOS_AUTOCRITICA, tiene_anclaje_en_escena
from taller.generador import GeneradorImagen, ResultadoTaller, fabricar_obra_visual, hay_minimodelo
from taller.minimodelos.ficha import normalizar as normalizar_ficha
from taller.minimodelos.traductor import (
    ESQUEMA_FICHA,
    contexto_pulso,
    ficha_por_diccionario,
    prompt_ficha,
    texto_de_decision,
)

FORMATOS_VISUALES: frozenset[str] = frozenset({"boceto", "cuadro_pequeno", "cuadro_mediano"})

ESQUEMA_AUTOCRITICA_VISUAL: dict[str, Any] = {
    "$schema": "https://json-schema.org/draft/2020-12/schema",
    "title": "Autocrítica visual de obra del taller",
    "type": "object",
    "properties": {
        "aceptada": {"type": "boolean"},
        "nota": {"type": "string", "minLength": 1},
    },
    "required": ["aceptada", "nota"],
    "additionalProperties": False,
}


def _nombres_jugadores_desde_pulso(pulso: dict[str, Any]) -> list[str]:
    nombres: list[str] = []
    hechos = pulso.get("hechos") or {}
    for ent in hechos.get("cerca") or []:
        if isinstance(ent, dict) and isinstance(ent.get("nombre"), str) and ent["nombre"].strip():
            nombres.append(ent["nombre"].strip())
    return nombres


def _parsear_critica(bruto: dict[str, Any] | str) -> dict[str, Any]:
    if isinstance(bruto, dict):
        return bruto
    if isinstance(bruto, str):
        try:
            datos = json.loads(bruto)
            return datos if isinstance(datos, dict) else {}
        except json.JSONDecodeError:
            return {}
    return {}


def _prompt_autocritica_visual(
    voz: str,
    pulso: dict[str, Any],
    decision: dict[str, Any],
    resultado_taller: ResultadoTaller,
    intento: int,
) -> PromptEnsamblado:
    idioma_interior = pulso.get("idioma_interior") or idioma_actual()
    with para_pulso(idioma_interior):
        sprite_b64 = base64.b64encode(resultado_taller.png_bytes).decode("ascii")
        sw, sh = resultado_taller.sprite.size
        colores = ", ".join(resultado_taller.metadatos.get("paleta_usada") or ())
        lineas = [
            t("Escena de origen: {valor}").format(valor=pulso.get('escena', '')),
            t("Obra ({formato}, intento {intento}): «{titulo}»").format(formato=resultado_taller.formato, intento=intento, titulo=decision.get('titulo', '')),
            t("Tema: {tema} · Composición: {composicion} · Paleta: {paleta}").format(tema=decision.get('tema', ''), composicion=decision.get('composicion', ''), paleta=decision.get('paleta', '')),
            t("Sprite generado: {ancho}x{alto} px por `{generador}` (colores: {colores})").format(ancho=sw, alto=sh, generador=resultado_taller.generador_usado, colores=colores or t('paleta vanilla')),
            f"Imagen PNG base64: {sprite_b64}",
            "",
            t("Evalúa con ojo crítico si el cuadro responde a la escena y merece colgarse en la partida:"),
            "Devuelve JSON `{ \"aceptada\": bool, \"nota\": \"...\" }`.",
        ]
        return PromptEnsamblado(sistema=construir_prefijo_sistema(voz, idioma_interior), usuario="\n".join(lineas))


def obtener_ficha_visual(
    pulso: dict[str, Any],
    voz: str,
    decision: dict[str, Any],
    formato: str,
    modelo: ModeloMente,
    *,
    instrucciones: Sequence[str] = (),
    puede_llamar: Callable[[], bool] | None = None,
    al_llamar_modelo: Callable[[PromptEnsamblado, dict[str, Any] | str], None] | None = None,
) -> tuple[dict[str, Any], int]:
    """Ficha visual cerrada de la obra (receta §10): llamada aparte con respaldo de diccionario.

    Devuelve ``(ficha, llamadas_extra)``. Sin presupuesto, con error del modelo o JSON inválido,
    se usa el diccionario de palabras clave y, en último término, estación y hora del pulso.
    """
    estacion, momento = contexto_pulso(pulso)
    respaldo = ficha_por_diccionario(
        " ".join([texto_de_decision(decision), *instrucciones]), estacion=estacion, momento=momento, formato=formato
    )
    if puede_llamar is not None and not puede_llamar():
        return respaldo, 0

    idioma_interior = pulso.get("idioma_interior") or idioma_actual()
    with para_pulso(idioma_interior):
        prompt = PromptEnsamblado(
            sistema=construir_prefijo_sistema(voz, idioma_interior),
            usuario=prompt_ficha(decision, list(instrucciones), idioma=idioma_interior, traducir=t),
        )
    try:
        bruto = modelo.generar(prompt, ESQUEMA_FICHA)
    except (PresupuestoTokensAgotadoError, ErrorModeloError):
        return respaldo, 0
    if al_llamar_modelo is not None:
        al_llamar_modelo(prompt, bruto)
    datos = _parsear_critica(bruto)
    ficha = normalizar_ficha(datos) if datos else {}
    # Una ficha sin ningún campo reconocible no sirve: manda el diccionario.
    if not any(ficha.get(c) for c in ("tema", "elementos", "colores")):
        return respaldo, 1
    for campo in ("momento", "estacion"):
        if not ficha.get(campo):
            ficha[campo] = respaldo.get(campo)
    ficha["formato"] = formato
    return ficha, 1


def elaborar_obra_visual(
    pulso: dict[str, Any],
    voz: str,
    obra_propuesta: dict[str, Any],
    modelo: ModeloMente,
    *,
    generadores: Sequence[GeneradorImagen] | None = None,
    recuerdos: list[Any] | None = None,
    max_intentos: int = MAX_INTENTOS_AUTOCRITICA,
    puede_llamar: Callable[[], bool] | None = None,
    al_llamar_modelo: Callable[[PromptEnsamblado, dict[str, Any] | str], None] | None = None,
) -> tuple[dict[str, Any], ResultadoTaller | None, int]:
    """Ejecuta generación + autocrítica visual acotada a 2 intentos como máximo (CP-402)."""
    formato = str(obra_propuesta.get("formato") or "")
    decision = dict(obra_propuesta.get("decision") or {})
    limite = max(1, min(int(max_intentos), MAX_INTENTOS_AUTOCRITICA))

    texto_decision = " ".join(
        str(decision.get(k) or "") for k in ("titulo", "tema", "composicion", "paleta", "nota")
    )
    if not tiene_anclaje_en_escena(pulso, decision, texto_decision, recuerdos=recuerdos):
        return {
            "formato": formato,
            "decision": {
                **decision,
                "nota": t("la decisión no cita ningún elemento concreto de la escena o memoria"),
            },
            "estado": "descartada",
            "intentos": 0,
        }, None, 0

    nombres_jugadores = _nombres_jugadores_desde_pulso(pulso)
    llamadas_extra = 0
    ultima_nota = str(decision.get("nota") or "").strip() or t("pendiente de revisión visual")
    intentos_realizados = 0
    ultimo_resultado: ResultadoTaller | None = None

    # Ficha visual para el minimodelo (receta §10). Solo vive en la mente y el taller: la
    # ``decision`` que vuelve al motor no la lleva (``decisionObra`` es cerrado).
    decision_taller = decision
    ficha_visual: dict[str, Any] | None = None
    if hay_minimodelo(generadores):
        taller = (pulso.get("hechos") or {}).get("obra_en_taller") or {}
        instrucciones = [str(i) for i in (taller.get("instrucciones_visuales") or []) if str(i).strip()]
        ficha_visual, extra = obtener_ficha_visual(
            pulso, voz, decision, formato, modelo,
            instrucciones=instrucciones,
            puede_llamar=puede_llamar,
            al_llamar_modelo=al_llamar_modelo,
        )
        llamadas_extra += extra
        decision_taller = {**decision, "ficha_visual": ficha_visual}

    for intento in range(1, limite + 1):
        resultado_taller = fabricar_obra_visual(
            decision_taller,
            formato,
            generadores=generadores,
            semilla=intento,
            nombres_jugadores=nombres_jugadores,
        )
        ultimo_resultado = resultado_taller
        if ficha_visual:
            resultado_taller.metadatos["ficha_visual"] = ficha_visual

        if resultado_taller.como_boceto:
            return {
                "formato": "boceto",
                "decision": {
                    **decision,
                    "nota": t("{nota} (quedó como boceto al no responder el taller)").format(nota=ultima_nota),
                },
                "estado": "en_curso",
                "intentos": intento,
                **({"ficha_visual": ficha_visual} if ficha_visual else {}),
            }, resultado_taller, llamadas_extra

        if puede_llamar is not None and not puede_llamar():
            break

        prompt_critica = _prompt_autocritica_visual(voz, pulso, decision, resultado_taller, intento)
        try:
            bruto_critica = modelo.generar(prompt_critica, ESQUEMA_AUTOCRITICA_VISUAL)
        except (PresupuestoTokensAgotadoError, ErrorModeloError):
            break

        llamadas_extra += 1
        if al_llamar_modelo is not None:
            al_llamar_modelo(prompt_critica, bruto_critica)

        intentos_realizados = intento
        critica = _parsear_critica(bruto_critica)
        aceptada = bool(critica.get("aceptada"))
        nota = str(critica.get("nota") or "").strip() or ultima_nota
        ultima_nota = nota

        if aceptada:
            return {
                "formato": resultado_taller.formato,
                "decision": {**decision, "nota": nota},
                "estado": "en_curso",
                "intentos": intento,
                **({"ficha_visual": ficha_visual} if ficha_visual else {}),
            }, resultado_taller, llamadas_extra

    return {
        "formato": formato,
        "decision": {**decision, "nota": ultima_nota},
        "estado": "descartada",
        "intentos": min(limite, max(1, intentos_realizados)),
    }, ultimo_resultado, llamadas_extra
