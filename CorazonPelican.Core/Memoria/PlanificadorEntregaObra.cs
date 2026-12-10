using System;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Idioma;

namespace CorazonPelican.Core.Memoria
{
    /// <summary>Qué debe hacer el host cuando un acto <c>ensena</c>, <c>regala</c> o <c>vende</c> toca una obra (CP-417).</summary>
    public enum TipoEntregaObra
    {
        /// <summary>No hay nada que mostrar ni entregar (p. ej. cuadro sin sprite todavía).</summary>
        Ninguna,

        /// <summary>Abrir la lectura de una obra literaria en pantalla solo para el destinatario.</summary>
        LecturaEnPantalla,

        /// <summary>Mostrar el sprite de una obra visual en un menú simple solo para el destinatario.</summary>
        SpriteEnPantalla,

        /// <summary>Enviar la obra literaria como carta <c>CorazonPelican.ObraTexto.&lt;obraId&gt;</c>.</summary>
        CartaTexto,

        /// <summary>Entregar el mueble <c>(F)CorazonPelican.Obra.&lt;obraId&gt;</c>: inventario si hay sitio, si no carta con el objeto adjunto.</summary>
        MuebleObra,
    }

    /// <summary>Plan puro, sin SMAPI, de presentación o entrega de una obra al granjero destinatario (CP-417).</summary>
    public sealed record PlanEntregaObra(
        TipoEntregaObra Tipo,
        string ObraId,
        string Titulo,
        bool EsBorrador,
        int PrecioCobrar);

    /// <summary>
    /// Decide cómo ve o recibe el jugador una obra del portafolio tras un acto aceptado (CP-417, ADR-0009).
    /// El host solo traduce el plan a menús, cartas e ítems de Stardew.
    /// </summary>
    public static class PlanificadorEntregaObra
    {
        public const string PrefijoMuebleObra = "CorazonPelican.Obra.";
        public const string PrefijoCartaMuebleObra = "CorazonPelican.ObraRegalo.";
        public const string SufijoBorrador = "(borrador)";

        public static string IdMuebleObra(string obraId) => $"{PrefijoMuebleObra}{obraId.Trim()}";

        /// <summary>Identificador cualificado del mueble para <c>ItemRegistry</c> y adjuntos de carta (<c>(F)…</c>).</summary>
        public static string IdCualificadoMuebleObra(string obraId) => $"(F){IdMuebleObra(obraId)}";

        public static string IdCartaMuebleObra(string obraId) => $"{PrefijoCartaMuebleObra}{obraId.Trim()}";

        /// <summary>Prefijo del mueble tipo libro con que se expone una obra literaria en casa del personaje (CP-418).</summary>
        public const string PrefijoMuebleLibro = "CorazonPelican.ObraLibro.";

        public static string IdMuebleLibro(string obraId) => $"{PrefijoMuebleLibro}{obraId.Trim()}";

        /// <summary>Mueble con que se expone la obra: cuadro (<c>CorazonPelican.Obra.</c>) o libro (<c>CorazonPelican.ObraLibro.</c>).</summary>
        public static string IdMuebleExpuesto(ObraPortafolio obra)
            => GestorPortafolio.EsFormatoTexto(obra.Formato) ? IdMuebleLibro(obra.ObraId) : IdMuebleObra(obra.ObraId);

        public static string IdCualificadoMuebleExpuesto(ObraPortafolio obra) => $"(F){IdMuebleExpuesto(obra)}";

        public static bool EsBorrador(ObraPortafolio? obra)
            => obra is not null
                && (string.Equals(obra.Estado, EstadosObra.EnCurso, StringComparison.Ordinal)
                    || string.Equals(obra.Estado, EstadosObra.Boceto, StringComparison.Ordinal));

        /// <summary>Título visible de la obra; una obra aún en curso se marca «(borrador)».</summary>
        public static string TituloPresentacion(ObraPortafolio obra)
        {
            if (obra is null)
            {
                throw new ArgumentNullException(nameof(obra));
            }

            var titulo = !string.IsNullOrWhiteSpace(obra.Decision?.Titulo)
                ? obra.Decision!.Titulo.Trim()
                : !string.IsNullOrWhiteSpace(obra.Nota) ? obra.Nota.Trim() : obra.ObraId;
            return EsBorrador(obra) ? $"{titulo} {TextosMotor.T(SufijoBorrador)}" : titulo;
        }

        /// <summary>
        /// Una obra visual tiene mueble en <c>Data/Furniture</c> mientras tenga sprite y siga existiendo en el mundo:
        /// terminada, colgada, regalada o vendida (al regalarla cambia de estado pero el ítem del jugador debe seguir siendo válido).
        /// </summary>
        public static bool TieneMuebleRegistrable(ObraPortafolio? obra)
            => obra is not null
                && !string.IsNullOrWhiteSpace(obra.ObraId)
                && !GestorPortafolio.EsFormatoTexto(obra.Formato)
                && !string.IsNullOrWhiteSpace(obra.PngBase64)
                && obra.Estado is EstadosObra.Terminada or EstadosObra.Colgada or EstadosObra.Regalada or EstadosObra.Vendida;

        public static PlanEntregaObra Planificar(string actoTipo, ObraPortafolio obra)
        {
            if (obra is null)
            {
                throw new ArgumentNullException(nameof(obra));
            }

            var titulo = string.IsNullOrWhiteSpace(obra.ObraId) ? string.Empty : TituloPresentacion(obra);
            var borrador = EsBorrador(obra);
            PlanEntregaObra Ninguna() => new(TipoEntregaObra.Ninguna, obra.ObraId ?? string.Empty, titulo, borrador, 0);

            if (string.IsNullOrWhiteSpace(obra.ObraId))
            {
                return Ninguna();
            }

            var esTexto = GestorPortafolio.EsFormatoTexto(obra.Formato);
            var tieneSprite = !string.IsNullOrWhiteSpace(obra.PngBase64);
            switch (actoTipo)
            {
                case TiposActo.Ensena:
                    if (esTexto)
                    {
                        return string.IsNullOrWhiteSpace(obra.Texto) && string.IsNullOrWhiteSpace(obra.Nota)
                            ? Ninguna()
                            : new(TipoEntregaObra.LecturaEnPantalla, obra.ObraId, titulo, borrador, 0);
                    }

                    return tieneSprite
                        ? new(TipoEntregaObra.SpriteEnPantalla, obra.ObraId, titulo, borrador, 0)
                        : Ninguna();

                case TiposActo.Regala:
                case TiposActo.Vende:
                {
                    var precio = actoTipo == TiposActo.Vende
                        ? obra.Precio ?? GestorPortafolio.PrecioFijoPorFormato(obra.Formato)
                        : 0;
                    if (esTexto)
                    {
                        return new(TipoEntregaObra.CartaTexto, obra.ObraId, titulo, borrador, precio);
                    }

                    return TieneMuebleRegistrable(obra)
                        ? new(TipoEntregaObra.MuebleObra, obra.ObraId, titulo, borrador, precio)
                        : Ninguna();
                }

                default:
                    return Ninguna();
            }
        }

        /// <summary>
        /// Carta nativa de <c>Data/Mail</c> que acompaña un cuadro regalado o vendido cuando no cabe en el inventario,
        /// con el mueble adjunto (<c>%item id (F)… 1 %%</c>).
        /// </summary>
        public static string FormatearCartaMailMueble(ObraPortafolio obra, string nombreAutor)
        {
            if (obra is null)
            {
                throw new ArgumentNullException(nameof(obra));
            }

            var titulo = TituloPresentacion(obra).Replace("[", "(").Replace("]", ")").Replace("%", string.Empty);
            var autor = string.IsNullOrWhiteSpace(nombreAutor) ? string.Empty : nombreAutor.Trim();
            var cuerpo = string.IsNullOrWhiteSpace(autor)
                ? TextosMotor.F("Te dejo «{0}». Cuídalo.", titulo)
                : TextosMotor.F("Te dejo «{0}». Cuídalo.^^   — {1}", titulo, autor);
            return $"{cuerpo}%item id {IdCualificadoMuebleObra(obra.ObraId)} 1 %%[#]{titulo}";
        }
    }
}
