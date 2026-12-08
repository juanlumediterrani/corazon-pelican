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


def test_elliott_genera_poema_pasa_autocritica_en_segundo_intento_y_entra_en_portafolio(tmp_path) -> None:
    pulso = _pulso_elliott(pulso_id=11, epoca="ep-elliott-01")
    motor = MotorSimulado(epoca="ep-elliott-01")
    motor.pulsos = [pulso]
    cliente = ClienteMotor(transport=httpx.MockTransport(motor.handler))

    # 1 llamada para el pulso + 4 llamadas para borrador/crítica x2 = 5 llamadas exactas.
    modelo = FakeLLM(
        [
            {
                "pensamiento": "El mar frente a la ventana pide un poema corto.",
                "epoca": "ep-elliott-01",
                "basada_en": 11,
                "obra": {
                    "formato": "poema",
                    "decision": _decision_base(),
                },
            },
            {"texto": "Oh vasto océano eterno de majestad infinita."},
            {"aceptada": False, "nota": "demasiado grandilocuente y sin anclaje concreto al mar de la ventana"},
            {"texto": "Sobre el mar calla el viento,\nla ventana guarda tu calma."},
            {"aceptada": True, "nota": "sobrio y fiel a la escena de la cabaña"},
        ]
    )

    voz_elliott = cargar_voz(RAIZ / "CorazonPelican" / "assets" / "personajes" / "elliott.voz.md")
    ciclo = CicloMente(cliente, modelo, voz_elliott, almacen_cursor=AlmacenCursor(tmp_path / "cursor.json"))

    resultados = ciclo.ejecutar_paso()

    assert len(resultados) == 1
    assert resultados[0].estado == "aceptada"
    assert resultados[0].intentos_modelo == 5
    assert len(modelo.llamadas) == 5

    enviada = motor.respuestas_recibidas[0]
    assert contrato.errores("respuesta", enviada) == []
    assert enviada["obra"]["formato"] == "poema"
    assert enviada["obra"]["estado"] == "terminada"
    assert enviada["obra"]["intentos"] == 2
    assert "el mar" in enviada["obra"]["texto"]
    assert enviada["obra"]["decision"]["nota"] == _decision_base()["nota"]
    assert enviada["obra"]["autocritica"] == "sobrio y fiel a la escena de la cabaña"


def test_tras_dos_intentos_rechazados_la_obra_queda_descartada_sin_bucle(tmp_path) -> None:
    pulso = _pulso_elliott(pulso_id=12, epoca="ep-elliott-02")
    motor = MotorSimulado(epoca="ep-elliott-02")
    motor.pulsos = [pulso]
    cliente = ClienteMotor(transport=httpx.MockTransport(motor.handler))

    # Dos borradores y dos autocríticas negativas: no debe intentar una tercera ronda.
    modelo = FakeLLM(
        [
            {
                "pensamiento": "Quiero anotar unas líneas antes de salir.",
                "epoca": "ep-elliott-02",
                "basada_en": 12,
                "obra": {
                    "formato": "apunte",
                    "decision": _decision_base(),
                },
            },
            {"texto": "Primer borrador excesivamente solemne."},
            {"aceptada": False, "nota": "suena hueco"},
            {"texto": "Segundo borrador igualmente forzado sobre el papel."},
            {"aceptada": False, "nota": "sigue sin voz ni escena clara; mejor descartarlo"},
            # Respuesta extra que nunca debería consumirse:
            {"texto": "Tercer intento prohibido"},
        ]
    )

    voz_elliott = cargar_voz(RAIZ / "CorazonPelican" / "assets" / "personajes" / "elliott.voz.md")
    ciclo = CicloMente(cliente, modelo, voz_elliott, almacen_cursor=AlmacenCursor(tmp_path / "cursor.json"))

    resultados = ciclo.ejecutar_paso()

    assert len(resultados) == 1
    assert resultados[0].estado == "aceptada"
    assert resultados[0].intentos_modelo == 5
    assert len(modelo.llamadas) == 5

    enviada = motor.respuestas_recibidas[0]
    assert contrato.errores("respuesta", enviada) == []
    assert enviada["obra"]["estado"] == "descartada"
    assert enviada["obra"]["intentos"] == 2
    assert "texto" not in enviada["obra"]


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
    assert "## Obra literaria" not in prompt_leah.usuario
    assert set(esquema_leah["$defs"]["formatoObra"]["enum"]) == {
        "boceto",
        "cuadro_pequeno",
        "cuadro_mediano",
    }

    assert "pequeña cabaña sobre la arena de la playa" in prompt_elliott.sistema
    assert "## Obra literaria" in prompt_elliott.usuario
    assert set(esquema_elliott["$defs"]["formatoObra"]["enum"]) == {
        "apunte",
        "poema",
        "manuscrito",
    }


def test_idioma_interior_ingles_en_obra_texto_e_intentos_cero_CP414(tmp_path) -> None:
    pulso = {
        **_pulso_elliott(pulso_id=21, epoca="ep-elliott-en"),
        "idioma_interior": "en",
        "idioma": "es",
        "escena": "You are at your desk by the window looking at the calm sea.",
    }
    motor = MotorSimulado(epoca="ep-elliott-en")
    motor.pulsos = [pulso]
    cliente = ClienteMotor(transport=httpx.MockTransport(motor.handler))

    # Simula un modelo que emite explícitamente "intentos": 0: debe entrar en redacción y autocrítica igualmente.
    modelo = FakeLLM(
        [
            {
                "pensamiento": "The sea wind calls for a brief note.",
                "epoca": "ep-elliott-en",
                "basada_en": 21,
                "obra": {
                    "formato": "apunte",
                    "intentos": 0,
                    "decision": _decision_base(),
                },
            },
            {"texto": "Sea salt rests along the window ledge."},
            {"aceptada": True, "nota": "Calm and grounded in the cabin scene."},
        ]
    )

    voz_en = cargar_voz(RAIZ / "CorazonPelican" / "assets" / "personajes" / "elliott.en.voz.md")
    ciclo = CicloMente(cliente, modelo, voz_en, almacen_cursor=AlmacenCursor(tmp_path / "cursor.json"))

    resultados = ciclo.ejecutar_paso()

    assert len(resultados) == 1
    assert resultados[0].estado == "aceptada"
    assert resultados[0].intentos_modelo == 3
    assert "Write `pensamiento`" in modelo.llamadas[1].prompt.sistema
    assert "Write `pensamiento`" in modelo.llamadas[2].prompt.sistema
    enviada = motor.respuestas_recibidas[0]
    assert enviada["obra"]["estado"] == "terminada"
    assert enviada["obra"]["intentos"] == 1
    assert enviada["obra"]["decision"]["nota"] == _decision_base()["nota"]
    assert enviada["obra"]["autocritica"] == "Calm and grounded in the cabin scene."
