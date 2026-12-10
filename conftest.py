"""Configuración común de pytest.

Los tests no deben depender de los minimodelos instalados en la máquina (CP-416): cada test ve
una carpeta de datos vacía y sin ruta de pesos, salvo los que monten un doble explícitamente.
"""
import pytest


@pytest.fixture(autouse=True)
def _minimodelos_aislados(tmp_path_factory, monkeypatch):
    monkeypatch.setenv("CORAZON_MINIMODELOS", str(tmp_path_factory.mktemp("minimodelos")))
    monkeypatch.delenv("CORAZON_MINIMODELO_PINTOR", raising=False)
