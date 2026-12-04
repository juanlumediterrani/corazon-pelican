"""Traduce el diálogo ya decidido sin volver a generar su pensamiento ni sus actos."""

from __future__ import annotations

import json
from typing import Any

from mente.ensamblador import PromptEnsamblado
from mente.idioma import nombre, t


def campos_hablados(respuesta: dict[str, Any]) -> list[tuple[dict[str, Any], str]]:
    campos = [(respuesta, "frase")] if respuesta.get("frase") else []
    dialogo = respuesta.get("dialogo")
    if dialogo:
        campos.append((dialogo, "texto"))
        for opcion in dialogo.get("opciones", []):
            campos.extend(((opcion, "texto"), (opcion, "respuesta")))
    return campos


def preparar_traduccion(
    campos: list[tuple[dict[str, Any], str]], idioma: str,
) -> tuple[PromptEnsamblado, dict[str, Any]]:
    regla = t(
        "Traduce cada entrada del diálogo a {idioma} ({codigo}). Mantén el orden, la persona que habla, "
        "el sentido, el tono y los nombres propios. Devuelve cada traducción en el mismo índice de `textos`."
    ).format(idioma=nombre(idioma), codigo=idioma)
    prompt = PromptEnsamblado(
        sistema=regla,
        usuario=json.dumps([objeto[clave] for objeto, clave in campos], ensure_ascii=False),
    )
    esquema = {
        "type": "object",
        "properties": {"textos": {
            "type": "array",
            "minItems": len(campos),
            "maxItems": len(campos),
            "items": {"type": "string", "minLength": 1},
        }},
        "required": ["textos"],
        "additionalProperties": False,
    }
    return prompt, esquema
