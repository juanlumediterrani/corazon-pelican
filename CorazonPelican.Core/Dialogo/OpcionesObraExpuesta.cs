using System;
using System.Collections.Generic;
using CorazonPelican.Core.Idioma;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Perfil;

namespace CorazonPelican.Core.Dialogo
{
    /// <summary>Opción del menú al interactuar con una obra expuesta (CP-418).</summary>
    public sealed record OpcionObraExpuesta(string Id, string Etiqueta);

    /// <summary>
    /// Menú de una obra expuesta en casa del personaje (CP-418). «Mirar»/«Leer» es local; preguntar, pedir y comprar
    /// no transfieren nada: emiten un pulso de interlocución y es el personaje quien decide con <c>regala</c>/<c>vende</c>,
    /// por eso solo se ofrecen si está presente y su apertura por corazones lo permitiría.
    /// </summary>
    public static class OpcionesObraExpuesta
    {
        public const string IdMirar = "obra_expuesta:mirar";
        public const string IdPreguntar = "obra_expuesta:preguntar";
        public const string IdPedir = "obra_expuesta:pedir";
        public const string IdComprar = "obra_expuesta:comprar";
        public const string IdDejar = "obra_expuesta:dejar";

        public static IReadOnlyList<OpcionObraExpuesta> Generar(
            ObraPortafolio obra,
            PerfilPersonaje perfil,
            int corazones,
            bool autorPresente)
        {
            if (obra is null)
            {
                throw new ArgumentNullException(nameof(obra));
            }

            if (perfil is null)
            {
                throw new ArgumentNullException(nameof(perfil));
            }

            var opciones = new List<OpcionObraExpuesta>
            {
                new(IdMirar, GestorPortafolio.EsFormatoTexto(obra.Formato) ? TextosMotor.T("Leer") : TextosMotor.T("Mirar")),
            };

            if (autorPresente)
            {
                var apertura = AperturaPerfil.TramoPara(perfil, corazones);
                opciones.Add(new(IdPreguntar, TextosMotor.F("Preguntar a {0} por ella", perfil.Npc)));
                if (apertura.Regalar && EstadosObra.EsRegalable(obra.Estado))
                {
                    opciones.Add(new(IdPedir, TextosMotor.F("Pedírsela a {0}", perfil.Npc)));
                }

                if (apertura.Encargos && EstadosObra.EsVendible(obra.Estado))
                {
                    var precio = obra.Precio ?? GestorPortafolio.PrecioFijoPorFormato(obra.Formato);
                    opciones.Add(new(IdComprar, TextosMotor.F("Comprarla ({0}g)", precio)));
                }
            }

            opciones.Add(new(IdDejar, TextosMotor.T("Dejarla")));
            return opciones;
        }

        /// <summary>Lo que el jugador le dice al personaje al elegir la opción; <c>null</c> si la opción no habla con él.</summary>
        public static string? PeticionJugador(string opcionId, ObraPortafolio obra)
        {
            var titulo = PlanificadorEntregaObra.TituloPresentacion(obra);
            return opcionId switch
            {
                IdPreguntar => TextosMotor.F("Háblame de «{0}», la obra que tienes expuesta.", titulo),
                IdPedir => TextosMotor.F("¿Me regalarías «{0}»?", titulo),
                IdComprar => TextosMotor.F("¿Me venderías «{0}»? Pagaría {1}g.", titulo, obra.Precio ?? GestorPortafolio.PrecioFijoPorFormato(obra.Formato)),
                _ => null,
            };
        }
    }
}
