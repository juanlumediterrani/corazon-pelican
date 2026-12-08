using System;
using StardewValley;

namespace CorazonPelican.Adaptador
{
    /// <summary>
    /// Convierte el contador 0-based <c>WorldDate.TotalDays</c> de Stardew Valley (donde 0 = Primavera 1)
    /// al día de juego 1-based del contrato de Corazón Pelican (donde 1 = Primavera 1 y 29 = Verano 1, CP-112).
    /// </summary>
    internal static class CalendarioJuego
    {
        public static int DiaJuegoActual()
        {
            var totalDays = Game1.Date?.TotalDays ?? 0;
            return Math.Max(1, totalDays + 1);
        }
    }
}
