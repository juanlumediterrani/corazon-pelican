using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Sensorio;
using CorazonPelican.Framework;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace CorazonPelican.Adaptador
{
    /// <summary>
    /// Abre en la pantalla del granjero destinatario la lectura de una obra literaria (<see cref="LetterViewerMenu"/>)
    /// o el sprite de una obra visual (<see cref="MenuObraVisual"/>) (CP-417). Si el destinatario es un granjero remoto
    /// se le envía <see cref="ProtocoloMultijugador.MsgObraMostrar"/>; nunca se abre en la pantalla de otro jugador.
    /// La apertura se pospone hasta que el jugador está libre, para no tapar la frase que acompaña al acto.
    /// </summary>
    internal static class PresentadorObra
    {
        public const string TipoLectura = "lectura";
        public const string TipoSprite = "sprite";

        private static readonly Queue<ObraMostrarRemota> Pendientes = new();

        public static Farmer? BuscarGranjero(string? destinatarioRef)
        {
            if (string.IsNullOrWhiteSpace(destinatarioRef))
            {
                return null;
            }

            return Game1.getAllFarmers()?.FirstOrDefault(f =>
                string.Equals(IdentidadesObservacion.Granjero(f.UniqueMultiplayerID), destinatarioRef, StringComparison.Ordinal));
        }

        /// <summary>Presenta la obra solo al destinatario: en local se encola; en remoto se envía por mensaje de mod.</summary>
        public static void MostrarA(ModContext context, Farmer destinatario, ObraMostrarRemota carga)
        {
            if (destinatario.IsLocalPlayer)
            {
                Encolar(carga);
                return;
            }

            context.Helper.Multiplayer.SendMessage(
                carga,
                ProtocoloMultijugador.MsgObraMostrar,
                new[] { context.Manifest.UniqueID },
                new[] { destinatario.UniqueMultiplayerID });
        }

        public static void Encolar(ObraMostrarRemota carga)
        {
            if (carga is null || string.IsNullOrWhiteSpace(carga.Tipo))
            {
                return;
            }

            Pendientes.Enqueue(carga);
        }

        public static void Vaciar() => Pendientes.Clear();

        /// <summary>Abre la siguiente presentación pendiente cuando el jugador local no tiene menú ni diálogo abierto.</summary>
        public static void Procesar(IMonitor monitor)
        {
            if (Pendientes.Count == 0 || !Context.IsPlayerFree || Game1.activeClickableMenu is not null)
            {
                return;
            }

            var carga = Pendientes.Dequeue();
            try
            {
                switch (carga.Tipo)
                {
                    case TipoLectura when !string.IsNullOrWhiteSpace(carga.Lectura):
                        Game1.activeClickableMenu = new LetterViewerMenu(
                            carga.Lectura!.Replace("\r\n", "^", StringComparison.Ordinal).Replace("\n", "^", StringComparison.Ordinal));
                        break;

                    case TipoSprite when !string.IsNullOrWhiteSpace(carga.PngBase64):
                        Game1.activeClickableMenu = new MenuObraVisual(carga.Titulo, carga.NpcName, Convert.FromBase64String(carga.PngBase64!));
                        break;
                }
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException)
            {
                monitor.Log($"[Obras] No se pudo mostrar la obra «{carga.ObraId}»: {ex.Message}", LogLevel.Warn);
            }
        }

        /// <summary>Cobra al comprador el precio fijo de una obra vendida (P-13), también si es un granjero remoto.</summary>
        public static void CobrarAlJugador(Farmer comprador, int precio)
        {
            if (precio <= 0)
            {
                return;
            }

            var nuevoSaldo = Math.Max(0, comprador.Money - precio);
            if (Game1.player?.team != null && comprador != Game1.player)
            {
                Game1.player.team.SetIndividualMoney(comprador, nuevoSaldo);
            }
            else
            {
                comprador.Money = nuevoSaldo;
            }
        }
    }

    /// <summary>Menú simple que enseña el sprite de una obra visual a escala entera con su título (CP-417).</summary>
    internal sealed class MenuObraVisual : IClickableMenu
    {
        private const int Ancho = 560;
        private const int Alto = 600;
        private const int LadoMaximoSprite = 384;

        private readonly string titulo;
        private readonly string autor;
        private readonly Texture2D textura;
        private readonly int escala;

        public MenuObraVisual(string titulo, string autor, byte[] png)
            : base(
                (Game1.uiViewport.Width - Ancho) / 2,
                (Game1.uiViewport.Height - Alto) / 2,
                Ancho,
                Alto,
                showUpperRightCloseButton: true)
        {
            this.titulo = string.IsNullOrWhiteSpace(titulo) ? "…" : titulo.Trim();
            this.autor = autor?.Trim() ?? string.Empty;
            using var ms = new MemoryStream(png);
            this.textura = Texture2D.FromStream(Game1.graphics.GraphicsDevice, ms);
            var lado = Math.Max(1, Math.Max(this.textura.Width, this.textura.Height));
            this.escala = Math.Clamp(LadoMaximoSprite / lado, 1, 12);
        }

        public override void receiveLeftClick(int x, int y, bool playSound = true)
        {
            base.receiveLeftClick(x, y, playSound);
            if (this.readyToClose() && Game1.activeClickableMenu == this)
            {
                this.exitThisMenu();
            }
        }

        public override void draw(SpriteBatch b)
        {
            b.Draw(Game1.fadeToBlackRect, Game1.graphics.GraphicsDevice.Viewport.Bounds, Color.Black * 0.6f);
            Game1.drawDialogueBox(this.xPositionOnScreen, this.yPositionOnScreen, this.width, this.height, speaker: false, drawOnlyBox: true);

            SpriteText.drawStringWithScrollCenteredAt(
                b,
                this.titulo,
                this.xPositionOnScreen + (this.width / 2),
                this.yPositionOnScreen + 24);

            var anchoSprite = this.textura.Width * this.escala;
            var altoSprite = this.textura.Height * this.escala;
            var x = this.xPositionOnScreen + ((this.width - anchoSprite) / 2);
            var y = this.yPositionOnScreen + 120 + ((LadoMaximoSprite - altoSprite) / 2);
            b.Draw(this.textura, new Rectangle(x, y, anchoSprite, altoSprite), Color.White);

            if (!string.IsNullOrEmpty(this.autor))
            {
                var firma = $"— {this.autor}";
                var medida = Game1.smallFont.MeasureString(firma);
                Utility.drawTextWithShadow(
                    b,
                    firma,
                    Game1.smallFont,
                    new Vector2(this.xPositionOnScreen + this.width - 64 - medida.X, this.yPositionOnScreen + this.height - 88),
                    Game1.textColor);
            }

            base.draw(b);
            this.drawMouse(b);
        }

        protected override void cleanupBeforeExit()
        {
            base.cleanupBeforeExit();
            this.textura.Dispose();
        }
    }
}
