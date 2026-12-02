"""Pruebas de contrato del Project Brain (EST-001 v1.2) y alineación con schemas/*.schema.json (CP-906)."""

from __future__ import annotations

import re
from pathlib import Path

from mente import contrato

RAIZ = Path(__file__).resolve().parent.parent.parent


def test_agents_y_claude_cumplen_estandar_brain() -> None:
    agents = RAIZ / "AGENTS.md"
    claude = RAIZ / "CLAUDE.md"
    assert agents.is_file()
    assert claude.is_file()

    texto = agents.read_text(encoding="utf-8")
    assert not texto.startswith("---\n") and not texto.startswith("---\r\n")
    assert len(texto.splitlines()) < 150
    assert agents.stat().st_size < 20 * 1024
    assert "@AGENTS.md" in claude.read_text(encoding="utf-8")

    for marca in (
        "docs/archive/**",
        "docs/verifications/**",
        "docs/spikes/**",
        "backlog/reportes/**",
        "**/*.en.md",
        "**/*.zh-CN.md",
    ):
        assert marca in texto


def test_adrs_y_contrato_pelican4ever_alineados() -> None:
    dir_adr = RAIZ / "docs" / "adr"
    indice = (dir_adr / "README.md").read_text(encoding="utf-8")
    assert not (dir_adr / ".gitkeep").exists()

    archivos = sorted(p for p in dir_adr.glob("*.md") if re.match(r"^\d{4}-.+\.md$", p.name))
    assert [p.name[:4] for p in archivos][:7] == [f"{i:04d}" for i in range(1, 8)]
    for adr in archivos:
        assert adr.name in indice
        cabecera = "\n".join(adr.read_text(encoding="utf-8").splitlines()[:20])
        assert "* **Estado:**" in cabecera
        assert "* **Fecha:**" in cabecera
        assert "* **Ámbito:**" in cabecera

    contrato_p4e = (RAIZ / "docs" / "contrato-pelican4ever.md").read_text(encoding="utf-8")
    for n in range(1, 6):
        assert f"## {n}." in contrato_p4e


def test_todos_los_esquemas_en_disco_estan_en_contrato_y_brain() -> None:
    esquemas_disco = {
        p.name.removesuffix(".schema.json")
        for p in (RAIZ / "schemas").glob("*.schema.json")
    }
    assert esquemas_disco == set(contrato.ESQUEMAS)

    corpus_brain = "\n".join(
        [
            (RAIZ / "AGENTS.md").read_text(encoding="utf-8"),
            (RAIZ / "docs" / "README.md").read_text(encoding="utf-8"),
            (RAIZ / "architecture.md").read_text(encoding="utf-8"),
            *(p.read_text(encoding="utf-8") for p in sorted((RAIZ / "docs" / "adr").glob("0*.md"))),
        ]
    )
    assert "schemas/*.schema.json" in corpus_brain
    for nombre in esquemas_disco:
        assert f"{nombre}.schema.json" in corpus_brain
