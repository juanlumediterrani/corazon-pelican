# Contrato de Interoperabilidad · `Corazón Pelican ↔ Pelican 4Ever`

* **Estado:** Vigente (`EST-001` v1.2)
* **Última actualización:** 2026-12-08
* **Propietario:** Corazón Pelican (`repo_id="corazon-pelican"`) · Contraparte en `MCP Pelican`: `Pelican 4Ever` (`docs/host-api.md`, `ADR-0001`, `ADR-0002`, `ADR-0013`)

---

## 1. Descubrimiento Sin Acoplamiento de Ensamblados (`IPelicanApi`)

`Corazón Pelican` nunca enlaza DLLs de `Pelican 4Ever` en tiempo de compilación. El acoplamiento es completamente opcional vía `Helper.ModRegistry.GetApi<IPelicanApi>("Pelican4Ever.SVRTMP")` (`CorazonPelican/Framework/ModContext.cs` e `IPelicanApi.cs`).

Métodos consumidos sobre `Pelican4Ever.SVRTMP`:
- `RegisterPreSaveHook(Action)` / `UnregisterPreSaveHook(Action)` (`PersistenciaModule.cs`): sincroniza el volcado del estado del habitante justo antes de un checkpoint/guardado gestionado por `Pelican 4Ever`.
- `RegisterTimeJumpHook(Action<int, int>)` / `UnregisterTimeJumpHook(Action<int, int>)` (`HabitanteModule.cs`): notifica saltos de reloj autoritativos del host para coherencia de ventana y cadencia de pulsión.
- `bool IsNightHold()` y `bool IsRolloverBusy()`: congelan o degradan de forma segura decisiones de movimiento/diálogo cuando el servidor se encuentra en retención nocturna o transición de día (*rollover*). `HabitanteModule` aplica además `GuardaCicloPelican` (`CorazonPelican.Core/Tiempo/GuardaCicloPelican.cs`) sobre `IsNightHold()`, `IsRolloverBusy()` y una ventana de sincronización inicial de `2_000 ms` tras `SaveLoaded`, `DayStarted` o salida de *rollover* antes de emitir pulsos del sensorio a las `06:00`.

Cuando `Pelican4Ever.SVRTMP` no está presente, `ModoRelojEfectivo` degrada limpiamente a modo autónomo vanilla sin errores en consola.

---

## 2. Bus de Eventos del Host (`IntegracionPelicanModule`)

Cuando `CorazonConfig.PelicanApiUrl` está configurado (`CorazonPelican.Core/Config/CorazonConfig.cs`):
- `IntegracionPelicanModule` consulta en segundo plano `GET /api/v1/host/events?since={ultimoEventoId}` cada `2_000 ms` (`timeout = 5 s`), enviando opcionalmente `Authorization: Bearer <PelicanApiToken>`.
- Los eventos deserializados por `ConversorSucesosPelican.ParsearRespuestaJson` se encolan en `Context.SucesosPelican` (`CorazonPelican.Core/Sensorio/SucesosPelican.cs`) para su consumo seguro en el hilo principal en el siguiente tick de observación.
- Si `PelicanApiUrl` no está configurado o el host aún no arranca, el sondeo se omite o reintenta en silencio sin degradar la partida local.

---

## 3. Control de NPC y Convivencia (`modData["CorazonPelican.Control"]`)

- `ReclamacionNpc.ClaveControlModData = "CorazonPelican.Control"` se escribe en `NPC.modData` con `<motivo>@<timeOfDay>` mientras `Corazón Pelican` gobierna un habitante (junto con `ignoreScheduleToday = true` y gestión de `PathFindController` sin teletransporte visible).
- `CuerpoNpc` coordina movimientos, pausas y devolución de control sin destruir `NPC.Schedule`.
- `TallaModule.PrefijoModDataUbicacion = "CorazonPelican.Talla/"` (`GameLocation.modData["CorazonPelican.Talla/<personajeId>"]`, `ADR-0007`): el anfitrión publica únicamente el índice de celda visible (`0..8`) del atlas `assets/esculturas/tallas.png` sobre la ubicación de la mesa para renderizado en host y *farmhands*, mientras la pieza real persiste en `EstadoPartida` (cubierta por `RegisterPreSaveHook`). Cuando se archiva una pieza terminada (`talla="archivar"` tras 2 días de exhibición, `CP-414`), `MotorHabitante` mueve la pieza a `EsculturasTerminadas`, limpia `Escultura` y `TallaModule.SincronizarMesaPersonaje` elimina la clave de `modData`.
- **API HTTP de solo lectura del motor (`CP-203`, `CP-614`):** `GET /api/v1/salud`, `GET /api/v1/memoria/{personaje}` (incluye `talla`, `resumen_portafolio`, obras en estado `archivada` desde 0.3.2 (ADR-0011: siguen en `portafolio` pero no llegan a la mente), desde 0.3.1 `cuaderno[]` (últimas 10 semillas), `exposicion[]` (`obra_id`, `hueco`) y `sprites[]` (`obra_id`, `hash_sprite`, `png_base64` de las obras visuales), `compromisos[]` con estado/prórroga y `relaciones[]` con corazones, etiqueta y último regalo), `GET /api/v1/escena/{personaje}`, `GET /api/v1/estado/{personaje}` (telemetría completa de fecha, cuerpo, rutina/agenda, presupuesto de pulsos y tramos de apertura), `GET /api/v1/resumen` (estado agregado de época, fecha, retención/festival, resumen por habitante y últimos eventos) y `GET /api/v1/eventos`.
- En entornos headless/servidor (`Pelican 4Ever` / `HeadlessEventGuard`), el anfitrión ejecuta el bucle autoritativo (`HabitanteModule`, `PersistenciaModule`, `TallaModule`) mientras los farmhands reciben estado vía mensajes SMAPI.

---

## 4. Protocolo Multijugador de Diálogo y Prórroga por Carta

Definido en `CorazonPelican.Core/Dialogo/ProtocoloMultijugador.cs` y `CorazonPelican/Modules/{DialogoModule,CorreoProrrogaModule}.cs`:
- **Claves en `modData`:** `CorazonPelican.DialogoPreparado`, prefijo `CorazonPelican.DialogoUltimo.<playerId>` y `CorazonPelican.DialogoActivo`.
- **Mensajes de diálogo libre y regalos:** `CorazonPelican.Dialogo.Iniciar`, `CorazonPelican.Dialogo.Resultado`, `CorazonPelican.Dialogo.Consumido`, `CorazonPelican.Dialogo.EntregarIniciativa`, `CorazonPelican.Dialogo.ClienteIdioma`, `CorazonPelican.Regalo.Iniciar` (`ADR-0008`, `CP-413`).
- **Mensajes de prórroga por carta:** `CorazonPelican.Prorroga.SincronizarMail`, `CorazonPelican.Prorroga.AbrirCarta`, `CorazonPelican.Prorroga.MostrarPregunta`, `CorazonPelican.Prorroga.ResponderCarta`, `CorazonPelican.Prorroga.InvalidarMail`.
- **Entrega por carta de obras en texto (`ObrasTextoModule`, `CP-410`):** `ObrasTextoModule.PrefijoMailObraTexto = "CorazonPelican.ObraTexto."` inyecta entradas en `Data/Mail` y entrega cartas mediante `RequestSetMail` (cobrando precio fijo vía `SetIndividualMoney` en `vende`, sin tocar dinero en `regala`).
- **Obras visuales y portafolio (`ObrasModule`, `CP-403`, `CP-405`):** `ObrasModule.PrefijoMuebleObra = "CorazonPelican.Obra."` inyecta cuadros terminados en `Data/Furniture` y `Mods/CorazonPelican/Obras/<obraId>` reconstruidos desde `ObraPortafolio.PngBase64` tras recibir `POST /api/v1/obras/{obra_id}/sprite` (`ApiMotor.ProcesarSpriteObraAsync`). `cp_preparar_desinstalacion confirmar` exporta PNG+JSON a `~/Documentos/Niu D'Ocells/produccio/exportaciones/` y sustituye muebles por cuadros vanilla (`1280` / `1282`). Desde `CP-415` (`ADR-0009`) un cuadro solo acepta sprite en fase `cierre` (`obra_sin_cerrar` antes), y las obras pasan por cuaderno → borrador → reposo → revisión → cierre; la carta y el mueble siguen naciendo únicamente de obras terminadas.
- **El jugador ve y recibe las obras (`CP-417`):** `MotorHabitante.ObraEntregada(acto, obra, destinatarioRef)` se emite para **toda** obra tocada por `ensena`/`regala`/`vende` (se conserva `ObraTextoEntregada` solo para texto). El host la traduce con `PlanificadorEntregaObra.Planificar` (Core, sin SMAPI): `ensena` de texto abre `LetterViewerMenu` con `GestorPortafolio.FormatearLecturaObraTexto` (una obra `en_curso` se titula «… (borrador)»); `ensena` de cuadro con sprite abre `MenuObraVisual`; `regala`/`vende` de cuadro entrega el mueble `(F)CorazonPelican.Obra.<obraId>` al destinatario (inventario si cabe y es el jugador local; si no, carta `CorazonPelican.ObraRegalo.<obraId>` con `%item id … %%`), cobrando el precio fijo en `vende`. `Data/Furniture` mantiene el mueble mientras la obra tenga sprite y esté `terminada`, `colgada`, `regalada` o `vendida`. La presentación se abre solo en la pantalla del destinatario: en local se encola hasta que el jugador está libre; a un granjero remoto el anfitrión le envía `ProtocoloMultijugador.MsgObraMostrar` (`ObraMostrarRemota`: tipo, título, lectura o PNG). La opción del jugador `obra:ensenar` («¿Me enseñas en qué trabajas?») aparece con apertura `ensenar` y algo enseñable en el portafolio, y emite un pulso de interlocución (`MotorHabitante.PedirVerObra`).
- **Obras expuestas en casa (`ExposicionModule`, `CP-418`, [ADR-0010](adr/0010-obras-expuestas-en-casa.md)):** el personaje decide con `respuesta.exposicion` (`expone`/`retira`) a partir de `hechos.exposicion`, y el motor valida contra `huecos_exposicion` del perfil y el estado (`GestorExposicion`; lo expuesto queda `colgada` con `hueco`). `MotorHabitante.ExposicionActualizada` avisa al host, que en el anfitrión coloca o retira el mueble del hueco: el cuadro `CorazonPelican.Obra.<id>`, o el libro `CorazonPelican.ObraLibro.<id>` con la textura `Mods/CorazonPelican/ObraLibro`. Lo marca con `modData["CorazonPelican.Expuesta"] = "<personaje>|<hueco>|<obra>"` y lo reconcilia al cargar y al empezar el día. El clic sobre una obra expuesta se suprime y abre un menú (`OpcionesObraExpuesta`): «Mirar»/«Leer», y con el personaje presente «Preguntar», «Pedírsela» (apertura `regalar`) y «Comprarla» (apertura `encargos`). Las tres últimas solo emiten un pulso de interlocución (`MotorHabitante.PedirSobreObraExpuesta`). `cp_exposicion` lista y recoloca; `cp_preparar_desinstalacion` exporta los textos expuestos y retira esos muebles. Los granjeros remotos no tienen las entradas de `Data/Furniture` (CP-404) y no abren el menú.
- Invariante de frontera: este protocolo transporta estado y texto entre cliente y anfitrión dentro de Stardew; no mezcla canales de pensamiento de `mente/` entre jugadores.

---

## 5. Pruebas de Referencia y *Write-Back*

- Cualquier cambio en `IPelicanApi`, `IntegracionPelicanModule`, `ConversorSucesosPelican`, `TallaModule`, `ObrasTextoModule`, `ObrasModule`, `ExposicionModule` o `ProtocoloMultijugador` obliga a revisar compatibilidad con `Pelican4Ever` (`read_contract("pelican4ever", "host-api")` en `MCP Pelican`) y actualizar este documento en el mismo commit.
- Suite de referencia: `dotnet test CorazonPelican.sln -p:EnableModDeploy=false -p:EnableModZip=false` (`SucesosPelicanTests`, `ProtocoloMultijugador`, `DegradacionVanillaTests`, `LimpiezaControlCP610Tests`, `NightHoldArranqueTests`, `TallaMesaTests`, `ObraTextoTests`, `ObrasVisualesTests`, `RegalosHumorRelacionTests`, `BrainContractTests`).
