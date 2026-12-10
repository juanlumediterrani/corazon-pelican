"""Generador enchufable de imágenes para el taller de obras visuales (CP-401, P-3, ADS §7).

Convierte una ``decision`` de obra (prosa) en un sprite PNG cuantizado a ``PALETA_VANILLA``
siguiendo una cadena ordenada de generadores con respaldos deterministas y seguros:

    Generador principal (API / Space) ─▶ Respaldo SVG validado ─▶ Rejilla local ─▶ boceto
"""

from __future__ import annotations

import hashlib
import io
import json
import os
import re
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from collections.abc import Iterable, Sequence
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Protocol, runtime_checkable

import numpy as np
from PIL import Image

from taller.asset import MetodoReduccion, generar_vista_4x, obtener_formato, procesar_imagen
from taller.paleta import PALETA_VANILLA, indice_de_nombre

MAX_ELEMENTOS_SVG = 128

_ETIQUETAS_SVG_PROHIBIDAS: frozenset[str] = frozenset({
    "script",
    "foreignobject",
    "iframe",
    "object",
    "embed",
    "image",
    "audio",
    "video",
})


class GeneradorError(RuntimeError):
    """Error al generar o validar la imagen bruta de una obra."""


class SvgInvalidoError(GeneradorError):
    """El SVG excede los límites estructurales o contiene elementos no permitidos."""


class GeneradorAgotadoError(GeneradorError):
    """Ningún generador de la cadena pudo producir la imagen; la obra queda como boceto."""


@runtime_checkable
class GeneradorImagen(Protocol):
    """Interfaz común de generadores enchufables del taller."""

    nombre: str

    def generar(
        self,
        prompt: str,
        *,
        formato: str,
        semilla: int,
        decision: dict[str, Any],
    ) -> Image.Image: ...


@dataclass(frozen=True)
class ResultadoTaller:
    """Resultado completo de fabricar el sprite determinista de una obra visual."""

    obra_id: str | None
    formato: str
    como_boceto: bool
    generador_usado: str
    sprite: Image.Image
    vista_4x: Image.Image
    png_bytes: bytes
    sha256: str
    prompt_usado: str
    metadatos: dict[str, Any] = field(default_factory=dict)


def sanitizar_prompt_imagen(texto: str, nombres_jugadores: Iterable[str] = ()) -> str:
    """Elimina cualquier nombre de jugador del prompt enviado al generador de imagen (CP-401)."""
    limpio = str(texto or "").strip()
    for nombre in sorted({n.strip() for n in nombres_jugadores if n and n.strip()}, key=len, reverse=True):
        patron = re.compile(rf"\b{re.escape(nombre)}\b", flags=re.IGNORECASE)
        limpio = patron.sub("alguien del valle", limpio)
    return re.sub(r"\s{2,}", " ", limpio).strip()


def construir_prompt_imagen(
    decision: dict[str, Any],
    formato: str,
    *,
    nombres_jugadores: Iterable[str] = (),
) -> str:
    """Construye un prompt visual pixel-art sin nombres de jugadores a partir de ``decision``."""
    titulo = str(decision.get("titulo") or "").strip()
    tema = str(decision.get("tema") or "").strip()
    composicion = str(decision.get("composicion") or "").strip()
    paleta = str(decision.get("paleta") or "").strip()
    spec = obtener_formato(formato)
    lw, lh = spec.tamano_lienzo(enmarcar=True)

    bruto = (
        f"Pixel art painting ({lw}x{lh}px, Stardew Valley rustic frame style). "
        f"Title: {titulo}. Subject: {tema}. Composition: {composicion}. Palette: {paleta}. "
        "Clean crisp clusters, no text, no watermarks."
    )
    return sanitizar_prompt_imagen(bruto, nombres_jugadores)


def validar_svg_seguro(svg_texto: str, *, max_elementos: int = MAX_ELEMENTOS_SVG) -> ET.Element:
    """Valida que el SVG esté bien formado, sea seguro y no exceda ``max_elementos`` antes de rasterizar."""
    contenido = str(svg_texto or "").strip()
    if not contenido:
        raise SvgInvalidoError("El SVG está vacío.")

    try:
        raiz = ET.fromstring(contenido)
    except ET.ParseError as exc:
        raise SvgInvalidoError(f"SVG mal formado: {exc}") from exc

    tag_raiz = raiz.tag.rsplit("}", 1)[-1].lower()
    if tag_raiz != "svg":
        raise SvgInvalidoError(f"La raíz debe ser <svg>, recibido <{tag_raiz}>.")

    total = 0
    for elem in raiz.iter():
        total += 1
        if total > max_elementos:
            raise SvgInvalidoError(
                f"El SVG excede el máximo de {max_elementos} elementos ({total})."
            )
        etiqueta = elem.tag.rsplit("}", 1)[-1].lower()
        if etiqueta in _ETIQUETAS_SVG_PROHIBIDAS:
            raise SvgInvalidoError(f"Elemento SVG prohibido: <{etiqueta}>.")
        for clave, valor in elem.attrib.items():
            attr = clave.rsplit("}", 1)[-1].lower()
            val_low = str(valor).strip().lower()
            if attr.startswith("on") or "javascript:" in val_low or "http://" in val_low or "https://" in val_low:
                raise SvgInvalidoError(f"Atributo SVG no seguro: {attr}={valor!r}.")

    return raiz


def _png_bytes_deterministas(imagen: Image.Image) -> tuple[bytes, str]:
    buf = io.BytesIO()
    imagen.save(buf, format="PNG", optimize=False, compress_level=9)
    crudo = buf.getvalue()
    return crudo, hashlib.sha256(crudo).hexdigest()


def hash_decision_semilla(decision: dict[str, Any], formato: str, semilla: int) -> str:
    """Calcula un hash estable para la pareja (decisión, formato, semilla)."""
    canon = json.dumps(
        {"decision": decision, "formato": formato, "semilla": int(semilla)},
        sort_keys=True,
        ensure_ascii=False,
        separators=(",", ":"),
    )
    return hashlib.sha256(canon.encode("utf-8")).hexdigest()


def _seleccionar_colores_decision(decision: dict[str, Any]) -> tuple[tuple[int, int, int], tuple[int, int, int], tuple[int, int, int]]:
    texto = " ".join(
        str(decision.get(k) or "") for k in ("titulo", "tema", "composicion", "paleta", "nota")
    ).lower()

    cielo = PALETA_VANILLA[indice_de_nombre("bruma_azulada")].rgb
    medio = PALETA_VANILLA[indice_de_nombre("azul_lago")].rgb
    acento = PALETA_VANILLA[indice_de_nombre("oro_atardecer")].rgb

    if any(w in texto for w in ("noche", "luna", "nocturn", "sombra")):
        cielo = PALETA_VANILLA[indice_de_nombre("pizarra_nocturna")].rgb
        medio = PALETA_VANILLA[indice_de_nombre("azul_profundo")].rgb
    elif any(w in texto for w in ("atardecer", "ocaso", "sol", "otoño", "otono")):
        cielo = PALETA_VANILLA[indice_de_nombre("oro_atardecer")].rgb
        acento = PALETA_VANILLA[indice_de_nombre("terracota")].rgb

    if any(w in texto for w in ("bosque", "sauce", "arbol", "árbol", "hoja", "pino", "prado")):
        medio = PALETA_VANILLA[indice_de_nombre("verde_bosque")].rgb
        acento = PALETA_VANILLA[indice_de_nombre("oliva_sauce")].rgb
    elif any(w in texto for w in ("mar", "lago", "agua", "ola", "rio", "río", "playa")):
        medio = PALETA_VANILLA[indice_de_nombre("azul_lago")].rgb
        acento = PALETA_VANILLA[indice_de_nombre("turquesa_reflejo")].rgb

    return cielo, medio, acento


class GeneradorRejillaLocal:
    """Respaldo local determinista que genera un lienzo pixel-art directo sobre ``PALETA_VANILLA``."""

    nombre = "rejilla_local"

    def generar(
        self,
        prompt: str,
        *,
        formato: str,
        semilla: int,
        decision: dict[str, Any],
    ) -> Image.Image:
        _ = prompt
        spec = obtener_formato(formato)
        lw, lh = spec.tamano_lienzo(enmarcar=True)
        cielo, medio, acento = _seleccionar_colores_decision(decision)
        tinta = PALETA_VANILLA[indice_de_nombre("negro_tinta")].rgb

        rng_seed = int.from_bytes(
            hashlib.sha256(f"{hash_decision_semilla(decision, formato, semilla)}".encode("utf-8")).digest()[:8],
            "big",
        )
        rng = np.random.default_rng(rng_seed)

        lienzo = np.zeros((lh, lw, 4), dtype=np.uint8)
        horizonte = max(2, lh // 2)
        lienzo[:horizonte, :, :3] = cielo
        lienzo[horizonte:, :, :3] = medio
        lienzo[:, :, 3] = 255

        # Franja o reflejo central según tema y semilla.
        cx = int(rng.integers(max(1, lw // 4), max(2, (3 * lw) // 4)))
        cy = max(1, horizonte - 2)
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                ny, nx = cy + dy, cx + dx
                if 0 <= ny < lh and 0 <= nx < lw and (abs(dx) + abs(dy) <= 1):
                    lienzo[ny, nx, :3] = acento

        for x in range(lw):
            if rng.random() < 0.35 and horizonte < lh:
                lienzo[horizonte, x, :3] = acento if (x + int(semilla)) % 2 == 0 else tinta

        return Image.fromarray(lienzo, mode="RGBA")


class GeneradorSvgLocal:
    """Respaldo SVG validado (máx. elementos y atributos seguros) rasterizado vía Inkscape o resvg."""

    nombre = "svg_local"

    def __init__(self, proveedor_svg: Any = None, *, max_elementos: int = MAX_ELEMENTOS_SVG) -> None:
        self.proveedor_svg = proveedor_svg
        self.max_elementos = max_elementos

    def generar(
        self,
        prompt: str,
        *,
        formato: str,
        semilla: int,
        decision: dict[str, Any],
    ) -> Image.Image:
        if self.proveedor_svg is None:
            raise GeneradorError("No hay proveedor SVG configurado.")

        svg_texto = self.proveedor_svg(prompt, formato=formato, semilla=semilla, decision=decision)
        validar_svg_seguro(svg_texto, max_elementos=self.max_elementos)
        spec = obtener_formato(formato)
        lw, lh = spec.tamano_lienzo(enmarcar=True)

        with tempfile.TemporaryDirectory() as tmp:
            ruta_svg = Path(tmp) / "obra.svg"
            ruta_png = Path(tmp) / "obra.png"
            ruta_svg.write_text(svg_texto, encoding="utf-8")

            for cmd in (
                ["resvg", "-w", str(lw), "-h", str(lh), str(ruta_svg), str(ruta_png)],
                ["inkscape", str(ruta_svg), "--export-type=png", f"--export-filename={ruta_png}", f"--export-width={lw}", f"--export-height={lh}"],
            ):
                try:
                    proc = subprocess.run(cmd, capture_output=True, check=False, timeout=15)
                except FileNotFoundError:
                    continue
                if proc.returncode == 0 and ruta_png.is_file():
                    with Image.open(ruta_png) as img:
                        return img.convert("RGBA")

        raise GeneradorError("Ningún rasterizador SVG (resvg/inkscape) pudo renderizar el SVG.")


ENV_RUTA_PINTOR = "CORAZON_MINIMODELO_PINTOR"


def ruta_pesos_pintor() -> Path | None:
    """Ruta del ``.onnx`` del pintor: variable ``CORAZON_MINIMODELO_PINTOR`` o ``<datos>/pintor.onnx``.

    Devuelve ``None`` si no existe el fichero (el minimodelo queda desactivado).
    """
    crudo = os.environ.get(ENV_RUTA_PINTOR, "").strip()
    if crudo:
        ruta = Path(crudo).expanduser()
    else:
        try:
            from taller.minimodelos.comun import dir_datos

            ruta = dir_datos() / "pintor.onnx"
        except Exception:  # noqa: BLE001
            return None
    return ruta if ruta.is_file() else None


def minimodelo_disponible() -> bool:
    """Hay pesos configurados y ``onnxruntime`` (comprobado por ``inferencia.disponible``)."""
    if ruta_pesos_pintor() is None:
        return False
    try:
        from taller.minimodelos import inferencia

        return bool(inferencia.disponible())
    except Exception:  # noqa: BLE001 — sin módulo, sin onnxruntime o cualquier fallo: eslabón saltado
        return False


class GeneradorMinimodelo:
    """Primer eslabón de la cadena: el pintor discreto sobre la paleta vanilla (receta §8).

    Condiciona con la ficha visual (``decision["ficha_visual"]``; si falta la deriva con el
    diccionario de palabras clave) y, por defecto, con el boceto ÷4 que la maqueta de
    ``minimodelos.boceto.componer_boceto`` deduce de esa ficha y de la semilla (pintor v2: sin
    boceto el pintor no compone sujetos). ``usar_boceto=False`` lo desactiva. Devuelve el lienzo
    interior exacto del formato, ya en paleta, de modo que la canalización lo acepte sin reescalar.
    """

    nombre = "minimodelo"

    def __init__(self, ruta_onnx: Path | None = None, *, muestreador: Any = None, usar_boceto: bool = True) -> None:
        self.ruta_onnx = Path(ruta_onnx) if ruta_onnx is not None else None
        self._muestreador = muestreador
        self.usar_boceto = usar_boceto

    def _boceto(self, ficha: dict[str, Any], formato: str, semilla: int) -> np.ndarray | None:
        if not self.usar_boceto:
            return None
        from taller.minimodelos.boceto import componer_boceto
        from taller.minimodelos.comun import TAMANOS_PINTOR

        if formato not in TAMANOS_PINTOR:
            return None
        return componer_boceto(ficha, formato, semilla)

    def _obtener_muestreador(self) -> Any:
        if self._muestreador is None:
            ruta = self.ruta_onnx or ruta_pesos_pintor()
            if ruta is None:
                raise GeneradorError("Sin pesos del minimodelo.")
            from taller.minimodelos.inferencia import MuestreadorOnnx

            meta = ruta.with_suffix(".meta.json")
            self._muestreador = MuestreadorOnnx(ruta, meta if meta.is_file() else None)
        return self._muestreador

    def generar(
        self,
        prompt: str,
        *,
        formato: str,
        semilla: int,
        decision: dict[str, Any],
    ) -> Image.Image:
        _ = prompt
        from taller.minimodelos.comun import tokens_a_rgba
        from taller.minimodelos.traductor import ficha_por_diccionario, texto_de_decision

        ficha = decision.get("ficha_visual")
        if not isinstance(ficha, dict):
            ficha = ficha_por_diccionario(texto_de_decision(decision), estacion=None, momento=None, formato=formato)
        ficha = {**ficha, "formato": formato}

        lw, lh = obtener_formato(formato).tamano_lienzo(enmarcar=True)
        boceto = self._boceto(ficha, formato, int(semilla))
        tokens = np.asarray(self._obtener_muestreador().pintar(ficha, formato, int(semilla), boceto=boceto))
        if tokens.shape != (lh, lw):
            # Otro tamaño de entrenamiento: ajuste exacto por vecino más cercano (sin suavizado).
            filas = (np.arange(lh) * tokens.shape[0]) // lh
            cols = (np.arange(lw) * tokens.shape[1]) // lw
            tokens = tokens[np.ix_(filas, cols)]
        return Image.fromarray(tokens_a_rgba(tokens), mode="RGBA")


def cadena_por_defecto() -> tuple[GeneradorImagen, ...]:
    """Cadena de generadores por defecto: minimodelo (solo si hay pesos y runtime) → rejilla local."""
    cadena: list[GeneradorImagen] = []
    if minimodelo_disponible():
        cadena.append(GeneradorMinimodelo())
    cadena.append(GeneradorRejillaLocal())
    return tuple(cadena)


def hay_minimodelo(generadores: Sequence[GeneradorImagen] | None) -> bool:
    """¿La cadena (la dada o la de por defecto) incluye el minimodelo?"""
    if generadores is None:
        return minimodelo_disponible()
    return any(isinstance(g, GeneradorMinimodelo) for g in generadores)


def fabricar_obra_visual(
    decision: dict[str, Any],
    formato: str,
    *,
    generadores: Sequence[GeneradorImagen] | None = None,
    obra_id: str | None = None,
    semilla: int = 1,
    reduccion: MetodoReduccion = "nearest",
    nombres_jugadores: Iterable[str] = (),
) -> ResultadoTaller:
    """Ejecuta la cadena de generadores con respaldo y produce sprite + hash determinista (CP-401)."""
    spec = obtener_formato(formato)
    prompt = construir_prompt_imagen(decision, formato, nombres_jugadores=nombres_jugadores)
    cadena: Sequence[GeneradorImagen] = (
        generadores if generadores is not None else cadena_por_defecto()
    )

    errores: list[str] = []
    bruta: Image.Image | None = None
    usado = ""

    for gen in cadena:
        try:
            bruta = gen.generar(prompt, formato=formato, semilla=semilla, decision=decision)
            usado = getattr(gen, "nombre", gen.__class__.__name__)
            break
        except Exception as exc:  # noqa: BLE001 — fallback ordenado al siguiente respaldo
            errores.append(f"{getattr(gen, 'nombre', gen.__class__.__name__)}: {exc}")

    if bruta is None:
        # Sin respaldos operativos, la obra queda en formato boceto determinista sin bloquear a la mente.
        boceto_spec = obtener_formato("boceto")
        lw, lh = boceto_spec.tamano_lienzo(enmarcar=False)
        rgba_vacio = np.zeros((lh, lw, 4), dtype=np.uint8)
        tinta = PALETA_VANILLA[indice_de_nombre("sepia_sombra")].rgb
        arena = PALETA_VANILLA[indice_de_nombre("arena_lino")].rgb
        rgba_vacio[:, :, :3] = arena
        rgba_vacio[:, :, 3] = 255
        rgba_vacio[0, :, :3] = tinta
        rgba_vacio[-1, :, :3] = tinta
        rgba_vacio[:, 0, :3] = tinta
        rgba_vacio[:, -1, :3] = tinta
        sprite_boceto = Image.fromarray(rgba_vacio, mode="RGBA")
        vista_4x = generar_vista_4x(sprite_boceto, factor=4)
        png_bytes, sha256 = _png_bytes_deterministas(sprite_boceto)
        return ResultadoTaller(
            obra_id=obra_id,
            formato="boceto",
            como_boceto=True,
            generador_usado="boceto_respaldo",
            sprite=sprite_boceto,
            vista_4x=vista_4x,
            png_bytes=png_bytes,
            sha256=sha256,
            prompt_usado=prompt,
            metadatos={
                "formato": "boceto",
                "como_boceto": True,
                "errores_generadores": errores,
                "semilla": int(semilla),
            },
        )

    sprite, vista_4x, meta = procesar_imagen(bruta, spec.nombre, reduccion=reduccion)
    png_bytes, sha256 = _png_bytes_deterministas(sprite)
    meta["sha256"] = sha256
    meta["semilla"] = int(semilla)
    meta["generador"] = usado
    if errores:
        meta["respaldos_previos_fallidos"] = errores

    return ResultadoTaller(
        obra_id=obra_id,
        formato=spec.nombre,
        como_boceto=False,
        generador_usado=usado,
        sprite=sprite,
        vista_4x=vista_4x,
        png_bytes=png_bytes,
        sha256=sha256,
        prompt_usado=prompt,
        metadatos=meta,
    )
