"""Pruebas de la parte Python pura del lanzador de capturas (CP-416)."""

from __future__ import annotations

import argparse
import json
from pathlib import Path

import pytest

from tools import capturar_escenas as ce


def _slot(saves: Path, nombre: str = "CorazonDev_123") -> Path:
    carpeta = saves / nombre
    carpeta.mkdir(parents=True)
    (carpeta / nombre).write_text("<SaveGame/>", encoding="utf-8")
    (carpeta / f"{nombre}_old").write_text("<viejo/>", encoding="utf-8")
    (carpeta / "SaveGameInfo").write_text("<Farmer/>", encoding="utf-8")
    (carpeta / "pelican4ever_pairing.json").write_text("{}", encoding="utf-8")
    return carpeta


def test_nombre_slot_captura_conserva_id() -> None:
    assert ce.nombre_slot_captura("CorazonDev_454975123") == "CorazonDevCaptura_454975123"
    with pytest.raises(ce.ErrorCaptura):
        ce.nombre_slot_captura("Prueba_1")
    with pytest.raises(ce.ErrorCaptura):
        ce.nombre_slot_captura("CorazonDev_abc")


def test_clonar_slot_renombra_ficheros_y_no_toca_origen(tmp_path: Path) -> None:
    saves = tmp_path / "saves"
    origen = _slot(saves)
    destino = ce.clonar_slot("CorazonDev_123", saves=saves)
    assert destino == saves / "CorazonDevCaptura_123"
    assert (destino / "CorazonDevCaptura_123").read_text() == "<SaveGame/>"
    assert (destino / "CorazonDevCaptura_123_old").read_text() == "<viejo/>"
    assert (destino / "SaveGameInfo").is_file()
    assert not (destino / "CorazonDev_123").exists()
    assert not (destino / "pelican4ever_pairing.json").exists()
    assert (origen / "CorazonDev_123").is_file() and (origen / "pelican4ever_pairing.json").is_file()


def test_clonar_slot_sobrescribe_y_respeta_flag(tmp_path: Path) -> None:
    saves = tmp_path / "saves"
    _slot(saves)
    destino = ce.clonar_slot("CorazonDev_123", saves=saves)
    (destino / "basura").write_text("x")
    ce.clonar_slot("CorazonDev_123", saves=saves)
    assert not (destino / "basura").exists()
    with pytest.raises(ce.ErrorCaptura):
        ce.clonar_slot("CorazonDev_123", saves=saves, sobrescribir=False)


def test_clonar_slot_rechaza_destinos_ajenos_y_origen_ausente(tmp_path: Path) -> None:
    saves = tmp_path / "saves"
    _slot(saves)
    with pytest.raises(ce.ErrorCaptura):
        ce.clonar_slot("CorazonDev_123", saves=saves, destino="MiCampana_1")
    with pytest.raises(ce.ErrorCaptura):
        ce.clonar_slot("CorazonDev_999", saves=saves)


def test_copiar_mod_aisla_y_limpia(tmp_path: Path) -> None:
    build = tmp_path / "build"
    build.mkdir()
    (build / "CapturaEscenas.dll").write_bytes(b"dll")
    (build / "manifest.json").write_text("{}")
    juego = tmp_path / "juego"
    (juego / "Mods" / "ConsoleCommands").mkdir(parents=True)
    (juego / "Mods" / "ConsoleCommands" / "manifest.json").write_text("{}")
    (juego / "Mods" / "OtroMod").mkdir()
    destino = tmp_path / "mods-captura"
    (destino / "restos").mkdir(parents=True)

    copiados = ce.copiar_mod(destino, salida_build=build, juego=juego)
    assert sorted(p.name for p in destino.iterdir()) == ["CapturaEscenas", "ConsoleCommands"]
    assert "ConsoleCommands/" in copiados
    assert (destino / "CapturaEscenas" / "CapturaEscenas.dll").is_file()

    with pytest.raises(ce.ErrorCaptura):
        ce.copiar_mod(tmp_path / "otro", salida_build=tmp_path / "vacio", juego=juego)


def test_contar_capturas_y_resumen(tmp_path: Path) -> None:
    assert ce.contar_capturas(tmp_path / "no_existe")["png"] == 0
    (tmp_path / "a.png").write_bytes(b"x")
    (tmp_path / "a.json").write_text("{}")
    (tmp_path / "b.png").write_bytes(b"x")
    (tmp_path / "resumen.json").write_text(json.dumps({"capturas_ok": 1}))
    info = ce.contar_capturas(tmp_path)
    assert (info["png"], info["json"], info["completas"]) == (2, 1, 1)
    assert info["resumen"] == {"capturas_ok": 1}


def test_rutas_respetan_entorno(monkeypatch: pytest.MonkeyPatch, tmp_path: Path) -> None:
    monkeypatch.setenv("CORAZON_PELICAN_MINIMODELOS", str(tmp_path))
    assert ce.dir_mods_captura() == tmp_path / "mods-captura"
    assert ce.dir_capturas() == tmp_path / "capturas"


def test_construir_entorno(tmp_path: Path) -> None:
    args = argparse.Namespace(lugares="Farm,Town", estaciones=None, momentos="noche", climas="", limite=3, no_reanudar=True)
    env = ce.construir_entorno(args, base=tmp_path, slot="CorazonDevCaptura_1")
    assert env["CAPTURA_PARTIDA"] == "CorazonDevCaptura_1"
    assert env["CAPTURA_SALIDA"] == str(tmp_path / "capturas")
    assert env["CAPTURA_LUGARES"] == "Farm,Town"
    assert env["CAPTURA_LIMITE"] == "3"
    assert env["CAPTURA_REANUDAR"] == "0"
    assert "CAPTURA_ESTACIONES" not in env and "CAPTURA_CLIMAS" not in env
