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

        /// <summary>Revisiones como máximo antes de tener que cerrar o abandonar (ADR-0009).</summary>
        public const int MaxRevisiones = 3;

        /// <summary>Versiones de texto que se conservan por obra.</summary>
        public const int MaxVersiones = 6;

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

        /// <summary>
        /// Archiva obras terminadas por identificador (ADR-0011). Es idempotente: una obra ya archivada se cuenta
        /// aparte y no se toca; las que no están terminadas (en curso, expuestas, regaladas…) no se archivan.
        /// </summary>
        public static ResultadoArchivo Archivar(EstadoPersonaje estado, IEnumerable<string>? obraIds)
        {
            if (estado is null)
            {
                throw new ArgumentNullException(nameof(estado));
            }

            var resultado = new ResultadoArchivo();
            foreach (var id in (obraIds ?? Array.Empty<string>()).Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()).Distinct(StringComparer.Ordinal))
            {
                var obra = estado.Portafolio.FirstOrDefault(o => o is not null && string.Equals(o.ObraId, id, StringComparison.Ordinal));
                if (obra is null)
                {
                    resultado.NoEncontradas.Add(id);
                }
                else if (string.Equals(obra.Estado, EstadosObra.Archivada, StringComparison.Ordinal))
                {
                    resultado.YaArchivadas.Add(id);
                }
                else if (string.Equals(obra.Estado, EstadosObra.Terminada, StringComparison.Ordinal))
                {
                    obra.Estado = EstadosObra.Archivada;
                    resultado.Archivadas.Add(id);
                }
                else
                {
                    resultado.NoArchivables.Add($"{id} ({obra.Estado})");
                }
            }

            return resultado;
        }

        /// <summary>Formatos menores que ya no son obra: van al cuaderno como semillas (ADR-0009).</summary>
        public static bool EsFormatoMenor(string? formato) => string.Equals(formato, "apunte", StringComparison.Ordinal);

        /// <summary>Días que una obra reposa entre el borrador completo y la primera revisión.</summary>
        public static int DiasReposo(string? formato) => formato == "manuscrito" ? 3 : 2;

        /// <summary>Extensión máxima del texto acumulado de una obra literaria.</summary>
        public static int MaxCaracteresTexto(string? formato) => formato switch
        {
            "manuscrito" => 6000,
            "poema" => 2400,
            _ => 1200,
        };

        /// <summary>El proyecto activo más reciente del personaje, si lo hay (ADR-0009).</summary>
        public static ObraPortafolio? ProyectoActivo(EstadoPersonaje? estado)
            => estado?.Portafolio.LastOrDefault(o => o is not null && o.EsProyectoActivo());

        /// <summary>Pasos del proceso que el motor aceptaría hoy; alimenta <c>hechos.acciones_obra</c>.</summary>
        public static List<string> AccionesPermitidas(EstadoPersonaje estado, PerfilPersonaje perfil, int dia)
        {
            var acciones = new List<string>();
            if (estado is null || perfil is null)
            {
                return acciones;
            }

            var activo = ProyectoActivo(estado);
            if (activo is null)
            {
                if (perfil.FormatosObra.Any(f => !EsFormatoMenor(f))
                    && GestorCuaderno.Contar(estado) >= GestorCuaderno.MinSemillasParaAbrir)
                {
                    acciones.Add(AccionesObra.Abrir);
                }

                return acciones;
            }

            var sesionHoy = activo.UltimaSesionDia == dia;
            switch (activo.Fase)
            {
                case FasesObra.Borrador:
                    if (!sesionHoy)
                    {
                        acciones.Add(AccionesObra.Trabajar);
                    }

                    break;
                case FasesObra.Reposo:
                    if (activo.ReposoHasta is null || dia >= activo.ReposoHasta)
                    {
                        if (!sesionHoy)
                        {
                            acciones.Add(AccionesObra.Revisar);
                        }

                        acciones.Add(AccionesObra.Cerrar);
                    }

                    break;
                case FasesObra.Revision:
                    if (!sesionHoy && activo.Revisiones < MaxRevisiones)
                    {
                        acciones.Add(AccionesObra.Revisar);
                    }

                    acciones.Add(AccionesObra.Cerrar);
                    break;
                case FasesObra.Cierre:
                    acciones.Add(AccionesObra.Cerrar);
                    break;
            }

            acciones.Add(AccionesObra.Abandonar);
            return acciones;
        }

        /// <summary>Proyecta el proyecto activo para <c>hechos.obra_en_taller</c>.</summary>
        public static ObraEnTaller? ProyectarObraEnTaller(EstadoPersonaje estado)
        {
            var activo = ProyectoActivo(estado);
            if (activo is null)
            {
                return null;
            }

            return new ObraEnTaller
            {
                Id = activo.ObraId,
                Formato = activo.Formato,
                Titulo = string.IsNullOrWhiteSpace(activo.Decision?.Titulo) ? activo.ObraId : activo.Decision.Titulo.Trim(),
                Tema = string.IsNullOrWhiteSpace(activo.Decision?.Tema) ? null : activo.Decision.Tema.Trim(),
                Fase = activo.Fase ?? FasesObra.Borrador,
                Plan = (activo.Plan ?? new List<ParteObra>())
                    .Select(p => new ParteObra { Id = p.Id, Intencion = p.Intencion, Estado = p.Estado })
                    .ToList(),
                Texto = string.IsNullOrWhiteSpace(activo.Texto) ? null : activo.Texto,
                InstruccionesVisuales = activo.InstruccionesVisuales is { Count: > 0 } iv ? iv.ToList() : null,
                NotaProximaSesion = string.IsNullOrWhiteSpace(activo.NotaProximaSesion) ? null : activo.NotaProximaSesion,
                ReposoHasta = activo.ReposoHasta,
                Sesiones = Math.Max(0, activo.Sesiones),
                Revisiones = Math.Max(0, activo.Revisiones),
                MaxRevisiones = MaxRevisiones,
            };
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

            var accion = propuesta.Accion?.Trim() ?? string.Empty;
            if (accion is not (AccionesObra.Abrir or AccionesObra.Trabajar or AccionesObra.Revisar or AccionesObra.Cerrar or AccionesObra.Abandonar))
            {
                return new MotivoRechazo(
                    "accion_obra_invalida",
                    "obra.accion",
                    "indica qué paso das con la obra: abrir, trabajar, revisar, cerrar o abandonar");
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

            var esTexto = EsFormatoTexto(propuesta.Formato);
            if (esTexto && !string.IsNullOrWhiteSpace(propuesta.Texto)
                && propuesta.Texto.Trim().Length > MaxCaracteresTexto(propuesta.Formato))
            {
                return new MotivoRechazo(
                    "obra_texto_largo",
                    "obra.texto",
                    $"el texto supera la extensión de un {propuesta.Formato} ({MaxCaracteresTexto(propuesta.Formato)} caracteres)");
            }

            if (accion == AccionesObra.Abrir)
            {
                return ValidarApertura(propuesta, perfil, estado, esTexto);
            }

            if (string.IsNullOrWhiteSpace(propuesta.ObraId))
            {
                return new MotivoRechazo(
                    "obra_id_requerido",
                    "obra.obra_id",
                    $"para {accion} una obra indica su obra_id del taller");
            }

            if (estado is null)
            {
                return null;
            }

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

            if (!existente.EsProyectoActivo())
            {
                return new MotivoRechazo(
                    "obra_no_continuable",
                    "obra.obra_id",
                    $"la obra «{idBuscado}» ya está «{existente.Estado}» y no puede modificarse");
            }

            if (!string.Equals(existente.Formato, propuesta.Formato.Trim(), StringComparison.Ordinal))
            {
                return new MotivoRechazo(
                    "formato_distinto",
                    "obra.formato",
                    $"«{idBuscado}» es un {existente.Formato}; no puede cambiar de formato a mitad de proceso");
            }

            if (accion == AccionesObra.Abandonar)
            {
                return null;
            }

            var sesionHoy = diaActual is int dia && existente.UltimaSesionDia == dia;
            var reposoCumplido = existente.ReposoHasta is null || (diaActual is int diaR && diaR >= existente.ReposoHasta);

            if (accion == AccionesObra.Trabajar)
            {
                if (existente.Fase != FasesObra.Borrador)
                {
                    return FaseNoAdmite(accion, existente);
                }

                if (sesionHoy)
                {
                    return SesionYaHecha(existente);
                }

                var errorParte = ValidarParte(propuesta.Parte, existente.Plan, permitirRevisada: false);
                if (errorParte is not null)
                {
                    return errorParte;
                }

                return ValidarMaterial(propuesta, esTexto, accion);
            }

            if (accion == AccionesObra.Revisar)
            {
                if (existente.Fase == FasesObra.Reposo && !reposoCumplido)
                {
                    return new MotivoRechazo(
                        "obra_en_reposo",
                        "obra.accion",
                        $"«{existente.Decision?.Titulo}» reposa hasta el día {existente.ReposoHasta}; míralo con ojos frescos entonces");
                }

                if (existente.Fase is not (FasesObra.Reposo or FasesObra.Revision))
                {
                    return FaseNoAdmite(accion, existente);
                }

                if (sesionHoy)
                {
                    return SesionYaHecha(existente);
                }

                if (existente.Revisiones >= MaxRevisiones)
                {
                    return new MotivoRechazo(
                        "revisiones_agotadas",
                        "obra.accion",
                        $"ya has revisado «{existente.Decision?.Titulo}» {MaxRevisiones} veces: ciérrala o abandónala");
                }

                if (propuesta.Cambios is not { Count: > 0 } || propuesta.Cambios.Any(string.IsNullOrWhiteSpace))
                {
                    return new MotivoRechazo(
                        "revision_sin_cambios",
                        "obra.cambios",
                        "una revisión enumera los cambios concretos que haces; si no hay ninguno, cierra la obra");
                }

                return ValidarMaterial(propuesta, esTexto, accion);
            }

            // Cerrar.
            if (existente.Fase == FasesObra.Borrador || (existente.Fase == FasesObra.Reposo && !reposoCumplido))
            {
                return new MotivoRechazo(
                    "obra_sin_revisar",
                    "obra.accion",
                    "una obra se cierra después del reposo, al volver a leerla; antes termina el borrador y déjala reposar");
            }

            if (esTexto && string.IsNullOrWhiteSpace(propuesta.Texto) && string.IsNullOrWhiteSpace(existente.Texto))
            {
                return new MotivoRechazo(
                    "obra_texto_vacio",
                    "obra.texto",
                    "una obra literaria terminada debe incluir su texto");
            }

            return null;
        }

        private static MotivoRechazo? ValidarApertura(ObraPropuesta propuesta, PerfilPersonaje perfil, EstadoPersonaje? estado, bool esTexto)
        {
            if (!string.IsNullOrWhiteSpace(propuesta.ObraId))
            {
                return new MotivoRechazo(
                    "abrir_con_obra_id",
                    "obra.obra_id",
                    "abrir crea un proyecto nuevo: no lleva obra_id; para seguir uno existente usa trabajar");
            }

            if (EsFormatoMenor(propuesta.Formato))
            {
                return new MotivoRechazo(
                    "apunte_en_cuaderno",
                    "obra.formato",
                    "un apunte suelto va a tu cuaderno como semilla (campo semillas), no al portafolio");
            }

            var plan = propuesta.Plan;
            if (plan is not { Count: > 0 } || plan.Count > 12
                || plan.Any(p => p is null || string.IsNullOrWhiteSpace(p.Id) || string.IsNullOrWhiteSpace(p.Intencion))
                || plan.Select(p => p.Id.Trim()).Distinct(StringComparer.Ordinal).Count() != plan.Count)
            {
                return new MotivoRechazo(
                    "plan_obra_invalido",
                    "obra.plan",
                    "abrir una obra exige un plan de 1 a 12 partes con id único e intención");
            }

            if (!string.IsNullOrWhiteSpace(propuesta.Parte)
                && !plan.Any(p => string.Equals(p.Id.Trim(), propuesta.Parte.Trim(), StringComparison.Ordinal)))
            {
                return new MotivoRechazo("parte_inexistente", "obra.parte", $"la parte «{propuesta.Parte}» no está en el plan");
            }

            if (propuesta.Cambios is { Count: > 0 })
            {
                return new MotivoRechazo("cambios_fuera_de_revision", "obra.cambios", "los cambios pertenecen a una revisión, no a la apertura");
            }

            if (estado is null)
            {
                return null;
            }

            if (ProyectoActivo(estado) is { } activo)
            {
                return new MotivoRechazo(
                    "proyecto_activo",
                    "obra.accion",
                    $"ya tienes «{activo.Decision?.Titulo}» ({activo.ObraId}) entre manos: trabájala, ciérrala o abandónala antes de empezar otra");
            }

            if (GestorCuaderno.Contar(estado) < GestorCuaderno.MinSemillasParaAbrir)
            {
                return new MotivoRechazo(
                    "cuaderno_insuficiente",
                    "obra.accion",
                    $"una obra nace de varias observaciones: anota al menos {GestorCuaderno.MinSemillasParaAbrir} semillas en tu cuaderno antes de abrirla");
            }

            var tituloPropuesto = propuesta.Decision.Titulo.Trim();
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

            return null;
        }

        private static MotivoRechazo? ValidarParte(string? parte, List<ParteObra>? plan, bool permitirRevisada)
        {
            if (string.IsNullOrWhiteSpace(parte))
            {
                return new MotivoRechazo("parte_requerida", "obra.parte", "indica en qué parte del plan trabajas hoy");
            }

            var encontrada = plan?.FirstOrDefault(p => string.Equals(p.Id, parte.Trim(), StringComparison.Ordinal));
            if (encontrada is null)
            {
                return new MotivoRechazo("parte_inexistente", "obra.parte", $"la parte «{parte}» no está en el plan");
            }

            if (!permitirRevisada && encontrada.Estado == EstadosParteObra.Revisada)
            {
                return new MotivoRechazo("parte_revisada", "obra.parte", $"la parte «{parte}» ya está revisada");
            }

            return null;
        }

        private static MotivoRechazo? ValidarMaterial(ObraPropuesta propuesta, bool esTexto, string accion)
        {
            if (esTexto && string.IsNullOrWhiteSpace(propuesta.Texto))
            {
                return new MotivoRechazo(
                    "obra_texto_vacio",
                    "obra.texto",
                    $"al {accion} una obra literaria envía su texto completo tal como queda hoy");
            }

            if (!esTexto && accion == AccionesObra.Trabajar && string.IsNullOrWhiteSpace(propuesta.InstruccionVisual))
            {
                return new MotivoRechazo(
                    "instruccion_visual_vacia",
                    "obra.instruccion_visual",
                    "describe en instruccion_visual qué estudias o resuelves hoy en el cuadro");
            }

            return null;
        }

        private static MotivoRechazo FaseNoAdmite(string accion, ObraPortafolio obra)
            => new(
                "fase_no_admite",
                "obra.accion",
                $"«{obra.Decision?.Titulo}» está en fase {obra.Fase}; no admite {accion}");

        private static MotivoRechazo SesionYaHecha(ObraPortafolio obra)
            => new(
                "sesion_obra_hoy",
                "obra.accion",
                $"hoy ya has trabajado en «{obra.Decision?.Titulo}»; vuelve a ella otro día");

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
            var accion = propuesta.Accion.Trim();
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
            if (accion == AccionesObra.Abrir)
            {
                obra = new ObraPortafolio
                {
                    ObraId = SiguienteIdObra(estado, perfil.Id),
                    Formato = propuesta.Formato.Trim(),
                    Estado = EstadosObra.EnCurso,
                    Fase = FasesObra.Borrador,
                    Decision = decisionCopia,
                    Nota = decisionCopia.Nota,
                    Autocritica = autocritica,
                    Plan = (propuesta.Plan ?? new List<PartePlanPropuesta>())
                        .Select(p => new ParteObra { Id = p.Id.Trim(), Intencion = p.Intencion.Trim(), Estado = EstadosParteObra.Pendiente })
                        .ToList(),
                    Intentos = propuesta.Intentos ?? 0,
                    Precio = PrecioFijoPorFormato(propuesta.Formato),
                    EscenaOrigen = pulso.Escena ?? string.Empty,
                    CreadoEn = new TiempoJuego { Dia = dia, Hora = hora },
                };
                estado.Portafolio.Add(obra);
                GestorCuaderno.ConsumirParaProyecto(estado);

                var parteInicial = !string.IsNullOrWhiteSpace(propuesta.Parte)
                    ? propuesta.Parte.Trim()
                    : obra.Plan.FirstOrDefault()?.Id;
                var hayMaterial = esTexto ? !string.IsNullOrWhiteSpace(propuesta.Texto) : !string.IsNullOrWhiteSpace(propuesta.InstruccionVisual);
                if (hayMaterial)
                {
                    RegistrarSesion(obra, propuesta, accion, dia, parteInicial);
                }

                estado.AgregarEpisodio(dia, hora, TextosMotor.F("Has empezado a preparar «{0}».", obra.Decision.Titulo), 0.65);
                EntrarEnReposoSiCompleta(estado, obra, dia, hora);
                return obra;
            }

            obra = estado.Portafolio.First(o => o is not null && string.Equals(o.ObraId, propuesta.ObraId!.Trim(), StringComparison.Ordinal));
            obra.Decision = decisionCopia;
            obra.Nota = decisionCopia.Nota;
            if (autocritica is not null)
            {
                obra.Autocritica = autocritica;
            }

            if (propuesta.Intentos is int intentos)
            {
                obra.Intentos = intentos;
            }

            obra.CreadoEn ??= new TiempoJuego { Dia = dia, Hora = hora };
            switch (accion)
            {
                case AccionesObra.Trabajar:
                    RegistrarSesion(obra, propuesta, accion, dia, propuesta.Parte?.Trim());
                    estado.AgregarEpisodio(dia, hora, TextosMotor.F("Has trabajado en «{0}».", obra.Decision.Titulo), 0.6);
                    EntrarEnReposoSiCompleta(estado, obra, dia, hora);
                    break;

                case AccionesObra.Revisar:
                    RegistrarSesion(obra, propuesta, accion, dia, parte: null);
                    obra.Fase = FasesObra.Revision;
                    obra.Revisiones++;
                    foreach (var parte in obra.Plan ?? new List<ParteObra>())
                    {
                        parte.Estado = EstadosParteObra.Revisada;
                    }

                    var cambios = (propuesta.Cambios ?? new List<string>()).Select(c => c.Trim()).Where(c => c.Length > 0).ToList();
                    obra.Autocritica = autocritica ?? string.Join("; ", cambios);
                    estado.AgregarEpisodio(
                        dia,
                        hora,
                        TextosMotor.F("Has revisado «{0}»: {1}.", obra.Decision.Titulo, cambios.FirstOrDefault() ?? string.Empty),
                        0.62);
                    break;

                case AccionesObra.Cerrar:
                    if (esTexto)
                    {
                        if (!string.IsNullOrWhiteSpace(propuesta.Texto)
                            && !string.Equals(propuesta.Texto.Trim(), obra.Texto, StringComparison.Ordinal))
                        {
                            obra.Texto = propuesta.Texto.Trim();
                            AgregarVersion(obra, dia, accion, obra.Texto);
                        }

                        obra.Estado = EstadosObra.Terminada;
                        obra.Fase = null;
                        obra.NotaProximaSesion = null;
                        estado.AgregarEpisodio(
                            dia,
                            hora,
                            TextosMotor.F("Has terminado tu {0} «{1}».", TextosMotor.T(obra.Formato), obra.Decision.Titulo),
                            0.78);
                    }
                    else
                    {
                        obra.Fase = FasesObra.Cierre;
                        obra.NotaProximaSesion = null;
                        if (!string.IsNullOrWhiteSpace(propuesta.InstruccionVisual))
                        {
                            AgregarInstruccion(obra, propuesta.InstruccionVisual.Trim());
                        }

                        estado.AgregarEpisodio(
                            dia,
                            hora,
                            TextosMotor.F("Has dado por resuelta la composición de «{0}»; falta pintarla.", obra.Decision.Titulo),
                            0.7);
                    }

                    break;

                case AccionesObra.Abandonar:
                    obra.Estado = EstadosObra.Descartada;
                    obra.Fase = null;
                    obra.NotaProximaSesion = null;
                    GestorCuaderno.Devolver(estado, $"{obra.Decision.Titulo}: {obra.Decision.Tema}", dia);
                    estado.AgregarEpisodio(
                        dia,
                        hora,
                        TextosMotor.F("Has descartado el borrador de «{0}» tras revisarlo.", obra.Decision.Titulo),
                        0.55);
                    break;
            }

            return obra;
        }

        private static void RegistrarSesion(ObraPortafolio obra, ObraPropuesta propuesta, string accion, int dia, string? parte)
        {
            if (EsFormatoTexto(obra.Formato) && !string.IsNullOrWhiteSpace(propuesta.Texto))
            {
                obra.Texto = propuesta.Texto.Trim();
                AgregarVersion(obra, dia, accion, obra.Texto);
            }

            if (!string.IsNullOrWhiteSpace(propuesta.InstruccionVisual))
            {
                var instruccion = propuesta.InstruccionVisual.Trim();
                AgregarInstruccion(obra, string.IsNullOrWhiteSpace(parte) ? instruccion : $"{parte}: {instruccion}");
                if (!EsFormatoTexto(obra.Formato))
                {
                    AgregarVersion(obra, dia, accion, instruccion);
                }
            }

            if (!string.IsNullOrWhiteSpace(parte)
                && obra.Plan?.FirstOrDefault(p => string.Equals(p.Id, parte, StringComparison.Ordinal)) is { } parteObra
                && parteObra.Estado == EstadosParteObra.Pendiente)
            {
                parteObra.Estado = EstadosParteObra.Borrador;
            }

            obra.NotaProximaSesion = string.IsNullOrWhiteSpace(propuesta.NotaProximaSesion)
                ? null
                : propuesta.NotaProximaSesion.Trim();
            obra.Sesiones++;
            obra.UltimaSesionDia = dia;
        }

        private static void EntrarEnReposoSiCompleta(EstadoPersonaje estado, ObraPortafolio obra, int dia, int hora)
        {
            if (obra.Fase != FasesObra.Borrador
                || obra.Plan is not { Count: > 0 } plan
                || plan.Any(p => p.Estado == EstadosParteObra.Pendiente))
            {
                return;
            }

            obra.Fase = FasesObra.Reposo;
            obra.ReposoHasta = dia + DiasReposo(obra.Formato);
            estado.AgregarEpisodio(
                dia,
                hora,
                TextosMotor.F("Has completado el borrador de «{0}» y lo dejas reposar unos días.", obra.Decision?.Titulo ?? obra.ObraId),
                0.66);
        }

        private static void AgregarVersion(ObraPortafolio obra, int dia, string accion, string texto)
        {
            obra.Versiones ??= new List<VersionObra>();
            obra.Versiones.Add(new VersionObra { Dia = dia, Accion = accion, Texto = texto });
            if (obra.Versiones.Count > MaxVersiones)
            {
                obra.Versiones.RemoveRange(0, obra.Versiones.Count - MaxVersiones);
            }
        }

        private static void AgregarInstruccion(ObraPortafolio obra, string instruccion)
        {
            obra.InstruccionesVisuales ??= new List<string>();
            obra.InstruccionesVisuales.Add(instruccion);
            if (obra.InstruccionesVisuales.Count > 12)
            {
                obra.InstruccionesVisuales.RemoveRange(0, obra.InstruccionesVisuales.Count - 12);
            }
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

                // Las archivadas salen del portafolio activo: la mente no las ve (ADR-0011).
                if (string.Equals(obra.Estado, EstadosObra.Archivada, StringComparison.Ordinal))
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
                if (obra.EsProyectoActivo())
                {
                    prosa = $"{prosa} ({obra.Fase})";
                }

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

            // CP-417: una obra en curso se lee como borrador («Título (borrador)»).
            var titulo = PlanificadorEntregaObra.TituloPresentacion(obra);
            var formato = string.IsNullOrWhiteSpace(obra.Formato) ? "texto" : obra.Formato.Trim();
            var cuerpo = !string.IsNullOrWhiteSpace(obra.Texto) ? obra.Texto.Trim() : (obra.Nota ?? string.Empty).Trim();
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

            if (!string.IsNullOrWhiteSpace(obra.Fase) && obra.Fase != FasesObra.Cierre)
            {
                return ResultadoSpriteObra.Rechazo("obra_sin_cerrar");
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
            var faseAnterior = obra.Fase;
            obra.Estado = EstadosObra.Terminada;
            obra.Fase = null;

            var limiteBytes = Math.Max(1, tamanoMaxMemoriaKb) * 1024L;
            if (Consolidacion.MedirTamanoBytes(estado) > limiteBytes)
            {
                obra.PngBase64 = pngAnterior;
                obra.HashSprite = hashAnterior;
                obra.Estado = estadoAnterior;
                obra.Fase = faseAnterior;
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

    /// <summary>Resultado de <see cref="GestorPortafolio.Archivar"/>.</summary>
    public sealed class ResultadoArchivo
    {
        public List<string> Archivadas { get; } = new();
        public List<string> YaArchivadas { get; } = new();
        public List<string> NoEncontradas { get; } = new();
        public List<string> NoArchivables { get; } = new();
    }
}
