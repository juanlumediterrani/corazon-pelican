using System;
using System.Collections.Generic;
using System.Linq;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Tiempo;

namespace CorazonPelican.Core.Intencion
{
    /// <summary>Contexto de día, clima, hora y relación para evaluar hitos elegibles del catálogo (CP-910).</summary>
    public sealed record ContextoElegibilidadHito(
        string Estacion,
        string Clima,
        int Hora,
        int Corazones,
        int PulsosLibresRestantes = int.MaxValue,
        int ReservaCadenas = 2);

    /// <summary>Propuesta de variación determinista sobre un hito existente o de catálogo (CP-910).</summary>
    public sealed record PropuestaVariacionHito(
        string LugarLexico,
        int HoraAjustada,
        string Actividad,
        string Prosa);

    /// <summary>Resultado de intentar integrar un hito del catálogo en la agenda del día.</summary>
    public sealed record ResultadoIntegracionHito(
        bool Aceptado,
        string Motivo,
        EntradaAgendaDia? EntradaCreada);

    /// <summary>
    /// Evaluador y planificador puro para el catálogo de hitos elegibles y variaciones de rutina (GSS §14, CP-910).
    /// Opera exclusivamente sobre el léxico, condiciones y presupuesto del perfil, sin efectos mecánicos.
    /// </summary>
    public static class CatalogoHitos
    {
        public static IReadOnlyList<CatalogoHito> FiltrarElegibles(
            PerfilPersonaje perfil,
            ContextoElegibilidadHito contexto)
        {
            if (perfil is null)
            {
                throw new ArgumentNullException(nameof(perfil));
            }

            if (contexto is null)
            {
                throw new ArgumentNullException(nameof(contexto));
            }

            if (perfil.CatalogoHitos is null || perfil.CatalogoHitos.Count == 0)
            {
                return Array.Empty<CatalogoHito>();
            }

            var lugares = new HashSet<string>(perfil.Lexico.Lugares.Select(l => l.Id), StringComparer.Ordinal);
            var resultado = new List<CatalogoHito>();

            foreach (var hito in perfil.CatalogoHitos)
            {
                if (hito is null || string.IsNullOrWhiteSpace(hito.Id) || !lugares.Contains(hito.LugarLexico))
                {
                    continue;
                }

                if (hito.Estaciones is { Count: > 0 }
                    && !hito.Estaciones.Any(e => string.Equals(e, contexto.Estacion, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (hito.Climas is { Count: > 0 }
                    && !hito.Climas.Any(c => string.Equals(c, contexto.Clima, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (hito.DesdeHora is not null && contexto.Hora < hito.DesdeHora.Value)
                {
                    continue;
                }

                if (hito.HastaHora is not null && contexto.Hora > hito.HastaHora.Value)
                {
                    continue;
                }

                if (hito.MinCorazones is not null && contexto.Corazones < hito.MinCorazones.Value)
                {
                    continue;
                }

                resultado.Add(hito);
            }

            return resultado
                .OrderByDescending(h => h.Peso ?? 1.0)
                .ThenBy(h => h.Id, StringComparer.Ordinal)
                .ToList();
        }

        public static PropuestaVariacionHito? ProponerVariacion(
            CatalogoHito hito,
            PerfilPersonaje perfil,
            int horaBase,
            int semilla)
        {
            if (hito is null)
            {
                throw new ArgumentNullException(nameof(hito));
            }

            if (perfil is null)
            {
                throw new ArgumentNullException(nameof(perfil));
            }

            if (hito.Variaciones is null || hito.Variaciones.Count == 0)
            {
                var lugarBase = perfil.Lexico.Lugares.FirstOrDefault(l => l.Id == hito.LugarLexico);
                if (lugarBase is null)
                {
                    return null;
                }

                return new PropuestaVariacionHito(
                    lugarBase.Id,
                    horaBase,
                    hito.Actividad,
                    $"{hito.Titulo} en {lugarBase.Prosa}");
            }

            var indice = Math.Abs(semilla) % hito.Variaciones.Count;
            var elegida = hito.Variaciones[indice];
            var lugarId = string.IsNullOrWhiteSpace(elegida.LugarLexico) ? hito.LugarLexico : elegida.LugarLexico;
            var lugar = perfil.Lexico.Lugares.FirstOrDefault(l => l.Id == lugarId)
                ?? perfil.Lexico.Lugares.FirstOrDefault(l => l.Id == hito.LugarLexico);
            if (lugar is null)
            {
                return null;
            }

            var desplazamiento = elegida.DesplazamientoMin ?? 0;
            var horaAjustada = Math.Clamp(SumarMinutosJuego(horaBase, desplazamiento), 600, 2530);
            var actividad = string.IsNullOrWhiteSpace(elegida.Actividad) ? hito.Actividad : elegida.Actividad;

            return new PropuestaVariacionHito(
                lugar.Id,
                horaAjustada,
                actividad,
                $"{hito.Titulo} en {lugar.Prosa}");
        }

        public static ResultadoIntegracionHito IntegrarEnAgenda(
            AgendaDia agenda,
            CatalogoHito hito,
            PerfilPersonaje perfil,
            ContextoElegibilidadHito contexto,
            int horaObjetivo,
            VariacionHito? variacion = null)
        {
            if (agenda is null)
            {
                throw new ArgumentNullException(nameof(agenda));
            }

            if (hito is null)
            {
                throw new ArgumentNullException(nameof(hito));
            }

            if (perfil is null)
            {
                throw new ArgumentNullException(nameof(perfil));
            }

            if (contexto is null)
            {
                throw new ArgumentNullException(nameof(contexto));
            }

            // Respetar la reserva de cadenas de rutina antes de añadir un hito opcional (CP-910).
            if (contexto.PulsosLibresRestantes <= contexto.ReservaCadenas)
            {
                return new ResultadoIntegracionHito(false, "presupuesto_reservado_cadenas", null);
            }

            var hitoId = $"catalogo:{hito.Id}";
            if (agenda.Contiene(hitoId))
            {
                return new ResultadoIntegracionHito(false, "hito_ya_integrado", null);
            }

            var lugarId = string.IsNullOrWhiteSpace(variacion?.LugarLexico) ? hito.LugarLexico : variacion!.LugarLexico!;
            var lugar = perfil.Lexico.Lugares.FirstOrDefault(l => l.Id == lugarId);
            if (lugar is null)
            {
                return new ResultadoIntegracionHito(false, "lugar_fuera_de_lexico", null);
            }

            var horaFinal = variacion?.DesplazamientoMin is int delta
                ? Math.Clamp(SumarMinutosJuego(horaObjetivo, delta), 600, 2530)
                : horaObjetivo;

            var resuelto = HitosRutina.DeIntencion(hitoId, perfil.Rutina);
            var prosa = $"{hito.Titulo} en {lugar.Prosa}";
            var entrada = new EntradaAgendaDia(
                hitoId,
                horaFinal,
                prosa,
                resuelto,
                idAnotacion: null,
                limites: null,
                estado: EstadoHito.Pendiente,
                ubicacion: lugar.Ubicacion);

            agenda.InsertarEntradaOrdenada(entrada);
            return new ResultadoIntegracionHito(true, "integrado", entrada);
        }

        private static int SumarMinutosJuego(int hora, int deltaMinutos)
        {
            var totalMin = (hora / 100) * 60 + (hora % 100) + deltaMinutos;
            totalMin = Math.Clamp(totalMin, 6 * 60, 25 * 60 + 50);
            return (totalMin / 60) * 100 + (totalMin % 60);
        }
    }
}
