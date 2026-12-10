using System;
using System.Collections.Generic;
using System.Linq;
using CorazonPelican.Adaptador;
using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Sensorio;
using CorazonPelican.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Network.NetEvents;
using CorazonPelican.Core.Idioma;

namespace CorazonPelican.Modules
{
    /// <summary>
    /// Gestiona la entrega de obras literarias (<c>poema</c>, <c>manuscrito</c>, <c>apunte</c>) en vivo:
    /// inyecta cartas <c>CorazonPelican.ObraTexto.&lt;obraId&gt;</c> en <c>Data/Mail</c>, cobra el precio fijo
    /// al vender (P-13) y ofrece el comando de consola <c>cp_obras</c> (CP-410).
    /// </summary>
    internal sealed class ObrasTextoModule : IModule, IDisposable
    {
        public const string PrefijoMailObraTexto = "CorazonPelican.ObraTexto.";

        private readonly Dictionary<MotorHabitante, Action<string, ObraPortafolio, string?>> suscripciones = new();
        private ModContext? context;

        public string Nombre => "ObrasTexto";

        public LadoModulo Lado => LadoModulo.Ambos;

        public static string IdCartaObra(string obraId)
            => $"{PrefijoMailObraTexto}{obraId.Trim()}";

        public void Registrar(ModContext contexto)
        {
            this.context = contexto;

            contexto.Helper.Events.Content.AssetRequested += this.OnAssetRequested;
            contexto.Helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
            contexto.Helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
            contexto.Helper.ConsoleCommands.Add(
                "cp_obras",
                "Lista el portafolio persistido de un personaje: cp_obras [personaje].",
                this.OnComandoObras);
        }

        public void Dispose()
        {
            this.DesuscribirMotores();
            if (this.context is null)
            {
                return;
            }

            this.context.Helper.Events.Content.AssetRequested -= this.OnAssetRequested;
            this.context.Helper.Events.GameLoop.SaveLoaded -= this.OnSaveLoaded;
            this.context.Helper.Events.GameLoop.ReturnedToTitle -= this.OnReturnedToTitle;
        }

        private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
        {
            this.DesuscribirMotores();
            if (this.context is null || !Context.IsMainPlayer)
            {
                return;
            }

            foreach (var (id, motor) in this.context.MotoresHabitante)
            {
                var perfil = motor.Perfil;
                Action<string, ObraPortafolio, string?> manejador = (actoTipo, obra, destinatarioRef) =>
                    this.OnObraTextoEntregada(id, perfil.Npc, actoTipo, obra, destinatarioRef);
                motor.ObraTextoEntregada += manejador;
                this.suscripciones[motor] = manejador;
            }

            this.context.Helper.GameContent.InvalidateCache("Data/Mail");
        }

        private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
            => this.DesuscribirMotores();

        private void DesuscribirMotores()
        {
            foreach (var (motor, manejador) in this.suscripciones)
            {
                motor.ObraTextoEntregada -= manejador;
            }

            this.suscripciones.Clear();
        }

        private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
        {
            if (this.context is null || !Context.IsWorldReady || !e.NameWithoutLocale.IsEquivalentTo("Data/Mail"))
            {
                return;
            }

            e.Edit(asset =>
            {
                var mail = asset.AsDictionary<string, string>().Data;
                foreach (var (id, perfil) in this.context.PersonajesGobernados)
                {
                    var estado = this.context.EstadoPartida.ObtenerSiExiste(id);
                    if (estado is null)
                    {
                        continue;
                    }

                    foreach (var obra in estado.Portafolio)
                    {
                        if (obra is null
                            || string.IsNullOrWhiteSpace(obra.ObraId)
                            || !GestorPortafolio.EsFormatoTexto(obra.Formato))
                        {
                            continue;
                        }

                        mail[IdCartaObra(obra.ObraId)] = GestorPortafolio.FormatearCartaMail(obra, perfil.Npc);
                    }
                }
            }, AssetEditPriority.Late);
        }

        private void OnObraTextoEntregada(
            string personajeId,
            string nombreAutor,
            string actoTipo,
            ObraPortafolio obra,
            string? destinatarioRef)
        {
            if (this.context is null || !Context.IsWorldReady || !Context.IsMainPlayer)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(obra.ObraId) || !GestorPortafolio.EsFormatoTexto(obra.Formato))
            {
                return;
            }

            this.context.Helper.GameContent.InvalidateCache("Data/Mail");

            var destinatario = PresentadorObra.BuscarGranjero(destinatarioRef);
            if (destinatario is null)
            {
                this.context.Monitor.Log(
                    $"[ObrasTexto:{personajeId}] Obra «{obra.ObraId}» ({actoTipo}) sin granjero destinatario ({destinatarioRef ?? "ninguno"}); no se muestra ni se envía.",
                    LogLevel.Trace);
                return;
            }

            var plan = PlanificadorEntregaObra.Planificar(actoTipo, obra);
            switch (plan.Tipo)
            {
                case TipoEntregaObra.LecturaEnPantalla:
                    // CP-417: la lectura se abre solo en la pantalla del destinatario; un borrador lleva «(borrador)».
                    PresentadorObra.MostrarA(this.context, destinatario, new ObraMostrarRemota
                    {
                        Tipo = PresentadorObra.TipoLectura,
                        NpcName = nombreAutor,
                        ObraId = obra.ObraId,
                        Titulo = plan.Titulo,
                        Lectura = GestorPortafolio.FormatearLecturaObraTexto(obra, nombreAutor),
                    });
                    this.context.Monitor.Log(
                        $"[ObrasTexto:{personajeId}] Obra «{obra.ObraId}» ({obra.Formato}{(plan.EsBorrador ? ", borrador" : string.Empty)}) enseñada a {destinatario.Name}.",
                        LogLevel.Info);
                    return;

                case TipoEntregaObra.CartaTexto:
                    break;

                default:
                    return;
            }

            PresentadorObra.CobrarAlJugador(destinatario, plan.PrecioCobrar);

            var cartaId = IdCartaObra(obra.ObraId);
            if (!destinatario.hasOrWillReceiveMail(cartaId))
            {
                Game1.player.team.RequestSetMail(
                    PlayerActionTarget.All,
                    cartaId,
                    MailType.Now,
                    add: true,
                    onlyPlayerId: destinatario.UniqueMultiplayerID);
                this.context.Monitor.Log(
                    $"[ObrasTexto:{personajeId}] Obra «{obra.ObraId}» ({actoTipo}) enviada como carta «{cartaId}» a {destinatario.Name}.",
                    LogLevel.Info);
            }
        }

        private void OnComandoObras(string comando, string[] args)
        {
            if (this.context is null || !Context.IsWorldReady)
            {
                this.context?.Monitor.Log("[Obras] Carga una partida primero.", LogLevel.Warn);
                return;
            }

            var filtro = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : null;
            foreach (var (id, perfil) in this.context.PersonajesGobernados.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (!string.IsNullOrEmpty(filtro) && !string.Equals(id, filtro, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var estado = this.context.EstadoPartida.ObtenerSiExiste(id);
                if (estado is null || estado.Portafolio.Count == 0)
                {
                    this.context.Monitor.Log($"[Obras:{id}] ({perfil.Npc}) portafolio vacío.", LogLevel.Info);
                    continue;
                }

                this.context.Monitor.Log($"[Obras:{id}] ({perfil.Npc}) {estado.Portafolio.Count} obra(s):", LogLevel.Info);
                foreach (var obra in estado.Portafolio)
                {
                    var titulo = obra.Decision?.Titulo ?? TextosMotor.T("(sin título)");
                    var precio = obra.Precio ?? GestorPortafolio.PrecioFijoPorFormato(obra.Formato);
                    var extracto = string.IsNullOrWhiteSpace(obra.Texto)
                        ? string.Empty
                        : $" | «{obra.Texto.Replace('\n', ' ').Trim()}»";
                    this.context.Monitor.Log(
                        $"  - {obra.ObraId} [{obra.Formato}] estado={obra.Estado} intentos={obra.Intentos} precio={precio}g | {titulo}{extracto}",
                        LogLevel.Info);
                }
            }
        }
    }
}
