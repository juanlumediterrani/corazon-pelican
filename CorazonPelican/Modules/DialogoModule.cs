using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CorazonPelican.Adaptador;
using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Sensorio;
using CorazonPelican.Framework;
using HarmonyLib;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using CorazonPelican.Core.Idioma;

namespace CorazonPelican.Modules
{
    /// <summary>
    /// Módulo de diálogo (GSS §8, ADS §8, R-12, CP-010, CP-503):
    /// intercepta la conversación ordinaria en <c>NPC.checkAction</c> conservando amistad (+20), regalos y misiones,
    /// muestra el reflejo inmediato en &lt; 300 ms y espera la frase pensada o cae a vanilla si caduca.
    /// </summary>
    internal sealed class DialogoModule : IModule, IDisposable
    {
        private const string ClaveDialogoActivoModData = "CorazonPelican.DialogoActivo";
        private const string MsgClienteIdioma = "CorazonPelican.Dialogo.ClienteIdioma";

        private static DialogoModule? instanciaActiva;

        [ThreadStatic]
        private static bool enPrefixCheckAction;

        private readonly Dictionary<string, TurnoEnVivo> turnosActivos = new(StringComparer.Ordinal);
        private readonly Dictionary<(int Dia, string NpcName), string> clienteUltimoPorNpc = new();
        private readonly HashSet<string> avisosValleyTalkEmitidos = new(StringComparer.Ordinal);
        private string? idiomaClientePreferido;
        private ModContext? context;
        private Harmony? harmony;
        private bool parchesAplicados;

        private sealed class TurnoEnVivo
        {
            public string PersonajeId { get; init; } = "";
            public string NpcName { get; init; } = "";
            public string InterlocutorRef { get; init; } = "";
            public string Ubicacion { get; init; } = "";
            public long? PulsoId { get; init; }
            public long TargetPlayerId { get; init; }
        }

        private sealed class EstadoCapturaRegalo
        {
            public string PersonajeId { get; init; } = "";
            public string NpcName { get; init; } = "";
            public Farmer Giver { get; init; } = null!;
            public string? ObjetoId { get; init; }
            public string ObjetoNombre { get; init; } = "";
            public string Gusto { get; init; } = GustosRegalo.Neutral;
        }

        public string Nombre => "Dialogo";

        public LadoModulo Lado => LadoModulo.Ambos;

        /// <summary>Cierra turnos de diálogo activos en el anfitrión durante un reinicio técnico off-role (CP-611).</summary>
        public static void CancelarTurnosActivos()
        {
            var instancia = instanciaActiva;
            if (instancia is null)
            {
                return;
            }

            foreach (var turno in instancia.turnosActivos.Values.ToList())
            {
                var npc = Game1.getCharacterFromName(turno.NpcName);
                MarcarDialogoActivo(npc, false);
            }

            instancia.turnosActivos.Clear();
            instancia.clienteUltimoPorNpc.Clear();
        }

        public static string? ObtenerIdiomaClientePreferido()
            => instanciaActiva?.idiomaClientePreferido;

        public static void PublicarDialogoPreparadoEnNpc(string npcName, int dia, DialogoPreparado dialogo)
        {
            if (!Context.IsMainPlayer || string.IsNullOrWhiteSpace(npcName))
            {
                return;
            }

            var npc = Game1.getCharacterFromName(npcName);
            if (npc is null)
            {
                return;
            }

            npc.modData[ProtocoloMultijugador.ClaveDialogoPreparadoModData] = ProtocoloMultijugador.SerializarPreparado(dia, dialogo);
            foreach (var claveVieja in npc.modData.Keys
                .Where(k => k.StartsWith(ProtocoloMultijugador.PrefijoDialogoUltimoModData, StringComparison.Ordinal))
                .ToList())
            {
                var snap = ProtocoloMultijugador.DeserializarUltimoMensaje(npc.modData[claveVieja]);
                if (snap is null || snap.Dia < Math.Max(1, dia))
                {
                    npc.modData.Remove(claveVieja);
                }
            }
        }

        public static void LimpiarEstadoDialogoNpc(NPC? npc)
        {
            if (npc is not null)
            {
                npc.modData.Remove(ProtocoloMultijugador.ClaveDialogoPreparadoModData);
                foreach (var clave in npc.modData.Keys
                    .Where(k => k.StartsWith(ProtocoloMultijugador.PrefijoDialogoUltimoModData, StringComparison.Ordinal))
                    .ToList())
                {
                    npc.modData.Remove(clave);
                }
            }

            if (instanciaActiva is not null)
            {
                instanciaActiva.clienteUltimoPorNpc.Clear();
            }
        }

        /// <summary>
        /// Entrega el diálogo precalculado tras completar una iniciativa <c>acercarse_a</c> (CP-613),
        /// tanto si el objetivo es el jugador anfitrión como si es un farmhand remoto.
        /// </summary>
        public static void EntregarIniciativaDesdeMotor(string npcName, MotorHabitante motor, int dia, string objetivoRef)
        {
            var instancia = instanciaActiva;
            if (instancia?.context is null || !Context.IsMainPlayer || string.IsNullOrWhiteSpace(npcName) || string.IsNullOrWhiteSpace(objetivoRef))
            {
                return;
            }

            if (Game1.CurrentEvent != null || Game1.isFestival() || instancia.EstaValleyTalkActivo(motor.Perfil.Id, npcName))
            {
                return;
            }

            var npc = Game1.getCharacterFromName(npcName);
            if (npc is null || npc.IsInvisible || npc.isSleeping.Value)
            {
                return;
            }

            var instantaneo = motor.ConsultarDialogoInstantaneo(dia, objetivoRef, marcarSiEsAfirmacion: false);
            if (instantaneo.Modo is not (ModoDialogoInstantaneo.Afirmacion or ModoDialogoInstantaneo.Pregunta))
            {
                return;
            }

            var hostRef = ProtocoloMultijugador.ConstruirReferenciaGranjero(Game1.player.UniqueMultiplayerID);
            if (string.Equals(objetivoRef, hostRef, StringComparison.Ordinal))
            {
                if (Game1.dialogueUp || Game1.activeClickableMenu is not null || !Game1.player.CanMove || Game1.player.isRidingHorse())
                {
                    return;
                }

                instancia.AbrirDialogoInstantaneoEnPantalla(npc, npc.currentLocation, Game1.player, motor, dia, instantaneo);
                instancia.context.Monitor.Log($"[Dialogo:{motor.Perfil.Id}] Iniciativa entregada a {Game1.player.Name} ({instantaneo.Modo}).", LogLevel.Info);
                return;
            }

            if (!objetivoRef.StartsWith("farmer:", StringComparison.Ordinal)
                || !long.TryParse(objetivoRef.Substring("farmer:".Length), out var targetPlayerId))
            {
                return;
            }

            var preparado = motor.Dialogo.ObtenerPreparadoVigente(dia, objetivoRef);
            if (preparado is null)
            {
                return;
            }

            instancia.context.Helper.Multiplayer.SendMessage(
                new DialogoIniciativaRemota
                {
                    NpcName = npcName,
                    Dia = dia,
                    InstantaneaJson = ProtocoloMultijugador.SerializarPreparado(dia, preparado),
                },
                ProtocoloMultijugador.MsgDialogoEntregarIniciativa,
                new[] { instancia.context.Manifest.UniqueID },
                new[] { targetPlayerId });
        }

        public void Registrar(ModContext contexto)
        {
            this.context = contexto;
            instanciaActiva = this;
            this.AplicarParches();

            contexto.Helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
            contexto.Helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
            contexto.Helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
            contexto.Helper.Events.Multiplayer.ModMessageReceived += this.OnModMessageReceived;
            contexto.Helper.ConsoleCommands.Add(
                "cp_dialogo",
                "Inspecciona o prueba turnos de DialogoModule en vivo: cp_dialogo <estado|simular_respuesta <texto>|forzar_caducidad>.",
                this.OnComandoDialogo);
        }

        public void Dispose()
        {
            if (this.context is not null)
            {
                this.context.Helper.Events.GameLoop.SaveLoaded -= this.OnSaveLoaded;
                this.context.Helper.Events.GameLoop.UpdateTicked -= this.OnUpdateTicked;
                this.context.Helper.Events.GameLoop.ReturnedToTitle -= this.OnReturnedToTitle;
                this.context.Helper.Events.Multiplayer.ModMessageReceived -= this.OnModMessageReceived;
            }

            if (ReferenceEquals(instanciaActiva, this))
            {
                instanciaActiva = null;
            }

            if (this.parchesAplicados && this.harmony is not null)
            {
                this.harmony.UnpatchAll(this.harmony.Id);
                this.parchesAplicados = false;
            }

            this.turnosActivos.Clear();
            this.clienteUltimoPorNpc.Clear();
            this.idiomaClientePreferido = null;
        }

        private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
        {
            if (this.context is null || Context.IsMainPlayer)
            {
                return;
            }

            var codigo = LocalizedContentManager.LanguageCodeString(LocalizedContentManager.CurrentLanguageCode);
            if (string.IsNullOrWhiteSpace(codigo))
            {
                codigo = "en";
            }

            this.context.Helper.Multiplayer.SendMessage(
                codigo.Trim().ToLowerInvariant(),
                MsgClienteIdioma,
                new[] { this.context.Manifest.UniqueID },
                new[] { Game1.MasterPlayer.UniqueMultiplayerID });
        }

        private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
        {
            this.turnosActivos.Clear();
            this.clienteUltimoPorNpc.Clear();
            this.idiomaClientePreferido = null;
            ObservadorJuego.LimpiarRegalosRegistrados();
        }

        private void OnModMessageReceived(object? sender, ModMessageReceivedEventArgs e)
        {
            if (this.context is null
                || !Context.IsWorldReady
                || !string.Equals(e.FromModID, this.context.Manifest.UniqueID, StringComparison.Ordinal))
            {
                return;
            }

            if (Context.IsMainPlayer && e.Type == MsgClienteIdioma)
            {
                var idiomaRemoto = e.ReadAs<string>();
                if (!string.IsNullOrWhiteSpace(idiomaRemoto))
                {
                    this.idiomaClientePreferido = idiomaRemoto.Trim().ToLowerInvariant();
                    foreach (var motor in this.context.MotoresHabitante.Values)
                    {
                        motor.Idioma = this.idiomaClientePreferido;
                    }

                    this.context.Monitor.Log($"[Dialogo] Idioma preferido recibido del cliente: {this.idiomaClientePreferido}.", LogLevel.Trace);
                }

                return;
            }

            if (Context.IsMainPlayer && e.Type == ProtocoloMultijugador.MsgDialogoConsumido)
            {
                var consumo = e.ReadAs<DialogoConsumidoRemoto>();
                if (consumo is null || string.IsNullOrWhiteSpace(consumo.NpcName) || !this.context.MotorActivoEnPartida)
                {
                    return;
                }

                string? personajeId = null;
                foreach (var (id, perfil) in this.context.PersonajesGobernados)
                {
                    if (string.Equals(perfil.Npc, consumo.NpcName, StringComparison.Ordinal))
                    {
                        personajeId = id;
                        break;
                    }
                }

                if (personajeId is null || !this.context.MotoresHabitante.TryGetValue(personajeId, out var motor))
                {
                    return;
                }

                var dia = consumo.Dia > 0 ? consumo.Dia : CalendarioJuego.DiaJuegoActual();
                var farmerRef = ProtocoloMultijugador.ConstruirReferenciaGranjero(e.FromPlayerID);
                var farmerName = ObservadorJuego.ResolverNombreGranjero(null, e.FromPlayerID, consumo.FarmerName);
                var ahoraMs = this.context.RelojMs?.Invoke() ?? 0;

                var eleccion = motor.RegistrarConsumoDialogoInstantaneo(
                    dia,
                    Game1.timeOfDay,
                    farmerRef,
                    farmerName,
                    consumo.OpcionId,
                    consumo.UltimoMensaje,
                    ahoraMs);

                var mensajePersistir = !string.IsNullOrWhiteSpace(eleccion.Vuelta)
                    ? eleccion.Vuelta
                    : (consumo.UltimoMensaje?.Trim() ?? string.Empty);
                var npc = Game1.getCharacterFromName(motor.Perfil.Npc);
                if (npc is not null && !string.IsNullOrWhiteSpace(mensajePersistir))
                {
                    npc.modData[ProtocoloMultijugador.ClaveUltimoDialogoJugador(e.FromPlayerID)] =
                        ProtocoloMultijugador.SerializarUltimoMensaje(dia, mensajePersistir);
                }

                return;
            }

            if (Context.IsMainPlayer && e.Type == ProtocoloMultijugador.MsgRegaloIniciar)
            {
                var solicitud = e.ReadAs<RegaloSolicitudRemota>();
                if (solicitud is null
                    || string.IsNullOrWhiteSpace(solicitud.NpcName)
                    || string.IsNullOrWhiteSpace(solicitud.ObjetoNombre)
                    || !this.context.MotorActivoEnPartida)
                {
                    return;
                }

                if (!this.TryResolverPersonajeGobernado(solicitud.NpcName, out var personajeId)
                    || !this.context.MotoresHabitante.TryGetValue(personajeId, out var motor))
                {
                    return;
                }

                var npc = Game1.getCharacterFromName(motor.Perfil.Npc);
                var dia = CalendarioJuego.DiaJuegoActual();
                var gusto = GustosRegalo.Normalizar(solicitud.Gusto) ?? GustosRegalo.Neutral;
                ObservadorJuego.RegistrarRegaloRecibido(
                    dia,
                    motor.Perfil.Npc,
                    e.FromPlayerID,
                    solicitud.ObjetoId,
                    solicitud.ObjetoNombre,
                    gusto);

                var obs = this.ObtenerObservacionParaNpc(personajeId, motor, npc);
                var ahoraMs = this.context.RelojMs?.Invoke() ?? 0;
                var interlocutorRef = ProtocoloMultijugador.ConstruirReferenciaGranjero(e.FromPlayerID);
                var interlocutorNombre = ObservadorJuego.ResolverNombreGranjero(null, e.FromPlayerID, solicitud.FarmerName);
                this.SuscribirResultadoDialogoSiFalta(personajeId, motor);

                var enEvento = Game1.CurrentEvent != null || Game1.isFestival();
                var reaccion = motor.IniciarTurnoRegalo(
                    obs,
                    interlocutorRef,
                    interlocutorNombre,
                    solicitud.ObjetoId,
                    solicitud.ObjetoNombre,
                    gusto,
                    ahoraMs,
                    reaccionMs: 0,
                    enEvento: enEvento,
                    valleyTalkActivo: this.EstaValleyTalkActivo(personajeId, motor.Perfil.Npc));

                if (!string.IsNullOrWhiteSpace(reaccion.FraseAnticipada))
                {
                    this.context.Helper.Multiplayer.SendMessage(
                        new DialogoResultadoRemoto
                        {
                            NpcName = motor.Perfil.Npc,
                            Tipo = "frase",
                            Frase = reaccion.FraseAnticipada,
                        },
                        ProtocoloMultijugador.MsgDialogoResultado,
                        new[] { this.context.Manifest.UniqueID },
                        new[] { e.FromPlayerID });
                    return;
                }

                this.turnosActivos[personajeId] = new TurnoEnVivo
                {
                    PersonajeId = personajeId,
                    NpcName = motor.Perfil.Npc,
                    InterlocutorRef = interlocutorRef,
                    Ubicacion = npc?.currentLocation?.NameOrUniqueName ?? string.Empty,
                    PulsoId = reaccion.Pulso?.Id,
                    TargetPlayerId = e.FromPlayerID,
                };
                return;
            }

            if (Context.IsMainPlayer && e.Type == ProtocoloMultijugador.MsgDialogoIniciar)
            {
                var solicitud = e.ReadAs<DialogoSolicitudRemota>();
                if (!ProtocoloMultijugador.EsPeticionDialogoValida(solicitud) || !this.context.MotorActivoEnPartida)
                {
                    return;
                }

                string? personajeId = null;
                foreach (var (id, perfil) in this.context.PersonajesGobernados)
                {
                    if (string.Equals(perfil.Npc, solicitud!.NpcName, StringComparison.Ordinal))
                    {
                        personajeId = id;
                        break;
                    }
                }

                if (personajeId is null || !this.context.MotoresHabitante.TryGetValue(personajeId, out var motor))
                {
                    return;
                }

                var npc = Game1.getCharacterFromName(motor.Perfil.Npc);
                var obs = this.context.ProveedorObservacion?.Invoke(personajeId)
                    ?? motor.UltimaObservacion
                    ?? new Observacion(
                        CalendarioJuego.DiaJuegoActual(),
                        Game1.timeOfDay,
                        npc?.currentLocation?.NameOrUniqueName ?? string.Empty,
                        npc?.TilePoint.X ?? 0,
                        npc?.TilePoint.Y ?? 0,
                        1.0,
                        "soleado",
                        Array.Empty<EntidadObservada>());

                var ahoraMs = this.context.RelojMs?.Invoke() ?? 0;
                var interlocutorRef = ProtocoloMultijugador.ConstruirReferenciaGranjero(e.FromPlayerID);
                var interlocutorNombre = ObservadorJuego.ResolverNombreGranjero(null, e.FromPlayerID, solicitud!.FarmerName);
                this.SuscribirResultadoDialogoSiFalta(personajeId, motor);

                var enEvento = Game1.CurrentEvent != null || Game1.isFestival();
                var reaccion = motor.IniciarTurnoDialogo(
                    obs,
                    interlocutorRef,
                    interlocutorNombre,
                    ahoraMs,
                    reaccionMs: 0,
                    enEvento: enEvento,
                    valleyTalkActivo: this.EstaValleyTalkActivo(personajeId, motor.Perfil.Npc));

                if (!string.IsNullOrWhiteSpace(reaccion.FraseAnticipada))
                {
                    this.context.Helper.Multiplayer.SendMessage(
                        new DialogoResultadoRemoto
                        {
                            NpcName = motor.Perfil.Npc,
                            Tipo = "frase",
                            Frase = reaccion.FraseAnticipada,
                        },
                        ProtocoloMultijugador.MsgDialogoResultado,
                        new[] { this.context.Manifest.UniqueID },
                        new[] { e.FromPlayerID });
                    return;
                }

                this.turnosActivos[personajeId] = new TurnoEnVivo
                {
                    PersonajeId = personajeId,
                    NpcName = motor.Perfil.Npc,
                    InterlocutorRef = interlocutorRef,
                    Ubicacion = npc?.currentLocation?.NameOrUniqueName ?? string.Empty,
                    PulsoId = reaccion.Pulso?.Id,
                    TargetPlayerId = e.FromPlayerID,
                };
                return;
            }

            if (!Context.IsMainPlayer && e.Type == ProtocoloMultijugador.MsgDialogoEntregarIniciativa)
            {
                var iniciativa = e.ReadAs<DialogoIniciativaRemota>();
                if (iniciativa is null
                    || string.IsNullOrWhiteSpace(iniciativa.NpcName)
                    || Game1.dialogueUp
                    || Game1.activeClickableMenu is not null
                    || Game1.player is null
                    || !Game1.player.CanMove
                    || Game1.player.isRidingHorse())
                {
                    return;
                }

                var npc = Game1.getCharacterFromName(iniciativa.NpcName);
                if (npc is null || npc.currentLocation != Game1.currentLocation)
                {
                    return;
                }

                var dia = iniciativa.Dia > 0 ? iniciativa.Dia : CalendarioJuego.DiaJuegoActual();
                var instantaneo = ProtocoloMultijugador.ResolverDialogoDesdeInstantaneas(
                    dia,
                    Game1.player.UniqueMultiplayerID,
                    jsonUltimo: null,
                    jsonPreparado: iniciativa.InstantaneaJson);
                if (instantaneo.Modo is ModoDialogoInstantaneo.Afirmacion or ModoDialogoInstantaneo.Pregunta)
                {
                    this.AbrirDialogoInstantaneoEnPantalla(npc, npc.currentLocation, Game1.player, motor: null, dia, instantaneo);
                }

                return;
            }

            if (!Context.IsMainPlayer && e.Type == ProtocoloMultijugador.MsgDialogoResultado)
            {
                var resultado = e.ReadAs<DialogoResultadoRemoto>();
                if (resultado is null || string.IsNullOrWhiteSpace(resultado.NpcName))
                {
                    return;
                }

                var npc = Game1.getCharacterFromName(resultado.NpcName);
                if (npc is null)
                {
                    return;
                }

                if (Game1.activeClickableMenu is DialogueBox)
                {
                    Game1.exitActiveMenu();
                }

                npc.CurrentDialogue.Clear();
                if (string.Equals(resultado.Tipo, "frase", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(resultado.Frase))
                {
                    npc.CurrentDialogue.Push(new Dialogue(npc, null, resultado.Frase));
                }
                else
                {
                    npc.doEmote(GestorDialogo.EmoteCaducado);
                    if (Game1.player is not null && Game1.player.friendshipData.TryGetValue(npc.Name, out var amistad))
                    {
                        var corazones = amistad.Points / 250;
                        if (!npc.checkForNewCurrentDialogue(corazones))
                        {
                            npc.checkForNewCurrentDialogue(corazones, noPreface: true);
                        }
                    }

                    if (npc.CurrentDialogue.Count == 0)
                    {
                        npc.CurrentDialogue.Push(new Dialogue(npc, null, GestorDialogo.TextoCaducado));
                    }
                }

                Game1.drawDialogue(npc);
            }
        }

        private void AplicarParches()
        {
            if (this.context is null || this.parchesAplicados)
            {
                return;
            }

            var metodoCheckAction = AccessTools.Method(
                typeof(NPC),
                nameof(NPC.checkAction),
                new[] { typeof(Farmer), typeof(GameLocation) });

            if (metodoCheckAction is null)
            {
                this.context.Monitor.Log("[DialogoModule] No se encontró NPC.checkAction(Farmer, GameLocation).", LogLevel.Error);
                return;
            }

            this.harmony = new Harmony($"{this.context.Manifest.UniqueID}.Dialogo");
            this.harmony.Patch(
                original: metodoCheckAction,
                prefix: new HarmonyMethod(typeof(DialogoModule), nameof(PrefixCheckAction)));

            var metodoReceiveGift = AccessTools.Method(
                typeof(NPC),
                nameof(NPC.receiveGift),
                new[] { typeof(StardewValley.Object), typeof(Farmer), typeof(bool), typeof(float), typeof(bool) });
            if (metodoReceiveGift is not null)
            {
                this.harmony.Patch(
                    original: metodoReceiveGift,
                    prefix: new HarmonyMethod(typeof(DialogoModule), nameof(PrefixReceiveGift)),
                    postfix: new HarmonyMethod(typeof(DialogoModule), nameof(PostfixReceiveGift)));
                this.context.Monitor.Log("[DialogoModule] Parches sobre NPC.checkAction y NPC.receiveGift registrados.", LogLevel.Trace);
            }
            else
            {
                this.context.Monitor.Log("[DialogoModule] Prefijo sobre NPC.checkAction registrado (receiveGift no localizado).", LogLevel.Warn);
            }

            this.parchesAplicados = true;
        }

        private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
        {
            if (this.context is null || !Context.IsWorldReady || !Context.IsMainPlayer)
            {
                return;
            }

            if (Game1.activeClickableMenu is not DialogueBox)
            {
                this.LimpiarMarcasDialogoActivo();
            }

            if (this.turnosActivos.Count == 0)
            {
                return;
            }

            var ahoraMs = this.context.RelojMs?.Invoke() ?? 0;
            var dia = CalendarioJuego.DiaJuegoActual();
            var hora = Game1.timeOfDay;

            foreach (var personajeId in this.turnosActivos.Keys.ToList())
            {
                if (!this.turnosActivos.TryGetValue(personajeId, out var turno)
                    || !this.context.MotoresHabitante.TryGetValue(personajeId, out var motor))
                {
                    this.turnosActivos.Remove(personajeId);
                    continue;
                }

                var npc = Game1.getCharacterFromName(turno.NpcName);
                var jugadorTurno = turno.TargetPlayerId == Game1.player.UniqueMultiplayerID
                    ? Game1.player
                    : Game1.GetPlayer(turno.TargetPlayerId, onlyOnline: true);
                var presente = EstaInterlocutorPresente(npc, jugadorTurno);

                var res = motor.EvaluarTickDialogo(ahoraMs, presente, dia, hora, turno.InterlocutorRef);
                if (res.Desenlace == DesenlaceTurnoDialogo.CaducadoCaerAVanilla)
                {
                    this.turnosActivos.Remove(personajeId);
                    this.MostrarCaidaAVanilla(npc, turno);
                }
                else if (!motor.Dialogo.HayTurnoActivo)
                {
                    this.turnosActivos.Remove(personajeId);
                }
            }
        }

        private void OnComandoDialogo(string comando, string[] args)
        {
            if (this.context is null || !Context.IsWorldReady || !Context.IsMainPlayer)
            {
                this.context?.Monitor.Log("[Dialogo] Carga una partida en el anfitrión primero.", LogLevel.Warn);
                return;
            }

            var sub = args.Length > 0 ? args[0].ToLowerInvariant() : "estado";
            if (sub == "estado")
            {
                foreach (var (id, motor) in this.context.MotoresHabitante)
                {
                    this.context.Monitor.Log(
                        $"[Dialogo:{id}] menteHabilitada={motor.MenteHabilitada} menteCaida={motor.EstaMenteCaida} " +
                        $"turnoActivo={motor.Dialogo.HayTurnoActivo} pulsoId={motor.Dialogo.PulsoTurnoActivoId?.ToString() ?? "-"} " +
                        $"valleyTalk={this.EstaValleyTalkActivo(id, motor.Perfil.Npc)}",
                        LogLevel.Info);
                }

                return;
            }

            if (sub == "simular_respuesta" && args.Length >= 2)
            {
                var texto = string.Join(' ', args.Skip(1));
                var primero = this.turnosActivos.Values.FirstOrDefault();
                if (primero is null || !this.context.MotoresHabitante.TryGetValue(primero.PersonajeId, out var motor) || primero.PulsoId is null)
                {
                    this.context.Monitor.Log("[Dialogo] No hay turno activo esperando respuesta.", LogLevel.Warn);
                    return;
                }

                var resultado = this.context.Api.ProcesarRespuestaEnHiloPrincipal(new Respuesta
                {
                    Epoca = this.context.Api.EpocaVigente ?? string.Empty,
                    BasadaEn = primero.PulsoId.Value,
                    Pensamiento = "Respuesta simulada en vivo para CP-503.",
                    Frase = texto,
                });

                this.context.Monitor.Log($"[Dialogo] Respuesta aplicada: estado={resultado.Estado}", LogLevel.Info);
                return;
            }

            if (sub == "texto_libre")
            {
                var primerPersonaje = this.context.MotoresHabitante.FirstOrDefault();
                if (primerPersonaje.Value is null)
                {
                    this.context.Monitor.Log("[Dialogo] No hay personaje gobernado cargado.", LogLevel.Warn);
                    return;
                }

                var obs = this.context.ProveedorObservacion?.Invoke(primerPersonaje.Key)
                    ?? primerPersonaje.Value.UltimaObservacion;
                if (obs is null)
                {
                    this.context.Monitor.Log("[Dialogo] No hay observación disponible.", LogLevel.Warn);
                    return;
                }

                var interlocutorRef = $"farmer:{Game1.player.UniqueMultiplayerID}";
                this.AbrirMenuTextoLibre(primerPersonaje.Key, primerPersonaje.Value.Perfil.Npc, obs, interlocutorRef);
                this.context.Monitor.Log("[Dialogo] MenuTextoLibre abierto para prueba interactiva.", LogLevel.Info);
                return;
            }

            if (sub == "hablar")
            {
                var objetivo = args.Length >= 2 ? args[1] : "Leah";
                var npc = Game1.getCharacterFromName(objetivo);
                if (npc is null || Game1.currentLocation is null)
                {
                    this.context.Monitor.Log($"[Dialogo] NPC '{objetivo}' no encontrado.", LogLevel.Warn);
                    return;
                }

                npc.checkAction(Game1.player, Game1.currentLocation);
                return;
            }

            if (sub == "regalar" && args.Length >= 2)
            {
                var objetivo = args[1];
                var npc = Game1.getCharacterFromName(objetivo);
                if (npc is null || Game1.player is null)
                {
                    this.context.Monitor.Log($"[Dialogo] NPC '{objetivo}' no encontrado.", LogLevel.Warn);
                    return;
                }

                var itemId = args.Length >= 3 ? args[2] : Game1.player.ActiveObject?.QualifiedItemId;
                if (string.IsNullOrWhiteSpace(itemId))
                {
                    this.context.Monitor.Log("[Dialogo] Indica itemId o sostén un objeto en la mano.", LogLevel.Warn);
                    return;
                }

                var ok = this.IntentarEntregarRegaloDesdeOpcion(npc, Game1.player, itemId);
                this.context.Monitor.Log(
                    ok ? $"[Dialogo] Regalo '{itemId}' entregado a {npc.Name}." : $"[Dialogo] No se pudo entregar '{itemId}' a {npc.Name}.",
                    ok ? LogLevel.Info : LogLevel.Warn);
                return;
            }

            this.context.Monitor.Log("[Dialogo] Uso: cp_dialogo estado | cp_dialogo simular_respuesta <texto> | cp_dialogo texto_libre | cp_dialogo hablar [npc] | cp_dialogo regalar <npc> [itemId]", LogLevel.Warn);
        }

        private bool EstaValleyTalkActivo(string personajeId, string npcName)
        {
            if (this.context is null)
            {
                return false;
            }

            var mods = this.context.Helper.ModRegistry
                .GetAll()
                .Select(m => new ModInstaladoResumen(m.Manifest.UniqueID, m.Manifest.Name, m.Manifest.Author))
                .ToList();

            var ceder = ConvivenciaValleyTalk.DebeCederAVanilla(
                personajeId,
                npcName,
                mods,
                this.context.Config.ValleyTalkDesactivadoPara);

            if (ceder && this.avisosValleyTalkEmitidos.Add(personajeId))
            {
                var vt = ConvivenciaValleyTalk.DetectarValleyTalk(mods);
                this.context.Monitor.Log(
                    ConvivenciaValleyTalk.ConstruirAvisoConsola(personajeId, npcName, vt?.UniqueId),
                    LogLevel.Warn);
            }

            return ceder;
        }

        private void SuscribirResultadoDialogoSiFalta(string personajeId, MotorHabitante motor)
        {
            motor.ResultadoDialogoDisponible -= this.OnResultadoDialogoDisponible;
            motor.ResultadoDialogoDisponible += this.OnResultadoDialogoDisponible;
        }

        private void OnResultadoDialogoDisponible(DesenlaceDialogoTurno res)
        {
            if (this.context is null)
            {
                return;
            }

            if (res.Desenlace == DesenlaceTurnoDialogo.MostrarFrasePensada && !string.IsNullOrWhiteSpace(res.Frase))
            {
                var primerTurno = this.turnosActivos.Values.FirstOrDefault();
                if (primerTurno is null)
                {
                    return;
                }

                var npc = Game1.getCharacterFromName(primerTurno.NpcName);
                if (primerTurno.TargetPlayerId != Game1.player.UniqueMultiplayerID)
                {
                    this.context.Helper.Multiplayer.SendMessage(
                        new DialogoResultadoRemoto
                        {
                            NpcName = primerTurno.NpcName,
                            Tipo = "frase",
                            Frase = res.Frase,
                        },
                        ProtocoloMultijugador.MsgDialogoResultado,
                        new[] { this.context.Manifest.UniqueID },
                        new[] { primerTurno.TargetPlayerId });
                    this.context.Monitor.Log(
                        $"[Dialogo:{primerTurno.PersonajeId}] Frase pensada enviada a farmhand {primerTurno.TargetPlayerId}: \"{res.Frase}\"",
                        LogLevel.Info);
                }
                else if (npc is not null)
                {
                    if (Game1.activeClickableMenu is DialogueBox)
                    {
                        Game1.exitActiveMenu();
                    }

                    npc.CurrentDialogue.Clear();
                    npc.CurrentDialogue.Push(new Dialogue(npc, null, res.Frase));
                    MarcarDialogoActivo(npc, true);
                    Game1.drawDialogue(npc);
                    this.context.Monitor.Log(
                        $"[Dialogo:{primerTurno.PersonajeId}] Frase pensada mostrada para {npc.Name}: \"{res.Frase}\"",
                        LogLevel.Info);
                }

                this.turnosActivos.Remove(primerTurno.PersonajeId);
            }
        }

        private static void MarcarDialogoActivo(NPC? npc, bool activo)
        {
            if (npc is null)
            {
                return;
            }

            if (activo)
            {
                npc.modData[ClaveDialogoActivoModData] = "1";
            }
            else
            {
                npc.modData.Remove(ClaveDialogoActivoModData);
            }
        }

        private void LimpiarMarcasDialogoActivo()
        {
            if (this.context is null)
            {
                return;
            }

            foreach (var perfil in this.context.PersonajesGobernados.Values)
            {
                var npc = Game1.getCharacterFromName(perfil.Npc);
                if (npc is not null && npc.modData.ContainsKey(ClaveDialogoActivoModData))
                {
                    npc.modData.Remove(ClaveDialogoActivoModData);
                }
            }
        }

        private void MostrarCaidaAVanilla(NPC? npc, TurnoEnVivo turno)
        {
            if (this.context is not null && turno.TargetPlayerId != Game1.player.UniqueMultiplayerID)
            {
                this.context.Helper.Multiplayer.SendMessage(
                    new DialogoResultadoRemoto
                    {
                        NpcName = turno.NpcName,
                        Tipo = "vanilla",
                    },
                    ProtocoloMultijugador.MsgDialogoResultado,
                    new[] { this.context.Manifest.UniqueID },
                    new[] { turno.TargetPlayerId });
                return;
            }

            if (npc is null)
            {
                return;
            }

            MarcarDialogoActivo(npc, false);
            npc.doEmote(GestorDialogo.EmoteCaducado);
            if (Game1.activeClickableMenu is DialogueBox)
            {
                Game1.exitActiveMenu();
            }

            npc.CurrentDialogue.Clear();
            if (Game1.player is not null && Game1.player.friendshipData.TryGetValue(npc.Name, out var amistad))
            {
                var corazones = amistad.Points / 250;
                if (!npc.checkForNewCurrentDialogue(corazones))
                {
                    npc.checkForNewCurrentDialogue(corazones, noPreface: true);
                }
            }

            if (npc.CurrentDialogue.Count == 0)
            {
                npc.CurrentDialogue.Push(new Dialogue(npc, null, GestorDialogo.TextoCaducado));
            }

            Game1.drawDialogue(npc);
            this.context?.Monitor.Log(
                $"[Dialogo:{turno.PersonajeId}] Pulso caducado -> caída a diálogo vanilla para {npc.Name}.",
                LogLevel.Info);
        }

        /// <summary>Construye las opciones de diálogo del jugador leyendo inventario real y amistad en Stardew (CP-504).</summary>
        public IReadOnlyList<OpcionJugador> ConstruirOpcionesParaJugadorEnVivo(
            MotorHabitante motor,
            Farmer who,
            IReadOnlyList<PropuestaEncargo>? encargosDisponibles = null,
            int maxOpciones = 3)
        {
            var corazones = who.getFriendshipHeartLevelForNPC(motor.Perfil.Npc);
            var inventario = new List<ObjetoInventarioJugador>();
            foreach (var item in who.Items)
            {
                if (item is null || item.Stack <= 0 || string.IsNullOrWhiteSpace(item.QualifiedItemId))
                {
                    continue;
                }

                inventario.Add(new ObjetoInventarioJugador(
                    item.QualifiedItemId,
                    item.DisplayName,
                    EsRegalable: item.canBeGivenAsGift(),
                    Cantidad: item.Stack));
            }

            return motor.ConstruirOpcionesJugador(
                corazones,
                inventario,
                encargosDisponibles ?? Array.Empty<PropuestaEncargo>(),
                maxOpciones: maxOpciones);
        }

        /// <summary>
        /// El jugador eligió «¿Me enseñas en qué trabajas?»: consume la pregunta preparada y emite un pulso de
        /// interlocución con esa petición para que la mente decida si responde con <c>ensena</c> (CP-417).
        /// </summary>
        private bool PedirVerObraDesdeOpcion(NPC npc, MotorHabitante motor, Farmer who, int diaActual)
        {
            if (this.context is null || !Context.IsMainPlayer || !this.TryResolverPersonajeGobernado(npc.Name, out var personajeId))
            {
                return false;
            }

            var etiqueta = GeneradorOpcionesJugador.EtiquetaPedirVerObra();
            this.RegistrarConsumoLocalYRemoto(npc, motor, who, diaActual, GeneradorOpcionesJugador.IdPedirVerObra, etiqueta);
            var observacion = this.ObtenerObservacionParaNpc(personajeId, motor, npc);
            var farmerRef = ProtocoloMultijugador.ConstruirReferenciaGranjero(who.UniqueMultiplayerID);
            var pulso = motor.PedirVerObra(observacion, farmerRef, this.context.RelojMs?.Invoke() ?? 0);
            this.context.Monitor.Log(
                pulso is null
                    ? $"[Dialogo:{personajeId}] {who.Name} pidió ver la obra de {npc.Name}, pero no hay nada que enseñar."
                    : $"[Dialogo:{personajeId}] {who.Name} pidió ver la obra de {npc.Name} → pulso {pulso.Id}.",
                LogLevel.Info);
            return pulso is not null;
        }

        /// <summary>Abre el menú nativo de texto libre para «Decir otra cosa…» y envía la frase tal cual al motor (CP-504).</summary>
        public void AbrirMenuTextoLibre(
            string personajeId,
            string npcName,
            Observacion observacion,
            string interlocutorRef)
        {
            if (this.context is null || !this.context.MotoresHabitante.TryGetValue(personajeId, out var motor))
            {
                return;
            }

            Game1.activeClickableMenu = new MenuTextoLibre(
                TextosMotor.F("¿Qué quieres decirle a {0}?", npcName),
                texto =>
                {
                    var ahoraMs = this.context.RelojMs?.Invoke() ?? 0;
                    motor.EnviarTextoLibreJugador(observacion, interlocutorRef, texto, ahoraMs);
                });
        }

        private static bool EstaInterlocutorPresente(NPC? npc, Farmer? player)
        {
            if (npc?.currentLocation is null || player?.currentLocation is null)
            {
                return false;
            }

            if (!string.Equals(npc.currentLocation.NameOrUniqueName, player.currentLocation.NameOrUniqueName, StringComparison.Ordinal))
            {
                return false;
            }

            var dist = Math.Abs(npc.TilePoint.X - player.TilePoint.X) + Math.Abs(npc.TilePoint.Y - player.TilePoint.Y);
            return dist <= 4;
        }

        private static bool PrefixCheckAction(NPC __instance, Farmer who, GameLocation l, ref bool __result)
        {
            var instancia = instanciaActiva;
            if (instancia?.context is null || enPrefixCheckAction || !Context.IsWorldReady || who is null || !who.IsLocalPlayer || __instance is null)
            {
                return true;
            }

            if (!instancia.context.EstaActivo)
            {
                return true;
            }

            if (Context.IsMainPlayer && !instancia.context.MotorActivoEnPartida)
            {
                return true;
            }

            string? personajeId = null;
            foreach (var (id, perfil) in instancia.context.PersonajesGobernados)
            {
                if (string.Equals(perfil.Npc, __instance.Name, StringComparison.Ordinal))
                {
                    personajeId = id;
                    break;
                }
            }

            if (personajeId is null)
            {
                return true;
            }

            var enEvento = Game1.CurrentEvent != null || Game1.isFestival();
            MotorHabitante? motor = null;
            if (Context.IsMainPlayer)
            {
                if (!instancia.context.MotoresHabitante.TryGetValue(personajeId, out motor))
                {
                    return true;
                }

                var decision = GestorDialogo.EvaluarIntercepcion(new ContextoIntercepcionDialogo(
                    motor.MenteHabilitada && instancia.context.Config.MenteHabilitada,
                    motor.EstaMenteCaida,
                    enEvento,
                    instancia.EstaValleyTalkActivo(personajeId, __instance.Name)));

                if (!decision.Interceptar)
                {
                    return true;
                }
            }
            else
            {
                var decisionCliente = GestorDialogo.EvaluarIntercepcion(new ContextoIntercepcionDialogo(
                    instancia.context.Config.MenteHabilitada,
                    MenteCaida: false,
                    enEvento,
                    instancia.EstaValleyTalkActivo(personajeId, __instance.Name)));

                if (!decisionCliente.Interceptar)
                {
                    return true;
                }
            }

            enPrefixCheckAction = true;
            try
            {
                // 1. Guardas iniciales vanilla (NPC.cs:2467-2483, 2669, 873).
                if (__instance.IsInvisible
                    || __instance.isSleeping.Value
                    || !who.CanMove
                    || __instance.SimpleNonVillagerNPC
                    || !__instance.canTalk())
                {
                    return true;
                }

                // 2. Primer contacto: inicializar entrada de amistad (NPC.cs:2512-2514).
                if (__instance.CanReceiveGifts() && !who.friendshipData.ContainsKey(__instance.Name))
                {
                    who.friendshipData.Add(__instance.Name, new Friendship(0));
                }

                // 3. Misiones con diálogo propio al socializar (NPC.cs:2522-2526).
                if (who.NotifyQuests(quest => quest.OnNpcSocialized(__instance)) && Game1.dialogueUp)
                {
                    __instance.faceTowardFarmerForPeriod(6000, 3, faceAway: false, who);
                    __result = true;
                    return false;
                }

                // 4. Cónyuge: Stardrop, beso matinal o diálogo matrimonial (NPC.cs:2569-2668, 2726-2739).
                who.friendshipData.TryGetValue(__instance.Name, out var amistad);
                if (string.Equals(__instance.Name, who.spouse, StringComparison.Ordinal))
                {
                    var tieneStardrop = amistad is not null && amistad.Points >= 3125 && !who.mailReceived.Contains("CF_Spouse");
                    var candidatoBeso = __instance.Sprite.CurrentAnimation == null
                        && !__instance.hasTemporaryMessageAvailable()
                        && __instance.currentMarriageDialogue.Count == 0
                        && __instance.CurrentDialogue.Count == 0
                        && Game1.timeOfDay < 2200
                        && !__instance.isMoving()
                        && who.ActiveObject == null;
                    var tieneDialogoMatrimonial = __instance.shouldSayMarriageDialogue.Value && __instance.currentMarriageDialogue.Count > 0;
                    if (tieneStardrop || candidatoBeso || tieneDialogoMatrimonial)
                    {
                        return true;
                    }
                }

                // 5. Regalos, ramos, colgantes y entregas de misión (NPC.cs:1713-1775, 2761, 2782).
                if (who.ActiveObject != null && !who.isRidingHorse() && __instance.tryToReceiveActiveObject(who, probe: true))
                {
                    return true;
                }

                // 6. Enfriamiento de mensaje silencioso temporal (NPC.cs:4335).
                if (__instance.isOnSilentTemporaryMessage())
                {
                    return true;
                }

                // 7. Diálogo precalculado al detectar jugador (afirmación o pregunta con opciones y vuelta)
                // o repetición de la última vuelta del día; sin espera artificial ni fallback en bucle (CP-612).
                var diaActual = CalendarioJuego.DiaJuegoActual();
                var farmerRef = ProtocoloMultijugador.ConstruirReferenciaGranjero(who.UniqueMultiplayerID);
                DialogoInstantaneo instantaneo;

                if (Context.IsMainPlayer)
                {
                    instantaneo = motor!.ConsultarDialogoInstantaneo(diaActual, farmerRef, marcarSiEsAfirmacion: false);
                }
                else
                {
                    string? jsonUltimo = null;
                    if (instancia.clienteUltimoPorNpc.TryGetValue((diaActual, __instance.Name), out var ultimoLocal)
                        && !string.IsNullOrWhiteSpace(ultimoLocal))
                    {
                        jsonUltimo = ProtocoloMultijugador.SerializarUltimoMensaje(diaActual, ultimoLocal);
                    }
                    else
                    {
                        __instance.modData.TryGetValue(ProtocoloMultijugador.ClaveUltimoDialogoJugador(who.UniqueMultiplayerID), out jsonUltimo);
                    }

                    __instance.modData.TryGetValue(ProtocoloMultijugador.ClaveDialogoPreparadoModData, out var jsonPreparado);
                    instantaneo = ProtocoloMultijugador.ResolverDialogoDesdeInstantaneas(
                        diaActual,
                        who.UniqueMultiplayerID,
                        jsonUltimo,
                        jsonPreparado);
                }

                if (instantaneo.Modo == ModoDialogoInstantaneo.Ninguno)
                {
                    return true;
                }

                if (instancia.AbrirDialogoInstantaneoEnPantalla(__instance, l, who, motor, diaActual, instantaneo))
                {
                    __result = true;
                    return false;
                }

                return true;
            }
            finally
            {
                enPrefixCheckAction = false;
            }
        }

        private bool AbrirDialogoInstantaneoEnPantalla(
            NPC npc,
            GameLocation? location,
            Farmer who,
            MotorHabitante? motor,
            int diaActual,
            DialogoInstantaneo instantaneo)
        {
            var textura = npc.Sprite.Texture;
            if (textura != null && textura.Bounds.Height > 32)
            {
                npc.faceTowardFarmerForPeriod(5000, 4, faceAway: false, who);
            }

            npc.grantConversationFriendship(who);

            if (instantaneo.Modo is ModoDialogoInstantaneo.Afirmacion or ModoDialogoInstantaneo.RepetirUltimaVuelta)
            {
                npc.CurrentDialogue.Clear();
                npc.CurrentDialogue.Push(new Dialogue(npc, null, instantaneo.Texto));
                MarcarDialogoActivo(npc, true);
                Game1.drawDialogue(npc);

                if (instantaneo.Modo == ModoDialogoInstantaneo.Afirmacion)
                {
                    this.RegistrarConsumoLocalYRemoto(npc, motor, who, diaActual, opcionId: null, ultimoMensaje: instantaneo.Texto);
                }

                return true;
            }

            if (instantaneo.Modo == ModoDialogoInstantaneo.Pregunta && instantaneo.Opciones is { Count: >= 2 } opciones)
            {
                var opcionesEfectivas = opciones.ToList();
                if (Context.IsMainPlayer
                    && who.IsLocalPlayer
                    && motor is not null
                    && opcionesEfectivas.Count < GeneradorOpcionesJugador.MaxOpcionesConcretas
                    && PuedeEntregarRegaloOrdinario(npc, who))
                {
                    var opcionRegalo = this.ConstruirOpcionesParaJugadorEnVivo(motor, who)
                        .FirstOrDefault(o => string.Equals(o.Categoria, "regalar", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(o.ItemId));
                    if (opcionRegalo is not null)
                    {
                        opcionesEfectivas.Add(new OpcionDialogoPreparado
                        {
                            Id = opcionRegalo.Id,
                            Texto = opcionRegalo.Etiqueta,
                            Respuesta = string.Empty,
                        });
                    }
                }

                // CP-417: «¿Me enseñas en qué trabajas?» si la apertura deja enseñar y hay obra en el portafolio.
                if (Context.IsMainPlayer
                    && who.IsLocalPlayer
                    && motor is not null
                    && opcionesEfectivas.Count < GeneradorOpcionesJugador.MaxOpcionesConcretas
                    && !opcionesEfectivas.Any(o => string.Equals(o.Id, GeneradorOpcionesJugador.IdPedirVerObra, StringComparison.Ordinal)))
                {
                    var opcionObra = this.ConstruirOpcionesParaJugadorEnVivo(motor, who, maxOpciones: GeneradorOpcionesJugador.MaxOpcionesConcretas)
                        .FirstOrDefault(o => string.Equals(o.Id, GeneradorOpcionesJugador.IdPedirVerObra, StringComparison.Ordinal));
                    if (opcionObra is not null)
                    {
                        opcionesEfectivas.Add(new OpcionDialogoPreparado
                        {
                            Id = opcionObra.Id,
                            Texto = opcionObra.Etiqueta,
                            Respuesta = string.Empty,
                        });
                    }
                }

                var respuestas = opcionesEfectivas
                    .Select(o => new Response(o.Id, o.Texto))
                    .ToArray();
                var loc = location ?? npc.currentLocation ?? Game1.currentLocation;
                if (loc is null)
                {
                    return false;
                }

                MarcarDialogoActivo(npc, true);
                loc.createQuestionDialogue(
                    instantaneo.Texto,
                    respuestas,
                    (whoPicker, answerKey) =>
                    {
                        var picker = whoPicker ?? who;
                        if (answerKey.StartsWith("regalar:", StringComparison.OrdinalIgnoreCase))
                        {
                            var itemId = answerKey.Substring("regalar:".Length);
                            if (this.IntentarEntregarRegaloDesdeOpcion(npc, picker, itemId))
                            {
                                return;
                            }
                        }

                        if (string.Equals(answerKey, GeneradorOpcionesJugador.IdPedirVerObra, StringComparison.Ordinal)
                            && motor is not null
                            && this.PedirVerObraDesdeOpcion(npc, motor, picker, diaActual))
                        {
                            return;
                        }

                        var elegida = opcionesEfectivas.FirstOrDefault(o =>
                            string.Equals(o.Id, answerKey, StringComparison.OrdinalIgnoreCase))
                            ?? opcionesEfectivas[0];

                        this.RegistrarConsumoLocalYRemoto(
                            npc,
                            motor,
                            picker,
                            diaActual,
                            opcionId: elegida.Id,
                            ultimoMensaje: elegida.Respuesta);

                        npc.CurrentDialogue.Clear();
                        npc.CurrentDialogue.Push(new Dialogue(npc, null, elegida.Respuesta));
                        MarcarDialogoActivo(npc, true);
                        Game1.drawDialogue(npc);
                    },
                    speaker: npc);

                return true;
            }

            return false;
        }

        private bool TryResolverPersonajeGobernado(string? npcName, out string personajeId)
        {
            personajeId = string.Empty;
            if (this.context is null || string.IsNullOrWhiteSpace(npcName))
            {
                return false;
            }

            foreach (var (id, perfil) in this.context.PersonajesGobernados)
            {
                if (string.Equals(perfil.Npc, npcName, StringComparison.Ordinal))
                {
                    personajeId = id;
                    return true;
                }
            }

            return false;
        }

        private Observacion ObtenerObservacionParaNpc(string personajeId, MotorHabitante motor, NPC? npc)
            => this.context?.ProveedorObservacion?.Invoke(personajeId)
                ?? (npc is not null ? new ObservadorJuego().Observar(npc, npc.currentLocation) : null)
                ?? motor.UltimaObservacion
                ?? new Observacion(
                    CalendarioJuego.DiaJuegoActual(),
                    Game1.timeOfDay,
                    npc?.currentLocation?.NameOrUniqueName ?? string.Empty,
                    npc?.TilePoint.X ?? 0,
                    npc?.TilePoint.Y ?? 0,
                    1.0,
                    "soleado",
                    Array.Empty<EntidadObservada>());

        private static string MapearGustoRegalo(int tasteCode) => tasteCode switch
        {
            NPC.gift_taste_love => GustosRegalo.Encanta,
            NPC.gift_taste_like => GustosRegalo.Gusta,
            NPC.gift_taste_dislike => GustosRegalo.NoGusta,
            NPC.gift_taste_hate => GustosRegalo.Detesta,
            _ => GustosRegalo.Neutral,
        };

        private static bool PuedeEntregarRegaloOrdinario(NPC npc, Farmer who)
        {
            if (npc is null || who is null || !npc.CanReceiveGifts())
            {
                return false;
            }

            if (who.friendshipData.TryGetValue(npc.Name, out var amistad))
            {
                if (amistad.IsDivorced() || amistad.GiftsToday >= 1)
                {
                    return false;
                }

                if (amistad.GiftsThisWeek >= 2 && who.spouse != npc.Name && !npc.isBirthday())
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Entrega un objeto real del inventario desde una opción <c>regalar:&lt;itemId&gt;</c> activando el ciclo de regalo (CP-413).</summary>
        public bool IntentarEntregarRegaloDesdeOpcion(NPC npc, Farmer who, string itemId)
        {
            if (this.context is null || !Context.IsWorldReady || npc is null || who is null || string.IsNullOrWhiteSpace(itemId))
            {
                return false;
            }

            if (!npc.CanReceiveGifts())
            {
                return false;
            }

            if (!who.friendshipData.TryGetValue(npc.Name, out var amistad))
            {
                amistad = new Friendship(0);
                who.friendshipData.Add(npc.Name, amistad);
            }

            var esTeEstelar = string.Equals(itemId, "(O)StardropTea", StringComparison.OrdinalIgnoreCase);
            if (amistad.IsDivorced())
            {
                return false;
            }

            if (amistad.GiftsToday >= 1 && !esTeEstelar)
            {
                return false;
            }

            if (amistad.GiftsThisWeek >= 2 && who.spouse != npc.Name && !npc.isBirthday() && !esTeEstelar)
            {
                return false;
            }

            for (var i = 0; i < who.Items.Count; i++)
            {
                if (who.Items[i] is StardewValley.Object obj
                    && obj.Stack > 0
                    && string.Equals(obj.QualifiedItemId, itemId, StringComparison.Ordinal)
                    && obj.canBeGivenAsGift())
                {
                    var copia = (StardewValley.Object)obj.getOne();
                    if (obj.Stack <= 1)
                    {
                        who.Items[i] = null;
                    }
                    else
                    {
                        obj.Stack--;
                    }

                    npc.receiveGift(copia, who, updateGiftLimitInfo: !esTeEstelar, friendshipChangeMultiplier: 1f, showResponse: true);
                    npc.faceTowardFarmerForPeriod(4000, 3, faceAway: false, who);
                    return true;
                }
            }

            return false;
        }

        private static bool PrefixReceiveGift(
            NPC __instance,
            StardewValley.Object o,
            Farmer giver,
            ref bool showResponse,
            out EstadoCapturaRegalo? __state)
        {
            __state = null;
            try
            {
                var instancia = instanciaActiva;
                if (instancia?.context is null || !Context.IsWorldReady || __instance is null || o is null || giver is null)
                {
                    return true;
                }

                if (!instancia.context.EstaActivo || (Context.IsMainPlayer && !instancia.context.MotorActivoEnPartida))
                {
                    return true;
                }

                if (!instancia.TryResolverPersonajeGobernado(__instance.Name, out var personajeId))
                {
                    return true;
                }

                var enEvento = Game1.CurrentEvent != null || Game1.isFestival();
                bool interceptar;
                if (Context.IsMainPlayer)
                {
                    if (!instancia.context.MotoresHabitante.TryGetValue(personajeId, out var motor))
                    {
                        return true;
                    }

                    interceptar = GestorDialogo.EvaluarIntercepcion(new ContextoIntercepcionDialogo(
                        motor.MenteHabilitada && instancia.context.Config.MenteHabilitada,
                        motor.EstaMenteCaida,
                        enEvento,
                        instancia.EstaValleyTalkActivo(personajeId, __instance.Name))).Interceptar;
                }
                else
                {
                    if (!giver.IsLocalPlayer)
                    {
                        return true;
                    }

                    interceptar = GestorDialogo.EvaluarIntercepcion(new ContextoIntercepcionDialogo(
                        instancia.context.Config.MenteHabilitada,
                        MenteCaida: false,
                        enEvento,
                        instancia.EstaValleyTalkActivo(personajeId, __instance.Name))).Interceptar;
                }

                if (!interceptar)
                {
                    return true;
                }

                var tasteCode = __instance.getGiftTasteForThisItem(o);
                var gusto = MapearGustoRegalo(tasteCode);
                var objetoNombre = string.IsNullOrWhiteSpace(o.DisplayName) ? o.Name : o.DisplayName;
                var dia = CalendarioJuego.DiaJuegoActual();
                ObservadorJuego.RegistrarRegaloRecibido(
                    dia,
                    __instance.Name,
                    giver.UniqueMultiplayerID,
                    o.QualifiedItemId,
                    objetoNombre,
                    gusto);

                showResponse = false;
                __state = new EstadoCapturaRegalo
                {
                    PersonajeId = personajeId,
                    NpcName = __instance.Name,
                    Giver = giver,
                    ObjetoId = o.QualifiedItemId,
                    ObjetoNombre = objetoNombre,
                    Gusto = gusto,
                };
            }
            catch (Exception ex)
            {
                instanciaActiva?.context?.Monitor.Log($"[DialogoModule] Error en PrefixReceiveGift: {ex.Message}", LogLevel.Trace);
            }

            return true;
        }

        private static void PostfixReceiveGift(NPC __instance, EstadoCapturaRegalo? __state)
        {
            if (__state is null || __instance is null)
            {
                return;
            }

            try
            {
                instanciaActiva?.IniciarReaccionRegaloEnVivo(__instance, __state);
            }
            catch (Exception ex)
            {
                instanciaActiva?.context?.Monitor.Log($"[DialogoModule] Error en PostfixReceiveGift: {ex.Message}", LogLevel.Trace);
            }
        }

        private void IniciarReaccionRegaloEnVivo(NPC npc, EstadoCapturaRegalo captura)
        {
            if (this.context is null)
            {
                return;
            }

            if (!Context.IsMainPlayer)
            {
                if (captura.Giver.IsLocalPlayer)
                {
                    this.context.Helper.Multiplayer.SendMessage(
                        new RegaloSolicitudRemota
                        {
                            NpcName = captura.NpcName,
                            FarmerName = ObservadorJuego.ResolverNombreGranjero(captura.Giver, captura.Giver.UniqueMultiplayerID),
                            ObjetoId = captura.ObjetoId ?? string.Empty,
                            ObjetoNombre = captura.ObjetoNombre,
                            Gusto = captura.Gusto,
                        },
                        ProtocoloMultijugador.MsgRegaloIniciar,
                        new[] { this.context.Manifest.UniqueID },
                        new[] { Game1.MasterPlayer.UniqueMultiplayerID });
                }

                return;
            }

            if (!this.context.MotoresHabitante.TryGetValue(captura.PersonajeId, out var motor))
            {
                return;
            }

            var obs = this.ObtenerObservacionParaNpc(captura.PersonajeId, motor, npc);
            var ahoraMs = this.context.RelojMs?.Invoke() ?? 0;
            var giverRef = ProtocoloMultijugador.ConstruirReferenciaGranjero(captura.Giver.UniqueMultiplayerID);
            var giverNombre = ObservadorJuego.ResolverNombreGranjero(captura.Giver, captura.Giver.UniqueMultiplayerID);
            this.SuscribirResultadoDialogoSiFalta(captura.PersonajeId, motor);

            var enEvento = Game1.CurrentEvent != null || Game1.isFestival();
            var reaccion = motor.IniciarTurnoRegalo(
                obs,
                giverRef,
                giverNombre,
                captura.ObjetoId,
                captura.ObjetoNombre,
                captura.Gusto,
                ahoraMs,
                reaccionMs: 0,
                enEvento: enEvento,
                valleyTalkActivo: this.EstaValleyTalkActivo(captura.PersonajeId, captura.NpcName));

            var textoMostrar = !string.IsNullOrWhiteSpace(reaccion.FraseAnticipada) ? reaccion.FraseAnticipada : reaccion.LineaBreve;
            if (captura.Giver.IsLocalPlayer)
            {
                if (reaccion.EmoteCodigo > 0)
                {
                    npc.doEmote(reaccion.EmoteCodigo);
                }

                npc.CurrentDialogue.Clear();
                npc.CurrentDialogue.Push(new Dialogue(npc, null, textoMostrar));
                MarcarDialogoActivo(npc, true);
                Game1.drawDialogue(npc);
            }
            else if (!string.IsNullOrWhiteSpace(reaccion.FraseAnticipada))
            {
                this.context.Helper.Multiplayer.SendMessage(
                    new DialogoResultadoRemoto
                    {
                        NpcName = captura.NpcName,
                        Tipo = "frase",
                        Frase = reaccion.FraseAnticipada,
                    },
                    ProtocoloMultijugador.MsgDialogoResultado,
                    new[] { this.context.Manifest.UniqueID },
                    new[] { captura.Giver.UniqueMultiplayerID });
                return;
            }

            if (string.IsNullOrWhiteSpace(reaccion.FraseAnticipada))
            {
                this.turnosActivos[captura.PersonajeId] = new TurnoEnVivo
                {
                    PersonajeId = captura.PersonajeId,
                    NpcName = captura.NpcName,
                    InterlocutorRef = giverRef,
                    Ubicacion = npc.currentLocation?.NameOrUniqueName ?? string.Empty,
                    PulsoId = reaccion.Pulso?.Id,
                    TargetPlayerId = captura.Giver.UniqueMultiplayerID,
                };
            }
        }

        private void RegistrarConsumoLocalYRemoto(
            NPC npc,
            MotorHabitante? motor,
            Farmer who,
            int diaActual,
            string? opcionId,
            string ultimoMensaje)
        {
            if (this.context is null)
            {
                return;
            }

            var mensajeLimpio = ultimoMensaje?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(mensajeLimpio))
            {
                this.clienteUltimoPorNpc[(diaActual, npc.Name)] = mensajeLimpio;
            }

            var whoNombre = ObservadorJuego.ResolverNombreGranjero(who, who.UniqueMultiplayerID);
            if (Context.IsMainPlayer && motor is not null)
            {
                var farmerRef = ProtocoloMultijugador.ConstruirReferenciaGranjero(who.UniqueMultiplayerID);
                var ahoraMs = this.context.RelojMs?.Invoke() ?? 0;
                var res = motor.RegistrarConsumoDialogoInstantaneo(
                    diaActual,
                    Game1.timeOfDay,
                    farmerRef,
                    whoNombre,
                    opcionId,
                    mensajeLimpio,
                    ahoraMs);
                var vuelta = !string.IsNullOrWhiteSpace(res.Vuelta) ? res.Vuelta : mensajeLimpio;
                if (!string.IsNullOrWhiteSpace(vuelta))
                {
                    npc.modData[ProtocoloMultijugador.ClaveUltimoDialogoJugador(who.UniqueMultiplayerID)] =
                        ProtocoloMultijugador.SerializarUltimoMensaje(diaActual, vuelta);
                }

                return;
            }

            this.context.Helper.Multiplayer.SendMessage(
                new DialogoConsumidoRemoto
                {
                    NpcName = npc.Name,
                    FarmerName = whoNombre,
                    Dia = diaActual,
                    OpcionId = opcionId,
                    UltimoMensaje = mensajeLimpio,
                },
                ProtocoloMultijugador.MsgDialogoConsumido,
                new[] { this.context.Manifest.UniqueID },
                new[] { Game1.MasterPlayer.UniqueMultiplayerID });
        }
    }
}
