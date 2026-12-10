using System;
using System.Collections.Generic;
using System.Linq;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Idioma;
using CorazonPelican.Core.Tiempo;

namespace CorazonPelican.Core.Memoria
{
    /// <summary>
    /// Cuaderno del artista (ADR-0009): semillas ancladas que todavía no son obra. Un proyecto nace
    /// de varias semillas; abandonarlo devuelve su idea al cuaderno. Agnóstico a personajes.
    /// </summary>
    public static class GestorCuaderno
    {
        public const int MaxSemillasPorDia = 2;
        public const int MaxSemillas = 24;
        public const int MaxCaracteresSemilla = 280;

        /// <summary>Semillas que hacen falta en el cuaderno para abrir un proyecto.</summary>
        public const int MinSemillasParaAbrir = 2;

        /// <summary>Semillas que absorbe un proyecto al abrirse (las más recientes).</summary>
        public const int SemillasPorProyecto = 3;

        /// <summary>Semillas que se exponen en el pulso, las más recientes.</summary>
        public const int SemillasEnPulso = 6;

        public static int Contar(EstadoPersonaje estado) => estado?.Cuaderno?.Count ?? 0;

        public static MotivoRechazo? Validar(IReadOnlyList<string>? semillas, EstadoPersonaje? estado, int? dia)
        {
            if (semillas is null)
            {
                return null;
            }

            if (semillas.Count == 0 || semillas.Count > MaxSemillasPorDia)
            {
                return new MotivoRechazo(
                    "semillas_invalidas",
                    "semillas",
                    $"anota entre 1 y {MaxSemillasPorDia} semillas");
            }

            foreach (var semilla in semillas)
            {
                if (string.IsNullOrWhiteSpace(semilla))
                {
                    return new MotivoRechazo("semilla_vacia", "semillas", "una semilla del cuaderno no puede estar vacía");
                }

                if (semilla.Trim().Length > MaxCaracteresSemilla)
                {
                    return new MotivoRechazo(
                        "semilla_larga",
                        "semillas",
                        $"una semilla es una observación breve (máx. {MaxCaracteresSemilla} caracteres), no una obra");
                }
            }

            if (estado is not null && dia is int d)
            {
                var deHoy = estado.Cuaderno?.Count(s => s is not null && s.Dia == d) ?? 0;
                if (deHoy + semillas.Count > MaxSemillasPorDia)
                {
                    return new MotivoRechazo(
                        "cupo_semillas_dia",
                        "semillas",
                        $"hoy ya has anotado {deHoy} semillas; el cuaderno admite {MaxSemillasPorDia} al día");
                }
            }

            return null;
        }

        /// <summary>Anota las semillas (ignorando repetidas) y deja un episodio breve en el diario.</summary>
        public static int Anotar(EstadoPersonaje estado, IEnumerable<string>? semillas, int dia, int hora)
        {
            if (estado is null)
            {
                throw new ArgumentNullException(nameof(estado));
            }

            if (semillas is null)
            {
                return 0;
            }

            estado.Cuaderno ??= new List<SemillaCuaderno>();
            var anotadas = 0;
            foreach (var bruta in semillas)
            {
                var texto = bruta?.Trim();
                if (string.IsNullOrEmpty(texto)
                    || estado.Cuaderno.Any(s => string.Equals(s?.Texto, texto, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                estado.Cuaderno.Add(new SemillaCuaderno { Dia = Math.Max(1, dia), Texto = texto });
                anotadas++;
                estado.AgregarEpisodio(
                    Math.Max(1, dia),
                    Math.Clamp(hora, HoraJuego.InicioDia, HoraJuego.FinDia),
                    TextosMotor.F("Has apuntado en tu cuaderno: {0}", texto),
                    0.4);
            }

            Recortar(estado);
            return anotadas;
        }

        /// <summary>Las semillas más recientes para el pulso.</summary>
        public static List<SemillaCuaderno> Recientes(EstadoPersonaje estado, int maximo = SemillasEnPulso)
            => (estado?.Cuaderno ?? new List<SemillaCuaderno>())
                .Where(s => s is not null && !string.IsNullOrWhiteSpace(s.Texto))
                .TakeLast(Math.Max(0, maximo))
                .ToList();

        /// <summary>Un proyecto nuevo absorbe las semillas más recientes que lo inspiraron.</summary>
        public static List<SemillaCuaderno> ConsumirParaProyecto(EstadoPersonaje estado)
        {
            if (estado?.Cuaderno is not { Count: > 0 } cuaderno)
            {
                return new List<SemillaCuaderno>();
            }

            var tomadas = cuaderno.TakeLast(SemillasPorProyecto).ToList();
            foreach (var semilla in tomadas)
            {
                cuaderno.Remove(semilla);
            }

            return tomadas;
        }

        /// <summary>Una escultura nueva toma la semilla más reciente como inspiración.</summary>
        public static string? TomarInspiracion(EstadoPersonaje estado)
        {
            if (estado?.Cuaderno is not { Count: > 0 } cuaderno)
            {
                return null;
            }

            var ultima = cuaderno[^1];
            cuaderno.RemoveAt(cuaderno.Count - 1);
            return ultima?.Texto;
        }

        /// <summary>Lo abandonado vuelve al cuaderno como idea, sin episodio propio.</summary>
        public static void Devolver(EstadoPersonaje estado, string texto, int dia)
        {
            if (estado is null || string.IsNullOrWhiteSpace(texto))
            {
                return;
            }

            estado.Cuaderno ??= new List<SemillaCuaderno>();
            var recortado = texto.Trim();
            if (recortado.Length > MaxCaracteresSemilla)
            {
                recortado = recortado[..MaxCaracteresSemilla];
            }

            estado.Cuaderno.Add(new SemillaCuaderno { Dia = Math.Max(1, dia), Texto = recortado });
            Recortar(estado);
        }

        private static void Recortar(EstadoPersonaje estado)
        {
            if (estado.Cuaderno is { Count: > MaxSemillas } cuaderno)
            {
                cuaderno.RemoveRange(0, cuaderno.Count - MaxSemillas);
            }
        }
    }
}
