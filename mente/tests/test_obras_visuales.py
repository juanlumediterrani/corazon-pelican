"""Pruebas de CP-402: decisión de obra visual, autocrítica acotada (máx. 2) y subida de sprite."""

from __future__ import annotations

import httpx

from mente.cliente_motor import AlmacenCursor, CicloMente, ClienteMotor
from mente.modelos import FakeLLM
from mente.obras_visuales import elaborar_obra_visual
from mente.tests.test_mente import VOZ_LEAH, MotorSimulado
from taller.generador import GeneradorError


def _pulso_leah_lago(pulso_id: int = 31, epoca: str = "ep-vis-01") -> dict:
    return {
        "id": pulso_id,
        "epoca": epoca,
        "personaje": "leah",
        "motivo": "deriva",
        "tiempo_juego": {"dia": 68, "hora": 1700},
        "escena": "Estás en la pasarela de madera del lago mirando el lago tranquilo con viento de otoño.",
        "hechos": {
            "energia": "media",
            "cerca": [{"ref": "farmer:1", "nombre": "Ana", "corazones": 6, "distancia": 4}],
            "formatos_obra": ["boceto", "cuadro_pequeno", "cuadro_mediano"],
        },
        "acciones_disponibles": ["ir_a(pasarela_lago)", "dibujar", "esperar", "volver_a_rutina"],
        "lugares": [{"id": "pasarela_lago", "prosa": "la pasarela de madera del lago"}],
        "bufer": [],
        "huella": {"desde_ultimo_pensamiento_min_juego": 20, "prosa": "El lago refleja la tarde.", "entidades": []},
    }


def _decision_anclada() -> dict[str, str]:
    return {
        "titulo": "Reflejo en el lago",
        "tema": "el lago bajo el viento de otoño",
        "composicion": "pasarela en esquina inferior y agua abierta",
        "paleta": "azul lago, madera y oro",
        "nota": "desde la pasarela",
    }


def test_tras_dos_rechazos_visuales_la_obra_queda_descartada_sin_bucle() -> None:
    pulso = _pulso_leah_lago()
    modelo = FakeLLM(
        [
            {"aceptada": False, "nota": "el horizonte quedó demasiado alto"},
            {"aceptada": False, "nota": "sigue plano; prefiero descartarlo"},
            {"aceptada": True, "nota": "no debe consumirse"},
        ]
    )

    obra, _, llamadas = elaborar_obra_visual(
        pulso,
        VOZ_LEAH,
        {"formato": "cuadro_mediano", "decision": _decision_anclada()},
        modelo,
    )

    assert llamadas == 2
    assert len(modelo.llamadas) == 2
    assert obra["estado"] == "descartada"
    assert obra["intentos"] == 2
    assert "descartarlo" in obra["decision"]["nota"]


def test_decision_sin_anclaje_en_escena_se_descarta_antes_de_generar() -> None:
    pulso = _pulso_leah_lago()
    modelo = FakeLLM([])
    obra, res_taller, llamadas = elaborar_obra_visual(
        pulso,
        VOZ_LEAH,
        {
            "formato": "cuadro_pequeno",
            "decision": {
                "titulo": "Volcán lejano",
                "tema": "magma rojo en el desierto",
                "composicion": "cielo púrpura",
                "paleta": "carmín",
                "nota": "inventada",
            },
        },
        modelo,
    )

    assert llamadas == 0
    assert res_taller is None
    assert obra["estado"] == "descartada"
    assert obra["intentos"] == 0


def test_generador_caido_deja_obra_como_boceto() -> None:
    class GenCaido:
        nombre = "caido"

        def generar(self, prompt: str, *, formato: str, semilla: int, decision: dict):
            _ = (prompt, formato, semilla, decision)
            raise GeneradorError("timeout")

    obra, res_taller, llamadas = elaborar_obra_visual(
        _pulso_leah_lago(),
        VOZ_LEAH,
        {"formato": "cuadro_mediano", "decision": _decision_anclada()},
        FakeLLM([]),
        generadores=[GenCaido()],
    )

    assert llamadas == 0
    assert res_taller is not None and res_taller.como_boceto
    assert obra["formato"] == "boceto"
    assert obra["estado"] == "en_curso"


def test_ciclo_mente_genera_critica_y_sube_sprite_cuando_motor_asigna_id(tmp_path) -> None:
    pulso = _pulso_leah_lago(pulso_id=41, epoca="ep-vis-subida")
    sprites_subidos: list[dict] = []

    pulso["obras"] = [{"id": "leah-0001", "prosa": "cuadro_mediano: Reflejo en el lago (reposo)", "estado": "en_curso"}]
    pulso["hechos"]["acciones_obra"] = ["revisar", "cerrar", "abandonar"]
    pulso["hechos"]["obra_en_taller"] = {
        "id": "leah-0001",
        "formato": "cuadro_mediano",
        "titulo": "Reflejo en el lago",
        "fase": "reposo",
        "plan": [{"id": "estudio_agua", "intencion": "el agua bajo el viento", "estado": "borrador"}],
        "instrucciones_visuales": ["estudio_agua: azul lago con ondas cortas"],
        "sesiones": 1,
        "revisiones": 0,
        "max_revisiones": 3,
    }
    motor = MotorSimulado(epoca="ep-vis-subida")
    motor.pulsos = [pulso]
    motor.al_recibir_respuesta = lambda _: {"estado": "aceptada", "obra_id": "leah-0001"}

    def _handler(request: httpx.Request) -> httpx.Response:
        if request.url.path == "/api/v1/obras/leah-0001/sprite" and request.method == "POST":
            import json
            cuerpo = json.loads(request.content.decode("utf-8"))
            sprites_subidos.append(cuerpo)
            return httpx.Response(200, json={"estado": "terminada", "obra_id": "leah-0001", "hash": cuerpo["hash"]})
        return motor.handler(request)

    cliente = ClienteMotor(transport=httpx.MockTransport(_handler))
    modelo = FakeLLM(
        [
            {
                "pensamiento": "El viento en el lago pide un cuadro mediano.",
                "epoca": "ep-vis-subida",
                "basada_en": 41,
                "obra": {"accion": "cerrar", "obra_id": "leah-0001", "formato": "cuadro_mediano", "decision": _decision_anclada()},
            },
            {"aceptada": True, "nota": "el azul del agua respira bien con el marco"},
        ]
    )

    ciclo = CicloMente(cliente, modelo, VOZ_LEAH, almacen_cursor=AlmacenCursor(tmp_path / "cursor.json"))
    resultados = ciclo.ejecutar_paso()

    assert len(resultados) == 1
    assert resultados[0].estado == "aceptada"
    assert len(sprites_subidos) == 1
    assert sprites_subidos[0]["personaje"] == "leah"
    assert sprites_subidos[0]["epoca"] == "ep-vis-subida"
    assert len(sprites_subidos[0]["png_base64"]) > 20
