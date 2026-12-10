"""Pruebas de CP-410: redacción/autocrítica de obras en texto (máx. 2 intentos) y voz multihabitante."""

from __future__ import annotations

from typing import Any

import httpx

from mente import contrato
from mente.cliente_motor import AlmacenCursor, CicloMente, ClienteMotor
from mente.ensamblador import cargar_voz
from mente.modelos import FakeLLM, PromptEnsamblado
from mente.servicio import ConfigServicioMente, construir_ciclo
from mente.tests.test_mente import RAIZ, MotorSimulado


def _pulso_elliott(pulso_id: int = 1, epoca: str = "ep-elliott-01") -> dict[str, Any]:
    return {
        "id": pulso_id,
        "epoca": epoca,
        "personaje": "elliott",
        "motivo": "deriva",
        "tiempo_juego": {"dia": 68, "hora": 1000},
        "escena": (
            "Estás en tu escritorio junto a la ventana mirando el mar tranquilo desde la cabaña."
        ),
        "hechos": {
            "energia": "media",
            "cerca": [
                {
                    "ref": "agua:Beach:mar",
                    "categoria": "terreno",
                    "nombre": "el mar",
                    "banda": "foco",
                }
            ],
            "formatos_obra": ["apunte", "poema", "manuscrito"],
        },
        "acciones_disponibles": ["ir_a(escritorio)", "sentarse", "esperar", "volver_a_rutina"],
        "lugares": [
            {"id": "escritorio", "prosa": "tu escritorio junto a la ventana"},
            {"id": "orilla_playa", "prosa": "la orilla frente a tu cabaña"},
        ],
        "bufer": [],
        "huella": {
            "desde_ultimo_pensamiento_min_juego": 20,
            "prosa": "El ruido constante del mar acompaña la mañana.",
            "entidades": [],
        },
    }


def _pulso_leah(pulso_id: int = 2, epoca: str = "ep-leah-01") -> dict[str, Any]:
    return {
        "id": pulso_id,
        "epoca": epoca,
        "personaje": "leah",
        "motivo": "deriva",
        "tiempo_juego": {"dia": 68, "hora": 1700},
        "escena": "Estás en la pasarela de madera del lago con la tarde despejada.",
        "hechos": {
            "energia": "media",
            "cerca": [
                {
                    "ref": "agua:Mountain:lago",
                    "categoria": "terreno",
                    "nombre": "el lago",
                    "banda": "foco",
                }
            ],
            "formatos_obra": ["boceto", "cuadro_pequeno", "cuadro_mediano"],
        },
        "acciones_disponibles": ["ir_a(pasarela_lago)", "esperar", "volver_a_rutina"],
        "lugares": [
            {"id": "pasarela_lago", "prosa": "la pasarela de madera del lago"},
        ],
        "bufer": [],
        "huella": {
            "desde_ultimo_pensamiento_min_juego": 30,
            "prosa": "Has observado el brillo lento del lago.",
            "entidades": [],
        },
    }


def _decision_base() -> dict[str, str]:
    return {
        "titulo": "Sal sobre la ventana",
        "tema": "el mar al otro lado de la cabaña",
        "composicion": "dos versos sobrios",
        "paleta": "sal, tinta y espuma",
        "nota": "idea inicial frente al mar",
    }


def _pulso_con_taller(pulso_id: int, epoca: str, fase: str, acciones: list[str]) -> dict[str, Any]:
    pulso = _pulso_elliott(pulso_id=pulso_id, epoca=epoca)
    pulso["obras"] = [{"id": "elliott-0001", "prosa": f"poema: Sal sobre la ventana ({fase})", "estado": "en_curso"}]
    pulso["hechos"]["acciones_obra"] = acciones
    pulso["hechos"]["obra_en_taller"] = {
        "id": "elliott-0001",
        "formato": "poema",
        "titulo": "Sal sobre la ventana",
        "tema": "el mar al otro lado de la cabaña",
        "fase": fase,
        "plan": [
            {"id": "orilla", "intencion": "el mar que golpea la orilla", "estado": "borrador"},
            {"id": "ventana", "intencion": "la sal que queda en la ventana", "estado": "pendiente" if fase == "borrador" else "borrador"},
        ],
        "texto": "Sobre el mar calla el viento,\nla orilla guarda la sal.",
        "nota_proxima_sesion": "mañana la ventana: no repetir sal",
        "sesiones": 1 if fase == "borrador" else 2,
        "revisiones": 0,
        "max_revisiones": 3,
    }
    return pulso


def _ciclo(tmp_path, pulso: dict[str, Any], respuestas: list[Any]) -> tuple[CicloMente, MotorSimulado, FakeLLM]:
    motor = MotorSimulado(epoca=pulso["epoca"])
    motor.pulsos = [pulso]
    cliente = ClienteMotor(transport=httpx.MockTransport(motor.handler))
    modelo = FakeLLM(respuestas)
    voz_elliott = cargar_voz(RAIZ / "CorazonPelican" / "assets" / "personajes" / "elliott.voz.md")
    ciclo = CicloMente(cliente, modelo, voz_elliott, almacen_cursor=AlmacenCursor(tmp_path / "cursor.json"))
    return ciclo, motor, modelo


def test_sesion_de_trabajo_escribe_solo_la_parte_de_hoy_sobre_el_texto_acumulado_ADR0009(tmp_path) -> None:
    pulso = _pulso_con_taller(11, "ep-elliott-01", "borrador", ["trabajar", "abandonar"])
    texto_completo = "Sobre el mar calla el viento,\nla orilla guarda la sal.\n\nEn la ventana, el mar\ndeja un velo que no limpio."
    ciclo, motor, modelo = _ciclo(
        tmp_path,
        pulso,
        [
            {
                "pensamiento": "Hoy toca la ventana, como me dejé anotado.",
                "epoca": "ep-elliott-01",
                "basada_en": 11,
                "obra": {"accion": "trabajar", "obra_id": "elliott-0001", "formato": "poema", "decision": _decision_base()},
            },
            {"texto": texto_completo, "nota_proxima_sesion": "dejarlo reposar y releer el cierre"},
            {"texto": "no debe consumirse"},
        ],
    )

    resultados = ciclo.ejecutar_paso()

    assert [r.estado for r in resultados] == ["aceptada"]
    assert len(modelo.llamadas) == 2
    prompt_sesion = modelo.llamadas[1].prompt.usuario
    assert "la orilla guarda la sal" in prompt_sesion
    assert "mañana la ventana: no repetir sal" in prompt_sesion
    assert "Parte de hoy: ventana" in prompt_sesion
    assert "## Obra en el taller" in modelo.llamadas[0].prompt.usuario

    enviada = motor.respuestas_recibidas[0]
    assert contrato.errores("respuesta", enviada) == []
    obra = enviada["obra"]
    assert obra["accion"] == "trabajar"
    assert obra["parte"] == "ventana"
    assert obra["texto"] == texto_completo
    assert obra["nota_proxima_sesion"] == "dejarlo reposar y releer el cierre"
    assert obra["intentos"] == 1
    assert "estado" not in obra


def test_si_el_modelo_devuelve_solo_la_parte_nueva_se_acumula_sobre_lo_escrito(tmp_path) -> None:
    pulso = _pulso_con_taller(12, "ep-elliott-02", "borrador", ["trabajar", "abandonar"])
    ciclo, motor, _ = _ciclo(
        tmp_path,
        pulso,
        [
            {
                "pensamiento": "Sigo con la ventana.",
                "epoca": "ep-elliott-02",
                "basada_en": 12,
                "obra": {"accion": "trabajar", "obra_id": "elliott-0001", "formato": "poema", "decision": _decision_base(), "parte": "ventana"},
            },
            {"texto": "Velo de mar."},
        ],
    )
    ciclo.ejecutar_paso()
    texto = motor.respuestas_recibidas[0]["obra"]["texto"]
    assert texto.startswith("Sobre el mar calla el viento")
    assert texto.endswith("Velo de mar.")


def test_revision_enumera_cambios_concretos_y_los_aplica(tmp_path) -> None:
    pulso = _pulso_con_taller(13, "ep-elliott-03", "reposo", ["revisar", "cerrar", "abandonar"])
    ciclo, motor, modelo = _ciclo(
        tmp_path,
        pulso,
        [
            {
                "pensamiento": "Ha reposado lo suficiente; vuelvo a leerlo.",
                "epoca": "ep-elliott-03",
                "basada_en": 13,
                "obra": {"accion": "revisar", "obra_id": "elliott-0001", "formato": "poema", "decision": _decision_base()},
            },
            {"cambios": ["orilla: «calla el viento» explica; dejar solo «el viento»"], "valoracion": "el cierre ya sugiere"},
            {"texto": "Sobre el mar, el viento;\nla orilla guarda la sal."},
        ],
    )

    resultados = ciclo.ejecutar_paso()

    assert [r.estado for r in resultados] == ["aceptada"]
    assert len(modelo.llamadas) == 3
    assert "¿El cierre sugiere en lugar de explicar?" in modelo.llamadas[1].prompt.usuario
    assert "calla el viento» explica" in modelo.llamadas[2].prompt.usuario
    obra = motor.respuestas_recibidas[0]["obra"]
    assert contrato.errores("respuesta", motor.respuestas_recibidas[0]) == []
    assert obra["accion"] == "revisar"
    assert obra["cambios"] == ["orilla: «calla el viento» explica; dejar solo «el viento»"]
    assert obra["texto"] == "Sobre el mar, el viento;\nla orilla guarda la sal."
    assert obra["autocritica"] == "el cierre ya sugiere"
    assert obra["intentos"] == 2


def test_revision_sin_cambios_cierra_la_obra_con_el_texto_reposado(tmp_path) -> None:
    pulso = _pulso_con_taller(14, "ep-elliott-04", "revision", ["revisar", "cerrar", "abandonar"])
    ciclo, motor, modelo = _ciclo(
        tmp_path,
        pulso,
        [
            {
                "pensamiento": "Una última lectura.",
                "epoca": "ep-elliott-04",
                "basada_en": 14,
                "obra": {"accion": "revisar", "obra_id": "elliott-0001", "formato": "poema", "decision": _decision_base()},
            },
            {"cambios": [], "valoracion": "ya dice lo que quería"},
            {"texto": "no debe consumirse"},
        ],
    )

    ciclo.ejecutar_paso()

    assert len(modelo.llamadas) == 2
    obra = motor.respuestas_recibidas[0]["obra"]
    assert obra["accion"] == "cerrar"
    assert obra["texto"] == "Sobre el mar calla el viento,\nla orilla guarda la sal."
    assert "cambios" not in obra


def test_el_esquema_estrechado_solo_admite_los_pasos_de_obra_de_hoy() -> None:
    from mente.modelos import estrechar_esquema

    pulso = _pulso_con_taller(15, "ep-elliott-05", "reposo", ["revisar", "cerrar", "abandonar"])
    esquema = estrechar_esquema(pulso)
    assert esquema["properties"]["obra"]["properties"]["accion"]["enum"] == ["revisar", "cerrar", "abandonar"]
    assert esquema["properties"]["obra"]["properties"]["obra_id"]["enum"] == ["elliott-0001"]

    pulso["hechos"]["acciones_obra"] = []
    assert "obra" not in estrechar_esquema(pulso)["properties"]


def test_ciclo_mente_resuelve_voz_de_elliott_y_leah_en_misma_sesion(tmp_path) -> None:
    pulso_leah = _pulso_leah(pulso_id=1, epoca="ep-mix-01")
    pulso_elliott = _pulso_elliott(pulso_id=2, epoca="ep-mix-01")
    motor = MotorSimulado(epoca="ep-mix-01")
    motor.pulsos = [pulso_leah, pulso_elliott]
    cliente = ClienteMotor(transport=httpx.MockTransport(motor.handler))

    observado_por_pulso: dict[int, tuple[PromptEnsamblado, dict[str, Any]]] = {}

    def _responder(prompt: PromptEnsamblado, esquema: dict[str, Any]) -> dict[str, Any]:
        if "pasarela de madera del lago" in prompt.usuario:
            observado_por_pulso[1] = (prompt, esquema)
            return {
                "pensamiento": "Observo el lago desde la pasarela.",
                "epoca": "ep-mix-01",
                "basada_en": 1,
            }
        observado_por_pulso[2] = (prompt, esquema)
        return {
            "pensamiento": "El mar frente a la ventana invita a escribir.",
            "epoca": "ep-mix-01",
            "basada_en": 2,
        }

    modelo = FakeLLM(generador=_responder)
    cfg = ConfigServicioMente(
        personaje="leah",
        voz_path=None,
        proveedor="fake",
        estado_dir=tmp_path,
    )
    ciclo, _ = construir_ciclo(cfg, modelo=modelo, cliente=cliente, raiz_repo=RAIZ)

    resultados = ciclo.ejecutar_paso()

    assert [r.estado for r in resultados] == ["aceptada", "aceptada"]
    prompt_leah, esquema_leah = observado_por_pulso[1]
    prompt_elliott, esquema_elliott = observado_por_pulso[2]

    assert "mesa de esculpir" in prompt_leah.sistema
    assert "## Proceso de obra" in prompt_leah.usuario
    assert set(esquema_leah["$defs"]["formatoObra"]["enum"]) == {
        "boceto",
        "cuadro_pequeno",
        "cuadro_mediano",
    }

    assert "pequeña cabaña sobre la arena de la playa" in prompt_elliott.sistema
    assert "## Proceso de obra" in prompt_elliott.usuario
    assert set(esquema_elliott["$defs"]["formatoObra"]["enum"]) == {
        "apunte",
        "poema",
        "manuscrito",
    }


def test_idioma_interior_ingles_al_abrir_una_obra_con_intentos_cero(tmp_path) -> None:
    pulso = {
        **_pulso_elliott(pulso_id=21, epoca="ep-elliott-en"),
        "idioma_interior": "en",
        "idioma": "es",
        "escena": "You are at your desk by the window looking at the calm sea.",
    }
    pulso["hechos"] = {
        **pulso["hechos"],
        "acciones_obra": ["abrir"],
        "cuaderno": [
            {"dia": 66, "texto": "Salt dries in white lines on the window."},
            {"dia": 67, "texto": "The calm sea sounds like slow breathing."},
        ],
    }
    ciclo, motor, modelo = _ciclo(
        tmp_path,
        pulso,
        [
            {
                "pensamiento": "These notes want to become a poem.",
                "epoca": "ep-elliott-en",
                "basada_en": 21,
                "semillas": ["The desk smells of salt and ink."],
                "obra": {
                    "accion": "abrir",
                    "formato": "poema",
                    "intentos": 0,
                    "decision": _decision_base(),
                    "plan": [
                        {"id": "ventana", "intencion": "salt on the window"},
                        {"id": "mar", "intencion": "the calm sea breathing"},
                    ],
                },
            },
            {"texto": "Sea salt rests along the window ledge.", "nota_proxima_sesion": "tomorrow the breathing sea"},
        ],
    )

    resultados = ciclo.ejecutar_paso()

    assert [r.estado for r in resultados] == ["aceptada"]
    assert resultados[0].intentos_modelo == 2
    assert "Write `pensamiento`" in modelo.llamadas[1].prompt.sistema
    assert "Salt dries in white lines on the window." in modelo.llamadas[1].prompt.usuario
    enviada = motor.respuestas_recibidas[0]
    assert contrato.errores("respuesta", enviada) == []
    assert enviada["semillas"] == ["The desk smells of salt and ink."]
    assert enviada["obra"]["accion"] == "abrir"
    assert enviada["obra"]["intentos"] == 1
    assert enviada["obra"]["texto"] == "Sea salt rests along the window ledge."
    assert enviada["obra"]["decision"]["nota"] == _decision_base()["nota"]
