using System;
using System.Collections.Generic;
using System.Linq;
using CorazonPelican.Adaptador;
using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Sensorio;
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
    /// Obras expuestas en casa del personaje como objetos del juego (CP-418). El anfitrión coloca en cada hueco del
    /// perfil el mueble de la obra expuesta (cuadro <c>CorazonPelican.Obra.&lt;id&gt;</c> o libro
    /// <c>CorazonPelican.ObraLibro.&lt;id&gt;</c>), lo reconcilia con el estado al cargar, al empezar el día y cuando
    /// el personaje expone o retira, y lo protege: el clic sobre una obra expuesta no la recoge, abre su menú.
    /// </summary>
    internal sealed class ExposicionModule : IModule, IDisposable
    {
        /// <summary>modData del mueble expuesto: «personajeId|huecoId|obraId».</summary>
        public const string ClaveModDataExpuesta = "CorazonPelican.Expuesta";
        public const string AssetTexturaLibro = "Mods/CorazonPelican/ObraLibro";
        private const string RutaTexturaLibro = "assets/obras/libro.png";

        private readonly Dictionary<MotorHabitante, (string Id, Action Manejador)> suscripciones = new();
        private ModContext? context;

        public string Nombre => "Exposicion";

        public LadoModulo Lado => LadoModulo.Ambos;

        public void Registrar(ModContext contexto)
        {
            this.context = contexto;
            contexto.Helper.Events.Content.AssetRequested += this.OnAssetRequested;
            contexto.Helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
            contexto.Helper.Events.GameLoop.DayStarted += this.OnDayStarted;
            contexto.Helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
            contexto.Helper.Events.Input.ButtonPressed += this.OnButtonPressed;
            contexto.Helper.ConsoleCommands.Add(
                "cp_exposicion",
                "Lista las obras expuestas en casa de cada personaje y vuelve a colocarlas: cp_exposicion.",
                this.OnComandoExposicion);
        }

        public void Dispose()
        {
            this.Desuscribir();
            if (this.context is null)
            {
                return;
            }

            this.context.Helper.Events.Content.AssetRequested -= this.OnAssetRequested;
            this.context.Helper.Events.GameLoop.SaveLoaded -= this.OnSaveLoaded;
            this.context.Helper.Events.GameLoop.DayStarted -= this.OnDayStarted;
            this.context.Helper.Events.GameLoop.ReturnedToTitle -= this.OnReturnedToTitle;
            this.context.Helper.Events.Input.ButtonPressed -= this.OnButtonPressed;
        }

        public static string ValorModData(string personajeId, string huecoId, string obraId)
            => $"{personajeId}|{huecoId}|{obraId}";

        public static bool EsMuebleExpuesto(Furniture mueble)
            => mueble.modData.ContainsKey(ClaveModDataExpuesta);

        private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
        {
            this.Desuscribir();
            if (this.context is null || !Context.IsMainPlayer)
            {
                return;
            }

            foreach (var (id, motor) in this.context.MotoresHabitante)
            {
                var personajeId = id;
                Action manejador = () => this.Sincronizar(personajeId, invalidar: true);
                motor.ExposicionActualizada += manejador;
                this.suscripciones[motor] = (personajeId, manejador);
            }

            this.context.Helper.GameContent.InvalidateCache("Data/Furniture");
            this.SincronizarTodo();
        }

        private void OnDayStarted(object? sender, DayStartedEventArgs e)
        {
            if (this.context is not null && Context.IsMainPlayer)
            {
                this.SincronizarTodo();
            }
        }

        private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e) => this.Desuscribir();

        private void Desuscribir()
        {
            foreach (var (motor, (_, manejador)) in this.suscripciones)
            {
                motor.ExposicionActualizada -= manejador;
            }

            this.suscripciones.Clear();
        }

        private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
        {
            if (this.context is null)
            {
                return;
            }

            if (e.NameWithoutLocale.IsEquivalentTo(AssetTexturaLibro))
            {
                e.LoadFromModFile<Texture2D>(RutaTexturaLibro, AssetLoadPriority.Exclusive);
                return;
            }

            if (!Context.IsWorldReady || !e.NameWithoutLocale.IsEquivalentTo("Data/Furniture"))
            {
                return;
            }

            e.Edit(asset =>
            {
                var data = asset.AsDictionary<string, string>().Data;
                foreach (var (_, _, obra) in this.EnumerarExpuestas())
                {
                    if (GestorPortafolio.EsFormatoTexto(obra.Formato))
                    {
                        data[PlanificadorEntregaObra.IdMuebleLibro(obra.ObraId)] = FormatearEntradaLibro(obra);
                    }
                }
            }, AssetEditPriority.Late);
        }

        private static string FormatearEntradaLibro(ObraPortafolio obra)
        {
            var titulo = PlanificadorEntregaObra.TituloPresentacion(obra).Replace('/', '-').Trim();
            var textura = AssetTexturaLibro.Replace('/', '\\');
            return $"{titulo}/decor/1 1/1 1/1/0/-1/{titulo}/0/{textura}/true";
        }

        private IEnumerable<(string PersonajeId, HuecoExposicion Hueco, ObraPortafolio Obra)> EnumerarExpuestas()
        {
            if (this.context is null)
            {
                yield break;
            }

            foreach (var (id, perfil) in this.context.PersonajesGobernados)
            {
                var estado = this.context.EstadoPartida.ObtenerSiExiste(id);
                if (estado is null)
                {
                    continue;
                }

                foreach (var expuesta in GestorExposicion.Expuestas(estado, perfil))
                {
                    yield return (id, expuesta.Hueco, expuesta.Obra);
                }
            }
        }

        private void SincronizarTodo()
        {
            if (this.context is null)
            {
                return;
            }

            foreach (var id in this.context.PersonajesGobernados.Keys)
            {
                this.Sincronizar(id, invalidar: false);
            }
        }

        /// <summary>Reconcilia los muebles de cada hueco del personaje con lo que el estado dice que está expuesto.</summary>
        private void Sincronizar(string personajeId, bool invalidar)
        {
            if (this.context is null
                || !Context.IsWorldReady
                || !Context.IsMainPlayer
                || !this.context.PersonajesGobernados.TryGetValue(personajeId, out var perfil))
            {
                return;
            }

            if (invalidar)
            {
                this.context.Helper.GameContent.InvalidateCache("Data/Furniture");
            }

            var estado = this.context.EstadoPartida.ObtenerSiExiste(personajeId);
            var expuestas = estado is null
                ? new Dictionary<string, ObraPortafolio>(StringComparer.Ordinal)
                : GestorExposicion.Expuestas(estado, perfil).ToDictionary(e => e.Hueco.Id, e => e.Obra, StringComparer.Ordinal);

            foreach (var hueco in GestorExposicion.Huecos(perfil))
            {
                var ubicacion = Game1.getLocationFromName(hueco.Ubicacion);
                if (ubicacion is null || hueco.Casilla is not { Count: 2 })
                {
                    this.context.Monitor.Log($"[Exposicion:{personajeId}] Hueco «{hueco.Id}»: ubicación «{hueco.Ubicacion}» no encontrada.", LogLevel.Warn);
                    continue;
                }

                expuestas.TryGetValue(hueco.Id, out var obra);
                var esperado = obra is null ? null : ValorModData(personajeId, hueco.Id, obra.ObraId);

                // Retirar lo que ya no corresponde a este hueco (obra retirada, regalada o sustituida).
                var prefijoHueco = $"{personajeId}|{hueco.Id}|";
                var actuales = ubicacion.furniture
                    .Where(f => f.modData.TryGetValue(ClaveModDataExpuesta, out var v) && v.StartsWith(prefijoHueco, StringComparison.Ordinal))
                    .ToList();
                var yaColocada = false;
                foreach (var existente in actuales)
                {
                    if (esperado is not null && existente.modData[ClaveModDataExpuesta] == esperado && !yaColocada)
                    {
                        yaColocada = true;
                        continue;
                    }

                    ubicacion.furniture.Remove(existente);
                }

                if (obra is null || yaColocada)
                {
                    continue;
                }

                var casilla = new Vector2(hueco.Casilla[0], hueco.Casilla[1]);
                var ocupante = ubicacion.furniture.FirstOrDefault(f => !EsMuebleExpuesto(f) && OcupaCasilla(f, casilla));
                if (ocupante is not null)
                {
                    this.context.Monitor.Log(
                        $"[Exposicion:{personajeId}] Hueco «{hueco.Id}» ocupado por «{ocupante.ItemId}» en {hueco.Ubicacion} {casilla}; no se expone «{obra.ObraId}».",
                        LogLevel.Warn);
                    continue;
                }

                var mueble = new Furniture(PlanificadorEntregaObra.IdMuebleExpuesto(obra), casilla);
                mueble.modData[ClaveModDataExpuesta] = esperado!;
                ubicacion.furniture.Add(mueble);
                this.context.Monitor.Log(
                    $"[Exposicion:{personajeId}] «{obra.ObraId}» expuesta en «{hueco.Id}» ({hueco.Ubicacion} {casilla}).",
                    LogLevel.Info);
            }
        }

        private static bool OcupaCasilla(Furniture mueble, Vector2 casilla)
        {
            var origen = mueble.TileLocation;
            return casilla.X >= origen.X && casilla.X < origen.X + mueble.getTilesWide()
                && casilla.Y >= origen.Y && casilla.Y < origen.Y + mueble.getTilesHigh();
        }

        private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
        {
            if (this.context is null
                || !Context.IsWorldReady
                || !Context.IsPlayerFree
                || Game1.currentLocation is null
                || !(e.Button.IsActionButton() || e.Button.IsUseToolButton()))
            {
                return;
            }

            var casilla = e.Button.IsActionButton() ? e.Cursor.GrabTile : e.Cursor.Tile;
            var mueble = Game1.currentLocation.furniture.FirstOrDefault(f => EsMuebleExpuesto(f) && OcupaCasilla(f, casilla))
                ?? Game1.currentLocation.furniture.FirstOrDefault(f => EsMuebleExpuesto(f) && OcupaCasilla(f, e.Cursor.Tile));
            if (mueble is null)
            {
                return;
            }

            // Protección: nadie recoge ni golpea una obra expuesta; el clic abre su menú.
            this.context.Helper.Input.Suppress(e.Button);
            if (!Context.IsMainPlayer)
            {
                Game1.addHUDMessage(new HUDMessage(mueble.DisplayName));
                return;
            }

            this.AbrirMenu(mueble);
        }

        private void AbrirMenu(Furniture mueble)
        {
            if (this.context is null
                || !mueble.modData.TryGetValue(ClaveModDataExpuesta, out var valor)
                || valor.Split('|') is not { Length: 3 } partes
                || !this.context.PersonajesGobernados.TryGetValue(partes[0], out var perfil))
            {
                return;
            }

            var personajeId = partes[0];
            var estado = this.context.EstadoPartida.ObtenerSiExiste(personajeId);
            var obra = estado?.Portafolio.FirstOrDefault(o => string.Equals(o.ObraId, partes[2], StringComparison.Ordinal));
            if (obra is null || !GestorExposicion.EstaExpuesta(obra))
            {
                return;
            }

            var npc = Game1.getCharacterFromName(perfil.Npc);
            var presente = npc?.currentLocation is not null
                && ReferenceEquals(npc.currentLocation, Game1.currentLocation);
            var corazones = Game1.player.getFriendshipHeartLevelForNPC(perfil.Npc);
            var opciones = OpcionesObraExpuesta.Generar(obra, perfil, corazones, presente);
            var titulo = PlanificadorEntregaObra.TituloPresentacion(obra);

            Game1.currentLocation.createQuestionDialogue(
                $"«{titulo}» — {perfil.Npc}",
                opciones.Select(o => new Response(o.Id, o.Etiqueta)).ToArray(),
                (quien, respuesta) => this.AlElegir(personajeId, perfil, obra, quien ?? Game1.player, respuesta));
        }

        private void AlElegir(string personajeId, PerfilPersonaje perfil, ObraPortafolio obra, Farmer quien, string opcionId)
        {
            if (this.context is null)
            {
                return;
            }

            if (opcionId == OpcionesObraExpuesta.IdMirar)
            {
                PresentadorObra.Encolar(GestorPortafolio.EsFormatoTexto(obra.Formato)
                    ? new ObraMostrarRemota
                    {
                        Tipo = PresentadorObra.TipoLectura,
                        NpcName = perfil.Npc,
                        ObraId = obra.ObraId,
                        Titulo = PlanificadorEntregaObra.TituloPresentacion(obra),
                        Lectura = GestorPortafolio.FormatearLecturaObraTexto(obra, perfil.Npc),
                    }
                    : new ObraMostrarRemota
                    {
                        Tipo = PresentadorObra.TipoSprite,
                        NpcName = perfil.Npc,
                        ObraId = obra.ObraId,
                        Titulo = PlanificadorEntregaObra.TituloPresentacion(obra),
                        PngBase64 = obra.PngBase64,
                    });
                return;
            }

            if (OpcionesObraExpuesta.PeticionJugador(opcionId, obra) is null
                || !this.context.MotoresHabitante.TryGetValue(personajeId, out var motor))
            {
                return;
            }

            var observacion = this.context.ProveedorObservacion?.Invoke(personajeId) ?? motor.UltimaObservacion;
            if (observacion is null)
            {
                return;
            }

            var pulso = motor.PedirSobreObraExpuesta(
                observacion,
                IdentidadesObservacion.Granjero(quien.UniqueMultiplayerID),
                obra.ObraId,
                opcionId,
                this.context.RelojMs?.Invoke() ?? 0);
            this.context.Monitor.Log(
                $"[Exposicion:{personajeId}] {quien.Name} → {opcionId} sobre «{obra.ObraId}»: {(pulso is null ? "sin pulso" : $"pulso {pulso.Id}")}.",
                LogLevel.Info);
        }

        private void OnComandoExposicion(string comando, string[] args)
        {
            if (this.context is null || !Context.IsWorldReady || !Context.IsMainPlayer)
            {
                this.context?.Monitor.Log("[Exposicion] Carga una partida en el anfitrión primero.", LogLevel.Warn);
                return;
            }

            foreach (var (id, perfil) in this.context.PersonajesGobernados.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var estado = this.context.EstadoPartida.ObtenerSiExiste(id);
                foreach (var hueco in GestorExposicion.Huecos(perfil))
                {
                    var obra = estado is null
                        ? null
                        : GestorExposicion.Expuestas(estado, perfil).FirstOrDefault(e => e.Hueco.Id == hueco.Id)?.Obra;
                    this.context.Monitor.Log(
                        $"[Exposicion:{id}] {hueco.Id} ({hueco.Ubicacion} {string.Join(",", hueco.Casilla)}): {(obra is null ? "libre" : $"{obra.ObraId} «{PlanificadorEntregaObra.TituloPresentacion(obra)}»")}",
                        LogLevel.Info);
                }
            }

            this.context.Helper.GameContent.InvalidateCache("Data/Furniture");
            this.SincronizarTodo();
        }
    }
}
