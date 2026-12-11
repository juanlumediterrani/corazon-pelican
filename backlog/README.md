# Backlog · *Corazón Pelican*

Tareas del proyecto, una por fichero en `tareas/`, con el formato de tarea v1 de
Dr4co Core (el mismo de Stardew Voyager). Este índice se mantiene sincronizado
con los ficheros en el mismo commit.

Fuentes: [`design.md`](../design.md) (GSS), [`architecture.md`](../architecture.md) (ADS),
[`docs/decisiones.md`](../docs/decisiones.md) (decisiones P-x, pendientes y riesgos) y
[`docs/notas-juego.md`](../docs/notas-juego.md) (hechos del juego y del entorno comprobados).

**Estados:** `pendiente` · `en-curso` · `hecha` · `bloqueada` · `dormida`.
**🎮** = requiere juego vivo en la partida DEV y autorización explícita en esa sesión.
**Hitos:** F0 cimientos · S spikes · F1 sensorio · F2 pulsión y mente · F3 cuerpo ·
F4 taller y obras · F5 diálogo con actos · F6 encuentro · D decisiones · Futuro (tareas
`dormida` con direcciones fuera de v1).

## Mapa

```text
v1:     F0 ──► F1 Sensorio ──► F2 Pulsión+mente ──► F3 Cuerpo ──► F5 Diálogo ──► F6 Encuentro
         │                                            ▲            ▲
         └──► S Spikes ── CP-011/012 (horario, anim.) ┘            │
                       ── CP-010/014 (conversación, texto libre) ──┘

Escultura de mesa (ADR-0007): CP-411 en curso ──► CP-412 modelo por pasadas (dormida)
Obra como proceso (ADR-0009): CP-415 fases (implementada; falta corrida real) ──► CP-416 minimodelos visuales (v1 entrenada: tallista utilizable, pintor necesita boceto)
                              └──► CP-417 ver y recibir obras en el juego (implementada; falta prueba 🎮) ──► CP-418 obras expuestas en casa (ADR-0010; falta prueba 🎮)

Fase 2 (en marcha · P-13):
        tras CP-508 ──► F4 Obras: CP-410 Elliott (texto) ✓ ──► CP-013/015/401–406 taller y cuadros (Leah · dormida)
```

Los spikes sin juego (CP-012, CP-014) pueden ejecutarse sin abrir el juego. Para leer datos
del juego (horarios, animaciones) está [`tools/xnbdump`](../tools/xnbdump/). Salvo la escultura de mesa de CP-411, la generación de obras
(F4 y sus spikes CP-013/CP-015) queda pospuesta a Fase 2 empezando por Elliott en texto (`CP-410`,
acuerdo [`P-13`](../docs/decisiones.md)).

## Tareas listas

Tras la auditoría del runtime AWS (`2026-12-08`, ver informe en `docs/verifications/2026-12-08-auditoria-runtime-rutinas-y-canvas.md`), quedan abiertas **7 tareas técnicas** ejecutables sin juego vivo para corregir coherencia de rutinas/sensorio/obras y articular el menú Canvas de Discord:

| Prioridad | Tareas por hito e identificador |
|---|---|
| P1 | `CP-112` (sensorio temporal, luz/noche, energía y ruido), `CP-217` (bucle `TerminarPlanIntencion`, `AgendaDia` e `IntencionActiva`), `CP-218` (rechazos locales, `idioma_interior` y rutinas Leah/Elliott), `CP-414` (obras literarias y rotación de `TallaMesa`), `CP-614` (API lectura extendida + `pelican-ops`), `CP-615` (Canvas Discord: obras, talla, `farmer:<PlayerId>`, valencia y fechas) — además de `CP-606` en curso a falta de prueba multijugador en vivo 🎮 |
| P2 | `CP-616` (Canvas Discord: `Routine & Schedule`, `Bonds & Mail`, `Valley Pulse` y mejoras de `Pulse`/`Diary`) — además de `CP-411` escultura en mesa en curso a falta del punto 6 en slot DEV 🎮, `CP-208` corrida 12 h en Pelican 🎮, `CP-504`/`CP-014` teclado/IME físico en vivo 🎮 y `CP-507` latencia en vanilla con proveedor real 🎮 |
| P3 | `CP-603` sesión de encuentro · Pelican, humano y granjero de Voyager con Leah 🎮 |

En Fase 2 (`P-13` / `ADR-0007`), `CP-410` (Elliott y obras en texto) queda completada como primera entrega y `CP-412` (modelo de talla por pasadas) depende de cerrar `CP-411`.

## Tareas

| ID | Tarea | Hito | Prio | Depende de | Estado |
| --- | --- | --- | --- | --- | --- |
| [CP-001](tareas/CP-001-repositorio-y-solucion.md) | Repositorio y solución multiproyecto que compila sin juego | F0 | P1 | — | hecha |
| [CP-002](tareas/CP-002-contrato-json-schema.md) | Contrato v1 en JSON Schema, con época de mundo, validado desde C# y Python | F0 | P1 | CP-001 | hecha |
| [CP-003](tareas/CP-003-perfil-leah.md) | Perfil de personaje cargado como asset y validado; perfil inicial de Leah | F0 | P1 | CP-002 | hecha |
| [CP-004](tareas/CP-004-fakeworld.md) | FakeWorld para probar el bucle completo sin juego | F0 | P1 | CP-001 | hecha |
| [CP-005](tareas/CP-005-config-modulos-consola.md) | Configuración validada, registro de módulos y comando cp_estado | F0 | P2 | CP-001 | hecha |
| [CP-006](tareas/CP-006-partida-dev-y-lugares.md) | Partida de desarrollo separada y medición de los lugares de Leah (V-09) 🎮 | F0 | P2 | CP-003 | hecha |
| [CP-010](tareas/CP-010-spike-interceptar-conversacion.md) | Spike V-01 · interceptar la conversación sin perder amistad, regalos ni misiones 🎮 | S | P1 | CP-006 | hecha |
| [CP-011](tareas/CP-011-spike-reclamar-npc.md) | Spike V-02 · reclamar a Leah y devolverla a su horario sin romperlo 🎮 | S | P1 | CP-006 | hecha |
| [CP-012](tareas/CP-012-spike-animaciones-leah.md) | Spike V-07 · mapear las animaciones de Leah a las acciones del cuerpo | S | P2 | CP-001 | hecha |
| [CP-013](tareas/CP-013-spike-taller-32px.md) | Spike del taller · ¿se reconoce una obra a la resolución de un cuadro vanilla? (V-04) | S | P1 | CP-001 | dormida |
| [CP-014](tareas/CP-014-spike-texto-libre.md) | Spike V-06 · menú nativo para «Decir otra cosa…» operable por humanos y por Voyager | S | P3 | CP-001 | en-curso |
| [CP-015](tareas/CP-015-spike-obra-como-mueble.md) | Spike V-03/V-05 · una textura generada como mueble colocable que sobrevive a guardar, cargar y multijugador 🎮 | S | P1 | CP-006 | dormida |
| [CP-101](tareas/CP-101-observador-juego.md) | ObservadorJuego · del estado del juego a una Observacion de solo lectura | F1 | P1 | CP-003, CP-005 | hecha |
| [CP-102](tareas/CP-102-saliencia.md) | Saliencia de cinco capas con distancia, línea de visión y novedad | F1 | P1 | CP-003, CP-004 | hecha |
| [CP-103](tareas/CP-103-bandas-gradiente.md) | Bandas de detalle foco/mención/periferia/ausente | F1 | P1 | CP-102 | hecha |
| [CP-104](tareas/CP-104-prosa-determinista.md) | Plantillas de prosa deterministas, escena y prosa de acción, con escenas doradas | F1 | P1 | CP-103, CP-105 | hecha |
| [CP-105](tareas/CP-105-lexico-unico.md) | Léxico único compartido por percepción, acción y diálogo | F1 | P2 | CP-003 | hecha |
| [CP-106](tareas/CP-106-bufer-diario.md) | Búfer de prosa de acción, huella de atención y diario con consolidación temporal | F1 | P2 | CP-104 | hecha |
| [CP-107](tareas/CP-107-persistencia-estado.md) | Estado del personaje persistido con la partida, con versión y migraciones | F1 | P1 | CP-106 | hecha |
| [CP-108](tareas/CP-108-aceptacion-sensorio.md) | Aceptación de fase 1 · un día completo de escenas legibles 🎮 | F1 | P2 | CP-101, CP-104, CP-107, CP-109, CP-006 | hecha |
| [CP-109](tareas/CP-109-habitante-y-telemetria.md) | HabitanteModule, telemetría JSONL y comandos cp_escena / cp_pulso | F1 | P1 | CP-101, CP-104, CP-106 | hecha |
| [CP-110](tareas/CP-110-proteger-memoria-tras-fallo-de-carga.md) | Proteger la memoria guardada si falla la carga o la migración | F1 | P1 | CP-107 | hecha |
| [CP-111](tareas/CP-111-parametros-atencion-perfil.md) | Parámetros de consolidación de búfer y fuga de huella por personaje (P-10) | F1 | P2 | CP-106 | hecha |
| [CP-112](tareas/CP-112-coherencia-temporal-ambiental-sensorio.md) | Coherencia temporal, ambiental y de prosa en el sensorio (estación, noche, energía y ruido) | F1 | P1 | CP-101, CP-104, CP-106, CP-608 | hecha |
| [CP-201](tareas/CP-201-integrador-disparadores.md) | Integrador con fuga, refractario y disparadores de pulsión, incluidos los hitos de rutina | F2 | P1 | CP-102, CP-004, CP-003 | hecha |
| [CP-202](tareas/CP-202-presupuesto-pulsos.md) | Presupuesto de pulsos aplicado por el motor, por modo de reloj, con reserva para las cadenas | F2 | P1 | CP-201 | hecha |
| [CP-203](tareas/CP-203-api-motor.md) | API loopback del motor con long-poll, cola al hilo principal, idempotencia y época | F2 | P1 | CP-002, CP-005 | hecha |
| [CP-204](tareas/CP-204-mente-sin-cuerpo.md) | Mente en Python que recibe pulsos y escribe pensamientos (sin cuerpo) | F2 | P1 | CP-203, CP-205 | hecha |
| [CP-205](tareas/CP-205-voz-y-rubrica.md) | Voz de Leah y rúbrica de coherencia de carácter | F2 | P1 | — | hecha |
| [CP-206](tareas/CP-206-memoria-recuperacion-reflexion.md) | Recuperación de memoria y reflexión del día | F2 | P2 | CP-204, CP-107, CP-211 | hecha |
| [CP-207](tareas/CP-207-costes-tokens.md) | Presupuesto de tokens, caché de prompt y telemetría de costes | F2 | P2 | CP-204 | hecha |
| [CP-208](tareas/CP-208-aceptacion-pulsion.md) | Aceptación de fase 2 · medir la cadencia de pensamiento en vanilla y en Pelican 🎮 | F2 | P2 | CP-202, CP-204, CP-206, CP-207, CP-209, CP-210, CP-108 | en-curso |
| [CP-209](tareas/CP-209-cadenas-despertar-acostarse.md) | Cadenas de pensamiento en los hitos, empezando por despertar y acostarse | F2 | P1 | CP-201, CP-204, CP-206, CP-212 | hecha |
| [CP-210](tareas/CP-210-humor-y-conducta.md) | Conservar el humor nacido de lo vivido y observar su efecto en la conducta | F2 | P1 | CP-107, CP-206, CP-209 | hecha |
| [CP-211](tareas/CP-211-origen-de-las-reflexiones.md) | Transportar y comprobar el origen de las reflexiones del diario | F2 | P1 | CP-002 | hecha |
| [CP-212](tareas/CP-212-agenda-y-cambios-rutina.md) | Agenda del día y validador de cambios de rutina en Core (R-16) | F2 | P1 | CP-003, CP-201 | hecha |
| [CP-213](tareas/CP-213-aplicar-respuestas-en-el-host.md) | Confirmar las respuestas de memoria después de aplicarlas en el host | F2 | P1 | CP-203, CP-206, CP-109 | hecha |
| [CP-214](tareas/CP-214-recuperar-recuerdos-en-hitos.md) | Llevar los recuerdos pertinentes al prompt de un hito ordinario | F2 | P1 | CP-204, CP-206 | hecha |
| [CP-215](tareas/CP-215-conectar-proveedor-de-la-mente.md) | Conectar un proveedor de modelo al ciclo de la mente | F2 | P1 | CP-204 | hecha |
| [CP-216](tareas/CP-216-computar-tokens-de-cadenas.md) | Contabilizar las cadenas contra el límite diario de tokens | F2 | P2 | CP-207 | hecha |
| [CP-217](tareas/CP-217-cortar-bucle-pulsos-intencion-y-agenda.md) | Cortar bucle de pulsos por TerminarPlanIntencion, enfriamiento de intenciones y progreso real de AgendaDia | F2 | P1 | CP-201, CP-202, CP-302, CP-306 | hecha |
| [CP-218](tareas/CP-218-reducir-rechazos-mente-y-coherencia-rutinas-personajes.md) | Reducir tasa de rechazos locales de la mente, blindar idioma_interior y alinear rutinas de Leah y Elliott | F2 | P1 | CP-217, CP-112, CP-410, CP-910 | hecha |
| [CP-301](tareas/CP-301-intencion-validador.md) | Intención con ciclo de vida, pesos de atención y validador de precondiciones | F3 | P1 | CP-105, CP-203 | hecha |
| [CP-302](tareas/CP-302-cuerpo-vocabulario.md) | CuerpoNpc · vocabulario de acciones v1 sobre Leah 🎮 | F3 | P1 | CP-011, CP-012, CP-301 | hecha |
| [CP-303](tareas/CP-303-reclamacion-y-degradacion.md) | Reclamación, volver_a_rutina y degradación a la Leah vanilla | F3 | P1 | CP-011, CP-302 | hecha |
| [CP-304](tareas/CP-304-reflejos.md) | Reflejos del perfil en menos de 100 ms | F3 | P2 | CP-302 | hecha |
| [CP-305](tareas/CP-305-aceptacion-cuerpo.md) | Aceptación de fase 3 · intenciones cumplidas y rechazadas en vivo 🎮 | F3 | P2 | CP-303, CP-304, CP-306, CP-208 | hecha |
| [CP-306](tareas/CP-306-control-rutina.md) | El personaje controla su rutina · agenda del día, reequilibrio en cascada y cambios de hitos | F3 | P2 | CP-011, CP-212, CP-301, CP-303 | hecha |
| [CP-401](tareas/CP-401-taller.md) | Taller · generador enchufable y script de asset de la prosa a la PNG | F4 | P2 | CP-013, CP-002 | hecha |
| [CP-402](tareas/CP-402-decision-autocritica.md) | Decisión de obra y autocrítica de la mente | F4 | P2 | CP-401, CP-204 | hecha |
| [CP-403](tareas/CP-403-obras-y-portafolio.md) | ObrasModule · portafolio persistido y obras colocables como muebles | F4 | P2 | CP-015, CP-107, CP-401 | en-curso |
| [CP-404](tareas/CP-404-obras-multijugador.md) | Sincronización de obras a clientes multijugador 🎮 | F4 | P3 | CP-403 | dormida |
| [CP-405](tareas/CP-405-desinstalacion.md) | cp_preparar_desinstalacion · exportar obras y sustituirlas por cuadros vanilla | F4 | P3 | CP-403 | en-curso |
| [CP-406](tareas/CP-406-aceptacion-obras.md) | Aceptación de fase 4 · una obra nacida de la escena, colgada y vista en un cliente 🎮 | F4 | P2 | CP-402, CP-404, CP-305 | dormida |
| [CP-410](tareas/CP-410-obras-texto-elliott.md) | Segundo personaje y obras en texto · Elliott como primera entrega de Fase 2 | F4 | P2 | CP-508 | hecha |
| [CP-411](tareas/CP-411-escultura-mesa.md) | Escultura de Leah en su mesa con continuidad entre días | F4 | P2 | CP-107, CP-302 | en-curso |
| [CP-412](tareas/CP-412-escultura-modelo.md) | Ensayar un modelo propio de talla por pasadas | F4 | P3 | CP-411 | dormida |
| [CP-413](tareas/CP-413-regalos-humor-impresion-relacion.md) | Articulación completa de regalos, humor e impresión relacional entre cuerpo, mente y partida | F5 | P1 | CP-210, CP-501, CP-503, CP-504, CP-612, CP-613 | hecha |
| [CP-414](tareas/CP-414-ciclo-obras-literarias-y-rotacion-escultura-mesa.md) | Continuación y cupo de obras literarias, separación de autocrítica y rotación de escultura en mesa | F4 | P1 | CP-410, CP-411, CP-217 | hecha |
| [CP-415](tareas/CP-415-obra-como-proceso-por-fases.md) | La obra como proceso · cuaderno, proyecto por fases, reposo y revisión para Elliott y Leah | F4 | P1 | CP-414, CP-411, CP-402 | en-curso |
| [CP-416](tareas/CP-416-minimodelos-visuales-leah.md) | Minimodelos visuales para Leah · pintura y talla por pasadas sobre la interfaz de etapas | F4 | P2 | CP-415, CP-013, CP-412 | en-curso |
| [CP-417](tareas/CP-417-ver-y-recibir-obras-en-el-juego.md) | El jugador ve y recibe las obras · lectura y sprite en pantalla, cuadro entregado y petición «¿Me enseñas en qué trabajas?» | F4 | P1 | CP-415, CP-403, CP-410, CP-504 | en-curso |
| [CP-418](tareas/CP-418-obras-expuestas-en-casa.md) | Obras expuestas en casa · el personaje expone o retira, mueble protegido y menú bidireccional para el jugador | F4 | P1 | CP-417, CP-415, CP-403 | en-curso |
| [CP-419](tareas/CP-419-obras-en-paneles-externos.md) | Obras en los paneles externos · cuaderno, exposición y sprites en /memoria para Valley Pulse | F4 | P2 | CP-415, CP-416, CP-418 | en-curso |
| [CP-420](tareas/CP-420-obras-archivadas.md) | Obras archivadas · estado archivada, archivo por configuración y criba de las obras previas de Elliott | F4 | P2 | CP-415, CP-419 | en-curso |
| [CP-501](tareas/CP-501-actos-validador.md) | Actos de habla y validador «todos válidos o ninguno» | F5 | P1 | CP-107, CP-301 | hecha |
| [CP-502](tareas/CP-502-compromisos.md) | Compromisos con plazo cuya saliencia sube hasta provocar una pulsión | F5 | P1 | CP-501, CP-201, CP-202 | hecha |
| [CP-503](tareas/CP-503-dialogo-intercepcion.md) | DialogoModule · reflejo inmediato, respuesta pensada y caída a vanilla 🎮 | F5 | P1 | CP-010, CP-501, CP-304 | hecha |
| [CP-504](tareas/CP-504-opciones-jugador.md) | Opciones del jugador desde affordances reales y texto libre | F5 | P2 | CP-503, CP-014 | en-curso |
| [CP-505](tareas/CP-505-valleytalk.md) | Convivencia con ValleyTalk · nunca dos voces para la misma persona | F5 | P3 | CP-503 | hecha |
| [CP-506](tareas/CP-506-validador-menciones.md) | Validador de menciones · la mente no nombra lo que no existe para Leah | F5 | P2 | CP-501, CP-206 | hecha |
| [CP-507](tareas/CP-507-pensamiento-anticipado.md) | Pensamiento anticipado y su cancelación | F5 | P2 | CP-503, CP-201 | en-curso |
| [CP-508](tareas/CP-508-aceptacion-dialogo.md) | Aceptación de fase 5 · una promesa hecha hoy y cumplida mañana 🎮 | F5 | P2 | CP-502, CP-504, CP-505, CP-506, CP-507, CP-509, CP-305 | hecha |
| [CP-509](tareas/CP-509-prorroga-por-carta.md) | Pedir una prórroga por carta y aplicar la respuesta del destinatario | F5 | P2 | CP-502 | hecha |
| [CP-601](tareas/CP-601-pelican-micro-wandering.md) | Pelican 4Ever · WorldLifeModule ignora NPCs reclamados por Corazón Pelican | F6 | P3 | CP-303 | hecha |
| [CP-602](tareas/CP-602-sucesos-pelican.md) | IntegracionPelicanModule · sucesos del servidor como percepción | F6 | P3 | CP-101 | hecha |
| [CP-603](tareas/CP-603-encuentro.md) | Sesión de encuentro · Pelican, un humano y el granjero de Voyager con Leah 🎮 | F6 | P3 | CP-508, CP-601, CP-602 | pendiente |
| [CP-604](tareas/CP-604-persistencia-checkpoints-pelican.md) | Persistencia de Corazón Pelican en checkpoints y guardados de rollover de Pelican 4Ever | F6 | P1 | CP-107, CP-602 | hecha |
| [CP-605](tareas/CP-605-headless-guard-dialogos.md) | Pelican 4Ever · HeadlessEventGuardModule respeta diálogos y cartas activos de Corazón Pelican | F6 | P1 | CP-601 | hecha |
| [CP-606](tareas/CP-606-multijugador-farmhand-dialogo-cartas.md) | Multijugador farmhand · puente de diálogo y cartas de prórroga + API loopback solo en anfitrión | F6 | P1 | CP-503, CP-509, CP-601 | en-curso |
| [CP-607](tareas/CP-607-sucesos-pelican-tick-y-filtro.md) | IntegracionPelican · drenar sucesos en tick ordinario, filtrar ruido de admin y soportar varios personajes | F6 | P2 | CP-602 | hecha |
| [CP-608](tareas/CP-608-madrugada-nighthold-arranque.md) | Madrugada NightHold (2550) y arranque con desfase horario en HabitanteModule | F6 | P2 | CP-201, CP-601 | hecha |
| [CP-609](tareas/CP-609-festivales-pelican.md) | Festivales reprogramados y ventana prime-time (FestivalAccessModule / WorldLifeModule) | F6 | P2 | CP-306, CP-601 | hecha |
| [CP-610](tareas/CP-610-limpieza-control-ir-a-velocidad-time.md) | Limpieza de control tras bloqueo de AccionIrA, velocidad residual de micro-wandering y saltos de reloj de prueba | F6 | P3 | CP-303, CP-601 | hecha |
| [CP-611](tareas/CP-611-reinicio-off-role-salto-reloj.md) | Tratamiento técnico off-role ante saltos de reloj (/time / p4e_time) en Pelican 4Ever | F6 | P1 | CP-606, CP-610 | hecha |
| [CP-612](tareas/CP-612-dialogo-precalculado-al-detectar-jugador.md) | Diálogo precalculado al detectar jugador (afirmación o pregunta con opciones y vuelta) sin esperas hardcoded | F6 | P1 | CP-503, CP-507, CP-606 | hecha |
| [CP-613](tareas/CP-613-iniciativa-acercarse-al-jugador.md) | Iniciativa esporádica del personaje para acercarse al jugador y entregarle el diálogo preparado | F6 | P2 | CP-302, CP-303, CP-612 | hecha |
| [CP-614](tareas/CP-614-api-lectura-extendida-corazon-y-pelican-ops.md) | Ampliar API de lectura de Corazón Pelican (/memoria, /escena, /resumen, /eventos) y catálogo pelican-ops | F6 | P1 | CP-203, CP-411, CP-413, CP-509 | hecha |
| [CP-615](tareas/CP-615-canvas-discord-correcciones-obras-talla-y-vinculos.md) | Corregir en el menú Canvas de Discord el portafolio de obras, escultura en mesa, vínculos por PlayerId, valencia y fechas | F6 | P1 | CP-414, CP-614 | hecha |
| [CP-616](tareas/CP-616-canvas-discord-nuevos-apartados-mod.md) | Articular nuevos apartados del mod en el menú Canvas de Discord (Routine & Schedule, Bonds & Mail, Valley Pulse) | F6 | P2 | CP-614, CP-615 | hecha |
| [CP-901](tareas/CP-901-adrs.md) | Redactar ADR-0001 a ADR-0006 | D | P2 | CP-001 | hecha |
| [CP-902](tareas/CP-902-preguntas-abiertas.md) | Decidir los pendientes de docs/decisiones.md (P-5…P-7, GSS §14 y otros) | D | P2 | — | hecha |
| [CP-903](tareas/CP-903-estado-y-ruta-del-proyecto.md) | Actualizar el estado del proyecto y la ruta de tareas listas | D | P2 | CP-901 | hecha |
| [CP-904](tareas/CP-904-vida-propia-del-habitante.md) | Revisar el diseño y las aceptaciones desde la vida propia del habitante | D | P1 | — | hecha |
| [CP-905](tareas/CP-905-revision-argon.md) | Registrar la revisión de Argón y la prueba de continuidad entre días | D | P1 | — | hecha |
| [CP-906](tareas/CP-906-evolucion-brain-agentes-y-conexion-mcp-pelican.md) | Evolucionar documentación a Project Brain (estándar Niu D'Ocells) y conectar contratos con MCP Pelican | D | P2 | CP-901 | hecha |
| [CP-910](tareas/CP-910-catalogo-hitos.md) | Catálogo de hitos elegibles y variaciones de los existentes | Futuro | profunda | CP-306, CP-208 | hecha |
| [CP-911](tareas/CP-911-intenciones-arnes-voyager.md) | Intenciones propias potenciadas con un ejecutor al estilo del arnés de Stardew Voyager | Futuro | profunda | CP-302, CP-306 | hecha |

## Trazabilidad de reglas (GSS §13)

Ninguna regla está vigente hasta que su guarda exista (moratoria de prosa).

| Regla | Guarda | Tarea |
| --- | --- | --- |
| R-01 | `EscenaDeterministaTests` | CP-104 |
| R-02 | `EscenaSinAlucinacionTests` | CP-104 |
| R-03 | `GradienteDetalleTests` | CP-103 |
| R-04 | `PresupuestoPulsionesTests` | CP-202 |
| R-05 | `CuerpoNoBloqueaTests` | CP-203 |
| R-06 | `ValidadorIntencionTests` | CP-301 |
| R-07 | `ActosAntesDeFraseTests` | CP-501 |
| R-08 | `ActoRegalaTests` | CP-501 |
| R-09 | `CompromisoSalienciaTests`, `ProrrogaCompromisoTests` | CP-502, CP-509 |
| R-10 | `MemoriaConPartidaTests`, `ObraTextoTests`, `RegalosHumorRelacionTests`, `EntregaObraTests`, `ExposicionObrasTests` | CP-107 (diario), CP-410 (obras en texto), CP-413 (humor y relaciones), CP-403 (cuadros), CP-417 (ver y recibir obras), CP-418 (obras expuestas) |
| R-11 | `DegradacionVanillaTests` | CP-303 |
| R-12 | `ConvivenciaValleyTalkTests` | CP-505 |
| R-13 | `EsquemaIntencionTests` | CP-002, CP-301 |
| R-14 | `LexicoUnicoTests` | CP-105 |
| R-15 | `MencionesAncladasTests` | CP-506 |
| R-16 | `CambioRutinaTests` | CP-212, CP-306 |

## Verificaciones

Estado de V-01…V-09 en la ADS §16; detalle en `docs/notas-juego.md`.
