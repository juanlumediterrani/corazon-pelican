---
id: CP-217
titulo: Cortar bucle de pulsos por TerminarPlanIntencion, enfriamiento de intenciones y progreso real de AgendaDia
estado: hecha
fecha: 2026-12-08
prioridad: P1
hito: F2
depende_de: [CP-201, CP-202, CP-302, CP-306]
tipo: code-heavy
complejidad: media
duracion_min: 180
sensibilidad: public
reglas: [R-04, R-16]
---

## Objetivo

Eliminar el bucle de retroalimentación inmediata entre `EjecutorCuerpo.PlanTerminado` y `Disparadores.TerminarPlanIntencion` que agota los 10 pulsos ordinarios del día en menos de un minuto cada mañana, asegurar el avance real de estados en `AgendaDia` y sustituir los identificadores técnicos `int-N` por objetivos legibles en escena y pulsos.

## Diagnóstico (evidencia AWS 2026-12-08)

1. **Bucle síncrono `TerminarPlanIntencion`:** en `CorazonPelican.Core/Intencion/Cuerpo.cs`, las acciones instantáneas o de arranque inmediato (`AccionSentarse` ya en destino con `DuracionAsentamientoSentarseMs == 0`, `AccionMirar`, `AccionMurmurar`, `AccionVolverARutina` y `AccionDibujar` con `EsContinua = true`) llaman a `this.Cumplir()` dentro de `AlIniciar`. `AvanzarCola()` emite `PlanTerminado` en el mismo tick (`MotorHabitante.cs:586-600`) → `Disparadores.TerminarPlanIntencion` evalúa `UltimoPulsoMs > inicio` (siempre `false`) → encola `Motivos.Hito (int-N)` en `rutinaPendiente` (`Disparadores.cs:266-278`), la cual **omite `refractario.EnVentana`** (`Disparadores.cs:149-154`).
2. **Impacto medido en producción:**
   - **Elliott** quemó todo su cupo ordinario entre `05:00:01` y `05:00:54` UTC (día 26) y entre `06:50:00` y `06:50:43` UTC (días 27 y 28) sentado en `ElliottHouse`. En 4 días, `38` de `43` escenas (88 %) ocurrieron en `ElliottHouse`, y `0` en biblioteca (`ArchaeologyHouse`), puente, ribera o Pierre.
   - **Leah** sufrió ráfagas de 5–9 pulsos en 1 minuto repitiendo `volver_a_rutina` (`día 26 14:52`) o `dibujar nueva` (`día 27 07:50`). El `7 dic` a las `21:50`, al responder `volver_a_rutina` ante `Mon:2200`, disparó `int-1` 2 s después.
3. **Agenda con hitos pasados todavía `pendiente`:** cuando un pulso `int-N` o `deriva` entra a media tarde/noche y `disparo.Agenda` es nulo, `MotorHabitante.ConstruirAgenda` (`líneas 2115-2154`) proyecta la `AgendaActual` completa con entradas de horas ya pasadas (`Mon:900`, `Mon:1100`, `Mon:1700`) aún marcadas como `pendiente`, confundiendo al modelo.
4. **Fuga de ID técnico `int-N` en escena:** `MotorHabitante.cs` (`líneas 640, 799, 1356, 1539, 1727`) pasa `IntencionActivaVigente.Id` (`int-9`, `int-1`) como `ContextoEscena.IntencionActiva` y `Pulso.IntencionActiva.Objetivo`, generando prosa como *"You remain occupied with the idea of int-9."* y planes que reutilizan `"int-9"` como título u objetivo.

## Alcance

- **Cortar rebote inmediato de planes sin trabajo real o continuos:**
  - No emitir `hito: int-N` en `TerminarPlanIntencion` cuando el plan terminó sincrónicamente en el mismo ciclo de respuesta (sin ruta física ni espera real, p. ej. `sentarse + murmurar`, `volver_a_rutina`, `gesto`) o cuando termina abriendo una acción continua (`AccionDibujar`, `EsContinua == true`), cuyo cierre natural lo marca `guardar_cuaderno`, la transición o el siguiente hito de rutina.
  - Exigir además ventana refractaria / enfriamiento mínimo para hitos de `OrigenIntencion` (evitando cadenas `int-N -> int-(N+1)` en segundos) y respetar un techo de re-planificaciones por intención/franja para repartir los pulsos entre mañana, tarde y noche.
- **Sincronizar estado de `AgendaDia` al avanzar el reloj:**
  - Marcar automáticamente en `AgendaDia` como `cumplido` (o `saltado` si fue omitido/rebasado) los hitos cuya hora ya pasó respecto al reloj actual y cuya entrada quedó ejecutada, tanto al avanzar `Rutina` en `Disparadores` como al proyectar `ConstruirAgenda`.
- **Prosa limpia para `IntencionActiva`:**
  - En `MotorHabitante.cs`, pasar `IntencionActivaVigente.Objetivo` (texto legible) a `ContextoEscena.IntencionActiva` y a `Pulso.IntencionActiva.Objetivo`, reservando `int-N` únicamente para el identificador estructural `Pulso.IntencionActiva.Id`.

## Criterios de aceptación

- [x] `DisparadoresTests` y `MotorHabitanteTests`: un plan compuesto por `sentarse` en sitio + `murmurar`, o `volver_a_rutina`, o `dibujar` (`EsContinua = true`) **no** dispara un nuevo pulso `int-N` inmediato al concluir `AvanzarCola`.
- [x] Una simulación `FakeWorld` de jornada completa (06:00–24:00) con presupuesto 10+2 mantiene saldo disponible para los hitos de mañana, mediodía, tarde y noche sin agotarse en la primera hora.
- [x] `AgendaDia` no proyecta hitos anteriores a la hora vigente en estado `pendiente` cuando el personaje ya avanzó en la jornada.
- [x] Ninguna escena generada ni `pulso.intencion_activa.objetivo` contiene `int-\d+` como prosa; todo el conjunto de pruebas C# y Python pasa en verde.
