using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using CorazonPelican.Core.Api;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Framework;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Objects;

namespace CorazonPelican.Modules
{
    /// <summary>
    /// Gestiona las obras visuales (<c>boceto</c>, <c>cuadro_pequeno</c>, <c>cuadro_mediano</c>) en el juego:
    /// recibe sprites PNG por la API del motor (<c>POST /api/v1/obras/{id}/sprite</c>), los inyecta en
    /// <c>Data/Furniture</c> reconstruyendo su textura desde memoria de partida y ofrece
    /// <c>cp_preparar_desinstalacion</c> para exportar y sustituir por cuadros vanilla (CP-403, CP-405).
    /// </summary>
    internal sealed class ObrasModule : IModule, IDisposable
    {
        public const string PrefijoMuebleObra = "CorazonPelican.Obra.";
        public const string PrefijoTexturaObra = "Mods/CorazonPelican/Obras/";

        private static readonly JsonSerializerOptions JsonBonito = new() { WriteIndented = true };

        private ModContext? context;

        public string Nombre => "Obras";

        public LadoModulo Lado => LadoModulo.Ambos;

        public static string IdMuebleObra(string obraId)
            => $"{PrefijoMuebleObra}{obraId.Trim()}";

        public static string NombreAssetTextura(string obraId)
            => $"{PrefijoTexturaObra}{obraId.Trim()}";

        public void Registrar(ModContext contexto)
        {
            this.context = contexto;

            contexto.Api.RegistrarAplicadorSprite(this.AplicarSpriteDesdeApi);
            contexto.Helper.Events.Content.AssetRequested += this.OnAssetRequested;
            contexto.Helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
            contexto.Helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;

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

            this.context.Api.RegistrarAplicadorSprite(null);
            this.context.Helper.Events.Content.AssetRequested -= this.OnAssetRequested;
            this.context.Helper.Events.GameLoop.SaveLoaded -= this.OnSaveLoaded;
            this.context.Helper.Events.GameLoop.ReturnedToTitle -= this.OnReturnedToTitle;
        }

        private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
        {
            if (this.context is null || !Context.IsMainPlayer)
            {
                return;
            }

            this.context.Helper.GameContent.InvalidateCache("Data/Furniture");
        }

        private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
        {
            this.context?.Helper.GameContent.InvalidateCache("Data/Furniture");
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
                    foreach (var (_, obra) in this.EnumerarObrasVisualesTerminadas())
                    {
                        data[IdMuebleObra(obra.ObraId)] = FormatearEntradaMueble(obra);
                    }
                }, AssetEditPriority.Late);
                return;
            }

            var nombreAsset = e.NameWithoutLocale.Name;
            if (nombreAsset.StartsWith(PrefijoTexturaObra, StringComparison.OrdinalIgnoreCase))
            {
                var obraId = nombreAsset.Substring(PrefijoTexturaObra.Length).Trim();
                var obra = this.EnumerarObrasVisualesTerminadas()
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

        private IEnumerable<(string PersonajeId, ObraPortafolio Obra)> EnumerarObrasVisualesTerminadas()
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
                    if (obra is null
                        || string.IsNullOrWhiteSpace(obra.ObraId)
                        || GestorPortafolio.EsFormatoTexto(obra.Formato)
                        || !string.Equals(obra.Estado, EstadosObra.Terminada, StringComparison.Ordinal)
                        || string.IsNullOrWhiteSpace(obra.PngBase64))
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

            var obras = this.EnumerarObrasVisualesTerminadas().ToList();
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

            var reemplazados = 0;
            Utility.ForEachLocation(loc =>
            {
                for (var i = loc.furniture.Count - 1; i >= 0; i--)
                {
                    var mueble = loc.furniture[i];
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
