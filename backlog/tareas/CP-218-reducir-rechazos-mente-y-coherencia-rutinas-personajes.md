---
id: CP-218
titulo: Reducir tasa de rechazos locales de la mente, blindar idioma_interior y alinear rutinas de Leah y Elliott
estado: hecha
fecha: 2026-12-08
prioridad: P1
hito: F2
depende_de: [CP-217, CP-112, CP-410, CP-910]
tipo: code
complejidad: media
duracion_min: 180
sensibilidad: public
reglas: [R-06, R-13, R-14, R-16]
---

## Objetivo

Reducir drásticamente la tasa actual de rechazos/reintentos locales en la mente Python (>40 % con Bedrock Nova 2 Lite), garantizar la estabilidad de `idioma_interior` sin deriva mixta y revisar la coherencia de las rutinas y actividades disponibles para **Leah** y **Elliott** respecto a su carácter y horarios canónicos de Stardew Valley.

## Diagnóstico (evidencia AWS 2026-12-08)

1. **Tasa de rechazo/reintento >40 % (`telemetria-mente.jsonl`):** frente a `225` `pensamiento_aceptado`, se produjeron `178` `reintento_local` y `121` `rechazo_local` (~`49–50` pulsos perdidos por servicio en 7 días, duplicando gasto en Bedrock hasta `$2.2033`).
   - Causa #1 (`55` eventos): `intencion: 'plan' is a required property` (el modelo intenta expresar intención sin lista de pasos válida).
   - Causa #2 (>40 eventos): el modelo coloca acciones físicas (`ir_a`, `dibujar`) dentro de `actos` (`actos/0: {'acto': 'ir_a', ...}`) aunque no haya ningún interlocutor ni destinatario en el pulso.
   - Causa #3: verbos inventados en `plan` (`escribir`, `dibujar` en Elliott) y propiedades extra (`formato`).
   - Causa #4: `talla-ep-685` usado como `obra` u `objetivo` tras aparecer en `hechos.pieza_en_mesa`.
   - Causa #5: `obra/decision: 'continuar' is not of type 'object'`.
2. **Deriva idiomática:** aunque `CORAZON_IDIOMA=en` y `idioma_interior=en`, los prompts de obra/títulos previos en español y cadenas sin propagar inducen salidas mezcladas (*"Comenzar la escritura..."*, *"Primavera en la claridad del amanecer"*).
3. **Coherencia de rutinas de personaje:**
   - **Elliott** carece de acción continua propia para su oficio (su vocabulario solo tiene `ir_a`, `sentarse`, `mirar`, `levantar_la_vista`, `gesto`, `murmurar`, `esperar`, `volver_a_rutina`) y su perfil `elliott.json` / `elliott.en.json` tiene **vacío `catalogo_hitos`**, mientras `leah.json` sí cuenta con hitos elegibles (`dibujar_pasarela_atardecer`, `buscar_madera_bosque`). Como resultado, Elliott no tiene forma natural de ocupar sesiones de escritura/piano con duración real ni paseos estacionales alternativos.
   - **Leah** aceptó un paseo nocturno al bosque a las `21:50` en `Mon:2200` sin freno de horario nocturno o coherencia de rutina de descanso.

## Alcance

- **Estrechamiento de esquema y claridad en `mente/contrato.py` y `mente/ensamblador.py`:**
  - Omitir `actos` del esquema estrechado de `respuesta` cuando no hay destinatario válido (ni interlocutor ni jugador en escena/alcance) ni actos de habla aplicables en ese pulso, eliminando de raíz la confusión `actos` vs `intencion.plan`.
  - Reforzar en el prompt dinámico de `ensamblador.py` cuándo omitir `intencion` por completo (si solo quiere observar o seguir en rutina sin ejecutar pasos) y la lista exacta de propiedades permitidas por verbo en `plan`.
  - Ajustar la instrucción cuando hay rechazo previo para guiar exactamente el campo que falló sin desperdiciar reintentos.
- **Blindaje de `idioma_interior`:**
  - Propagar explícitamente `idioma_interior` en todos los sub-prompts (`mente/obras_texto.py`, `mente/cadenas.py`, `mente/obras_visuales.py`) para evitar mezcla inglés/español cuando haya títulos antiguos en memoria.
- **Coherencia de rutinas y oficios de Leah y Elliott (contrastado con `xnbdump` / `notas-juego.md`):**
  - Revisar las anotaciones de `rutina` y añadir `catalogo_hitos` a `elliott.json` / `elliott.en.json` coherente con su horario canónico (p. ej. escritura matinal en cabaña, paseo por muelle/playa, lectura en biblioteca `ArchaeologyHouse`, puente del río / bosque en verano, Saloon viernes/domingos limitado).
  - Evaluar actividad con duración natural para Elliott (p. ej. `esperar` acotado / `escribir` o sesión de escritorio/piano sin disparar bucles ni exigir sprites inexistentes) y acotar salidas nocturnas impropias de descanso tras `21:30–22:00` en `ValidadorIntencion` o `CatalogoHitos`.

## Criterios de aceptación

- [x] `mente/tests/test_contrato.py` verifica que el esquema estrechado para un pulso solitario sin destinatarios excluye `actos` y valida respuestas válidas sin `intencion`.
- [x] `elliott.json` y `elliott.en.json` incluyen `catalogo_hitos` validado por `PerfilValidator` y alineado con su horario canónico de Stardew Valley.
- [x] Los sub-prompts de `obras_texto.py` y `cadenas.py` respetan `idioma_interior` con pruebas unitarias explícitas.
- [ ] En batería controlada de escenarios (`mente/tests/escenas_caracter/` + proveedor real en entorno de pruebas), la tasa de `rechazo_local` cae por debajo del 10 % *(suites deterministas C# y Python al 100 % en verde local; medición con proveedor Bedrock vivo diferida a despliegue/staging)*.
