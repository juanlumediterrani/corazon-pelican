using System;
using System.Collections.Generic;
using System.Linq;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Idioma;
using CorazonPelican.Core.Perfil;

namespace CorazonPelican.Core.Memoria
{
    /// <summary>Obra expuesta en un hueco concreto del perfil (CP-418).</summary>
    public sealed record ObraEnHueco(HuecoExposicion Hueco, ObraPortafolio Obra);

    /// <summary>
    /// Exposición de obras terminadas en casa del personaje (CP-418): el personaje decide exponer o retirar
    /// con el campo <c>exposicion</c> de la respuesta; el motor valida contra los huecos del perfil y el estado.
    /// Lo expuesto queda en estado <see cref="EstadosObra.Colgada"/> con <see cref="ObraPortafolio.Hueco"/>.
    /// </summary>
    public static class GestorExposicion
    {
        public static IReadOnlyList<HuecoExposicion> Huecos(PerfilPersonaje perfil)
            => (IReadOnlyList<HuecoExposicion>?)perfil?.HuecosExposicion ?? Array.Empty<HuecoExposicion>();

        public static HuecoExposicion? BuscarHueco(PerfilPersonaje perfil, string? huecoId)
            => string.IsNullOrWhiteSpace(huecoId)
                ? null
                : Huecos(perfil).FirstOrDefault(h => string.Equals(h.Id, huecoId.Trim(), StringComparison.Ordinal));

        public static bool EstaExpuesta(ObraPortafolio? obra)
            => obra is not null
                && string.Equals(obra.Estado, EstadosObra.Colgada, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(obra.Hueco);

        /// <summary>Obras expuestas en huecos que el perfil sigue declarando, en el orden de los huecos.</summary>
        public static List<ObraEnHueco> Expuestas(EstadoPersonaje estado, PerfilPersonaje perfil)
        {
            var resultado = new List<ObraEnHueco>();
            if (estado is null || perfil is null)
            {
                return resultado;
            }

            foreach (var hueco in Huecos(perfil))
            {
                var obra = estado.Portafolio.FirstOrDefault(o => EstaExpuesta(o) && string.Equals(o.Hueco, hueco.Id, StringComparison.Ordinal));
                if (obra is not null)
                {
                    resultado.Add(new ObraEnHueco(hueco, obra));
                }
            }

            return resultado;
        }

        public static List<HuecoExposicion> HuecosLibres(EstadoPersonaje estado, PerfilPersonaje perfil)
        {
            var ocupados = new HashSet<string>(Expuestas(estado, perfil).Select(e => e.Hueco.Id), StringComparer.Ordinal);
            return Huecos(perfil).Where(h => !ocupados.Contains(h.Id)).ToList();
        }

        /// <summary>Obras terminadas, con objeto representable, que caben en algún hueco libre.</summary>
        public static List<ObraPortafolio> Exponibles(EstadoPersonaje estado, PerfilPersonaje perfil)
        {
            var libres = HuecosLibres(estado, perfil);
            if (libres.Count == 0)
            {
                return new List<ObraPortafolio>();
            }

            return estado.Portafolio
                .Where(o => PuedeExponerse(o) && libres.Any(h => h.Formatos.Contains(o.Formato)))
                .ToList();
        }

        /// <summary>Una obra puede exponerse si está terminada y tiene con qué mostrarse (texto o sprite).</summary>
        public static bool PuedeExponerse(ObraPortafolio? obra)
            => obra is not null
                && !string.IsNullOrWhiteSpace(obra.ObraId)
                && string.Equals(obra.Estado, EstadosObra.Terminada, StringComparison.Ordinal)
                && (GestorPortafolio.EsFormatoTexto(obra.Formato)
                    ? !string.IsNullOrWhiteSpace(obra.Texto)
                    : !string.IsNullOrWhiteSpace(obra.PngBase64));

        /// <summary>Proyección para <c>hechos.exposicion</c>; <c>null</c> si el perfil no declara huecos.</summary>
        public static ExposicionPulso? Proyectar(EstadoPersonaje estado, PerfilPersonaje perfil)
        {
            if (Huecos(perfil).Count == 0)
            {
                return null;
            }

            return new ExposicionPulso
            {
                Expuestas = Expuestas(estado, perfil).Select(e => new ObraExpuestaPulso
                {
                    Hueco = e.Hueco.Id,
                    ObraId = e.Obra.ObraId,
                    Titulo = PlanificadorEntregaObra.TituloPresentacion(e.Obra),
                }).ToList(),
                HuecosLibres = HuecosLibres(estado, perfil).Select(h => new HuecoLibrePulso
                {
                    Id = h.Id,
                    Prosa = h.Prosa,
                    Formatos = h.Formatos.ToList(),
                }).ToList(),
                Exponibles = Exponibles(estado, perfil).Select(o => o.ObraId).ToList(),
            };
        }

        /// <summary>Valida la decisión contra los huecos del perfil y el estado vigente (no contra el pulso, que puede haber caducado).</summary>
        public static MotivoRechazo? Validar(EstadoPersonaje estado, PerfilPersonaje perfil, DecisionExposicion decision)
        {
            if (decision is null)
            {
                return null;
            }

            const string campo = "exposicion";
            if (Huecos(perfil).Count == 0)
            {
                return new MotivoRechazo("exposicion_no_disponible", campo, "no tienes ningún sitio en casa donde exponer obras");
            }

            var obra = string.IsNullOrWhiteSpace(decision.ObraId) ? null : ValidadorActos.BuscarObra(estado, decision.ObraId);
            if (obra is null)
            {
                return new MotivoRechazo("obra_inexistente", $"{campo}.obra_id", $"no tienes ninguna obra con el identificador «{decision.ObraId}»");
            }

            switch (decision.Accion)
            {
                case DecisionExposicion.Expone:
                {
                    if (EstaExpuesta(obra))
                    {
                        return new MotivoRechazo("obra_ya_expuesta", $"{campo}.obra_id", $"«{obra.ObraId}» ya está expuesta en casa");
                    }

                    if (!PuedeExponerse(obra))
                    {
                        return new MotivoRechazo("obra_no_exponible", $"{campo}.obra_id", $"«{obra.ObraId}» no está terminada o no tiene con qué mostrarse");
                    }

                    var hueco = BuscarHueco(perfil, decision.Hueco);
                    if (hueco is null)
                    {
                        return new MotivoRechazo("hueco_inexistente", $"{campo}.hueco", $"no tienes ningún sitio llamado «{decision.Hueco}» para exponer");
                    }

                    if (!hueco.Formatos.Contains(obra.Formato))
                    {
                        return new MotivoRechazo("hueco_no_admite_formato", $"{campo}.hueco", $"en «{hueco.Id}» no cabe una obra de formato «{obra.Formato}»");
                    }

                    if (!HuecosLibres(estado, perfil).Any(h => string.Equals(h.Id, hueco.Id, StringComparison.Ordinal)))
                    {
                        return new MotivoRechazo("hueco_ocupado", $"{campo}.hueco", $"en «{hueco.Id}» ya hay otra obra; retírala antes");
                    }

                    return null;
                }

                case DecisionExposicion.Retira:
                    return EstaExpuesta(obra)
                        ? null
                        : new MotivoRechazo("obra_no_expuesta", $"{campo}.obra_id", $"«{obra.ObraId}» no está expuesta en casa");

                default:
                    return new MotivoRechazo("argumento_invalido", $"{campo}.accion", $"«{decision.Accion}» no es una acción de exposición");
            }
        }

        /// <summary>Aplica una decisión ya validada. Devuelve la obra afectada.</summary>
        public static ObraPortafolio Aplicar(EstadoPersonaje estado, DecisionExposicion decision)
        {
            var obra = ValidadorActos.BuscarObra(estado, decision.ObraId)
                ?? throw new InvalidOperationException($"La obra «{decision.ObraId}» no existe; valida antes de aplicar.");
            if (decision.Accion == DecisionExposicion.Expone)
            {
                obra.Estado = EstadosObra.Colgada;
                obra.Hueco = decision.Hueco!.Trim();
            }
            else
            {
                obra.Estado = EstadosObra.Terminada;
                obra.Hueco = null;
            }

            return obra;
        }

        /// <summary>Texto de entrada del diario al exponer o retirar (en segunda persona, como el resto del motor).</summary>
        public static string ProsaDiario(DecisionExposicion decision, ObraPortafolio obra, HuecoExposicion? hueco)
        {
            var titulo = PlanificadorEntregaObra.TituloPresentacion(obra);
            return decision.Accion == DecisionExposicion.Expone
                ? TextosMotor.F("Has expuesto «{0}» en {1}.", titulo, hueco?.Prosa ?? decision.Hueco ?? string.Empty)
                : TextosMotor.F("Has retirado «{0}» de la vista.", titulo);
        }
    }
}
