using System;
using System.Collections.Generic;
using System.Linq;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Sensorio;
using CorazonPelican.Core.Tiempo;

namespace CorazonPelican.Core.Memoria
{
    /// <summary>
    /// Custodia y validación de la impresión relacional por persona (ADR-0008, CP-413).
    /// Toda actualización de <see cref="RelacionEstado.Impresion"/> requiere origen en episodios vividos del diario.
    /// </summary>
    public static class GestorRelaciones
    {
        public const int MaxLongitudImpresion = 240;

        internal static bool EsNombrePersonaValido(string? nombre)
        {
            if (string.IsNullOrWhiteSpace(nombre))
            {
                return false;
            }

            var limpio = nombre.Trim();
            if (limpio.StartsWith("farmer:", StringComparison.OrdinalIgnoreCase)
                || limpio.StartsWith("npc:", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return !string.Equals(limpio, "granjero", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(limpio, "farmer", StringComparison.OrdinalIgnoreCase);
        }

        internal static string? ResolverNombreConocido(
            string? referencia,
            EstadoPersonaje? estado = null,
            Observacion? observacion = null,
            string? nombreExplicito = null,
            IReadOnlyDictionary<string, string>? nombresConocidos = null)
        {
            if (EsNombrePersonaValido(nombreExplicito))
            {
                return nombreExplicito!.Trim();
            }

            if (string.IsNullOrWhiteSpace(referencia))
            {
                return null;
            }

            var clave = referencia.Trim();
            if (observacion is not null)
            {
                var ent = observacion.Entidades.FirstOrDefault(e =>
                    e is not null && string.Equals(e.Ref, clave, StringComparison.Ordinal));
                if (ent is not null && EsNombrePersonaValido(ent.Nombre))
                {
                    return ent.Nombre.Trim();
                }
            }

            if (nombresConocidos is not null
                && nombresConocidos.TryGetValue(clave, out var conocido)
                && EsNombrePersonaValido(conocido))
            {
                return conocido.Trim();
            }

            if (estado?.Relaciones is not null
                && estado.Relaciones.TryGetValue(clave, out var rel)
                && EsNombrePersonaValido(rel.Nombre))
            {
                return rel.Nombre!.Trim();
            }

            return null;
        }

        /// <summary>Valida época, pulso base, destinatario, longitud y episodios de origen de <see cref="Respuesta.Relacion"/>.</summary>
        public static MotivoRechazo? ValidarPropuesta(Pulso pulso, Respuesta respuesta, EstadoPersonaje estado)
        {
            if (pulso is null)
            {
                throw new ArgumentNullException(nameof(pulso));
            }

            if (respuesta is null)
            {
                throw new ArgumentNullException(nameof(respuesta));
            }

            if (estado is null)
            {
                throw new ArgumentNullException(nameof(estado));
            }

            var propuesta = respuesta.Relacion;
            if (propuesta is null)
            {
                return null;
            }

            var errorEpoca = ValidadorEpoca.Comprobar(respuesta, pulso.Epoca);
            if (errorEpoca is not null)
            {
                return errorEpoca;
            }

            if (respuesta.BasadaEn != pulso.Id)
            {
                return new MotivoRechazo("pulso_distinto", "basada_en", "esa impresión sobre alguien pertenece a otro momento");
            }

            if (string.IsNullOrWhiteSpace(propuesta.Con))
            {
                return new MotivoRechazo("relacion_destinatario_vacio", "relacion.con", "indica de qué persona es esa impresión");
            }

            var con = propuesta.Con.Trim();
            var personasEnEscena = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(pulso.Interlocutor?.Ref))
            {
                personasEnEscena.Add(pulso.Interlocutor.Ref);
            }

            if (pulso.Hechos is not null
                && pulso.Hechos.TryGetValue("cerca", out var cercaElem)
                && cercaElem.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var item in cercaElem.EnumerateArray())
                {
                    if (item.ValueKind == System.Text.Json.JsonValueKind.Object
                        && item.TryGetProperty("ref", out var refProp)
                        && refProp.ValueKind == System.Text.Json.JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(refProp.GetString()))
                    {
                        personasEnEscena.Add(refProp.GetString()!);
                    }
                }
            }

            if (pulso.Relaciones is not null)
            {
                foreach (var r in pulso.Relaciones)
                {
                    if (!string.IsNullOrWhiteSpace(r.Con))
                    {
                        personasEnEscena.Add(r.Con);
                    }
                }
            }

            if (!personasEnEscena.Contains(con) && !estado.Relaciones.ContainsKey(con))
            {
                return new MotivoRechazo(
                    "relacion_desconocida",
                    "relacion.con",
                    $"no conoces ni tienes delante a «{con}» para anotar una impresión");
            }

            if (string.IsNullOrWhiteSpace(propuesta.Impresion) || propuesta.Impresion.Trim().Length > MaxLongitudImpresion)
            {
                return new MotivoRechazo(
                    "relacion_impresion_invalida",
                    "relacion.impresion",
                    $"resume en hasta {MaxLongitudImpresion} caracteres tu impresión sobre esa persona");
            }

            if (propuesta.OrigenDiario is null || propuesta.OrigenDiario.Count == 0)
            {
                return new MotivoRechazo(
                    "origen_ausente",
                    "relacion.origen_diario",
                    "indica qué episodio vivido justifica esa impresión sobre esa persona");
            }

            var conocidosEnEstado = new HashSet<string>(
                estado.Diario.Select(e => e.Id).Where(id => !string.IsNullOrWhiteSpace(id)),
                StringComparer.Ordinal);
            var vistos = new HashSet<string>(StringComparer.Ordinal);

            for (var i = 0; i < propuesta.OrigenDiario.Count; i++)
            {
                var epId = propuesta.OrigenDiario[i];
                if (string.IsNullOrWhiteSpace(epId) || !vistos.Add(epId))
                {
                    return new MotivoRechazo(
                        "origen_duplicado",
                        $"relacion.origen_diario[{i}]",
                        "no repitas ni dejes vacío el episodio de origen");
                }

                var enPulso = pulso.EpisodiosDiario is not null && pulso.EpisodiosDiario.ContainsKey(epId);
                var enEstado = conocidosEnEstado.Contains(epId);
                var valido = pulso.EpisodiosDiario is not null ? enPulso : enEstado;
                if (!valido)
                {
                    return new MotivoRechazo(
                        "episodio_desconocido",
                        $"relacion.origen_diario[{i}]",
                        "ese episodio no figura entre los que has vivido");
                }
            }

            return null;
        }

        /// <summary>Aplica una propuesta validada de <see cref="Respuesta.Relacion"/> sobre <paramref name="estado"/>.</summary>
        public static MotivoRechazo? AplicarPropuesta(EstadoPersonaje estado, Pulso pulso, Respuesta respuesta)
        {
            var rechazo = ValidarPropuesta(pulso, respuesta, estado);
            if (rechazo is not null)
            {
                return rechazo;
            }

            var propuesta = respuesta.Relacion;
            if (propuesta is null)
            {
                return null;
            }

            var con = propuesta.Con.Trim();
            if (!estado.Relaciones.TryGetValue(con, out var rel))
            {
                rel = new RelacionEstado();
                estado.Relaciones[con] = rel;
            }

            rel.Impresion = propuesta.Impresion.Trim();
            rel.UltimaVez = new TiempoJuego
            {
                Dia = Math.Max(1, pulso.TiempoJuego?.Dia ?? rel.UltimaVez?.Dia ?? 1),
                Hora = Math.Clamp(pulso.TiempoJuego?.Hora ?? rel.UltimaVez?.Hora ?? HoraJuego.InicioDia, HoraJuego.InicioDia, HoraJuego.FinDia),
            };
            EnriquecerDesdePulse(rel, con, pulso);
            return null;
        }

        private static void EnriquecerDesdePulse(RelacionEstado rel, string con, Pulso pulso)
        {
            if (pulso.Interlocutor is not null
                && string.Equals(pulso.Interlocutor.Ref, con, StringComparison.Ordinal)
                && EsNombrePersonaValido(pulso.Interlocutor.Nombre))
            {
                rel.Nombre = pulso.Interlocutor.Nombre!.Trim();
            }

            if (pulso.Hechos is not null)
            {
                if (pulso.Hechos.TryGetValue("cerca", out var cercaElem)
                    && cercaElem.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var item in cercaElem.EnumerateArray())
                    {
                        if (item.ValueKind == System.Text.Json.JsonValueKind.Object
                            && item.TryGetProperty("ref", out var refProp)
                            && string.Equals(refProp.GetString(), con, StringComparison.Ordinal))
                        {
                            if (item.TryGetProperty("nombre", out var nomProp)
                                && nomProp.ValueKind == System.Text.Json.JsonValueKind.String
                                && EsNombrePersonaValido(nomProp.GetString()))
                            {
                                rel.Nombre = nomProp.GetString()!.Trim();
                            }

                            if (item.TryGetProperty("corazones", out var corProp)
                                && corProp.TryGetInt32(out var corVal))
                            {
                                rel.Corazones = corVal;
                            }

                            break;
                        }
                    }
                }

                if (pulso.Hechos.TryGetValue("regalo_recibido", out var regaloElem)
                    && regaloElem.ValueKind == System.Text.Json.JsonValueKind.Object
                    && regaloElem.TryGetProperty("de", out var deProp)
                    && string.Equals(deProp.GetString(), con, StringComparison.Ordinal))
                {
                    if (regaloElem.TryGetProperty("de_nombre", out var deNomProp)
                        && deNomProp.ValueKind == System.Text.Json.JsonValueKind.String
                        && EsNombrePersonaValido(deNomProp.GetString()))
                    {
                        rel.Nombre = deNomProp.GetString()!.Trim();
                    }

                    if (regaloElem.TryGetProperty("objeto", out var objProp)
                        && objProp.ValueKind == System.Text.Json.JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(objProp.GetString()))
                    {
                        rel.UltimoRegalo = objProp.GetString()!.Trim();
                    }

                    if (regaloElem.TryGetProperty("gusto", out var gustoProp)
                        && gustoProp.ValueKind == System.Text.Json.JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(gustoProp.GetString()))
                    {
                        rel.UltimoGusto = gustoProp.GetString()!.Trim();
                    }
                }
            }

            if (!EsNombrePersonaValido(rel.Nombre) && pulso.Relaciones is not null)
            {
                var relPulso = pulso.Relaciones.FirstOrDefault(r =>
                    r is not null && string.Equals(r.Con, con, StringComparison.Ordinal));
                if (relPulso is not null && EsNombrePersonaValido(relPulso.Nombre))
                {
                    rel.Nombre = relPulso.Nombre!.Trim();
                }
            }
        }

        /// <summary>Proyecta a <c>pulso.relaciones</c> las impresiones vigentes de personas relevantes en el pulso.</summary>
        public static List<RelacionPulso> ProyectarParaPulso(
            EstadoPersonaje estado,
            IEnumerable<string> refsEnEscena,
            string? interlocutorRef,
            IReadOnlyDictionary<string, string>? nombresConocidos = null)
        {
            if (estado is null)
            {
                throw new ArgumentNullException(nameof(estado));
            }

            var relevantes = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(interlocutorRef))
            {
                relevantes.Add(interlocutorRef);
            }

            if (refsEnEscena is not null)
            {
                foreach (var r in refsEnEscena)
                {
                    if (!string.IsNullOrWhiteSpace(r))
                    {
                        relevantes.Add(r);
                    }
                }
            }

            var proyectadas = new List<RelacionPulso>();
            foreach (var (con, rel) in estado.Relaciones.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (rel is null || string.IsNullOrWhiteSpace(rel.Impresion))
                {
                    continue;
                }

                if (relevantes.Count > 0 && !relevantes.Contains(con))
                {
                    continue;
                }

                proyectadas.Add(new RelacionPulso
                {
                    Con = con,
                    Nombre = ResolverNombreConocido(con, estado, nombresConocidos: nombresConocidos),
                    Impresion = rel.Impresion.Trim(),
                    UltimaVez = rel.UltimaVez is null
                        ? null
                        : new TiempoJuego { Dia = rel.UltimaVez.Dia, Hora = rel.UltimaVez.Hora },
                });
            }

            return proyectadas;
        }
    }
}
