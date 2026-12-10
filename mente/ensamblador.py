"""Ensamblado determinista de prompts para la mente (ADS §6, P-11)."""

from __future__ import annotations

from dataclasses import dataclass
from pathlib import Path
from typing import Any

from .idioma import idioma_actual, nombre, t

REGLAS_SISTEMA = """\
Habitas el valle desde dentro de la escena que recibes. Piensa como el personaje antes de comprometerte con ninguna acción.

Reglas de respuesta (contrato P-11):
- Responde exclusivamente con un objeto JSON válido que cumpla el esquema proporcionado.
- El campo `pensamiento` va siempre primero: es prosa privada en primera persona; el juego nunca lo ejecuta.
- Decide en los campos efectivos (`intencion.plan`, `intencion.cambios_rutina`, `actos`, `agenda`) usando únicamente acciones, lugares, referencias (`ref`), hitos y obras que figuren en el pulso actual. Nunca inventes un lugar ni un identificador que no esté en el apéndice o en tus recuerdos.
- Dirígete a cada persona por su nombre propio cuando figure en la escena o el apéndice (nunca uses el identificador técnico `farmer:...` ni apodos genéricos como «Granjero» o «Farmer» en tu prosa, diálogo o recuerdos; reserva los identificadores `ref` únicamente para los campos de ID del JSON).
- Omite `intencion` si no vas a realizar ninguna acción física (`intencion.plan` nunca puede ir vacío).
- El campo `actos` solo admite actos de habla sociales (`promete`, `regala`, `vende`, `cita`, `ensena`, `rechaza`, `acepta_regalo`), nunca acciones físicas como `ir_a` o `sentarse`.
- Si lo que quieres no tiene identificador en el apéndice, elige entre las opciones disponibles o renuncia en tus propias palabras.
- Al guardar un recuerdo, cuenta en primera persona una impresión concreta de un episodio vivido. Conserva el papel de cada entidad: ver un objeto o enterarte de una llegada no equivale a encontrarte con una persona. Si la agenda sugiere un plan, déjalo en la agenda.
- Omite los campos opcionales cuando no correspondan en lugar de enviarlos como `null`.
- En pulsos con `motivo=interlocucion` (especialmente en modo anticipado al detectar a un jugador), precalcula `dialogo` en el idioma del jugador indicado en las reglas de idioma: una afirmación (`tipo="afirmacion"`, `texto`) o una pregunta con 2–3 opciones del jugador (`tipo="pregunta"`, `texto`, `opciones=[{id, texto, respuesta}]` donde `respuesta` es tu contestación inmediata a esa opción). Si respondes a un turno directo legado, incluye `frase`.
- Si propones `actos` con `cuando` (`encargo`, `cita`), el día y hora deben ser estrictamente posteriores al momento actual del pulso.
- Si la respuesta anterior fue rechazada, reformula atendiendo a la prosa de cada motivo."""


@dataclass(frozen=True)
class PromptEnsamblado:
    """Prompt separado en prefijo estable (caché del proveedor) y bloque dinámico del pulso."""

    sistema: str
    usuario: str


def cargar_voz(ruta: str | Path) -> str:
    """Lee el fichero markdown de voz de un personaje."""
    return Path(ruta).read_text(encoding="utf-8")


def _regla_idioma_interior(idioma: str) -> str:
    return t(
        "Escribe `pensamiento`, cada texto de `memoria.recordar` y cada `memoria.reflexiones[].texto` en {idioma} ({codigo}). "
        "Aplica esta regla también a cada paso de reflexión, aunque la voz, los recuerdos previos, "
        "la escena o el jugador usen otra lengua. Conserva los nombres propios, las claves JSON y los identificadores."
    ).format(idioma=nombre(idioma), codigo=idioma)


def construir_prefijo_sistema(voz: str, idioma_interior: str | None = None) -> str:
    """Construye el prefijo de sistema estable por voz e idioma interior."""
    voz_limpia = voz.replace("\r\n", "\n").strip()
    regla = _regla_idioma_interior(idioma_interior or idioma_actual())
    return f"{t(REGLAS_SISTEMA)}\n\n{t('## Voz del personaje')}\n\n{voz_limpia}\n\n{regla}"


def _formatear_hora(hora: int) -> str:
    return f"{hora // 100:02d}:{hora % 100:02d}"


def _formatear_tiempo_juego(tiempo: dict[str, Any] | None) -> str:
    if not tiempo:
        return t("desconocido")
    return t("día {dia}, {hora}").format(dia=tiempo.get('dia', '?'), hora=_formatear_hora(int(tiempo.get('hora', 0))))


_NOMBRES_GENERICOS_PERSONA = frozenset({"granjero", "farmer", "alguien", "someone"})


def _es_nombre_persona_valido(valor: Any, ref: str | None = None) -> bool:
    if not isinstance(valor, str):
        return False
    limpio = valor.strip()
    if not limpio or (ref and limpio == ref):
        return False
    bajo = limpio.lower()
    if bajo.startswith(("farmer:", "npc:")):
        return False
    return bajo not in _NOMBRES_GENERICOS_PERSONA


def _construir_mapa_nombres(pulso: dict[str, Any]) -> dict[str, str]:
    nombres: dict[str, str] = {}

    def registrar(ref: Any, nombre_cand: Any) -> None:
        if isinstance(ref, str) and ref and _es_nombre_persona_valido(nombre_cand, ref):
            nombres.setdefault(ref, str(nombre_cand).strip())

    inter = pulso.get("interlocutor")
    if isinstance(inter, dict):
        registrar(inter.get("ref"), inter.get("nombre"))

    hechos = pulso.get("hechos") or {}
    regalo = hechos.get("regalo_recibido")
    if isinstance(regalo, dict):
        registrar(regalo.get("de"), regalo.get("de_nombre"))

    for ent in hechos.get("cerca") or []:
        if isinstance(ent, dict):
            registrar(ent.get("ref"), ent.get("nombre"))

    for ent in hechos.get("entidades") or []:
        if isinstance(ent, dict) and isinstance(ent.get("id"), str):
            ref = ent["id"]
            if ref.startswith(("farmer:", "npc:")):
                registrar(ref, ent.get("prosa"))

    for rel in pulso.get("relaciones") or []:
        if isinstance(rel, dict):
            registrar(rel.get("con"), rel.get("nombre"))

    for comp in pulso.get("compromisos_proximos") or []:
        if isinstance(comp, dict):
            registrar(comp.get("con"), comp.get("nombre"))

    return nombres


def _etiquetar_persona(
    ref: Any,
    nombres: dict[str, str],
    nombre_explicito: Any = None,
) -> str:
    ref_txt = ref.strip() if isinstance(ref, str) and ref.strip() else ""
    if _es_nombre_persona_valido(nombre_explicito, ref_txt):
        nombre_txt = str(nombre_explicito).strip()
    elif ref_txt and _es_nombre_persona_valido(nombres.get(ref_txt), ref_txt):
        nombre_txt = nombres[ref_txt]
    else:
        nombre_txt = ""

    if nombre_txt:
        return f"{nombre_txt} (`{ref_txt}`)" if ref_txt else nombre_txt
    if ref_txt:
        return f"`{ref_txt}`"
    return t("alguien")


def _formatear_hechos(hechos: dict[str, Any]) -> list[str]:
    lineas: list[str] = []
    if "energia" in hechos:
        lineas.append(t("- energía: {valor}").format(valor=hechos['energia']))
    cerca = hechos.get("cerca") or []
    if cerca:
        for ent in cerca:
            ref = ent.get("ref")
            nom = ent.get("nombre")
            if _es_nombre_persona_valido(nom, ref):
                etiq = f"{str(nom).strip()} (`{ref}`)" if ref else str(nom).strip()
            else:
                etiq = f"`{ref}`" if ref else str(nom or t("alguien"))
            partes = [etiq]
            if "corazones" in ent:
                partes.append(t("{n} corazones").format(n=ent['corazones']))
            if "distancia" in ent:
                partes.append(t("a {n} casillas").format(n=ent['distancia']))
            lineas.append(t("- cerca: ") + ", ".join(partes))
    else:
        lineas.append(t("- cerca: nadie"))
    for clave in sorted(hechos):
        if clave == "entidades" and isinstance(hechos[clave], list):
            categorias = {"obj": t("objeto"), "mueble": t("mueble"), "npc": t("habitante"), "farmer": t("persona"),
                          "suceso": t("suceso"), "animal": t("animal"), "mascota": t("mascota"),
                          "terreno": t("terreno"), "agua": t("terreno")}
            for entidad in hechos[clave]:
                if isinstance(entidad, dict) and isinstance(entidad.get("id"), str):
                    ref = entidad["id"]
                    tipo = categorias.get(ref.partition(":")[0], t("entidad"))
                    lineas.append(f"- {tipo}: {entidad.get('prosa', '')} (`{ref}`)")
                else:
                    lineas.append(t("- entidad: {valor}").format(valor=entidad))
            continue
        if clave == "pieza_en_mesa" and isinstance(hechos[clave], dict):
            pieza = hechos[clave]
            lineas.append(
                t("- pieza_en_mesa: {motivo} (etapa: {etapa})").format(
                    motivo=pieza.get("motivo", "?"),
                    etapa=pieza.get("etapa", "?"),
                )
            )
            continue
        if clave in {"energia", "cerca", "regalo_recibido"}:
            continue
        lineas.append(f"- {clave}: {hechos[clave]}")
    return lineas


def _formatear_recuerdos(recuerdos: list[Any]) -> list[str]:
    lineas: list[str] = []
    for item in recuerdos:
        if isinstance(item, dict):
            texto = item.get("texto") or item.get("prosa") or str(item)
            origen = item.get("origen_diario")
            if isinstance(origen, list) and origen:
                etiqueta = ", ".join(f"`{ep}`" for ep in origen if isinstance(ep, str) and ep)
                if etiqueta:
                    lineas.append(t("- {texto} (origen: {etiqueta})").format(texto=texto, etiqueta=etiqueta))
                    continue
            if item.get("fuente") == "diario" and isinstance(item.get("id"), str) and item["id"]:
                lineas.append(f"- `{item['id']}` — {texto}")
                continue
            lineas.append(f"- {texto}")
        else:
            lineas.append(f"- {item}")
    return lineas


def _formatear_motivos_rechazo(motivos_rechazo: list[Any]) -> list[str]:
    lineas: list[str] = []
    for motivo in motivos_rechazo:
        if isinstance(motivo, dict):
            prosa = motivo.get("prosa", "")
            codigo = motivo.get("codigo")
            campo = motivo.get("campo")
            if codigo or campo:
                etiqueta = " · ".join(p for p in (codigo, campo) if p)
                lineas.append(f"- [{etiqueta}] {prosa}")
            else:
                lineas.append(f"- {prosa}")
        else:
            lineas.append(f"- {motivo}")
    return lineas


def ensamblar_prompt(
    voz: str,
    pulso: dict[str, Any],
    recuerdos: list[Any] | None = None,
    motivos_rechazo: list[Any] | None = None,
    *,
    pasos_cadena: list[dict[str, Any]] | None = None,
    instruccion_paso: str | None = None,
) -> PromptEnsamblado:
    """Ensambla el prompt de la mente manteniendo el prefijo `sistema` invariante entre pulsos."""
    idioma_interior = pulso.get("idioma_interior") or idioma_actual()
    sistema = construir_prefijo_sistema(voz, idioma_interior)
    idiomas_salida = [_regla_idioma_interior(idioma_interior)]
    if pulso.get("motivo") == "interlocucion":
        idioma = str(pulso.get("idioma") or idioma_interior).strip().lower()
        regla_dialogo = t(
            "Idioma del jugador ({idioma}): como personaje, escribe `frase`, `dialogo.texto` y el "
            "texto y la respuesta de `dialogo.opciones` en {nombre_idioma}. Antes de devolver el JSON, "
            "comprueba el idioma de cada campo por separado."
        ).format(idioma=idioma, nombre_idioma=nombre(idioma))
        idiomas_salida.append(regla_dialogo)

    secciones: list[str] = []
    nombres = _construir_mapa_nombres(pulso)

    encabezado = [
        f"Pulso #{pulso.get('id')} · motivo={pulso.get('motivo')} · {_formatear_tiempo_juego(pulso.get('tiempo_juego'))}"
    ]
    if pulso.get("anticipado"):
        encabezado.append(t("Modo: detección de jugador — precalcula ahora el campo `dialogo` (`afirmacion` o `pregunta` con 2–3 `opciones` y su `respuesta`/vuelta precalculada para cada opción)."))
    if "hito" in pulso and pulso["hito"]:
        h = pulso["hito"]
        encabezado.append(f"Hito: {h.get('id')} (origen={h.get('origen')}, forma={h.get('forma')})")
    secciones.append("\n".join(encabezado))

    secciones.append(t("## Escena") + f"\n{pulso.get('escena', '')}")

    if pulso.get("interlocutor"):
        inter = pulso["interlocutor"]
        bloque_inter = [
            t('De {persona}: "{texto}"').format(
                persona=_etiquetar_persona(inter.get("ref"), nombres, inter.get("nombre")),
                texto=inter.get("texto", ""),
            )
        ]
        if "caduca_en_ms" in pulso:
            bloque_inter.append(t("(Caduca en {ms} ms)").format(ms=pulso['caduca_en_ms']))
        secciones.append(t("## Interlocutor") + "\n" + " ".join(bloque_inter))

    hechos = pulso.get("hechos") or {}
    secciones.append(t("## Hechos") + "\n" + "\n".join(_formatear_hechos(hechos)))

    regalo = hechos.get("regalo_recibido")
    if isinstance(regalo, dict) and regalo.get("objeto"):
        gusto = str(regalo.get("gusto") or "neutral")
        de_persona = _etiquetar_persona(regalo.get("de"), nombres, regalo.get("de_nombre"))
        secciones.append(
            t("## Regalo recibido") + "\n"
            + t("De {de}: «{objeto}» (gusto: `{gusto}`). ").format(de=de_persona, objeto=regalo['objeto'], gusto=gusto)
            + t("Responde con tu voz y humor, puedes confirmar con `acepta_regalo` y, si hay episodios del día, actualizar `humor` o `relacion`.")
        )

    if hechos.get("opciones_talla"):
        secciones.append(t("## Mesa de talla\nSi algo que has atendido te sugiere una forma, puedes elegir "
                           "una de opciones_talla en el campo talla. Considera tu humor y la pieza que ya hay. "
                           "Puedes parar con pausar. El campo talla basta para preparar el trabajo de hoy. "
                           "La animación ocurre en la mesa durante tu rutina. Aún no has hecho ese corte. "
                           "Acompaña la elección con `talla_nota`: qué buscas o corriges en esta etapa."))
        if motivos_rechazo:
            secciones.append(t("Si tu única decisión era trabajar la pieza o dejarla reposar, reintenta "
                               "con solo pensamiento y talla. Omite las acciones y actos que el motor rechazó."))

    exposicion = hechos.get("exposicion")
    if isinstance(exposicion, dict) and (exposicion.get("exponibles") or exposicion.get("expuestas")):
        secciones.append(t("## Obras expuestas en casa\nTus obras terminadas pueden estar a la vista en tu casa. Puedes exponer una de `exponibles` en uno de `huecos_libres` con `exposicion` (`accion: expone`, `obra_id`, `hueco`) o retirar una de `expuestas` con `accion: retira`. Hazlo solo si de verdad quieres tenerla a la vista o dejar sitio; no es una tarea diaria."))

    formatos_obra = hechos.get("formatos_obra") or []
    if formatos_obra or hechos.get("cuaderno") or hechos.get("pieza_en_mesa"):
        secciones.extend(_secciones_proceso_obra(hechos))

    if hechos.get("impulso_social"):
        secciones.append(
            t("## Impulso social (opcional)") + "\n"
            f"{hechos['impulso_social']}\n"
            + t("Si de verdad te nace acercarte ahora (y `acercarse_a(...)` figura en tus acciones disponibles), "
                "puedes proponer `intencion.plan` con `acercarse_a` hacia ese jugador junto con tu `dialogo` precalculado. "
                "Si prefieres seguir con lo tuyo, simplemente omite `acercarse_a`.")
        )

    lugares = pulso.get("lugares") or []
    if lugares:
        lineas_lug = [f"- `{l['id']}` — {l['prosa']}" for l in lugares]
    else:
        lineas_lug = [t("- (ninguno)")]
    secciones.append(t("## Lugares") + "\n" + "\n".join(lineas_lug))

    acciones = pulso.get("acciones_disponibles") or []
    secciones.append(t("## Acciones disponibles") + "\n" + (", ".join(acciones) if acciones else t("(ninguna)")))

    obras = pulso.get("obras") or []
    if obras:
        lineas_obras = [f"- `{o['id']}` [{o['estado']}] — {o['prosa']}" for o in obras]
        secciones.append(t("## Obras") + "\n" + "\n".join(lineas_obras))

    bufer = pulso.get("bufer") or []
    if bufer:
        lineas_bufer = [f"- [{_formatear_hora(int(b['hora']))}] {b['prosa']}" for b in bufer]
    else:
        lineas_bufer = [t("- (sin entradas recientes)")]
    secciones.append(t("## Búfer") + "\n" + "\n".join(lineas_bufer))

    huella = pulso.get("huella") or {}
    lineas_huella = [
        t("Desde el último pensamiento: {min} min de juego.").format(min=huella.get('desde_ultimo_pensamiento_min_juego', 0))
    ]
    if huella.get("prosa"):
        lineas_huella.append(huella["prosa"])
    for ent in huella.get("entidades") or []:
        lineas_huella.append(t("- {ref} (atención {atencion})").format(ref=_etiquetar_persona(ent['ref'], nombres), atencion=ent['atencion']))
    secciones.append(t("## Huella de atención") + "\n" + "\n".join(lineas_huella))

    if pulso.get("intencion_activa"):
        ia = pulso["intencion_activa"]
        secciones.append(t("## Intención activa") + f"\n- `{ia.get('id')}`: {ia.get('objetivo')}")

    agenda = pulso.get("agenda") or []
    if agenda:
        lineas_ag = [f"- `{a['hito']}` [{a['estado']}] — {a['prosa']}" for a in agenda]
    else:
        lineas_ag = [t("- (vacía)")]
    secciones.append(t("## Agenda") + "\n" + "\n".join(lineas_ag))

    compromisos = pulso.get("compromisos_proximos") or []
    if compromisos:
        lineas_comp = [
            t("- `{id}` con {con} ({plazo}): {prosa}").format(
                id=c['id'],
                con=_etiquetar_persona(c.get('con'), nombres, c.get('nombre')),
                plazo=_formatear_tiempo_juego(c.get('plazo_juego')),
                prosa=c['prosa'],
            )
            for c in compromisos
        ]
        secciones.append(t("## Compromisos próximos") + "\n" + "\n".join(lineas_comp))

    episodios_diario = pulso.get("episodios_diario")
    if isinstance(episodios_diario, dict) and episodios_diario:
        lineas_ep = [f"- `{ep_id}` — {prosa}" for ep_id, prosa in episodios_diario.items()]
        secciones.append(t("## Episodios del diario") + "\n" + "\n".join(lineas_ep))
    elif pulso.get("diario_dia"):
        lineas_dd = [f"- {prosa}" for prosa in pulso["diario_dia"]]
        secciones.append(t("## Diario del día") + "\n" + "\n".join(lineas_dd))

    recuerdos_activos = recuerdos if recuerdos is not None else pulso.get("recuerdos")
    if recuerdos_activos:
        secciones.append(t("## Recuerdos") + "\n" + "\n".join(_formatear_recuerdos(recuerdos_activos)))

    humor = pulso.get("humor")
    if isinstance(humor, dict) and humor.get("resumen"):
        valencia = str(humor.get("valencia") or "").strip()
        etiqueta_valencia = t(", valencia {valencia}").format(valencia=valencia) if valencia else ""
        lineas_hum = [
            t("{resumen} (intensidad {intensidad}{valencia})").format(resumen=humor['resumen'], intensidad=f"{float(humor.get('intensidad', 0.0)):.2f}", valencia=etiqueta_valencia),
        ]
        origen_hum = humor.get("origen_diario") or []
        if origen_hum:
            etiquetas = ", ".join(f"`{ep}`" for ep in origen_hum if isinstance(ep, str) and ep)
            if etiquetas:
                lineas_hum.append(t("Origen: {etiquetas}").format(etiquetas=etiquetas))
        secciones.append(t("## Humor vigente") + "\n" + "\n".join(lineas_hum))

    relaciones = pulso.get("relaciones") or []
    if relaciones:
        lineas_rel: list[str] = []
        for rel in relaciones:
            if not isinstance(rel, dict) or not rel.get("impresion"):
                continue
            ultima = rel.get("ultima_vez")
            marca_tiempo = f" ({_formatear_tiempo_juego(ultima)})" if isinstance(ultima, dict) else ""
            persona_rel = _etiquetar_persona(rel.get("con"), nombres, rel.get("nombre"))
            lineas_rel.append(f"- {persona_rel}{marca_tiempo}: {rel['impresion']}")
        if lineas_rel:
            secciones.append(t("## Tu impresión de los demás") + "\n" + "\n".join(lineas_rel))

    if motivos_rechazo:
        secciones.append(
            t("## Rechazo anterior — reformula tu respuesta") + "\n"
            + "\n".join(_formatear_motivos_rechazo(motivos_rechazo))
        )

    if pasos_cadena:
        lineas_pasos = [
            f"{i}. **{paso.get('paso', f'paso_{i}')}**: {paso.get('pensamiento', '')}"
            for i, paso in enumerate(pasos_cadena, start=1)
        ]
        secciones.append(t("## Pensamiento previo de la cadena") + "\n" + "\n".join(lineas_pasos))

    if instruccion_paso:
        secciones.append(t("## Paso actual de la cadena") + f"\n{t(instruccion_paso)}")

    secciones.append("\n".join(idiomas_salida))

    return PromptEnsamblado(sistema=sistema, usuario="\n\n".join(secciones))


def _secciones_proceso_obra(hechos: dict[str, Any]) -> list[str]:
    """Guía del proceso de obra (ADR-0009): cuaderno, proyecto activo y pasos permitidos hoy."""
    secciones: list[str] = []
    cuaderno = [s for s in hechos.get("cuaderno") or [] if isinstance(s, dict) and s.get("texto")]
    if cuaderno:
        lineas = [t("- (día {dia}) {texto}").format(dia=s.get("dia", "?"), texto=s["texto"]) for s in cuaderno]
        secciones.append(t("## Cuaderno") + "\n" + "\n".join(lineas))

    pieza = hechos.get("pieza_en_mesa")
    if isinstance(pieza, dict) and (pieza.get("inspiracion") or pieza.get("intenciones")):
        lineas = []
        if pieza.get("inspiracion"):
            lineas.append(t("Nació de: {valor}").format(valor=pieza["inspiracion"]))
        lineas.extend(f"- {i}" for i in pieza.get("intenciones") or [])
        secciones.append(t("## Pieza en la mesa") + "\n" + "\n".join(lineas))

    taller = hechos.get("obra_en_taller")
    if isinstance(taller, dict):
        lineas = [
            t("`{id}` · {formato} «{titulo}» · fase `{fase}` · sesiones {sesiones} · revisiones {revisiones}/{max}").format(
                id=taller.get("id", ""),
                formato=taller.get("formato", ""),
                titulo=taller.get("titulo", ""),
                fase=taller.get("fase", ""),
                sesiones=taller.get("sesiones", 0),
                revisiones=taller.get("revisiones", 0),
                max=taller.get("max_revisiones", 3),
            )
        ]
        for parte in taller.get("plan") or []:
            if isinstance(parte, dict):
                lineas.append(f"- `{parte.get('id')}` [{parte.get('estado')}] — {parte.get('intencion', '')}")
        if taller.get("reposo_hasta"):
            lineas.append(t("Reposa hasta el día {dia}.").format(dia=taller["reposo_hasta"]))
        if taller.get("nota_proxima_sesion"):
            lineas.append(t("Te dejaste anotado: {valor}").format(valor=taller["nota_proxima_sesion"]))
        if taller.get("texto"):
            lineas.append(t("Texto hasta ahora:") + "\n" + str(taller["texto"]))
        for instruccion in taller.get("instrucciones_visuales") or []:
            lineas.append(f"- {instruccion}")
        secciones.append(t("## Obra en el taller") + "\n" + "\n".join(lineas))

    acciones = [a for a in hechos.get("acciones_obra") or [] if isinstance(a, str)]
    guia = [
        t("Creas como un artista: no cada día sale una obra. Lo que te llame la atención hoy va a tu cuaderno con "
          "`semillas` (una o dos observaciones breves y concretas). Una obra nace cuando varias semillas convergen."),
    ]
    if acciones:
        guia.append(t("Pasos de obra que puedes dar hoy en `obra.accion`: {acciones}.").format(acciones=", ".join(f"`{a}`" for a in acciones)))
        guia.append(
            t("`abrir`: un único proyecto con `plan` (partes con id e intención) y, si quieres, la primera `parte`. "
              "`trabajar`: una sola `parte` del plan por sesión, con `texto` completo acumulado (o `instruccion_visual` en un cuadro) "
              "y `nota_proxima_sesion`. Al completar el borrador la obra reposa unos días. `revisar`: tras el reposo, `cambios` "
              "concretos y el `texto` revisado. `cerrar`: cuando ya dice lo que querías. `abandonar`: si ya no te dice nada; "
              "su idea vuelve al cuaderno. Los apuntes sueltos son semillas, no obras.")
        )
    else:
        guia.append(t("Hoy no toca dar ningún paso de obra: deja reposar lo que tengas o sigue llenando el cuaderno."))
    guia.append(t("Puedes usar `ensena`, `regala` o `vende` (a precio fijo según el formato) sobre tus obras terminadas en `obras`."))
    secciones.append(t("## Proceso de obra") + "\n" + "\n".join(guia))
    return secciones

