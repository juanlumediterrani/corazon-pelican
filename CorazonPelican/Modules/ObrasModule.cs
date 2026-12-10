using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using CorazonPelican.Adaptador;
using CorazonPelican.Core.Api;
using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Framework;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Network.NetEvents;
using StardewValley.Objects;

namespace CorazonPelican.Modules
{
    /// <summary>
    /// Gestiona las obras visuales (<c>boceto</c>, <c>cuadro_pequeno</c>, <c>cuadro_mediano</c>) en el juego:
    /// recibe sprites PNG por la API del motor (<c>POST /api/v1/obras/{id}/sprite</c>), los inyecta en
    /// <c>Data/Furniture</c> reconstruyendo su textura desde memoria de partida y ofrece
    /// <c>cp_preparar_desinstalacion</c> para exportar y sustituir por cuadros vanilla (CP-403, CP-405).
    /// Desde CP-417 también enseña el sprite al destinatario con <c>ensena</c> y entrega el mueble
    /// <c>CorazonPelican.Obra.&lt;obraId&gt;</c> al regalar o vender (inventario si cabe, si no carta con el objeto adjunto).
    /// </summary>
    internal sealed class ObrasModule : IModule, IDisposable
    {
        public const string PrefijoMuebleObra = PlanificadorEntregaObra.PrefijoMuebleObra;
        public const string PrefijoTexturaObra = "Mods/CorazonPelican/Obras/";

        private static readonly JsonSerializerOptions JsonBonito = new() { WriteIndented = true };

        private readonly Dictionary<MotorHabitante, Action<string, ObraPortafolio, string?>> suscripciones = new();
        private ModContext? context;

        public string Nombre => "Obras";

        public LadoModulo Lado => LadoModulo.Ambos;

        public static string IdMuebleObra(string obraId)
            => PlanificadorEntregaObra.IdMuebleObra(obraId);

        public static string NombreAssetTextura(string obraId)
            => $"{PrefijoTexturaObra}{obraId.Trim()}";

        public void Registrar(ModContext contexto)
        {
            this.context = contexto;

            contexto.Api.RegistrarAplicadorSprite(this.AplicarSpriteDesdeApi);
            contexto.Helper.Events.Content.AssetRequested += this.OnAssetRequested;
            contexto.Helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
            contexto.Helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
            contexto.Helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
            contexto.Helper.Events.Multiplayer.ModMessageReceived += this.OnModMessageReceived;

            contexto.Helper.ConsoleCommands.Add(
                "cp_preparar_desinstalacion",
                "Exporta los cuadros a ~/Documentos/Niu D'Ocells/produccio/exportaciones y sustituye muebles del mod por cuadros vanilla: cp_preparar_desinstalacion [confirmar].",
                this.OnComandoPrepararDesinstalacion);
        }

        public void Dispose()
        {
            if (this.context is null)
            {
                return;
            }

            this.DesuscribirMotores();
            this.context.Api.RegistrarAplicadorSprite(null);
            this.context.Helper.Events.Content.AssetRequested -= this.OnAssetRequested;
            this.context.Helper.Events.GameLoop.SaveLoaded -= this.OnSaveLoaded;
            this.context.Helper.Events.GameLoop.ReturnedToTitle -= this.OnReturnedToTitle;
            this.context.Helper.Events.GameLoop.UpdateTicked -= this.OnUpdateTicked;
            this.context.Helper.Events.Multiplayer.ModMessageReceived -= this.OnModMessageReceived;
        }

        private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
        {
            this.DesuscribirMotores();
            PresentadorObra.Vaciar();
            if (this.context is null || !Context.IsMainPlayer)
            {
                return;
            }

            foreach (var (id, motor) in this.context.MotoresHabitante)
            {
                var perfil = motor.Perfil;
                Action<string, ObraPortafolio, string?> manejador = (actoTipo, obra, destinatarioRef) =>
                    this.OnObraEntregada(id, perfil.Npc, actoTipo, obra, destinatarioRef);
                motor.ObraEntregada += manejador;
                this.suscripciones[motor] = manejador;
            }

            this.context.Helper.GameContent.InvalidateCache("Data/Furniture");
            this.context.Helper.GameContent.InvalidateCache("Data/Mail");
        }

        private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
        {
            this.DesuscribirMotores();
            PresentadorObra.Vaciar();
            this.context?.Helper.GameContent.InvalidateCache("Data/Furniture");
        }

        private void DesuscribirMotores()
        {
            foreach (var (motor, manejador) in this.suscripciones)
            {
                motor.ObraEntregada -= manejador;
            }

            this.suscripciones.Clear();
        }

        private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
        {
            if (this.context is null || !Context.IsWorldReady || !e.IsMultipleOf(15))
            {
                return;
            }

            PresentadorObra.Procesar(this.context.Monitor);
        }

        private void OnModMessageReceived(object? sender, ModMessageReceivedEventArgs e)
        {
            if (this.context is null
                || !Context.IsWorldReady
                || e.Type != ProtocoloMultijugador.MsgObraMostrar
                || !string.Equals(e.FromModID, this.context.Manifest.UniqueID, StringComparison.Ordinal))
            {
                return;
            }

            // Solo el anfitrión emite este mensaje y SMAPI lo entrega únicamente al destinatario indicado.
            if (Game1.MasterPlayer is { } anfitrion && e.FromPlayerID != anfitrion.UniqueMultiplayerID)
            {
                return;
            }

            var carga = e.ReadAs<ObraMostrarRemota>();
            if (carga is not null)
            {
                PresentadorObra.Encolar(carga);
            }
        }

        /// <summary>Traduce un acto sobre una obra visual en sprite en pantalla o en el mueble entregado (CP-417).</summary>
        private void OnObraEntregada(
            string personajeId,
            string nombreAutor,
            string actoTipo,
            ObraPortafolio obra,
            string? destinatarioRef)
        {
            if (this.context is null || !Context.IsWorldReady || !Context.IsMainPlayer || GestorPortafolio.EsFormatoTexto(obra.Formato))
            {
                return;
            }

            var plan = PlanificadorEntregaObra.Planificar(actoTipo, obra);
            var destinatario = PresentadorObra.BuscarGranjero(destinatarioRef);
            if (plan.Tipo == TipoEntregaObra.Ninguna || destinatario is null)
            {
                this.context.Monitor.Log(
                    $"[Obras:{personajeId}] Obra «{obra.ObraId}» ({actoTipo}, estado={obra.Estado}) sin nada que mostrar o sin destinatario ({destinatarioRef ?? "ninguno"}).",
                    LogLevel.Trace);
                return;
            }

            if (plan.Tipo == TipoEntregaObra.SpriteEnPantalla)
            {
                PresentadorObra.MostrarA(this.context, destinatario, new ObraMostrarRemota
                {
                    Tipo = PresentadorObra.TipoSprite,
                    NpcName = nombreAutor,
                    ObraId = obra.ObraId,
                    Titulo = plan.Titulo,
                    PngBase64 = obra.PngBase64,
                });
                this.context.Monitor.Log(
                    $"[Obras:{personajeId}] Obra «{obra.ObraId}» ({obra.Formato}) enseñada a {destinatario.Name}.",
                    LogLevel.Info);
                return;
            }

            if (plan.Tipo != TipoEntregaObra.MuebleObra)
            {
                return;
            }

            // La obra ya está regalada/vendida en el estado: refrescar el mueble y la carta que la acompaña.
            this.context.Helper.GameContent.InvalidateCache("Data/Furniture");
            this.context.Helper.GameContent.InvalidateCache("Data/Mail");
            PresentadorObra.CobrarAlJugador(destinatario, plan.PrecioCobrar);

            if (destinatario.IsLocalPlayer)
            {
                var mueble = ItemRegistry.Create(PlanificadorEntregaObra.IdCualificadoMuebleObra(obra.ObraId));
                if (destinatario.couldInventoryAcceptThisItem(mueble) && destinatario.addItemToInventoryBool(mueble))
                {
                    Game1.addHUDMessage(HUDMessage.ForItemGained(mueble, 1));
                    this.context.Monitor.Log(
                        $"[Obras:{personajeId}] Obra «{obra.ObraId}» ({actoTipo}) entregada en el inventario de {destinatario.Name}.",
                        LogLevel.Info);
                    return;
                }
            }

            var cartaId = PlanificadorEntregaObra.IdCartaMuebleObra(obra.ObraId);
            if (!destinatario.hasOrWillReceiveMail(cartaId))
            {
                Game1.player.team.RequestSetMail(
                    PlayerActionTarget.All,
                    cartaId,
                    MailType.Now,
                    add: true,
                    onlyPlayerId: destinatario.UniqueMultiplayerID);
                this.context.Monitor.Log(
                    $"[Obras:{personajeId}] Obra «{obra.ObraId}» ({actoTipo}) enviada por carta «{cartaId}» con el mueble adjunto a {destinatario.Name}.",
                    LogLevel.Info);
            }
        }

        private ResultadoSpriteApi AplicarSpriteDesdeApi(string obraId, SolicitudSpriteObra solicitud)
        {
            if (this.context is null || !Context.IsWorldReady || !Context.IsMainPlayer)
            {
                return new ResultadoSpriteApi
                {
                    Estado = "rechazada",
                    ObraId = obraId,
                    Motivo = "mundo_no_cargado",
                };
            }

            EstadoPersonaje? estadoObjetivo = null;
            if (!string.IsNullOrWhiteSpace(solicitud.Personaje))
            {
                var candidato = this.context.EstadoPartida.ObtenerSiExiste(solicitud.Personaje.Trim());
                if (candidato is not null && candidato.Portafolio.Any(o => string.Equals(o.ObraId, obraId, StringComparison.Ordinal)))
                {
                    estadoObjetivo = candidato;
                }
            }

            if (estadoObjetivo is null)
            {
                foreach (var personajeId in this.context.PersonajesGobernados.Keys)
                {
                    var candidato = this.context.EstadoPartida.ObtenerSiExiste(personajeId);
                    if (candidato is not null && candidato.Portafolio.Any(o => string.Equals(o.ObraId, obraId, StringComparison.Ordinal)))
                    {
                        estadoObjetivo = candidato;
                        break;
                    }
                }
            }

            if (estadoObjetivo is null)
            {
                return new ResultadoSpriteApi
                {
                    Estado = "rechazada",
                    ObraId = obraId,
                    Motivo = "no_encontrada",
                };
            }

            var resultado = GestorPortafolio.AplicarSprite(
                estadoObjetivo,
                obraId,
                solicitud.PngBase64,
                solicitud.Hash,
                this.context.Config.TamanoMaxMemoriaKB);

            if (!resultado.Aceptado)
            {
                return new ResultadoSpriteApi
                {
                    Estado = "rechazada",
                    ObraId = obraId,
                    Motivo = resultado.Motivo,
                };
            }

            if (!resultado.Idempotente)
            {
                this.context.Helper.GameContent.InvalidateCache(NombreAssetTextura(obraId));
                this.context.Helper.GameContent.InvalidateCache("Data/Furniture");
            }

            return new ResultadoSpriteApi
            {
                Estado = "aceptada",
                ObraId = obraId,
                Hash = resultado.Hash,
                Idempotente = resultado.Idempotente,
            };
        }

        private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
        {
            if (this.context is null || !Context.IsWorldReady)
            {
                return;
            }

            if (e.NameWithoutLocale.IsEquivalentTo("Data/Furniture"))
            {
                e.Edit(asset =>
                {
                    var data = asset.AsDictionary<string, string>().Data;
                    foreach (var (_, obra) in this.EnumerarObrasVisualesConMueble())
                    {
                        data[IdMuebleObra(obra.ObraId)] = FormatearEntradaMueble(obra);
                    }
                }, AssetEditPriority.Late);
                return;
            }

            if (e.NameWithoutLocale.IsEquivalentTo("Data/Mail"))
            {
                e.Edit(asset =>
                {
                    var mail = asset.AsDictionary<string, string>().Data;
                    foreach (var (personajeId, obra) in this.EnumerarObrasVisualesConMueble())
                    {
                        var autor = this.context.PersonajesGobernados.TryGetValue(personajeId, out var perfil) ? perfil.Npc : string.Empty;
                        mail[PlanificadorEntregaObra.IdCartaMuebleObra(obra.ObraId)] = PlanificadorEntregaObra.FormatearCartaMailMueble(obra, autor);
                    }
                }, AssetEditPriority.Late);
                return;
            }

            var nombreAsset = e.NameWithoutLocale.Name;
            if (nombreAsset.StartsWith(PrefijoTexturaObra, StringComparison.OrdinalIgnoreCase))
            {
                var obraId = nombreAsset.Substring(PrefijoTexturaObra.Length).Trim();
                var obra = this.EnumerarObrasVisualesConMueble()
                    .Select(par => par.Obra)
                    .FirstOrDefault(o => string.Equals(o.ObraId, obraId, StringComparison.Ordinal));

                if (obra is null || string.IsNullOrWhiteSpace(obra.PngBase64))
                {
                    return;
                }

                var bytesPng = Convert.FromBase64String(obra.PngBase64);
                e.LoadFrom(
                    () =>
                    {
                        using var ms = new MemoryStream(bytesPng);
                        return Texture2D.FromStream(Game1.graphics.GraphicsDevice, ms);
                    },
                    AssetLoadPriority.Exclusive);
            }
        }

        /// <summary>Obras visuales con sprite que existen como mueble: terminadas, colgadas, regaladas o vendidas (CP-417).</summary>
        private IEnumerable<(string PersonajeId, ObraPortafolio Obra)> EnumerarObrasVisualesConMueble()
        {
            if (this.context is null)
            {
                yield break;
            }

            foreach (var personajeId in this.context.PersonajesGobernados.Keys)
            {
                var estado = this.context.EstadoPartida.ObtenerSiExiste(personajeId);
                if (estado is null)
                {
                    continue;
                }

                foreach (var obra in estado.Portafolio)
                {
                    if (!PlanificadorEntregaObra.TieneMuebleRegistrable(obra))
                    {
                        continue;
                    }

                    yield return (personajeId, obra);
                }
            }
        }

        private static string FormatearEntradaMueble(ObraPortafolio obra)
        {
            var tituloBase = !string.IsNullOrWhiteSpace(obra.Decision?.Titulo)
                ? obra.Decision.Titulo
                : !string.IsNullOrWhiteSpace(obra.Nota)
                    ? obra.Nota
                    : obra.ObraId;
            var titulo = tituloBase
                .Replace('/', '-')
                .Trim();
            var tamanoTiles = string.Equals(obra.Formato, "cuadro_mediano", StringComparison.Ordinal)
                ? "2 2"
                : "1 2";
            var textura = NombreAssetTextura(obra.ObraId).Replace('/', '\\');
            return $"{titulo}/painting/{tamanoTiles}/-1/1/0/-1/{titulo}/0/{textura}/true";
        }

        private void OnComandoPrepararDesinstalacion(string command, string[] args)
        {
            if (this.context is null)
            {
                return;
            }

            if (!Context.IsWorldReady || !Context.IsMainPlayer)
            {
                this.context.Monitor.Log("cp_preparar_desinstalacion requiere una partida cargada en el anfitrión.", LogLevel.Info);
                return;
            }

            var obras = this.EnumerarObrasVisualesConMueble().ToList();
            var formatosPorId = obras.ToDictionary(
                x => IdMuebleObra(x.Obra.ObraId),
                x => x.Obra.Formato,
                StringComparer.Ordinal);

            var confirmar = args.Length > 0 && string.Equals(args[0], "confirmar", StringComparison.OrdinalIgnoreCase);
            if (!confirmar)
            {
                this.context.Monitor.Log(
                    $"Simulación cp_preparar_desinstalacion: {obras.Count} obra(s) visual(es) lista(s) para exportar. " +
                    "Ejecuta `cp_preparar_desinstalacion confirmar` para exportar PNG+JSON y sustituir muebles del mod por cuadros vanilla.",
                    LogLevel.Info);
                return;
            }

            var nombrePartida = string.IsNullOrWhiteSpace(Constants.SaveFolderName)
                ? "partida"
                : string.Concat(Constants.SaveFolderName.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_'));
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var docsEs = Path.Combine(home, "Documentos");
            var docsBase = Directory.Exists(docsEs)
                ? docsEs
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var carpetaExportacion = Path.Combine(
                docsBase,
                "Niu D'Ocells",
                "produccio",
                "exportaciones",
                nombrePartida);
            Directory.CreateDirectory(carpetaExportacion);

            var exportadas = 0;
            foreach (var (personajeId, obra) in obras)
            {
                var baseNombre = GestorPortafolio.NombreArchivoSeguro(obra);
                var rutaPng = Path.Combine(carpetaExportacion, $"{baseNombre}.png");
                var rutaJson = Path.Combine(carpetaExportacion, $"{baseNombre}.json");

                var bytesPng = Convert.FromBase64String(obra.PngBase64!);
                File.WriteAllBytes(rutaPng, bytesPng);

                var metadatos = new
                {
                    obra_id = obra.ObraId,
                    personaje = personajeId,
                    titulo = obra.Decision?.Titulo,
                    nota = obra.Nota,
                    formato = obra.Formato,
                    escena_origen = obra.EscenaOrigen,
                    hash_sprite = obra.HashSprite,
                    estado = obra.Estado,
                };
                File.WriteAllText(rutaJson, JsonSerializer.Serialize(metadatos, JsonBonito));
                exportadas++;
            }

            // CP-418: las obras literarias expuestas en casa son muebles tipo libro; se exportan como texto.
            foreach (var (personajeId, perfil) in this.context.PersonajesGobernados)
            {
                var estado = this.context.EstadoPartida.ObtenerSiExiste(personajeId);
                if (estado is null)
                {
                    continue;
                }

                foreach (var expuesta in GestorExposicion.Expuestas(estado, perfil).Where(e => GestorPortafolio.EsFormatoTexto(e.Obra.Formato)))
                {
                    var rutaTxt = Path.Combine(carpetaExportacion, $"{GestorPortafolio.NombreArchivoSeguro(expuesta.Obra)}.txt");
                    File.WriteAllText(rutaTxt, GestorPortafolio.FormatearLecturaObraTexto(expuesta.Obra, perfil.Npc));
                    exportadas++;
                }
            }

            var reemplazados = 0;
            Utility.ForEachLocation(loc =>
            {
                for (var i = loc.furniture.Count - 1; i >= 0; i--)
                {
                    var mueble = loc.furniture[i];
                    // CP-418: lo expuesto en casa de un personaje (cuadro o libro) se retira, no se sustituye.
                    if (ExposicionModule.EsMuebleExpuesto(mueble)
                        || mueble.ItemId.StartsWith(PlanificadorEntregaObra.PrefijoMuebleLibro, StringComparison.Ordinal))
                    {
                        loc.furniture.RemoveAt(i);
                        reemplazados++;
                        continue;
                    }

                    if (!mueble.ItemId.StartsWith(PrefijoMuebleObra, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    formatosPorId.TryGetValue(mueble.ItemId, out var formato);
                    var idVanilla = GestorPortafolio.IdMuebleVanillaPorFormato(formato);
                    var sustituto = new Furniture(idVanilla, mueble.TileLocation, mueble.currentRotation.Value);
                    loc.furniture[i] = sustituto;
                    reemplazados++;
                }

                foreach (var obj in loc.Objects.Values)
                {
                    if (obj is Chest cofre)
                    {
                        reemplazados += ReemplazarEnListaItems(cofre.Items, formatosPorId);
                    }
                }

                return true;
            });

            reemplazados += ReemplazarEnListaItems(Game1.player.Items, formatosPorId);

            this.context.Monitor.Log(
                $"cp_preparar_desinstalacion completado: {exportadas} obra(s) exportada(s) en «{carpetaExportacion}», {reemplazados} mueble(s)/ítem(s) sustituidos por cuadros vanilla.",
                LogLevel.Info);
        }

        private static int ReemplazarEnListaItems(IList<Item?> items, IReadOnlyDictionary<string, string> formatosPorId)
        {
            var reemplazados = 0;
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item is null || !item.ItemId.StartsWith(PrefijoMuebleObra, StringComparison.Ordinal))
                {
                    continue;
                }

                formatosPorId.TryGetValue(item.ItemId, out var formato);
                var idVanilla = GestorPortafolio.IdMuebleVanillaPorFormato(formato);
                var sustituto = new Furniture(idVanilla, Vector2.Zero) { Stack = item.Stack };
                items[i] = sustituto;
                reemplazados++;
            }

            return reemplazados;
        }
    }
}
