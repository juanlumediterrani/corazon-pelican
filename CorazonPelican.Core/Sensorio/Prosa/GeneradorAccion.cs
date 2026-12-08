using System;
using System.Collections.Generic;
using System.Linq;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Idioma;

namespace CorazonPelican.Core.Sensorio.Prosa
{
    /// <summary>Entidad observada con su atención acumulada desde el último pensamiento (GSS §4.4).</summary>
    public sealed record EntidadAtendida(string Ref, string Prosa, double Atencion);

    /// <summary>
    /// Genera frases breves deterministas de acción y percepción para el búfer, y la frase resumen
    /// de la huella de atención entre pensamientos (GSS §3.4, §4.4; R-01, R-02).
    /// </summary>
    public static class GeneradorAccion
    {
        public static string GenerarAccion(
            PasoPlan paso,
            int dia,
            PlantillasProsa plantillas,
            LugaresOfrecidos? lugares = null,
            IReadOnlyDictionary<string, string>? nombresEntidades = null)
        {
            if (!plantillas.Acciones.TryGetValue(paso.Accion, out var variantes) || variantes.Count == 0)
            {
                throw new InvalidOperationException($"No hay plantillas para la acción «{paso.Accion}».");
            }

            var argumentoClave = paso.Lugar ?? paso.Objetivo ?? paso.Obra ?? paso.Tipo ?? "";
            var plantilla = PlantillasProsa.ElegirVariante(variantes, dia, $"accion:{paso.Accion}:{argumentoClave}");

            var lugar = lugares?.ResolverLugar(paso.Lugar)?.Prosa ?? paso.Lugar ?? "";
            var objetivo = paso.Objetivo is not null && nombresEntidades is not null && nombresEntidades.TryGetValue(paso.Objetivo, out var nombre)
                ? nombre
                : paso.Objetivo ?? "";
            var obra = paso.Obra == "nueva" ? TextosMotor.T("una obra nueva") : (paso.Obra ?? TextosMotor.T("el cuaderno"));
            var tipo = string.IsNullOrWhiteSpace(paso.Tipo) ? "" : TextosMotor.T(paso.Tipo);
            var texto = paso.Texto ?? "";
            var duracion = (paso.DuracionMin ?? 10).ToString();

            return plantilla
                .Replace("{lugar}", lugar, StringComparison.Ordinal)
                .Replace("{objetivo}", objetivo, StringComparison.Ordinal)
                .Replace("{obra}", obra, StringComparison.Ordinal)
                .Replace("{tipo}", tipo, StringComparison.Ordinal)
                .Replace("{texto}", texto, StringComparison.Ordinal)
                .Replace("{duracion}", duracion, StringComparison.Ordinal);
        }

        /// <summary>
        /// Prosa breve para el búfer cuando una entidad alcanza al menos la banda de mención (GSS §4.4).
        /// Devuelve <c>null</c> para periferia o ausente.
        /// </summary>
        public static string? GenerarPercepcion(
            EntidadObservada entidad,
            Banda banda,
            int dia,
            PlantillasProsa plantillas)
        {
            if (banda < Banda.Mencion)
            {
                return null;
            }

            var categoria = PlantillasProsa.ClaveCategoria(entidad.Categoria);
            if (!plantillas.PercepcionBufer.TryGetValue(categoria, out var variantes) || variantes.Count == 0)
            {
                return null;
            }

            var plantilla = PlantillasProsa.ElegirVariante(variantes, dia, $"bufer:{entidad.Ref}");
            return plantilla.Replace("{nombre}", entidad.Nombre, StringComparison.Ordinal);
        }

        /// <summary>
        /// Prosa breve de un granjero que entra (<paramref name="llega"/>) o sale del mapa del personaje.
        /// Usa <c>percepcion_bufer.granjero_llega</c> / <c>granjero_se_va</c>; si el perfil no las trae,
        /// la llegada cae a <c>percepcion_bufer.granjero</c> y la marcha no se narra.
        /// </summary>
        public static string? GenerarMovimientoGranjero(
            string referencia,
            string nombre,
            bool llega,
            int dia,
            PlantillasProsa plantillas)
        {
            if (string.IsNullOrWhiteSpace(nombre))
            {
                return null;
            }

            var clave = llega ? "granjero_llega" : "granjero_se_va";
            if (!plantillas.PercepcionBufer.TryGetValue(clave, out var variantes) || variantes.Count == 0)
            {
                if (!llega || !plantillas.PercepcionBufer.TryGetValue("granjero", out variantes) || variantes.Count == 0)
                {
                    return null;
                }
            }

            var plantilla = PlantillasProsa.ElegirVariante(variantes, dia, $"{clave}:{referencia}");
            return plantilla.Replace("{nombre}", nombre, StringComparison.Ordinal);
        }

        /// <summary>
        /// Construye la huella de atención (GSS §4.4): solo nombra entidades que estuvieron en la
        /// observación y utiliza las plantillas deterministas del perfil.
        /// </summary>
        public static Huella GenerarHuella(
            int minutosDesdeUltimoPensamiento,
            IReadOnlyList<EntidadAtendida> entidadesOrdenadas,
            int dia,
            PlantillasProsa plantillas)
        {
            var minutos = Math.Max(0, minutosDesdeUltimoPensamiento);
            var tiempo = FormatearTiempo(minutos);
            string prosa;

            if (entidadesOrdenadas.Count == 0)
            {
                var plantilla = PlantillasProsa.ElegirVariante(plantillas.Huella.SinEntidades, dia, "huella:sin");
                prosa = plantilla.Replace("{tiempo}", tiempo, StringComparison.Ordinal);
            }
            else if (entidadesOrdenadas.Count == 1)
            {
                var primera = entidadesOrdenadas[0];
                var plantilla = PlantillasProsa.ElegirVariante(plantillas.Huella.UnaEntidad, dia, $"huella:1:{primera.Ref}");
                prosa = plantilla
                    .Replace("{tiempo}", tiempo, StringComparison.Ordinal)
                    .Replace("{primera}", primera.Prosa, StringComparison.Ordinal);
            }
            else
            {
                var primera = entidadesOrdenadas[0];
                var segunda = entidadesOrdenadas[1];
                var plantilla = PlantillasProsa.ElegirVariante(plantillas.Huella.VariasEntidades, dia, $"huella:2:{primera.Ref}:{segunda.Ref}");
                prosa = plantilla
                    .Replace("{tiempo}", tiempo, StringComparison.Ordinal)
                    .Replace("{primera}", primera.Prosa, StringComparison.Ordinal)
                    .Replace("{segunda}", segunda.Prosa, StringComparison.Ordinal);
            }

            return new Huella
            {
                DesdeUltimoPensamientoMinJuego = minutos,
                Prosa = prosa,
                Entidades = entidadesOrdenadas.Select(e => new AtencionEntidad { Ref = e.Ref, Atencion = e.Atencion }).ToList(),
            };
        }

        public static string FormatearTiempo(int minutos)
        {
            if (minutos <= 0)
            {
                return TextosMotor.T("un instante");
            }

            if (minutos == 1)
            {
                return TextosMotor.T("un minuto");
            }

            if (minutos < 60)
            {
                return TextosMotor.F("{0} minutos", minutos);
            }

            var horas = minutos / 60;
            var resto = minutos % 60;
            var textoHoras = horas == 1 ? TextosMotor.T("una hora") : TextosMotor.F("{0} horas", horas);
            return resto switch
            {
                0 => textoHoras,
                30 => TextosMotor.F("{0} y media", textoHoras),
                1 => TextosMotor.F("{0} y un minuto", textoHoras),
                _ => TextosMotor.F("{0} y {1} minutos", textoHoras, resto),
            };
        }
    }
}
