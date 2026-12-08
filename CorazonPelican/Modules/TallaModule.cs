using System;
using System.Linq;
using CorazonPelican.Adaptador;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Framework;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Mods;

namespace CorazonPelican.Modules
{
    /// <summary>
    /// Confirma la ejecución corporal de talla en mesa y replica la celda visible sobre el mapa (ADR-0007, CP-411).
    /// </summary>
    internal sealed class TallaModule : IModule, IDisposable
    {
        internal const string PrefijoModDataUbicacion = "CorazonPelican.Talla/";

        private ModContext? context;
        private Texture2D? atlas;

        public string Nombre => "Talla";
        public LadoModulo Lado => LadoModulo.Ambos;

        public void Registrar(ModContext contexto)
        {
            this.context = contexto;

            contexto.Helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
            contexto.Helper.Events.GameLoop.DayStarted += this.OnDayStarted;
            contexto.Helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
            contexto.Helper.Events.Display.RenderingStep += this.OnRenderingStep;
            contexto.Helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
        }

        public void Dispose()
        {
            this.atlas = null;
            if (this.context is null)
            {
                return;
            }

            this.context.Helper.Events.GameLoop.SaveLoaded -= this.OnSaveLoaded;
            this.context.Helper.Events.GameLoop.DayStarted -= this.OnDayStarted;
            this.context.Helper.Events.GameLoop.UpdateTicked -= this.OnUpdateTicked;
            this.context.Helper.Events.Display.RenderingStep -= this.OnRenderingStep;
            this.context.Helper.Events.GameLoop.ReturnedToTitle -= this.OnReturnedToTitle;
        }

        private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
            => this.SincronizarTodasLasMesas();

        private void OnDayStarted(object? sender, DayStartedEventArgs e)
            => this.SincronizarTodasLasMesas();

        private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
            => this.atlas = null;

        private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
        {
            if (!Context.IsWorldReady || !Context.IsMainPlayer || this.context is not { MotorActivoEnPartida: true })
            {
                return;
            }

            foreach (var (id, motor) in this.context.MotoresHabitante)
            {
                if (!motor.Talla.Pendiente || Mesa(motor.Perfil) is not { } mesa)
                {
                    continue;
                }

                var npc = Game1.getCharacterFromName(motor.Perfil.Npc);
                var frame = npc?.Sprite.CurrentFrame;
                var enMesa = npc?.currentLocation?.NameOrUniqueName == mesa.Ubicacion
                    && npc.TilePoint.X >= mesa.Area[0] && npc.TilePoint.X < mesa.Area[0] + mesa.Area[2]
                    && npc.TilePoint.Y >= mesa.Area[1] && npc.TilePoint.Y < mesa.Area[1] + mesa.Area[3];
                if (!motor.MenteHabilitada || Game1.eventUp || !enMesa || npc == null
                    || !npc.doingEndOfRouteAnimation.Value || motor.Perfil.FramesTalla is null || !motor.Perfil.FramesTalla.Contains(frame ?? -1))
                {
                    frame = null;
                }

                if (motor.Talla.Observar(motor.Estado, CalendarioJuego.DiaJuegoActual(),
                    Math.Clamp(Game1.timeOfDay, 600, 2600), frame))
                {
                    Publicar(id, mesa, motor.Estado.Escultura);
                }
            }
        }

        private void OnRenderingStep(object? sender, RenderingStepEventArgs e)
        {
            if (e.Step != RenderSteps.World_Sorted
                || !Context.IsWorldReady
                || this.context is null
                || Game1.currentLocation is not { } ubicacionActual)
            {
                return;
            }

            foreach (var (id, perfil) in this.context.PersonajesGobernados)
            {
                if (Mesa(perfil) is not { } mesa
                    || ubicacionActual.NameOrUniqueName != mesa.Ubicacion
                    || !ubicacionActual.modData.TryGetValue(Clave(id), out var valor)
                    || !int.TryParse(valor, out var celda)
                    || celda is < 0 or >= 9)
                {
                    continue;
                }

                this.atlas ??= this.context.Helper.ModContent.Load<Texture2D>("assets/esculturas/tallas.png");
                var baseMesa = new Vector2((mesa.Area[0] + 0.5f) * 64, mesa.Area[1] * 64);
                e.SpriteBatch.Draw(this.atlas, Game1.GlobalToLocal(Game1.viewport, baseMesa),
                    new Rectangle(celda % 3 * 40, celda / 3 * 40, 40, 40), Color.White,
                    0f, new Vector2(20, 36), 2f, SpriteEffects.None, baseMesa.Y / 10000f);
            }
        }

        private void SincronizarTodasLasMesas()
        {
            if (!Context.IsMainPlayer || this.context is null)
            {
                return;
            }

            foreach (var (id, perfil) in this.context.PersonajesGobernados)
            {
                if (Mesa(perfil) is not { } mesa)
                {
                    continue;
                }

                var pieza = this.context.MotoresHabitante.TryGetValue(id, out var motor)
                    ? motor.Estado.Escultura
                    : this.context.EstadoPartida.ObtenerSiExiste(id)?.Escultura;
                Publicar(id, mesa, pieza);
            }
        }

        internal static void SincronizarMesaPersonaje(string id, PerfilPersonaje perfil, PiezaTallada? pieza)
        {
            if (Mesa(perfil) is { } mesa)
            {
                Publicar(id, mesa, pieza);
            }
        }

        private static Lugar? Mesa(PerfilPersonaje perfil) => perfil.MesaTalla == null ? null
            : perfil.Lexico.Lugares.Find(l => l.Id == perfil.MesaTalla && l.Area.Count == 4);

        private static string Clave(string id) => $"{PrefijoModDataUbicacion}{id}";

        private static void Publicar(string id, Lugar mesa, PiezaTallada? pieza)
        {
            var lugar = Game1.getLocationFromName(mesa.Ubicacion);
            if (lugar == null) return;
            if (pieza == null) lugar.modData.Remove(Clave(id));
            else
            {
                var fila = pieza.Motivo switch { "ola" => 0, "hoja" => 1, "arco" => 2, _ => -1 };
                if (fila >= 0) lugar.modData[Clave(id)] = (fila * 3 + pieza.Etapa).ToString();
            }
        }
    }
}
