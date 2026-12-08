using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Intencion;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Tiempo;
using CorazonPelican.Core.Idioma;

namespace CorazonPelican.Core.Memoria
{
    /// <summary>
    /// Custodia del portafolio, formatos en texto (P-13, CP-410), precios fijos y proyección citable.
    /// Agnóstico a personajes concretos.
    /// </summary>
    public static class GestorPortafolio
    {
        public const int MaxIntentosAutocritica = 2;
        public const int MaxObrasNuevasPorDia = 2;

        public static readonly IReadOnlyCollection<string> FormatosTexto = new HashSet<string>(StringComparer.Ordinal)
        {
            "poema",
            "manuscrito",
            "apunte",
        };

        public static bool EsFormatoTexto(string? formato)
            => !string.IsNullOrWhiteSpace(formato) && FormatosTexto.Contains(formato);

        /// <summary>Precio fijo por formato (P-13, GSS §14.2).</summary>
        public static int PrecioFijoPorFormato(string? formato) => formato switch
        {
            "apunte" => 120,
            "boceto" => 150,
            "poema" => 240,
            "cuadro_pequeno" => 300,
            "manuscrito" => 420,
            "cuadro_mediano" => 450,
            _ => 0,
        };

        public static string SiguienteIdObra(EstadoPersonaje estado, string personajeId)
        {
            if (estado is null)
            {
                throw new ArgumentNullException(nameof(estado));
            }

            var idLimpio = string.IsNullOrWhiteSpace(personajeId) ? "obra" : personajeId.Trim();
            var prefijo = $"{idLimpio}-";
            var max = 0;

            foreach (var obra in estado.Portafolio)
            {
                if (obra is null || string.IsNullOrWhiteSpace(obra.ObraId) || !obra.ObraId.StartsWith(prefijo, StringComparison.Ordinal))
                {
                    continue;
                }

                if (int.TryParse(obra.ObraId.AsSpan(prefijo.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var numero)
                    && numero > max)
                {
                    max = numero;
                }
            }

            return string.Create(CultureInfo.InvariantCulture, $"{prefijo}{max + 1:D4}");
        }

        public static MotivoRechazo? ValidarPropuesta(
            ObraPropuesta? propuesta,
            PerfilPersonaje perfil,
            EstadoPersonaje? estado = null,
            int? diaActual = null)
        {
            if (propuesta is null)
            {
                return null;
            }

            if (perfil is null)
            {
                throw new ArgumentNullException(nameof(perfil));
            }

            if (string.IsNullOrWhiteSpace(propuesta.Formato)
                || !perfil.FormatosObra.Contains(propuesta.Formato))
            {
                return new MotivoRechazo(
                    "formato_no_permitido",
                    "obra.formato",
                    $"el formato «{propuesta.Formato}» no pertenece a tu repertorio");
            }

            var d = propuesta.Decision;
            if (d is null
                || string.IsNullOrWhiteSpace(d.Titulo)
                || string.IsNullOrWhiteSpace(d.Tema)
                || string.IsNullOrWhiteSpace(d.Composicion)
                || string.IsNullOrWhiteSpace(d.Paleta)
                || string.IsNullOrWhiteSpace(d.Nota))
            {
                return new MotivoRechazo(
                    "decision_incompleta",
                    "obra.decision",
                    "la decisión de la obra debe incluir título, tema, composición, paleta y nota");
            }

            if (propuesta.Intentos is < 0 or > MaxIntentosAutocritica)
            {
                return new MotivoRechazo(
                    "intentos_invalidos",
                    "obra.intentos",
                    $"una obra admite como máximo {MaxIntentosAutocritica} intentos de revisión");
            }

            if (propuesta.Estado is not null
                && propuesta.Estado is not (EstadosObra.EnCurso or EstadosObra.Terminada or EstadosObra.Descartada))
            {
                return new MotivoRechazo(
                    "estado_obra_invalido",
                    "obra.estado",
                    $"el estado inicial de la obra no puede ser «{propuesta.Estado}»");
            }

            if (estado is not null)
            {
                if (!string.IsNullOrWhiteSpace(propuesta.ObraId))
                {
                    var idBuscado = propuesta.ObraId.Trim();
                    var existente = estado.Portafolio.FirstOrDefault(
                        o => o is not null && string.Equals(o.ObraId, idBuscado, StringComparison.Ordinal));
                    if (existente is null)
                    {
                        return new MotivoRechazo(
                            "obra_inexistente",
                            "obra.obra_id",
                            $"no existe ninguna obra con identificador «{idBuscado}»");
                    }

                    if (!string.Equals(existente.Estado, EstadosObra.EnCurso, StringComparison.Ordinal))
                    {
                        return new MotivoRechazo(
                            "obra_no_continuable",
                            "obra.obra_id",
                            $"la obra «{idBuscado}» ya está «{existente.Estado}» y no puede modificarse");
                    }
                }
                else
                {
                    if (diaActual is int dia && estado.Portafolio.Count(o => o?.CreadoEn?.Dia == dia) >= MaxObrasNuevasPorDia)
                    {
                        return new MotivoRechazo(
                            "cupo_obras_dia",
                            "obra",
                            $"ya has iniciado el máximo de {MaxObrasNuevasPorDia} obras nuevas en el día actual");
                    }

                    var tituloPropuesto = d.Titulo.Trim();
                    if (estado.Portafolio.Any(o =>
                        o is not null
                        && o.Estado is EstadosObra.EnCurso or EstadosObra.Terminada
                        && string.Equals(o.Decision?.Titulo?.Trim(), tituloPropuesto, StringComparison.OrdinalIgnoreCase)))
                    {
                        return new MotivoRechazo(
                            "obra_duplicada",
                            "obra.decision.titulo",
                            $"ya tienes una obra titulada «{tituloPropuesto}»");
                    }
                }
            }

            if (EsFormatoTexto(propuesta.Formato))
            {
                var estadoEfectivo = ResolverEstadoInicial(propuesta);
                if (estadoEfectivo == EstadosObra.Terminada && string.IsNullOrWhiteSpace(propuesta.Texto))
                {
                    return new MotivoRechazo(
                        "obra_texto_vacio",
                        "obra.texto",
                        "una obra literaria terminada debe incluir su texto");
                }

                if (propuesta.Estado is null && string.IsNullOrWhiteSpace(propuesta.Texto))
                {
                    return new MotivoRechazo(
                        "obra_texto_vacio",
                        "obra.texto",
                        "una propuesta de obra literaria debe incluir su texto o marcar estado en_curso o descartada");
                }
            }

            return null;
        }

        public static ObraPortafolio AplicarPropuesta(
            EstadoPersonaje estado,
            PerfilPersonaje perfil,
            Pulso pulso,
            ObraPropuesta propuesta)
        {
            if (estado is null)
            {
                throw new ArgumentNullException(nameof(estado));
            }

            if (perfil is null)
            {
                throw new ArgumentNullException(nameof(perfil));
            }

            if (pulso is null)
            {
                throw new ArgumentNullException(nameof(pulso));
            }

            if (propuesta is null)
            {
                throw new ArgumentNullException(nameof(propuesta));
            }

            var dia = Math.Max(1, pulso.TiempoJuego?.Dia ?? 1);
            var hora = Math.Clamp(pulso.TiempoJuego?.Hora ?? HoraJuego.InicioDia, HoraJuego.InicioDia, HoraJuego.FinDia);
            var esTexto = EsFormatoTexto(propuesta.Formato);
            var estadoEfectivo = ResolverEstadoInicial(propuesta);
            var d = propuesta.Decision;
            var autocritica = string.IsNullOrWhiteSpace(propuesta.Autocritica) ? null : propuesta.Autocritica.Trim();

            var decisionCopia = new DecisionObra
            {
                Titulo = d.Titulo.Trim(),
                Tema = d.Tema.Trim(),
                Composicion = d.Composicion.Trim(),
                Paleta = d.Paleta.Trim(),
                Nota = d.Nota.Trim(),
            };

            ObraPortafolio obra;
            if (!string.IsNullOrWhiteSpace(propuesta.ObraId)
                && estado.Portafolio.FirstOrDefault(
                    o => o is not null && string.Equals(o.ObraId, propuesta.ObraId.Trim(), StringComparison.Ordinal)) is { } existente)
            {
                existente.Formato = propuesta.Formato.Trim();
                existente.Estado = estadoEfectivo;
                existente.Decision = decisionCopia;
                existente.Nota = d.Nota.Trim();
                if (autocritica is not null)
                {
                    existente.Autocritica = autocritica;
                }

                if (!string.IsNullOrWhiteSpace(propuesta.Texto))
                {
                    existente.Texto = propuesta.Texto.Trim();
                }

                existente.Intentos = propuesta.Intentos ?? existente.Intentos;
                existente.Precio = PrecioFijoPorFormato(propuesta.Formato);
                existente.CreadoEn ??= new TiempoJuego { Dia = dia, Hora = hora };
                if (string.IsNullOrWhiteSpace(existente.EscenaOrigen))
                {
                    existente.EscenaOrigen = pulso.Escena ?? string.Empty;
                }

                obra = existente;
            }
            else
            {
                obra = new ObraPortafolio
                {
                    ObraId = SiguienteIdObra(estado, perfil.Id),
                    Formato = propuesta.Formato.Trim(),
                    Estado = estadoEfectivo,
                    Decision = decisionCopia,
                    Nota = d.Nota.Trim(),
                    Autocritica = autocritica,
                    Texto = string.IsNullOrWhiteSpace(propuesta.Texto) ? null : propuesta.Texto.Trim(),
                    Intentos = propuesta.Intentos ?? (esTexto ? 1 : 0),
                    Precio = PrecioFijoPorFormato(propuesta.Formato),
                    EscenaOrigen = pulso.Escena ?? string.Empty,
                    CreadoEn = new TiempoJuego { Dia = dia, Hora = hora },
                };

                estado.Portafolio.Add(obra);
            }

            var (resumen, saliencia) = obra.Estado switch
            {
                EstadosObra.Terminada => (TextosMotor.F("Has terminado tu {0} «{1}».", TextosMotor.T(obra.Formato), obra.Decision.Titulo), 0.78),
                EstadosObra.Descartada => (TextosMotor.F("Has descartado el borrador de «{0}» tras revisarlo.", obra.Decision.Titulo), 0.55),
                _ => (TextosMotor.F("Has empezado a preparar «{0}».", obra.Decision.Titulo), 0.65),
            };
            estado.AgregarEpisodio(dia, hora, resumen, saliencia);

            return obra;
        }

        public static List<ObraCitable> ProyectarObrasCitables(EstadoPersonaje estado)
        {
            if (estado is null)
            {
                throw new ArgumentNullException(nameof(estado));
            }

            var resultado = new List<ObraCitable>();
            foreach (var obra in estado.Portafolio)
            {
                if (obra is null || !Acciones.EsIdObraValido(obra.ObraId))
                {
                    continue;
                }

                var estadoPulso = obra.Estado switch
                {
                    EstadosObra.Colgada => EstadosObra.Terminada,
                    EstadosObra.Boceto => EstadosObra.EnCurso,
                    EstadosObra.EnCurso or EstadosObra.Terminada or EstadosObra.Descartada or EstadosObra.Regalada or EstadosObra.Vendida => obra.Estado,
                    _ => EstadosObra.EnCurso,
                };

                var titulo = !string.IsNullOrWhiteSpace(obra.Decision?.Titulo)
                    ? obra.Decision.Titulo.Trim()
                    : obra.ObraId;
                var prosa = string.IsNullOrWhiteSpace(obra.Formato)
                    ? titulo
                    : $"{obra.Formato}: {titulo}";

                resultado.Add(new ObraCitable
                {
                    Id = obra.ObraId,
                    Prosa = prosa,
                    Estado = estadoPulso,
                });
            }

            return resultado;
        }

        public static string FormatearLecturaObraTexto(ObraPortafolio obra, string nombreAutor)
        {
            if (obra is null)
            {
                throw new ArgumentNullException(nameof(obra));
            }

            var titulo = !string.IsNullOrWhiteSpace(obra.Decision?.Titulo) ? obra.Decision.Titulo.Trim() : obra.ObraId;
            var formato = string.IsNullOrWhiteSpace(obra.Formato) ? "texto" : obra.Formato.Trim();
            var cuerpo = !string.IsNullOrWhiteSpace(obra.Texto) ? obra.Texto.Trim() : obra.Nota.Trim();
            var autor = string.IsNullOrWhiteSpace(nombreAutor) ? string.Empty : $" — {nombreAutor.Trim()}";
            var nota = string.IsNullOrWhiteSpace(obra.Nota) ? string.Empty : $"\n\n({obra.Nota.Trim()})";
            return $"«{titulo}» ({formato}{autor})\n\n{cuerpo}{nota}";
        }

        /// <summary>Formatea una obra literaria al formato nativo de <c>Data/Mail</c> (<c>cuerpo[#]Título</c>).</summary>
        public static string FormatearCartaMail(ObraPortafolio obra, string nombreAutor)
        {
            if (obra is null)
            {
                throw new ArgumentNullException(nameof(obra));
            }

            var titulo = !string.IsNullOrWhiteSpace(obra.Decision?.Titulo) ? obra.Decision.Titulo.Trim() : obra.ObraId;
            var formato = string.IsNullOrWhiteSpace(obra.Formato) ? "texto" : obra.Formato.Trim();
            var cuerpoRaw = !string.IsNullOrWhiteSpace(obra.Texto) ? obra.Texto.Trim() : obra.Nota.Trim();
            var cuerpo = cuerpoRaw
                .Replace("\r\n", "^", StringComparison.Ordinal)
                .Replace("\n", "^", StringComparison.Ordinal);
            var autor = string.IsNullOrWhiteSpace(nombreAutor) ? string.Empty : $" — {nombreAutor.Trim()}";
            var nota = string.IsNullOrWhiteSpace(obra.Nota) ? string.Empty : $"^^({obra.Nota.Trim()})";
            return $"«{titulo}» ({formato}{autor})^^{cuerpo}{nota}[#]{titulo}";
        }

        /// <summary>
        /// Aplica un sprite PNG codificado en base64 a una obra visual existente del portafolio,
        /// verificando cabecera PNG, idempotencia por hash y el presupuesto de memoria por personaje.
        /// </summary>
        public static ResultadoSpriteObra AplicarSprite(
            EstadoPersonaje estado,
            string obraId,
            string pngBase64,
            string? hashContenido,
            int tamanoMaxMemoriaKb)
        {
            if (estado is null)
            {
                return ResultadoSpriteObra.Rechazo("estado_nulo");
            }

            if (string.IsNullOrWhiteSpace(obraId))
            {
                return ResultadoSpriteObra.Rechazo("obra_id_vacio");
            }

            if (string.IsNullOrWhiteSpace(pngBase64))
            {
                return ResultadoSpriteObra.Rechazo("png_vacio");
            }

            byte[] bytesPng;
            try
            {
                bytesPng = Convert.FromBase64String(pngBase64.Trim());
            }
            catch (FormatException)
            {
                return ResultadoSpriteObra.Rechazo("base64_invalido");
            }

            if (!EsCabeceraPngValida(bytesPng))
            {
                return ResultadoSpriteObra.Rechazo("png_invalido");
            }

            var obra = estado.Portafolio.FirstOrDefault(
                o => string.Equals(o.ObraId, obraId, StringComparison.Ordinal));
            if (obra is null)
            {
                return ResultadoSpriteObra.Rechazo("no_encontrada");
            }

            if (EsFormatoTexto(obra.Formato))
            {
                return ResultadoSpriteObra.Rechazo("formato_no_visual");
            }

            if (string.Equals(obra.Estado, EstadosObra.Descartada, StringComparison.Ordinal))
            {
                return ResultadoSpriteObra.Rechazo("obra_descartada");
            }

            var hashNormalizado = !string.IsNullOrWhiteSpace(hashContenido)
                ? hashContenido.Trim().ToLowerInvariant()
                : CalcularSha256Hex(bytesPng);

            if (!string.IsNullOrWhiteSpace(obra.HashSprite)
                && string.Equals(obra.HashSprite, hashNormalizado, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(obra.PngBase64))
            {
                return new ResultadoSpriteObra
                {
                    Aceptado = true,
                    Idempotente = true,
                    Hash = obra.HashSprite,
                    Obra = obra,
                };
            }

            if (string.Equals(obra.Estado, EstadosObra.Terminada, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(obra.PngBase64))
            {
                return ResultadoSpriteObra.Rechazo("obra_no_en_curso");
            }

            var pngAnterior = obra.PngBase64;
            var hashAnterior = obra.HashSprite;
            var estadoAnterior = obra.Estado;

            obra.PngBase64 = Convert.ToBase64String(bytesPng);
            obra.HashSprite = hashNormalizado;
            obra.Estado = EstadosObra.Terminada;

            var limiteBytes = Math.Max(1, tamanoMaxMemoriaKb) * 1024L;
            if (Consolidacion.MedirTamanoBytes(estado) > limiteBytes)
            {
                obra.PngBase64 = pngAnterior;
                obra.HashSprite = hashAnterior;
                obra.Estado = estadoAnterior;
                return ResultadoSpriteObra.Rechazo("memoria_llena");
            }

            return new ResultadoSpriteObra
            {
                Aceptado = true,
                Idempotente = false,
                Hash = hashNormalizado,
                Obra = obra,
            };
        }

        /// <summary>
        /// Genera un nombre de archivo seguro (ASCII alfanumérico, guiones y guiones bajos) para exportar una obra.
        /// </summary>
        public static string NombreArchivoSeguro(ObraPortafolio obra)
        {
            var baseId = string.IsNullOrWhiteSpace(obra?.ObraId) ? "obra" : obra.ObraId.Trim();
            var caracteres = baseId
                .Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_')
                .ToArray();
            var limpio = new string(caracteres).Trim('_');
            return string.IsNullOrEmpty(limpio) ? "obra" : limpio;
        }

        /// <summary>
        /// Devuelve el identificador de cuadro vanilla de Stardew Valley equivalente al formato visual
        /// (<c>1282</c> 2x2 para <c>cuadro_mediano</c>; <c>1280</c> 1x2 para el resto).
        /// </summary>
        public static string IdMuebleVanillaPorFormato(string? formato)
        {
            return string.Equals(formato, "cuadro_mediano", StringComparison.Ordinal)
                ? "1282"
                : "1280";
        }

        private static bool EsCabeceraPngValida(byte[] bytes)
        {
            return bytes.Length >= 8
                && bytes[0] == 0x89
                && bytes[1] == 0x50
                && bytes[2] == 0x4E
                && bytes[3] == 0x47
                && bytes[4] == 0x0D
                && bytes[5] == 0x0A
                && bytes[6] == 0x1A
                && bytes[7] == 0x0A;
        }

        private static string CalcularSha256Hex(byte[] bytes)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var hash = sha.ComputeHash(bytes);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private static string ResolverEstadoInicial(ObraPropuesta propuesta)
        {
            if (!string.IsNullOrWhiteSpace(propuesta.Estado))
            {
                return propuesta.Estado;
            }

            return EsFormatoTexto(propuesta.Formato) && !string.IsNullOrWhiteSpace(propuesta.Texto)
                ? EstadosObra.Terminada
                : EstadosObra.EnCurso;
        }
    }

    /// <summary>Resultado de aplicar o validar un sprite PNG sobre una obra del portafolio.</summary>
    public sealed class ResultadoSpriteObra
    {
        public bool Aceptado { get; init; }
        public bool Idempotente { get; init; }
        public string Motivo { get; init; } = string.Empty;
        public string Hash { get; init; } = string.Empty;
        public ObraPortafolio? Obra { get; init; }

        public static ResultadoSpriteObra Rechazo(string motivo)
        {
            return new ResultadoSpriteObra
            {
                Aceptado = false,
                Motivo = motivo,
            };
        }
    }
}
