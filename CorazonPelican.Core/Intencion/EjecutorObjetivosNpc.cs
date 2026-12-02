using System;
using System.Collections.Generic;
using System.Linq;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Sensorio;

namespace CorazonPelican.Core.Intencion
{
    /// <summary>
    /// Delimitación explícita de qué piezas del arnés de Stardew Voyager aplican a un NPC en C#
    /// y cuáles quedan excluidas por diseño (CP-911, GSS §14).
    /// </summary>
    public sealed record CapacidadesVoyagerNpc(
        bool HabilidadesConContratoPrePost = true,
        bool RutaYColisionNativas = true,
        bool DiagnosticoPrecondiciones = true,
        bool ResolucionAntesDeRechazo = true,
        bool EjecutorObjetivosConPresupuesto = true,
        bool UsaInventario = false,
        bool UsaHerramientas = false,
        bool UsaEnergia = false,
        bool ContextoCompartidoConVoyager = false);

    /// <summary>Diagnóstico SV-026: si el NPC puede actuar aquí y qué le falta exactamente.</summary>
    public sealed record DiagnosticoHabilidadNpc(
        bool PuedeActuar,
        IReadOnlyList<string> QueFalta,
        PasoPlan? PasoResolucionPrevio = null);

    /// <summary>Contexto observable que usa el registro de habilidades antes de actuar.</summary>
    public sealed record ContextoEjecucionNpc(
        PerfilPersonaje Perfil,
        IMediosCuerpo Medios,
        Observacion? Observacion = null,
        LugaresOfrecidos? LugaresOfrecidos = null,
        string? LugarObjetivoPreferido = null);

    /// <summary>Contrato de una habilidad registrada del NPC (equivalente a <c>@skill</c>).</summary>
    public sealed class HabilidadNpc
    {
        public HabilidadNpc(
            string nombre,
            Func<PasoPlan, ContextoEjecucionNpc, DiagnosticoHabilidadNpc> verificarPrecondicion,
            Func<PasoPlan, ContextoEjecucionNpc, bool> verificarPostcondicion)
        {
            this.Nombre = nombre;
            this.VerificarPrecondicion = verificarPrecondicion;
            this.VerificarPostcondicion = verificarPostcondicion;
        }

        public string Nombre { get; }

        public Func<PasoPlan, ContextoEjecucionNpc, DiagnosticoHabilidadNpc> VerificarPrecondicion { get; }

        public Func<PasoPlan, ContextoEjecucionNpc, bool> VerificarPostcondicion { get; }
    }

    /// <summary>
    /// Registro de habilidades del NPC sobre el vocabulario v1 con precondiciones (SV-026),
    /// resolución automática antes del rechazo (SV-028) y postcondiciones observables (CP-911).
    /// </summary>
    public static class RegistroHabilidadesNpc
    {
        public static CapacidadesVoyagerNpc Capacidades => new();

        public static IReadOnlyDictionary<string, HabilidadNpc> Habilidades { get; } = CrearHabilidades();

        public static DiagnosticoHabilidadNpc Diagnosticar(PasoPlan paso, ContextoEjecucionNpc contexto)
        {
            if (paso is null)
            {
                return new DiagnosticoHabilidadNpc(false, new[] { "paso_nulo" });
            }

            if (contexto is null)
            {
                throw new ArgumentNullException(nameof(contexto));
            }

            if (!contexto.Perfil.Acciones.Contains(paso.Accion) && paso.Accion != "volver_a_rutina")
            {
                return new DiagnosticoHabilidadNpc(false, new[] { $"accion_no_permitida:{paso.Accion}" });
            }

            return Habilidades.TryGetValue(paso.Accion, out var habilidad)
                ? habilidad.VerificarPrecondicion(paso, contexto)
                : new DiagnosticoHabilidadNpc(false, new[] { $"habilidad_desconocida:{paso.Accion}" });
        }

        /// <summary>
        /// SV-028: intenta resolver precondiciones físicas faltantes (p. ej. desplazarse al lugar antes de
        /// sentarse o dibujar) insertando el paso previo seguro en lugar de rechazar de plano.
        /// </summary>
        public static IReadOnlyList<PasoPlan> ResolverPlan(
            IReadOnlyList<PasoPlan> pasosOriginales,
            ContextoEjecucionNpc contexto,
            out IReadOnlyList<string> faltasNoResolubles)
        {
            if (pasosOriginales is null)
            {
                throw new ArgumentNullException(nameof(pasosOriginales));
            }

            var planResuelto = new List<PasoPlan>(pasosOriginales.Count + 2);
            var faltas = new List<string>();
            var ubicacionSimulada = contexto.Medios.UbicacionActual;
            var xSimulada = contexto.Medios.CasillaX;
            var ySimulada = contexto.Medios.CasillaY;

            foreach (var paso in pasosOriginales)
            {
                var diag = Diagnosticar(paso, contexto);
                if (!diag.PuedeActuar && diag.PasoResolucionPrevio is not null)
                {
                    var previo = diag.PasoResolucionPrevio;
                    var diagPrevio = Diagnosticar(previo, contexto);
                    if (diagPrevio.PuedeActuar)
                    {
                        var yaEnDestino = previo.Accion == "ir_a"
                            && EstaEnLugar(contexto.Perfil, previo.Lugar, ubicacionSimulada, xSimulada, ySimulada);
                        if (!yaEnDestino)
                        {
                            planResuelto.Add(previo);
                            var lugarPrevio = BuscarLugar(contexto.Perfil, previo.Lugar);
                            if (lugarPrevio is not null)
                            {
                                ubicacionSimulada = lugarPrevio.Ubicacion;
                                xSimulada = lugarPrevio.Area[0];
                                ySimulada = lugarPrevio.Area[1];
                            }
                        }

                        planResuelto.Add(paso);
                        continue;
                    }
                }

                if (!diag.PuedeActuar)
                {
                    // Si el paso previo en el plan ya movió al NPC en simulación al lugar requerido, lo aceptamos.
                    if (paso.Accion == "sentarse"
                        && EstaEnLugar(contexto.Perfil, paso.Lugar, ubicacionSimulada, xSimulada, ySimulada)
                        && EsLugarSentable(contexto.Perfil, paso.Lugar))
                    {
                        planResuelto.Add(paso);
                        continue;
                    }

                    faltas.AddRange(diag.QueFalta);
                }
                else
                {
                    if (paso.Accion == "ir_a")
                    {
                        var lugar = BuscarLugar(contexto.Perfil, paso.Lugar);
                        if (lugar is not null)
                        {
                            ubicacionSimulada = lugar.Ubicacion;
                            xSimulada = lugar.Area[0];
                            ySimulada = lugar.Area[1];
                        }
                    }

                    planResuelto.Add(paso);
                }
            }

            faltasNoResolubles = faltas;
            return planResuelto;
        }

        public static bool VerificarPostcondicion(PasoPlan paso, ContextoEjecucionNpc contexto)
        {
            if (paso is null || contexto is null)
            {
                return false;
            }

            return Habilidades.TryGetValue(paso.Accion, out var habilidad)
                && habilidad.VerificarPostcondicion(paso, contexto);
        }

        private static Dictionary<string, HabilidadNpc> CrearHabilidades()
        {
            return new Dictionary<string, HabilidadNpc>(StringComparer.Ordinal)
            {
                ["ir_a"] = new HabilidadNpc(
                    "ir_a",
                    (paso, ctx) =>
                    {
                        var lugar = BuscarLugar(ctx.Perfil, paso.Lugar);
                        if (lugar is null)
                        {
                            return new DiagnosticoHabilidadNpc(false, new[] { "lugar_fuera_de_lexico" });
                        }

                        if (ctx.LugaresOfrecidos is not null && ctx.LugaresOfrecidos.ResolverLugar(lugar.Id) is null)
                        {
                            return new DiagnosticoHabilidadNpc(false, new[] { "lugar_no_ofrecido" });
                        }

                        return new DiagnosticoHabilidadNpc(true, Array.Empty<string>());
                    },
                    (paso, ctx) =>
                    {
                        var lugar = BuscarLugar(ctx.Perfil, paso.Lugar);
                        return lugar is not null
                            && ctx.Medios.EstadoRutaActual != EstadoRutaCuerpo.Bloqueada
                            && string.Equals(ctx.Medios.UbicacionActual, lugar.Ubicacion, StringComparison.Ordinal);
                    }),

                ["sentarse"] = new HabilidadNpc(
                    "sentarse",
                    (paso, ctx) =>
                    {
                        var lugar = BuscarLugar(ctx.Perfil, paso.Lugar);
                        if (lugar is null)
                        {
                            return new DiagnosticoHabilidadNpc(false, new[] { "lugar_fuera_de_lexico" });
                        }

                        if (!lugar.Sentable)
                        {
                            return new DiagnosticoHabilidadNpc(false, new[] { "lugar_no_sentable" });
                        }

                        if (!EstaEnLugar(ctx.Perfil, lugar.Id, ctx.Medios.UbicacionActual, ctx.Medios.CasillaX, ctx.Medios.CasillaY))
                        {
                            return new DiagnosticoHabilidadNpc(
                                false,
                                new[] { "fuera_del_lugar_para_sentarse" },
                                new PasoPlan { Accion = "ir_a", Lugar = lugar.Id });
                        }

                        return new DiagnosticoHabilidadNpc(true, Array.Empty<string>());
                    },
                    (paso, ctx) => ctx.Medios.EstadoRutaActual != EstadoRutaCuerpo.Bloqueada),

                ["dibujar"] = new HabilidadNpc(
                    "dibujar",
                    (paso, ctx) =>
                    {
                        if (!ctx.Medios.PuedeDibujar(out var motivo))
                        {
                            var previo = !string.IsNullOrWhiteSpace(ctx.LugarObjetivoPreferido)
                                && BuscarLugar(ctx.Perfil, ctx.LugarObjetivoPreferido) is not null
                                    ? new PasoPlan { Accion = "ir_a", Lugar = ctx.LugarObjetivoPreferido }
                                    : null;
                            return new DiagnosticoHabilidadNpc(false, new[] { motivo ?? "no_puede_dibujar" }, previo);
                        }

                        return new DiagnosticoHabilidadNpc(true, Array.Empty<string>());
                    },
                    (_, ctx) => ctx.Medios.EstaEnAnimacionActividad),

                ["guardar_cuaderno"] = new HabilidadNpc(
                    "guardar_cuaderno",
                    (_, ctx) => ctx.Medios.EstaEnAnimacionActividad
                        ? new DiagnosticoHabilidadNpc(true, Array.Empty<string>())
                        : new DiagnosticoHabilidadNpc(false, new[] { "no_esta_dibujando" }),
                    (_, ctx) => !ctx.Medios.EstaEnAnimacionActividad),

                ["levantar_la_vista"] = new HabilidadNpc(
                    "levantar_la_vista",
                    (_, _) => new DiagnosticoHabilidadNpc(true, Array.Empty<string>()),
                    (_, ctx) => ctx.Medios.EstadoRutaActual != EstadoRutaCuerpo.Bloqueada),

                ["mirar"] = new HabilidadNpc(
                    "mirar",
                    (paso, ctx) =>
                    {
                        if (!Acciones.EsRefValida(paso.Objetivo))
                        {
                            return new DiagnosticoHabilidadNpc(false, new[] { "objetivo_invalido" });
                        }

                        if (ctx.Observacion is not null
                            && !ctx.Observacion.Entidades.Any(e => string.Equals(e.Ref, paso.Objetivo, StringComparison.Ordinal)))
                        {
                            return new DiagnosticoHabilidadNpc(false, new[] { "objetivo_ausente_en_escena" });
                        }

                        return new DiagnosticoHabilidadNpc(true, Array.Empty<string>());
                    },
                    (_, ctx) => ctx.Medios.EstadoRutaActual != EstadoRutaCuerpo.Bloqueada),

                ["gesto"] = new HabilidadNpc(
                    "gesto",
                    (paso, _) => string.IsNullOrWhiteSpace(paso.Tipo) || !Acciones.TiposGestoV1.Contains(paso.Tipo)
                        ? new DiagnosticoHabilidadNpc(false, new[] { "gesto_invalido" })
                        : new DiagnosticoHabilidadNpc(true, Array.Empty<string>()),
                    (_, _) => true),

                ["murmurar"] = new HabilidadNpc(
                    "murmurar",
                    (paso, _) => string.IsNullOrWhiteSpace(paso.Texto)
                        ? new DiagnosticoHabilidadNpc(false, new[] { "texto_vacio" })
                        : new DiagnosticoHabilidadNpc(true, Array.Empty<string>()),
                    (_, _) => true),

                ["esperar"] = new HabilidadNpc(
                    "esperar",
                    (paso, _) => (paso.DuracionMin ?? 0) <= 0
                        ? new DiagnosticoHabilidadNpc(false, new[] { "duracion_invalida" })
                        : new DiagnosticoHabilidadNpc(true, Array.Empty<string>()),
                    (_, _) => true),

                ["acercarse_a"] = new HabilidadNpc(
                    "acercarse_a",
                    (paso, _) => string.IsNullOrWhiteSpace(paso.Objetivo)
                        ? new DiagnosticoHabilidadNpc(false, new[] { "objetivo_requerido" })
                        : new DiagnosticoHabilidadNpc(true, Array.Empty<string>()),
                    (_, ctx) => ctx.Medios.EstadoRutaActual != EstadoRutaCuerpo.Bloqueada),

                ["volver_a_rutina"] = new HabilidadNpc(
                    "volver_a_rutina",
                    (_, _) => new DiagnosticoHabilidadNpc(true, Array.Empty<string>()),
                    (_, ctx) => !ctx.Medios.EstaEnAnimacionActividad),
            };
        }

        private static Lugar? BuscarLugar(PerfilPersonaje perfil, string? lugarId)
            => string.IsNullOrWhiteSpace(lugarId)
                ? null
                : perfil.Lexico.Lugares.FirstOrDefault(l => string.Equals(l.Id, lugarId, StringComparison.Ordinal));

        private static bool EsLugarSentable(PerfilPersonaje perfil, string? lugarId)
            => BuscarLugar(perfil, lugarId)?.Sentable ?? false;

        private static bool EstaEnLugar(PerfilPersonaje perfil, string? lugarId, string ubicacion, int x, int y)
        {
            var lugar = BuscarLugar(perfil, lugarId);
            if (lugar is null || !string.Equals(lugar.Ubicacion, ubicacion, StringComparison.Ordinal))
            {
                return false;
            }

            var area = lugar.Area;
            return x >= area[0] && x < area[0] + area[2] && y >= area[1] && y < area[1] + area[3];
        }
    }

    public enum EstadoObjetivoNpc
    {
        Pendiente,
        EnCurso,
        Completado,
        Bloqueado,
        OmitidoPorPresupuesto,
    }

    /// <summary>Objetivo priorizado del día para el ejecutor determinista del NPC (equivalente a <c>DayRunner</c>).</summary>
    public sealed class ObjetivoPriorizadoNpc
    {
        public ObjetivoPriorizadoNpc(
            string id,
            string origen,
            int prioridad,
            IReadOnlyList<PasoPlan> pasos,
            int costePresupuesto = 1)
        {
            this.Id = id;
            this.Origen = origen;
            this.Prioridad = prioridad;
            this.Pasos = pasos;
            this.CostePresupuesto = Math.Max(1, costePresupuesto);
        }

        public string Id { get; }
        public string Origen { get; }
        public int Prioridad { get; }
        public IReadOnlyList<PasoPlan> Pasos { get; }
        public int CostePresupuesto { get; }
        public EstadoObjetivoNpc Estado { get; internal set; } = EstadoObjetivoNpc.Pendiente;
        public string? Motivo { get; internal set; }
    }

    public sealed class PresupuestoObjetivosNpc
    {
        public PresupuestoObjetivosNpc(int totalUnidades, int reservaRutina = 1)
        {
            this.TotalUnidades = Math.Max(0, totalUnidades);
            this.ReservaRutina = Math.Max(0, reservaRutina);
        }

        public int TotalUnidades { get; }
        public int ReservaRutina { get; }
        public int Consumidas { get; private set; }
        public int Restantes => Math.Max(0, this.TotalUnidades - this.Consumidas);

        public bool PuedeConsumir(string origen, int coste)
        {
            var restantesTrasConsumo = this.Restantes - coste;
            if (restantesTrasConsumo < 0)
            {
                return false;
            }

            return string.Equals(origen, HitosRutina.OrigenRutina, StringComparison.Ordinal)
                || restantesTrasConsumo >= this.ReservaRutina;
        }

        public void Consumir(int coste) => this.Consumidas += Math.Max(0, coste);
    }

    /// <summary>Resultado de ejecutar un ciclo determinista sobre la lista de objetivos priorizados.</summary>
    public sealed record ResultadoCicloObjetivosNpc(
        ObjetivoPriorizadoNpc? ObjetivoAtendido,
        IReadOnlyList<PasoPlan> PasosEjecutados,
        string Motivo);

    /// <summary>
    /// Ejecutor determinista de objetivos priorizados con presupuesto (equivalente NPC al <c>DayRunner</c> v4
    /// de Stardew Voyager), apoyado en <see cref="RegistroHabilidadesNpc"/> y <see cref="IMediosCuerpo"/> (CP-911).
    /// </summary>
    public sealed class EjecutorObjetivosNpc
    {
        private readonly List<ObjetivoPriorizadoNpc> objetivos = new();

        public IReadOnlyList<ObjetivoPriorizadoNpc> Objetivos => this.objetivos;

        public void Agregar(ObjetivoPriorizadoNpc objetivo)
        {
            if (objetivo is null)
            {
                throw new ArgumentNullException(nameof(objetivo));
            }

            this.objetivos.Add(objetivo);
        }

        public ResultadoCicloObjetivosNpc EjecutarSiguiente(
            PresupuestoObjetivosNpc presupuesto,
            ContextoEjecucionNpc contexto)
        {
            if (presupuesto is null)
            {
                throw new ArgumentNullException(nameof(presupuesto));
            }

            if (contexto is null)
            {
                throw new ArgumentNullException(nameof(contexto));
            }

            var candidato = this.objetivos
                .Where(o => o.Estado is EstadoObjetivoNpc.Pendiente or EstadoObjetivoNpc.EnCurso)
                .OrderByDescending(o => o.Prioridad)
                .FirstOrDefault();

            if (candidato is null)
            {
                return new ResultadoCicloObjetivosNpc(null, Array.Empty<PasoPlan>(), "sin_objetivos_pendientes");
            }

            if (!presupuesto.PuedeConsumir(candidato.Origen, candidato.CostePresupuesto))
            {
                candidato.Estado = EstadoObjetivoNpc.OmitidoPorPresupuesto;
                candidato.Motivo = "presupuesto_insuficiente";
                return new ResultadoCicloObjetivosNpc(candidato, Array.Empty<PasoPlan>(), "presupuesto_insuficiente");
            }

            var planResuelto = RegistroHabilidadesNpc.ResolverPlan(candidato.Pasos, contexto, out var faltas);
            if (faltas.Count > 0 || planResuelto.Count == 0)
            {
                candidato.Estado = EstadoObjetivoNpc.Bloqueado;
                candidato.Motivo = faltas.FirstOrDefault() ?? "plan_vacio";
                return new ResultadoCicloObjetivosNpc(candidato, Array.Empty<PasoPlan>(), candidato.Motivo);
            }

            candidato.Estado = EstadoObjetivoNpc.EnCurso;
            var ejecutados = new List<PasoPlan>(planResuelto.Count);

            foreach (var paso in planResuelto)
            {
                if (!EjecutarPasoIndividual(paso, contexto)
                    || !RegistroHabilidadesNpc.VerificarPostcondicion(paso, contexto))
                {
                    candidato.Estado = EstadoObjetivoNpc.Bloqueado;
                    candidato.Motivo = contexto.Medios.MotivoBloqueoRuta ?? $"fallo_en_{paso.Accion}";
                    return new ResultadoCicloObjetivosNpc(candidato, ejecutados, candidato.Motivo);
                }

                ejecutados.Add(paso);
            }

            presupuesto.Consumir(candidato.CostePresupuesto);
            candidato.Estado = EstadoObjetivoNpc.Completado;
            candidato.Motivo = "completado";
            return new ResultadoCicloObjetivosNpc(candidato, ejecutados, "completado");
        }

        private static bool EjecutarPasoIndividual(PasoPlan paso, ContextoEjecucionNpc ctx)
        {
            switch (paso.Accion)
            {
                case "ir_a":
                {
                    var lugar = ctx.Perfil.Lexico.Lugares.FirstOrDefault(l => l.Id == paso.Lugar);
                    return lugar is not null && ctx.Medios.IniciarRutaHacia(lugar, 2);
                }
                case "sentarse":
                {
                    var lugar = ctx.Perfil.Lexico.Lugares.FirstOrDefault(l => l.Id == paso.Lugar);
                    return lugar is not null && ctx.Medios.AdoptarPosturaSentada(lugar, 2);
                }
                case "mirar":
                    return !string.IsNullOrWhiteSpace(paso.Objetivo) && ctx.Medios.IntentarMirarObjetivo(paso.Objetivo);
                case "dibujar":
                    return ctx.Medios.IniciarDibujo(paso.Obra);
                case "guardar_cuaderno":
                case "levantar_la_vista":
                    ctx.Medios.DetenerAnimacionActividad();
                    return true;
                case "gesto":
                    return !string.IsNullOrWhiteSpace(paso.Tipo) && ctx.Medios.HacerGesto(paso.Tipo);
                case "murmurar":
                    return !string.IsNullOrWhiteSpace(paso.Texto) && ctx.Medios.Murmurar(paso.Texto);
                case "esperar":
                    return true;
                case "volver_a_rutina":
                    return ctx.Medios.VolverARutina();
                default:
                    return false;
            }
        }
    }
}
