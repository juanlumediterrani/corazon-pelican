---
id: CP-420
titulo: Obras archivadas · estado archivada, archivo por configuración y criba de las obras previas de Elliott
estado: en-curso
fecha: 2026-12-11
prioridad: P2
hito: F4
depende_de: [CP-415, CP-419]
tipo: code-light
complejidad: baja
duracion_min: 120
sensibilidad: public
reglas: [R-08, R-10]
---

## Objetivo

Sacar del portafolio activo las obras antiguas y repetitivas sin borrarlas (ADR-0011). La mente deja de verlas y Valley Pulse las enseña aparte, en un archivo.

## Cambio (0.3.2)

- `EstadosObra.Archivada` y `GestorPortafolio.Archivar`: solo desde `terminada`, de forma idempotente.
- `ArchivarObras` en `config.json`: se aplica al cargar la partida en el anfitrión.
- `ProyectarObrasCitables` omite las archivadas y `ValidadorActos` impide prometer trabajo sobre ellas.
- `schemas/obra.schema.json` admite `archivada`.
- Valley Pulse (Yuki): la lista de Works oculta las archivadas y añade una vista Archive agrupada por series.

## Criba de Elliott (2026-12-11)

Se conservan 10 obras:

| Serie | Obras |
| --- | --- |
| Manuscritos | `0004`, `0041`, `0042` |
| Primavera en la playa | `0015`, `0019` |
| Lluvia de primavera | `0012` |
| Luz del amanecer | `0028` |
| Claridad y paso al verano | `0032`, `0036` |
| Serenidad del amanecer | `0044` |

Se archivan las otras 34:

- variaciones casi idénticas de cada serie;
- dos manuscritos que eran solo sinopsis (`0001`, `0016`);
- apuntes cortados en «…» (`0006`, `0007`, `0011`, `0023`);
- apuntes que solo dicen lo que se va a escribir (`0038`, `0043`).

## Pendiente

- Desarchivar, si llega a hacer falta.
- Que el propio personaje archive como paso del proceso de obra.
