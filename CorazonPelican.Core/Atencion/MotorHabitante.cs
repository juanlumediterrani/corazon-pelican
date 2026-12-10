using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CorazonPelican.Core.Api;
using CorazonPelican.Core.Config;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Intencion;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Observabilidad;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Sensorio;
using CorazonPelican.Core.Sensorio.Prosa;
using CorazonPelican.Core.Tiempo;
using CorazonPelican.Core.Idioma;

namespace CorazonPelican.Core.Atencion
{
    /// <summary>Resultado de ejecutar un paso del bucle sensorio → atención → pulso de un personaje.</summary>
    public sealed record ResultadoPasoHabitante(
        EscenaGenerada? Escena,
        IReadOnlyList<Pulso> Pulsos,
        IReadOnlyList<Disparo> Disparos,
        IReadOnlyList<EntidadEnBanda> Bandas);

    /// <summary>Resultado de forzar un pulso manual (<c>cp_pulso</c>).</summary>
    public sealed record ResultadoPulsoForzado(
        bool Emitido,
        Pulso? Pulso,
        EscenaGenerada? Escena,
        string? MotivoRechazo)
    {
        public static ResultadoPulsoForzado Exito(Pulso pulso, EscenaGenerada escena)
            => new(Emitido: true, pulso, escena, MotivoRechazo: null);

        public static ResultadoPulsoForzado Rechazado(string motivo)
            => new(Emitido: false, Pulso: null, Escena: null, motivo);
    }

    /// <summary>
    /// Orquestador puro del ciclo por personaje (ADS §4): sensorio (saliencia, novedad, bandas),
    /// memoria de trabajo (búfer, huella), disparadores, generación de escena/pulso, diario y telemetría.
    /// No depende de SMAPI ni contiene lógica específica de ningún personaje.
    /// </summary>
    public sealed class MotorHabitante
    {
        /// <summary>Minutos de juego durante los que no se vuelve a anunciar la llegada de un granjero que acaba de irse.</summary>
        public const int EnfriamientoLlegadaMin = 30;

        private readonly TelemetriaJsonl? telemetria;
        private readonly MedidorCosteBucle? medidor;
        private readonly Func<Pulso, Pulso>? publicarPulso;
        private readonly int tamanoMaxMemoriaKB;
        private readonly int tiempoMaxRespuestaMs;
        private readonly string modoValidacionMenciones;
        private readonly Bufer pendientesDiario;
        private readonly Dictionary<string, Banda> bandasRegistradasBufer = new(StringComparer.Ordinal);
        private readonly HashSet<string> objetosRegistradosBuferDia = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, GranjeroEnMapa> granjerosEnMapa = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> ultimaMarchaGranjero = new(StringComparer.Ordinal);
        private string? ubicacionGranjeros;
        private readonly HashSet<string> compromisosAvisados = new(StringComparer.Ordinal);
        private readonly Dictionary<long, HashSet<string>> iniciativasOfrecidasPorPulso = new();
        private readonly RastreadorTasaMenciones rastreadorMenciones = new();
        private int? ultimoDiaBufer;
        private int? ultimoDiaAgenda;
        private long siguientePulsoId = 1;
        private long? bloqueoSinReemplazoDesdeMs;

        public MotorHabitante(
            PerfilPersonaje perfil,
            PlantillasProsa plantillas,
            EstadoPersonaje estado,
            ModoReloj modoReloj = ModoReloj.Vanilla,
            TelemetriaJsonl? telemetria = null,
            MedidorCosteBucle? medidor = null,
            Func<Pulso, Pulso>? publicarPulso = null,
            int? maxEntradasBufer = null,
            int tamanoMaxMemoriaKB = 512,
            int tiempoMaxRespuestaMs = 8000,
            string modoValidacionMenciones = CorazonConfig.ValidacionMencionesRechazar)
        {
            this.Perfil = perfil ?? throw new ArgumentNullException(nameof(perfil));
            this.Plantillas = plantillas ?? throw new ArgumentNullException(nameof(plantillas));
            this.Estado = estado ?? throw new ArgumentNullException(nameof(estado));
            foreach (var (claveRel, rel) in this.Estado.Relaciones)
            {
                if (!string.IsNullOrWhiteSpace(claveRel)
                    && rel is not null
                    && GestorRelaciones.EsNombrePersonaValido(rel.Nombre))
                {
                    this.nombresPersonasConocidos[claveRel.Trim()] = rel.Nombre!.Trim();
                }
            }
            if (tamanoMaxMemoriaKB <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(tamanoMaxMemoriaKB));
            }

            if (tiempoMaxRespuestaMs <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(tiempoMaxRespuestaMs));
            }

            this.ModoReloj = modoReloj;
            this.telemetria = telemetria;
            this.medidor = medidor;
            this.publicarPulso = publicarPulso;
            this.tamanoMaxMemoriaKB = tamanoMaxMemoriaKB;
            this.tiempoMaxRespuestaMs = tiempoMaxRespuestaMs;
            this.modoValidacionMenciones = string.Equals(modoValidacionMenciones, CorazonConfig.ValidacionMencionesAviso, StringComparison.OrdinalIgnoreCase)
                ? CorazonConfig.ValidacionMencionesAviso
                : CorazonConfig.ValidacionMencionesRechazar;

            var configAtencion = perfil.ObtenerConfigAtencion();
            var topeBufer = maxEntradasBufer ?? configAtencion.BuferMaxEntradas;

            this.Novedad = new Novedad();
            this.ClasificadorBandas = new ClasificadorBandas(perfil.Umbrales);
            this.Bufer = new Bufer(topeBufer, configAtencion.BuferVentanaRecienteMin, configAtencion.BuferSemividaAntiguasMin);
            this.pendientesDiario = new Bufer(Math.Max(topeBufer, 64), configAtencion.BuferVentanaRecienteMin, configAtencion.BuferSemividaAntiguasMin);
            this.Huella = new HuellaAtencion(configAtencion.HuellaSemividaMin);
            this.Disparadores = new Disparadores(perfil, modoReloj, estado.Contadores);
            this.Disparadores.CompromisoSinCupo += disparo =>
            {
                if (!string.IsNullOrWhiteSpace(disparo.Ref))
                {
                    GestorCompromisos.RegistrarPeticionProrroga(
                        this.Estado,
                        disparo.Ref,
                        new TiempoJuego { Dia = disparo.Dia, Hora = disparo.Hora });
                }
            };
            this.LugaresOfrecidos = perfil.Lexico.OfrecerLugares(_ => true);
            this.ContextoRutina = new ContextoRutina(Math.Max(1, estado.Contadores?.Dia ?? 1));
            this.Reflejos = new EvaluadorReflejos(perfil);
            this.Disparadores.DebeOmitirAnticipacion = (dia, refJugador) => this.Dialogo.TieneDialogoListoOConsumido(dia, refJugador);
        }

        public PerfilPersonaje Perfil { get; }

        public PlantillasProsa Plantillas { get; }

        public SesionTalla Talla { get; } = new();
        private long ultimoPulsoTalla;

        public EstadoPersonaje Estado { get; }

        public ModoReloj ModoReloj { get; }

        public Novedad Novedad { get; }

        public ClasificadorBandas ClasificadorBandas { get; }

        public Bufer Bufer { get; }

        public HuellaAtencion Huella { get; }

        public Disparadores Disparadores { get; }

        public LugaresOfrecidos LugaresOfrecidos { get; }

        public AgendaDia? AgendaActual { get; private set; }

        public ContextoRutina ContextoRutina { get; }

        public EvaluadorReflejos Reflejos { get; }

        public GestorDialogo Dialogo { get; } = new();

        public bool EstaMenteCaida => this.menteCaidaReportada;

        public bool AnticipacionHabilitada
        {
            get => this.Disparadores.AnticipacionHabilitada;
            set => this.Disparadores.AnticipacionHabilitada = value;
        }

        public event Action<DesenlaceDialogoTurno>? ResultadoDialogoDisponible;

        /// <summary>Se emite cuando queda listo un diálogo precalculado para ofrecer al instante al hablar (CP-612).</summary>
        public event Action<int, DialogoPreparado>? DialogoPreparadoDisponible;

        /// <summary>Se emite cuando el cuerpo completa <c>acercarse_a</c> alcanzando al jugador objetivo (CP-613).</summary>
        public event Action<string>? AcercamientoAlJugadorCompletado;

        /// <summary>Idioma activo de la UI del juego para los pulsos emitidos por el motor (CP-612).</summary>
        public string Idioma { get; set; } = "es";

        /// <summary>Se emite cuando un pulso anticipado se cancela antes de que haya encuentro (pulsoId, interlocutorRef, motivo).</summary>
        public event Action<long, string, string>? AnticipacionCancelada;

        /// <summary>Se emite al enseñar, regalar o vender una obra literaria del portafolio (acto, obra, destinatarioRef).</summary>
        public event Action<string, ObraPortafolio, string?>? ObraTextoEntregada;

        /// <summary>
        /// Se emite al enseñar, regalar o vender cualquier obra del portafolio, literaria o visual (acto, obra, destinatarioRef).
        /// El host la traduce con <see cref="PlanificadorEntregaObra.Planificar"/> en lectura, sprite, carta o mueble (CP-417).
        /// </summary>
        public event Action<string, ObraPortafolio, string?>? ObraEntregada;

        /// <summary>Se emite cuando la escultura sobre la mesa cambia o se archiva despejando la mesa (CP-414).</summary>
        public event Action<PiezaTallada?>? EsculturaActualizada;

        /// <summary>Se emite cuando cambia lo expuesto en casa: exponer, retirar o regalar/vender una obra expuesta (CP-418).</summary>
        public event Action? ExposicionActualizada;

        public RastreadorTasaMenciones RastreadorMenciones => this.rastreadorMenciones;

        public Observacion? UltimaObservacion { get; private set; }

        public EscenaGenerada? UltimaEscena { get; private set; }

        public string Epoca { get; set; } = "local";

        /// <summary>Estado de atención vigente del cuerpo (p. ej. estrecha al dibujar, abierta al pasear o levantar la vista).</summary>
        public EstadoAtencion EstadoAtencionActual { get; set; } = EstadoAtencion.Abierta;

        /// <summary>Referencia de entidad enfocada por <c>mirar</c>, o <c>null</c> tras <c>levantar_la_vista</c> (GSS §3.6).</summary>
        public string? FocoSensorioRef { get; set; }

        /// <summary>Obra activa mientras el personaje está dibujando.</summary>
        public string? ObraEnCursoActual { get; set; }

        /// <summary>Intención activa en curso sobre el personaje, si la hay.</summary>
        public IntencionPersonaje? IntencionActivaVigente { get; private set; }

        /// <summary>Ejecutor del cuerpo conectado a este motor, si se vinculó (CP-302).</summary>
        public EjecutorCuerpo? EjecutorCuerpo { get; private set; }

        /// <summary>Indica si la mente externa está habilitada para gobernar el cuerpo (R-11, CP-303).</summary>
        public bool MenteHabilitada { get; set; } = true;

        /// <summary>Último motivo por el que el motor degradó al personaje a su rutina canónica (CP-303).</summary>
        public string? UltimoMotivoDegradacion { get; private set; }

        /// <summary>Instante en milisegundos reales de la última degradación a rutina.</summary>
        public long? UltimaDegradacionMs { get; private set; }

        /// <summary>Número total de degradaciones automáticas a rutina ejecutadas en la sesión.</summary>
        public int TotalDegradaciones { get; private set; }

        /// <summary>Evento emitido cuando el motor devuelve automáticamente al personaje a su horario canónico (CP-303).</summary>
        public event Action<string, long>? DegradadoARutina;

        private Func<long>? relojMotorMs;
        private long? ultimoContactoMenteMs;
        private long? pulsoPendienteDesdeMs;
        private long? pulsoPendienteId;
        private bool menteCaidaReportada;
        private string? errorModuloPendiente;
        private bool hayCambiosRutinaActivos;
        private readonly HashSet<string> hitosSustituidosLanzados = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (string Objeto, string? Gusto)> ultimosRegalosObservados = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> nombresPersonasConocidos = new(StringComparer.Ordinal);

        public bool EnNightHold { get; set; }

        public bool EsFestivalHoy { get; set; }

        /// <summary>Registra actividad reciente del proceso de la mente (latido, consulta o respuesta).</summary>
        public void NotificarActividadMente(long ahoraMs, long? ultimoSincePulsos = null)
        {
            this.ultimoContactoMenteMs = ahoraMs;
            this.menteCaidaReportada = false;
            if (ultimoSincePulsos is long since
                && this.pulsoPendienteId is long pendienteId
                && since >= pendienteId)
            {
                this.pulsoPendienteDesdeMs = null;
                this.pulsoPendienteId = null;
            }
        }

        /// <summary>
        /// Registra que la mente envió una respuesta HTTP en la época vigente (incluso si fue rechazada
        /// antes de aplicarse al cuerpo), limpiando la espera del pulso pendiente.
        /// </summary>
        public void NotificarRespuestaRecibida(long? ahoraMs = null)
        {
            var ms = ahoraMs ?? this.relojMotorMs?.Invoke();
            if (ms is long msActual)
            {
                this.ultimoContactoMenteMs = msActual;
            }

            this.pulsoPendienteDesdeMs = null;
            this.pulsoPendienteId = null;
            this.menteCaidaReportada = false;
        }

        /// <summary>Notifica que el proceso de la mente ha caído o cerrado conexión.</summary>
        public void NotificarMenteCaida(long ahoraMs)
        {
            this.menteCaidaReportada = true;
            if (this.EstaReclamadoOActuando())
            {
                this.DegradarARutina("mente_caida", ahoraMs);
            }
        }

        /// <summary>Notifica un fallo de módulo para degradar inmediatamente el personaje a su horario vanilla (CP-303).</summary>
        public void NotificarErrorModulo(string detalle, long ahoraMs)
        {
            this.errorModuloPendiente = string.IsNullOrWhiteSpace(detalle) ? "error_modulo" : detalle;
            this.DegradarARutina("error_modulo", ahoraMs);
        }

        /// <summary>Desactiva la mente en caliente (<c>cp_mente off</c>) y devuelve inmediatamente el personaje a su rutina si estaba reclamado.</summary>
        public bool DesactivarMente(long ahoraMs)
        {
            this.MenteHabilitada = false;
            return this.DegradarARutina("mente_deshabilitada", ahoraMs);
        }

        /// <summary>
        /// Cancela cualquier plan o intención activa, detiene animaciones de actividad y devuelve al personaje
        /// a su tramo vigente del horario canónico si estaba reclamado o actuando (CP-303, R-11).
        /// </summary>
        public bool DegradarARutina(string motivo, long ahoraMs)
        {
            this.Talla.Cancelar();
            var motivoNormalizado = string.IsNullOrWhiteSpace(motivo) ? "degradacion" : motivo.Trim();
            this.pulsoPendienteDesdeMs = null;
            this.pulsoPendienteId = null;
            this.menteCaidaReportada = false;
            this.errorModuloPendiente = null;

            var teniaIntencion = this.IntencionActivaVigente is { EstaActiva: true } || this.Estado.IntencionActiva is not null;
            if (this.IntencionActivaVigente is { EstaActiva: true } activa)
            {
                activa.Sustituir(this.UltimaObservacion, null, ahoraMs);
            }

            this.IntencionActivaVigente = null;
            this.Estado.IntencionActiva = null;
            this.EstadoAtencionActual = EstadoAtencion.Abierta;
            this.FocoSensorioRef = null;
            this.ObraEnCursoActual = null;

            var actuabaEnCuerpo = false;
            if (this.EjecutorCuerpo is not null)
            {
                var medios = this.EjecutorCuerpo.Contexto.Medios;
                actuabaEnCuerpo = this.EjecutorCuerpo.Ocupado
                    || this.EjecutorCuerpo.Continua is not null
                    || this.EjecutorCuerpo.Sentada
                    || medios.EstaReclamado
                    || medios.EstaEnAnimacionActividad;

                this.EjecutorCuerpo.CancelarPlan();
                this.EjecutorCuerpo.Contexto.AccionContinua = null;
                this.EjecutorCuerpo.Contexto.ObraEnCurso = null;
                this.EjecutorCuerpo.Contexto.Sentada = false;
                this.EjecutorCuerpo.Contexto.FocoObjetivoRef = null;
                this.EjecutorCuerpo.Contexto.EstadoAtencion = EstadoAtencion.Abierta;

                if (actuabaEnCuerpo || this.hayCambiosRutinaActivos)
                {
                    if (medios.EstaEnAnimacionActividad)
                    {
                        medios.DetenerAnimacionActividad();
                    }

                    medios.DetenerMovimiento();
                    if (this.hayCambiosRutinaActivos)
                    {
                        medios.RestaurarHorarioCanonico();
                    }

                    medios.VolverARutina();
                }
            }

            var teniaCambios = this.hayCambiosRutinaActivos;
            this.hayCambiosRutinaActivos = false;

            if (!teniaIntencion && !actuabaEnCuerpo && !teniaCambios)
            {
                return false;
            }

            this.UltimoMotivoDegradacion = motivoNormalizado;
            this.UltimaDegradacionMs = ahoraMs;
            this.TotalDegradaciones++;
            this.DegradadoARutina?.Invoke(motivoNormalizado, ahoraMs);
            return true;
        }

        /// <summary>
        /// Ejecuta un reinicio técnico «off-role» completo (p. ej. salto manual del reloj con <c>/time</c> o
        /// <c>p4e_time</c>): corta la intención y el plan en curso, cancela diálogos abiertos, limpia búfer/disparadores,
        /// restablece el presupuesto del día y libera el control del NPC para dejarlo en una instancia limpia (CP-611).
        /// </summary>
        public bool RestablecerOffRole(
            int dia,
            int nuevaHora,
            long ahoraMs,
            HorarioDia? horario = null,
            bool restaurarRutinaLocal = false)
        {
            this.pulsoPendienteDesdeMs = null;
            this.pulsoPendienteId = null;
            var teniaTallaPendiente = this.Talla.Pendiente;
            this.Talla.Cancelar();
            this.bloqueoSinReemplazoDesdeMs = null;
            this.menteCaidaReportada = false;
            this.errorModuloPendiente = null;

            var teniaEstado = this.EstaReclamadoOActuando()
                || teniaTallaPendiente
                || this.hayCambiosRutinaActivos
                || this.Dialogo.HayTurnoActivo
                || this.Dialogo.PulsoAnticipadoActual is not null;

            if (this.IntencionActivaVigente is { EstaActiva: true } activa)
            {
                activa.Sustituir(this.UltimaObservacion, null, ahoraMs);
            }

            this.IntencionActivaVigente = null;
            this.Estado.IntencionActiva = null;
            this.EstadoAtencionActual = EstadoAtencion.Abierta;
            this.FocoSensorioRef = null;
            this.ObraEnCursoActual = null;
            this.UltimaObservacion = null;
            this.UltimaEscena = null;
            this.AgendaActual = null;
            this.ultimoDiaAgenda = null;
            this.ultimoDiaBufer = null;
            this.bandasRegistradasBufer.Clear();
            this.objetosRegistradosBuferDia.Clear();
            this.ReiniciarGranjerosEnMapa();
            this.compromisosAvisados.Clear();
            this.hitosSustituidosLanzados.Clear();
            this.iniciativasOfrecidasPorPulso.Clear();
            this.Bufer.Limpiar();
            this.pendientesDiario.Limpiar();
            this.Dialogo.Cancelar();

            if (this.EjecutorCuerpo is not null)
            {
                var medios = this.EjecutorCuerpo.Contexto.Medios;
                this.EjecutorCuerpo.CancelarPlan();
                this.EjecutorCuerpo.Contexto.AccionContinua = null;
                this.EjecutorCuerpo.Contexto.ObraEnCurso = null;
                this.EjecutorCuerpo.Contexto.Sentada = false;
                this.EjecutorCuerpo.Contexto.FocoObjetivoRef = null;
                this.EjecutorCuerpo.Contexto.EstadoAtencion = EstadoAtencion.Abierta;

                medios.LiberarControlParaReubicacion();
                if (restaurarRutinaLocal)
                {
                    medios.VolverARutina();
                }
            }

            this.hayCambiosRutinaActivos = false;
            this.Disparadores.ReiniciarOffRole(dia, nuevaHora, horario, ahoraMs);
            this.Estado.Contadores = this.Disparadores.Contadores;

            if (teniaEstado)
            {
                this.UltimoMotivoDegradacion = "reinicio_off_role";
                this.UltimaDegradacionMs = ahoraMs;
                this.TotalDegradaciones++;
                this.DegradadoARutina?.Invoke("reinicio_off_role", ahoraMs);
            }

            return teniaEstado;
        }

        private bool EstaReclamadoOActuando()
        {
            if (this.IntencionActivaVigente is { EstaActiva: true } || this.Estado.IntencionActiva is not null)
            {
                return true;
            }

            if (this.EjecutorCuerpo?.Contexto.Medios.EstaReclamado == true)
            {
                return true;
            }

            if (this.EjecutorCuerpo is null)
            {
                return false;
            }

            var medios = this.EjecutorCuerpo.Contexto.Medios;
            return this.hayCambiosRutinaActivos
                || this.EjecutorCuerpo.Ocupado
                || this.EjecutorCuerpo.Continua is not null
                || medios.EstaReclamado;
        }

        private void EvaluarDegradacionAutomatica(long ahoraMs)
        {
            if (!this.MenteHabilitada)
            {
                if (this.EstaReclamadoOActuando())
                {
                    this.DegradarARutina("mente_deshabilitada", ahoraMs);
                }

                return;
            }

            if (this.errorModuloPendiente is not null)
            {
                this.DegradarARutina("error_modulo", ahoraMs);
                return;
            }

            if (this.menteCaidaReportada)
            {
                if (this.EstaReclamadoOActuando())
                {
                    this.DegradarARutina("mente_caida", ahoraMs);
                }
                else
                {
                    this.menteCaidaReportada = false;
                }

                return;
            }

            if (!this.EstaReclamadoOActuando())
            {
                return;
            }

            var tramoDiezMinMs = HoraJuego.MilisegundosPorDiezMinutos(this.ModoReloj);
            var topePulsoBaseMs = this.ModoReloj == ModoReloj.Pelican
                ? Math.Max((long)this.tiempoMaxRespuestaMs, 60_000L)
                : (long)this.tiempoMaxRespuestaMs;
            var topeCaidaPulsoMs = Math.Min(topePulsoBaseMs, tramoDiezMinMs);

            if (this.pulsoPendienteDesdeMs is long pendienteDesde && ahoraMs - pendienteDesde >= topeCaidaPulsoMs)
            {
                this.DegradarARutina("mente_caida", ahoraMs);
                return;
            }

            if (this.ultimoContactoMenteMs is long ultimoContacto && ahoraMs - ultimoContacto >= tramoDiezMinMs)
            {
                this.DegradarARutina("mente_caida", ahoraMs);
                return;
            }

            if (!this.Disparadores.TieneCupoOrdinarioDisponible
                && (this.EjecutorCuerpo is null || !this.EjecutorCuerpo.Ocupado))
            {
                this.DegradarARutina("sin_presupuesto", ahoraMs);
                return;
            }

            if (this.bloqueoSinReemplazoDesdeMs is long bloqueadoDesde
                && (this.EjecutorCuerpo is null || !this.EjecutorCuerpo.Ocupado)
                && this.pulsoPendienteDesdeMs is null
                && ahoraMs - bloqueadoDesde >= Math.Max(1_000, (long)this.tiempoMaxRespuestaMs))
            {
                this.bloqueoSinReemplazoDesdeMs = null;
                this.DegradarARutina("accion_bloqueada_sin_reemplazo", ahoraMs);
            }
        }

        /// <summary>Vincula un <see cref="EjecutorCuerpo"/> para registrar prosa de acción en el búfer y disparar hitos al terminar planes.</summary>
        public void ConectarEjecutorCuerpo(EjecutorCuerpo ejecutor, Func<long>? relojMs = null)
        {
            this.EjecutorCuerpo = ejecutor ?? throw new ArgumentNullException(nameof(ejecutor));
            this.relojMotorMs = relojMs;

            ejecutor.AccionIniciada += (paso, _) =>
            {
                this.bloqueoSinReemplazoDesdeMs = null;
                this.SincronizarDesdeContextoCuerpo(ejecutor.Contexto);
                var obs = this.UltimaObservacion;
                var dia = obs?.Dia ?? Math.Max(1, this.Estado.Contadores?.Dia ?? 1);
                var hora = obs?.Hora ?? HoraJuego.InicioDia;
                var nombres = obs?.Entidades.ToDictionary(e => e.Ref, e => e.Nombre, StringComparer.Ordinal);
                this.RegistrarAccion(paso, dia, hora, nombresEntidades: nombres);
            };

            ejecutor.AccionBloqueada += (paso, _, ahoraMs) =>
            {
                this.SincronizarDesdeContextoCuerpo(ejecutor.Contexto);
                if (this.IntencionActivaVigente is { EstaActiva: true } activa)
                {
                    activa.Bloquear(this.UltimaObservacion, this.Disparadores, ahoraMs);
                    this.Estado.IntencionActiva = null;
                }

                if (string.Equals(paso.Accion, "acercarse_a", StringComparison.Ordinal))
                {
                    this.DegradarARutina("acercamiento_cancelado", ahoraMs);
                    return;
                }

                this.bloqueoSinReemplazoDesdeMs = ahoraMs;
            };

            ejecutor.AccionTerminada += (paso, _) =>
            {
                this.SincronizarDesdeContextoCuerpo(ejecutor.Contexto);
                if (string.Equals(paso.Accion, "acercarse_a", StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(paso.Objetivo))
                {
                    this.AcercamientoAlJugadorCompletado?.Invoke(paso.Objetivo!);
                }
            };

            ejecutor.PlanTerminado += (idPlan, ahoraMs) =>
            {
                this.SincronizarDesdeContextoCuerpo(ejecutor.Contexto);
                if (this.IntencionActivaVigente is { EstaActiva: true } activa
                    && (string.IsNullOrWhiteSpace(idPlan) || string.Equals(activa.Id, idPlan, StringComparison.Ordinal)))
                {
                    activa.Cumplir();
                    this.Estado.IntencionActiva = null;
                }

                if (ejecutor.UltimoPlanEmitibleComoHito && !string.IsNullOrWhiteSpace(idPlan) && this.UltimaObservacion is { } obs)
                {
                    this.Disparadores.TerminarPlanIntencion(idPlan, obs, ahoraMs);
                }
            };
        }

        private void SincronizarDesdeContextoCuerpo(ContextoEjecucionAccion contexto)
        {
            this.EstadoAtencionActual = contexto.EstadoAtencion;
            this.FocoSensorioRef = contexto.FocoObjetivoRef;
            this.ObraEnCursoActual = contexto.AccionContinua == "dibujar" ? contexto.ObraEnCurso : null;
        }

        /// <summary>
        /// Ejecuta un paso completo del bucle para <paramref name="observacion"/>:
        /// saliencia/novedad, bandas, búfer y huella, disparadores y emisión de escena/pulso/diario.
        /// </summary>
        public ResultadoPasoHabitante ProcesarPaso(
            Observacion observacion,
            HorarioDia? horario,
            long ahoraMs,
            double minutosJuego,
            EstadoAtencion? estadoAtencion = null,
            IReadOnlyDictionary<string, double>? pesosIntencion = null,
            string? intencionActiva = null,
            string? obraEnCurso = null,
            AgendaDia? agendaDia = null,
            IReadOnlyCollection<string>? condicionesDia = null)
        {
            if (observacion is null)
            {
                throw new ArgumentNullException(nameof(observacion));
            }

            this.EvaluarDegradacionAutomatica(ahoraMs);

            if (this.EjecutorCuerpo is not null)
            {
                this.SincronizarDesdeContextoCuerpo(this.EjecutorCuerpo.Contexto);
            }

            var obs = NormalizarObservacion(observacion);
            this.UltimaObservacion = obs;
            this.RegistrarNombresDeObservacion(obs);
            this.SincronizarAgenda(obs.Dia, horario, agendaDia, condicionesDia);
            this.AgendaActual?.SincronizarProgreso(obs.Hora);
            this.AplicarReaccionesRegaloDeObservacion(obs);
            foreach (var ent in obs.Entidades)
            {
                if (ent.Categoria == CategoriaEntidad.Granjero
                    && this.Estado.Relaciones.TryGetValue(ent.Ref, out var relExistente))
                {
                    if (GestorRelaciones.EsNombrePersonaValido(ent.Nombre))
                    {
                        relExistente.Nombre = ent.Nombre.Trim();
                    }

                    if (ent.Corazones is int cor)
                    {
                        relExistente.Corazones = cor;
                    }
                }
            }

            var estadoEfectivo = estadoAtencion ?? (this.EstadoAtencionActual with { Energia = EstadoAtencion.EnergiaPorHora(obs.Hora) });
            var pesosEfectivos = pesosIntencion ?? this.IntencionActivaVigente?.PesosAtencionActivos;
            var intencionEfectiva = this.ResolverObjetivoIntencionActiva(intencionActiva);
            var obraEfectiva = obraEnCurso ?? this.ObraEnCursoActual;

            if (this.ultimoDiaBufer is int diaPrevio && diaPrevio != obs.Dia)
            {
                this.bandasRegistradasBufer.Clear();
                this.objetosRegistradosBuferDia.Clear();
                this.ReiniciarGranjerosEnMapa();
            }

            this.ultimoDiaBufer = obs.Dia;

            var pesosConHumor = this.CalcularPesosAtencionConHumor(obs, pesosEfectivos);
            IReadOnlyList<DesgloseSaliencia> saliencias;
            using (this.medidor?.Medir("saliencia"))
            {
                var contextoSaliencia = new ContextoSaliencia(
                    this.Perfil.Rasgos,
                    estadoEfectivo,
                    this.Perfil.Umbrales.Periferia,
                    pesosConHumor,
                    this.FocoSensorioRef);
                saliencias = Saliencia.Calcular(obs, contextoSaliencia, this.Novedad);
                this.Novedad.Exponer(obs.Entidades.Select(e => e.Ref), minutosJuego);
            }

            IReadOnlyList<EntidadEnBanda> bandas;
            using (this.medidor?.Medir("bandas"))
            {
                bandas = this.ClasificadorBandas.Clasificar(saliencias);
            }

            using (this.medidor?.Medir("bufer_huella"))
            {
                this.Huella.Observar(obs, bandas, minutosJuego);
                var llegadas = this.PercibirLlegadasYMarchasGranjeros(obs, bandas);
                this.AlimentarBufer(obs, bandas, llegadas);
            }

            if (this.MenteHabilitada && this.EjecutorCuerpo is not null)
            {
                using (this.medidor?.Medir("reflejos"))
                {
                    var humorReflejos = GestorHumor.ObtenerVigente(
                        this.Estado,
                        new TiempoJuego { Dia = obs.Dia, Hora = obs.Hora },
                        this.Perfil.ObtenerConfigHumor(),
                        disiparSiDebil: false);
                    if (this.Reflejos.EvaluarYEjecutar(obs, bandas, this.EjecutorCuerpo, ahoraMs, humorReflejos) is not null)
                    {
                        this.SincronizarDesdeContextoCuerpo(this.EjecutorCuerpo.Contexto);
                        estadoEfectivo = estadoAtencion ?? this.EstadoAtencionActual;
                        obraEfectiva = obraEnCurso ?? this.ObraEnCursoActual;
                    }
                }
            }

            this.GestorRutinaSustituidosEnPaso(obs, ahoraMs);

            GestorCompromisos.Evaluar(this.Estado, obs, this.Disparadores, ahoraMs, this.compromisosAvisados);

            var motivoCancelacionAnticipado = this.Dialogo.EvaluarCancelacionAnticipado(
                obs,
                bandas,
                this.Perfil.Umbrales.Periferia,
                ahoraMs,
                this.tiempoMaxRespuestaMs);
            if (motivoCancelacionAnticipado is not null)
            {
                var cancelado = this.Dialogo.CancelarAnticipado();
                var refCancelado = cancelado?.Interlocutor?.Ref ?? string.Empty;
                this.Disparadores.LimpiarAnticipado(refCancelado);
                this.telemetria?.RegistrarDialogo(
                    this.Perfil.Id,
                    refCancelado,
                    Math.Max(1, obs.Dia),
                    Math.Clamp(obs.Hora, HoraJuego.InicioDia, HoraJuego.FinDia),
                    "anticipacion_cancelada",
                    pulsoId: cancelado?.Id,
                    detalle: motivoCancelacionAnticipado,
                    epoca: this.Epoca);
                this.AnticipacionCancelada?.Invoke(cancelado?.Id ?? 0, refCancelado, motivoCancelacionAnticipado);
            }

            IReadOnlyList<Disparo> disparos;
            using (this.medidor?.Medir("disparadores"))
            {
                disparos = this.Disparadores.Observar(obs, bandas, horario, ahoraMs, minutosJuego);
            }

            GestorProrrogaCartas.PrepararCartasPendientes(this.Estado, this.Perfil, obs.Entidades.Select(e => e.Ref));

            var pulsos = new List<Pulso>();
            EscenaGenerada? escenaEmitida = null;

            if (disparos.Count > 0)
            {
                using (this.medidor?.Medir("pulso_escena"))
                {
                    foreach (var disparo in disparos)
                    {
                        var (pulso, escena) = this.EmitirPulsoDesdeDisparo(
                            obs,
                            disparo,
                            bandas,
                            horario,
                            agendaDia,
                            estadoEfectivo,
                            pesosEfectivos,
                            intencionEfectiva,
                            obraEfectiva,
                            origenTelemetria: disparo.Motivo);
                        pulsos.Add(pulso);
                        escenaEmitida = escena;
                        if (disparo.Anticipado)
                        {
                            this.Dialogo.RegistrarPulsoAnticipado(pulso, obs.Ubicacion, obs.Clima, ahoraMs);
                        }

                        if (this.MenteHabilitada && this.EstaReclamadoOActuando())
                        {
                            this.pulsoPendienteDesdeMs ??= ahoraMs;
                            this.pulsoPendienteId = pulso.Id;
                        }
                    }
                }
            }

            this.Estado.Contadores = this.Disparadores.Contadores;
            return new ResultadoPasoHabitante(escenaEmitida, pulsos, disparos, bandas);
        }

        /// <summary>
        /// Genera la escena actual (<c>cp_escena</c>, <c>GET /api/v1/escena/{personaje}</c>) sin gastar presupuesto,
        /// sin mutar ni reiniciar <see cref="Huella"/>, <see cref="Integrador"/>, <see cref="Novedad"/> ni el diario.
        /// </summary>
        public EscenaGenerada PrevisualizarEscena(
            Observacion observacion,
            EstadoAtencion? estadoAtencion = null,
            IReadOnlyDictionary<string, double>? pesosIntencion = null,
            string? intencionActiva = null,
            string? obraEnCurso = null)
        {
            if (observacion is null)
            {
                throw new ArgumentNullException(nameof(observacion));
            }

            if (this.EjecutorCuerpo is not null)
            {
                this.SincronizarDesdeContextoCuerpo(this.EjecutorCuerpo.Contexto);
            }

            var obs = NormalizarObservacion(observacion);
            var estadoEfectivo = estadoAtencion ?? (this.EstadoAtencionActual with { Energia = EstadoAtencion.EnergiaPorHora(obs.Hora) });
            var pesosEfectivos = pesosIntencion ?? this.IntencionActivaVigente?.PesosAtencionActivos;
            var intencionEfectiva = this.ResolverObjetivoIntencionActiva(intencionActiva);
            var obraEfectiva = obraEnCurso ?? this.ObraEnCursoActual;
            var contextoSaliencia = new ContextoSaliencia(
                this.Perfil.Rasgos,
                estadoEfectivo,
                this.Perfil.Umbrales.Periferia,
                pesosEfectivos,
                this.FocoSensorioRef);

            var saliencias = Saliencia.Calcular(obs, contextoSaliencia, this.Novedad);
            var bandasSinMutar = new ClasificadorBandas(this.Perfil.Umbrales).Clasificar(saliencias);
            var contextoEscena = this.CrearContextoEscena(estadoEfectivo, pesosEfectivos, intencionEfectiva, obraEfectiva);
            return GeneradorEscena.Generar(obs, bandasSinMutar, this.LugaresOfrecidos, this.Plantillas, contextoEscena);
        }

        /// <summary>Construye el DTO <see cref="EscenaActual"/> para <c>GET /api/v1/escena/{personaje}</c> y <c>GET /api/v1/estado/{personaje}</c> sin efectos laterales.</summary>
        public EscenaActual ConstruirEscenaActualApi(Observacion? observacion = null)
        {
            var obs = observacion is null ? this.UltimaObservacion : NormalizarObservacion(observacion);
            var cuerpo = this.ConstruirEstadoCuerpoApi(obs);
            var rutina = this.ConstruirRutinaActualApi();
            var presupuesto = this.ConstruirPresupuestoApi(obs);
            var apertura = this.ConstruirAperturaApi();

            if (obs is null)
            {
                return new EscenaActual
                {
                    Epoca = this.Epoca,
                    Personaje = this.Perfil.Id,
                    ObservacionDisponible = false,
                    Escena = string.Empty,
                    Cuerpo = cuerpo,
                    Rutina = rutina,
                    Presupuesto = presupuesto,
                    Apertura = apertura,
                };
            }

            var escena = this.PrevisualizarEscena(obs);
            return new EscenaActual
            {
                Epoca = this.Epoca,
                Personaje = this.Perfil.Id,
                ObservacionDisponible = true,
                TiempoJuego = new TiempoJuego { Dia = escena.Apendice.Dia, Hora = escena.Apendice.Hora },
                Ubicacion = obs.Ubicacion,
                Escena = escena.Escena,
                Hechos = escena.ConstruirHechosPulso(),
                Fecha = ConstruirFechaJuegoApi(escena.Apendice.Dia, escena.Apendice.Hora, escena.Apendice.Clima, escena.Apendice.NivelLuz),
                Cuerpo = cuerpo,
                Rutina = rutina,
                Presupuesto = presupuesto,
                Apertura = apertura,
            };
        }

        /// <summary>Construye el resumen agregado del personaje para <c>GET /api/v1/resumen</c> (CP-614).</summary>
        public ResumenPersonajeApi ConstruirResumenPersonaje()
        {
            var obs = this.UltimaObservacion;
            TiempoJuego? ahora = obs is not null
                ? new TiempoJuego { Dia = Math.Max(1, obs.Dia), Hora = Math.Clamp(obs.Hora, HoraJuego.InicioDia, HoraJuego.FinDia) }
                : null;
            var humor = this.Estado.Humor is null
                ? null
                : GestorHumor.ObtenerVigente(this.Estado, ahora ?? this.Estado.Humor.CreadoEn, this.Perfil.ObtenerConfigHumor(), disiparSiDebil: ahora is not null);
            var cont = this.Disparadores.Contadores;

            string? tallaResumen = null;
            if (this.Estado.Escultura is { } pieza)
            {
                var etapaTxt = pieza.Etapa >= 0 && pieza.Etapa < SesionTalla.Etapas.Count
                    ? SesionTalla.Etapas[pieza.Etapa]
                    : pieza.Etapa.ToString();
                tallaResumen = $"{pieza.Motivo} ({etapaTxt} · {pieza.Etapa + 1}/{SesionTalla.Etapas.Count})";
            }

            return new ResumenPersonajeApi
            {
                Personaje = this.Perfil.Id,
                Ubicacion = obs?.Ubicacion,
                HumorResumen = humor?.Resumen,
                HumorIntensidad = humor?.Intensidad,
                HumorValencia = humor?.Valencia,
                Controlado = this.EjecutorCuerpo?.Contexto.Medios.EstaReclamado ?? false,
                MenteHabilitada = this.MenteHabilitada,
                MenteCaida = this.menteCaidaReportada,
                IntencionActiva = this.ResolverObjetivoIntencionActiva(),
                PulsosGastados = cont?.OrdinariosLibresGastados ?? 0,
                PulsosMax = this.Disparadores.CupoOrdinarioDia,
                ObrasTotal = this.Estado.Portafolio.Count,
                ObrasTerminadas = this.Estado.Portafolio.Count(o => o?.Estado == EstadosObra.Terminada),
                TallaResumen = tallaResumen,
                CompromisosActivos = this.Estado.Compromisos.Count(c =>
                    c is not null && !string.Equals(c.Estado, "incumplido", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(c.Estado, "cumplido", StringComparison.OrdinalIgnoreCase)),
                TotalDegradaciones = this.TotalDegradaciones,
            };
        }

        internal static FechaJuegoApi ConstruirFechaJuegoApi(int dia, int hora, string? clima, string? nivelLuz)
        {
            var diaValido = Math.Max(1, dia);
            var horaValida = Math.Clamp(hora, HoraJuego.InicioDia, HoraJuego.FinDia);
            var (estacion, diaEstacion, anio, diaSemana) = PlantillasProsa.CalendarioDe(diaValido);
            return new FechaJuegoApi
            {
                Estacion = estacion,
                DiaEstacion = diaEstacion,
                Anio = anio,
                DiaSemana = diaSemana,
                HoraTexto = $"{(horaValida / 100) % 24:00}:{Math.Abs(horaValida % 100):00}",
                Franja = PlantillasProsa.ClaveFranja(horaValida),
                Clima = clima ?? string.Empty,
                NivelLuz = nivelLuz ?? string.Empty,
            };
        }

        private EstadoCuerpoApi ConstruirEstadoCuerpoApi(Observacion? obs)
        {
            var energia = obs is not null ? EstadoAtencion.EnergiaPorHora(obs.Hora) : this.EstadoAtencionActual.Energia;
            return new EstadoCuerpoApi
            {
                Controlado = this.EjecutorCuerpo?.Contexto.Medios.EstaReclamado ?? false,
                Ocupado = this.EjecutorCuerpo?.Ocupado ?? false,
                Sentada = this.EjecutorCuerpo?.Sentada ?? false,
                AccionContinua = this.EjecutorCuerpo?.Continua ?? this.EjecutorCuerpo?.Contexto.AccionContinua,
                ObraEnCurso = this.ObraEnCursoActual,
                IntencionActivaId = this.ResolverIdIntencionActiva(),
                IntencionActivaObjetivo = this.ResolverObjetivoIntencionActiva(),
                Energia = energia,
                Atencion = this.EstadoAtencionActual.Apertura < 0.9 ? "estrecha" : "abierta",
                MenteHabilitada = this.MenteHabilitada,
                MenteCaida = this.menteCaidaReportada,
                UltimoMotivoDegradacion = this.UltimoMotivoDegradacion,
                TotalDegradaciones = this.TotalDegradaciones,
            };
        }

        private RutinaActualApi ConstruirRutinaActualApi()
        {
            var agenda = this.AgendaActual?.Entradas
                .OrderBy(e => e.Hora)
                .Select(e => new EntradaAgendaEstadoApi
                {
                    Hito = e.Hito,
                    Hora = e.Hora,
                    Prosa = e.Prosa,
                    Estado = e.Estado,
                    Anotacion = e.IdAnotacion,
                })
                .ToList() ?? new List<EntradaAgendaEstadoApi>();

            return new RutinaActualApi
            {
                ClaveHorario = this.AgendaActual?.ClaveHorario,
                NightHold = this.EnNightHold,
                Festival = this.EsFestivalHoy,
                Agenda = agenda,
            };
        }

        private PresupuestoApi ConstruirPresupuestoApi(Observacion? obs)
        {
            var cont = this.Disparadores.Contadores;
            var dia = cont?.Dia ?? Math.Max(1, obs?.Dia ?? 1);
            return new PresupuestoApi
            {
                Dia = dia,
                OrdinariosGastados = cont?.OrdinariosLibresGastados ?? 0,
                OrdinariosMax = this.Disparadores.CupoOrdinarioDia,
                ExtrasCompromisosGastados = cont?.ExtrasCompromisosGastados ?? 0,
                ExtrasCompromisosMax = this.Disparadores.ExtraCompromisosDia,
                DespertarEmitido = cont?.DespertarEmitido ?? false,
                AcostarseEmitido = cont?.AcostarseEmitido ?? false,
                Interlocuciones = cont?.Interlocuciones ?? 0,
                Anticipaciones = cont?.Anticipaciones ?? 0,
            };
        }

        private List<NivelAperturaApi> ConstruirAperturaApi()
            => this.Perfil.Apertura
                .OrderBy(a => a.DesdeCorazones)
                .Select(a => new NivelAperturaApi
                {
                    DesdeCorazones = a.DesdeCorazones,
                    Ensenar = a.Ensenar,
                    Encargos = a.Encargos,
                    Regalar = a.Regalar,
                })
                .ToList();

        /// <summary>
        /// Fuerza un pulso manual (<c>cp_pulso</c>) respetando la contabilidad del presupuesto ordinario.
        /// Si el saldo ordinario está agotado, devuelve un resultado rechazado sin consumir ni emitir pulso.
        /// </summary>
        public ResultadoPulsoForzado ForzarPulso(
            Observacion observacion,
            long ahoraMs,
            string motivo = "manual",
            EstadoAtencion? estadoAtencion = null,
            IReadOnlyDictionary<string, double>? pesosIntencion = null,
            string? intencionActiva = null,
            string? obraEnCurso = null,
            HorarioDia? horario = null,
            AgendaDia? agendaDia = null)
        {
            if (observacion is null)
            {
                throw new ArgumentNullException(nameof(observacion));
            }

            var obs = NormalizarObservacion(observacion);
            this.UltimaObservacion = obs;
            this.SincronizarAgenda(obs.Dia, horario, agendaDia);

            var disparo = this.Disparadores.ForzarPulso(obs, ahoraMs, motivo);
            this.Estado.Contadores = this.Disparadores.Contadores;

            if (disparo is null)
            {
                return ResultadoPulsoForzado.Rechazado(
                    "Presupuesto ordinario de pulsos agotado para el día actual.");
            }

            var contextoSaliencia = new ContextoSaliencia(
                this.Perfil.Rasgos,
                estadoAtencion ?? EstadoAtencion.Abierta,
                this.Perfil.Umbrales.Periferia,
                pesosIntencion);
            var saliencias = Saliencia.Calcular(obs, contextoSaliencia, this.Novedad);
            var bandas = new ClasificadorBandas(this.Perfil.Umbrales).Clasificar(saliencias);

            var (pulso, escena) = this.EmitirPulsoDesdeDisparo(
                obs,
                disparo,
                bandas,
                horario,
                agendaDia,
                estadoAtencion,
                pesosIntencion,
                intencionActiva,
                obraEnCurso,
                origenTelemetria: disparo.Detalle ?? "manual");

            this.Estado.Contadores = this.Disparadores.Contadores;
            return ResultadoPulsoForzado.Exito(pulso, escena);
        }

        /// <summary>
        /// Cierra el día si el personaje aún no emitió su cadena de acostarse (p. ej. <c>DayEnding</c>).
        /// </summary>
        public Pulso? ProcesarFinDeDia(
            Observacion observacion,
            long ahoraMs,
            EstadoAtencion? estadoAtencion = null,
            IReadOnlyDictionary<string, double>? pesosIntencion = null,
            string? intencionActiva = null,
            string? obraEnCurso = null,
            HorarioDia? horario = null,
            AgendaDia? agendaDia = null)
        {
            if (observacion is null)
            {
                throw new ArgumentNullException(nameof(observacion));
            }

            var obs = NormalizarObservacion(observacion);
            this.UltimaObservacion = obs;
            this.SincronizarAgenda(obs.Dia, horario, agendaDia);

            var disparo = this.Disparadores.FinDeDia(obs, ahoraMs);
            this.Estado.Contadores = this.Disparadores.Contadores;
            if (disparo is null)
            {
                return null;
            }

            var contextoSaliencia = new ContextoSaliencia(
                this.Perfil.Rasgos,
                estadoAtencion ?? EstadoAtencion.Abierta,
                this.Perfil.Umbrales.Periferia,
                pesosIntencion);
            var saliencias = Saliencia.Calcular(obs, contextoSaliencia, this.Novedad);
            var bandas = new ClasificadorBandas(this.Perfil.Umbrales).Clasificar(saliencias);

            var (pulso, _) = this.EmitirPulsoDesdeDisparo(
                obs,
                disparo,
                bandas,
                horario,
                agendaDia,
                estadoAtencion,
                pesosIntencion,
                intencionActiva,
                obraEnCurso,
                origenTelemetria: "fin_de_dia");

            this.Estado.Contadores = this.Disparadores.Contadores;
            return pulso;
        }

        /// <summary>Registra en el búfer (y pendiente de diario) una acción ejecutada por el propio personaje.</summary>
        public bool RegistrarAccion(PasoPlan paso, int dia, int hora, double saliencia = 0.8, IReadOnlyDictionary<string, string>? nombresEntidades = null)
        {
            if (paso is null)
            {
                throw new ArgumentNullException(nameof(paso));
            }

            var diaValido = Math.Max(1, dia);
            var horaValida = Math.Clamp(hora, HoraJuego.InicioDia, HoraJuego.FinDia);
            var registrada = this.Bufer.RegistrarAccion(paso, diaValido, horaValida, this.Plantillas, saliencia, this.LugaresOfrecidos, nombresEntidades);
            if (registrada)
            {
                this.pendientesDiario.RegistrarAccion(paso, diaValido, horaValida, this.Plantillas, saliencia, this.LugaresOfrecidos, nombresEntidades);
            }

            return registrada;
        }

        /// <summary>
        /// Valida atómicamente una respuesta de la mente contra <paramref name="pulso"/>, el perfil y el
        /// estado vigente (origen de diario, intención, cambios de rutina, actos y memoria) y, solo si todo
        /// es válido, aplica los cambios en el orden intención/agenda → actos → memoria (ADS §4.1, CP-213).
        /// </summary>
        public Resultado AplicarRespuesta(Pulso pulso, Respuesta respuesta)
        {
            if (pulso is null)
            {
                throw new ArgumentNullException(nameof(pulso));
            }

            if (respuesta is null)
            {
                throw new ArgumentNullException(nameof(respuesta));
            }

            if (!this.MenteHabilitada)
            {
                var rechazoMenteOff = Resultado.Rechazar(new MotivoRechazo(
                    "mente_deshabilitada",
                    "respuesta",
                    "la mente está deshabilitada y el personaje sigue su rutina canónica"));
                this.telemetria?.RegistrarRechazo(this.Perfil.Id, respuesta.BasadaEn, rechazoMenteOff, pulso.Epoca);
                return rechazoMenteOff;
            }

            var ahoraRespuestaMs = this.relojMotorMs?.Invoke();
            this.NotificarRespuestaRecibida(ahoraRespuestaMs);

            var motivos = new List<MotivoRechazo>();
            var errorOrigen = ValidadorOrigenDiario.Comprobar(pulso, respuesta);
            if (errorOrigen is not null)
            {
                motivos.Add(errorOrigen);
            }

            if (respuesta.Talla is { } opcion && (this.Perfil.MesaTalla == null
                || pulso.Id <= this.ultimoPulsoTalla || pulso.Epoca != this.Epoca
                || !pulso.Hechos.TryGetValue("opciones_talla", out var oferta) || oferta.ValueKind != JsonValueKind.Array
                || !oferta.EnumerateArray().Any(v => v.ValueKind == JsonValueKind.String && v.GetString() == opcion)
                || this.UltimaObservacion?.Dia != pulso.TiempoJuego.Dia
                || !SesionTalla.Opciones(this.Estado.Escultura, pulso.TiempoJuego.Dia).Contains(opcion)))
                motivos.Add(new MotivoRechazo("talla_no_disponible", "talla", "la mesa ya no ofrece esa sesión de talla"));

            if (respuesta.Exposicion is { } decisionExposicion)
            {
                var errorExposicion = !pulso.Hechos.ContainsKey("exposicion")
                    ? new MotivoRechazo("exposicion_no_disponible", "exposicion", "en este momento no estás decidiendo qué exponer en casa")
                    : GestorExposicion.Validar(this.Estado, this.Perfil, decisionExposicion);
                if (errorExposicion is not null)
                {
                    motivos.Add(errorExposicion);
                }
            }

            var errorMemoria = AplicadorTurnoDialogo.PrevalidarMemoria(respuesta.Memoria);
            if (errorMemoria is not null)
            {
                motivos.Add(errorMemoria);
            }

            if (respuesta.Humor is not null)
            {
                var errorHumor = GestorHumor.ValidarPropuesta(pulso, respuesta, this.Estado);
                if (errorHumor is not null)
                {
                    motivos.Add(errorHumor);
                }
            }

            if (respuesta.Relacion is not null)
            {
                var errorRelacion = GestorRelaciones.ValidarPropuesta(pulso, respuesta, this.Estado);
                if (errorRelacion is not null)
                {
                    motivos.Add(errorRelacion);
                }
            }

            var diaObra = pulso.TiempoJuego?.Dia is > 0 ? pulso.TiempoJuego.Dia : (this.UltimaObservacion?.Dia ?? 1);
            if (respuesta.Obra is not null)
            {
                var errorObra = GestorPortafolio.ValidarPropuesta(respuesta.Obra, this.Perfil, this.Estado, diaObra);
                if (errorObra is not null)
                {
                    motivos.Add(errorObra);
                }
            }

            if (respuesta.Semillas is not null)
            {
                var errorSemillas = GestorCuaderno.Validar(respuesta.Semillas, this.Estado, diaObra);
                if (errorSemillas is not null)
                {
                    motivos.Add(errorSemillas);
                }
            }

            if (!string.IsNullOrWhiteSpace(respuesta.TallaNota) && respuesta.Talla is null)
            {
                motivos.Add(new MotivoRechazo("talla_nota_sin_talla", "talla_nota", "la intención de talla acompaña a una elección en talla"));
            }

            var obsVigente = this.UltimaObservacion ?? CrearObservacionDesdePulso(pulso);
            var agendaValidacion = this.AgendaActual ?? AgendaDia.DesdeHorario(null, this.Perfil);
            var cambios = respuesta.Intencion?.CambiosRutina;

            IntencionPersonaje? intencionValidada = null;
            if (respuesta.Intencion is not null)
            {
                var idIntencion = $"int-{(respuesta.BasadaEn > 0 ? respuesta.BasadaEn : 1)}";
                long? basadaEn = respuesta.BasadaEn > 0 ? respuesta.BasadaEn : null;
                var obrasConocidas = this.Estado.Portafolio
                    .Select(o => o.ObraId)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .ToList();

                var (creada, resIntencion) = ValidadorIntencion.ValidarYCrear(
                    idIntencion,
                    respuesta.Intencion,
                    obsVigente,
                    this.Perfil,
                    this.LugaresOfrecidos,
                    agendaValidacion,
                    this.ContextoRutina,
                    obrasConocidas: obrasConocidas,
                    basadaEn: basadaEn,
                    acercarsePermitidos: this.iniciativasOfrecidasPorPulso.TryGetValue(pulso.Id, out var permitidos)
                        ? permitidos
                        : Array.Empty<string>());

                if (!resIntencion.EsValido)
                {
                    motivos.AddRange(resIntencion.Motivos);
                }
                else
                {
                    intencionValidada = creada;
                }
            }

            if (pulso.Hito?.Id == HitosRutina.Despertar && respuesta.Agenda is not null)
            {
                var planesPermitidos = this.RecopilarPlanesPermitidos(pulso, intencionValidada);
                motivos.AddRange(ValidadorCambiosRutina.ValidarAgendaDespertar(respuesta.Agenda, agendaValidacion, planesPermitidos));
                ValidarEstadosAlteradosEnAgendaDespertar(respuesta.Agenda, agendaValidacion, cambios, motivos);
            }

            if (respuesta.Actos is { Count: > 0 })
            {
                var contextoActos = new ContextoValidacionActos(
                    obsVigente,
                    this.Perfil,
                    this.LugaresOfrecidos,
                    this.Estado,
                    InterlocutorRef: pulso.Interlocutor?.Ref,
                    Pulso: pulso,
                    Agenda: agendaValidacion,
                    ContextoRutina: this.ContextoRutina);
                var resActos = ValidadorActos.Validar(respuesta.Actos, contextoActos);
                if (!resActos.EsValido)
                {
                    motivos.AddRange(resActos.Motivos);
                }
            }

            var resMenciones = ValidadorMenciones.Validar(pulso, respuesta, this.Estado, this.Perfil, obsVigente);
            var diaMenciones = pulso.TiempoJuego?.Dia is > 0 ? pulso.TiempoJuego.Dia : obsVigente.Dia;
            var estadisticaDia = this.rastreadorMenciones.Registrar(this.Perfil.Id, diaMenciones, resMenciones);
            this.telemetria?.RegistrarTasaMenciones(
                this.Perfil.Id,
                diaMenciones,
                estadisticaDia.MencionesTotales,
                estadisticaDia.MencionesNoAncladas,
                estadisticaDia.TasaNoAncladas,
                resMenciones.MencionesNoAncladas,
                pulso.Epoca,
                this.modoValidacionMenciones);

            if (!resMenciones.EsValido
                && string.Equals(this.modoValidacionMenciones, CorazonConfig.ValidacionMencionesRechazar, StringComparison.Ordinal))
            {
                motivos.AddRange(resMenciones.Motivos);
            }

            if (motivos.Count > 0)
            {
                var rechazo = new Resultado { Estado = Resultado.Rechazada, Motivos = motivos };
                this.telemetria?.RegistrarRechazo(this.Perfil.Id, respuesta.BasadaEn, rechazo, pulso.Epoca);
                return rechazo;
            }

            // Aplicación atómica en orden ADS §4.1: intención/agenda → actos → memoria.
            if (this.AgendaActual is not null && cambios is { Count: > 0 })
            {
                ValidadorCambiosRutina.ValidarYAplicar(cambios, this.AgendaActual, this.Perfil, this.ContextoRutina);
                this.AplicarCambiosRutinaEnCuerpoYMemoria(cambios, obsVigente.Dia);
            }

            if (intencionValidada is not null)
            {
                if (this.IntencionActivaVigente is { EstaActiva: true } anterior)
                {
                    anterior.Sustituir();
                }

                intencionValidada.Activar();
                this.IntencionActivaVigente = intencionValidada;
                this.Estado.IntencionActiva = intencionValidada.AIntencionActivaContrato();

                foreach (var pasoAcercarse in intencionValidada.Plan.Where(p =>
                    string.Equals(p.Accion, "acercarse_a", StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(p.Objetivo)))
                {
                    EvaluadorIniciativaSocial.RegistrarIniciativa(this.Estado, diaMenciones, pasoAcercarse.Objetivo!);
                }

                if (this.EjecutorCuerpo is not null && intencionValidada.Plan.Count > 0)
                {
                    var ahoraMs = this.relojMotorMs?.Invoke() ?? 0;
                    this.Disparadores.IniciarPlanIntencion(intencionValidada.Id, ahoraMs);
                    this.EjecutorCuerpo.EjecutarPlan(intencionValidada.Plan, ahoraMs, intencionValidada.Id);
                }
            }

            if (respuesta.Actos is { Count: > 0 })
            {
                var compromisosCreados = new List<CompromisoEstado>();
                var obrasRegaladas = new List<ObraPortafolio>();
                var obrasVendidas = new List<ObraPortafolio>();
                foreach (var acto in respuesta.Actos)
                {
                    var estabaExpuesta = !string.IsNullOrWhiteSpace(acto.ObraId)
                        && GestorExposicion.EstaExpuesta(ValidadorActos.BuscarObra(this.Estado, acto.ObraId));
                    AplicadorTurnoDialogo.AplicarActo(acto, this.Estado, compromisosCreados, obrasRegaladas, obrasVendidas);
                    if (estabaExpuesta && !GestorExposicion.EstaExpuesta(ValidadorActos.BuscarObra(this.Estado, acto.ObraId!)))
                    {
                        this.ExposicionActualizada?.Invoke();
                    }

                    this.telemetria?.RegistrarActo(this.Perfil.Id, acto, obsVigente.Dia, obsVigente.Hora, aceptado: true);
                    if (acto.Tipo is TiposActo.Ensena or TiposActo.Regala or TiposActo.Vende
                        && !string.IsNullOrWhiteSpace(acto.ObraId)
                        && ValidadorActos.BuscarObra(this.Estado, acto.ObraId) is { } obraAfectada)
                    {
                        var destinatarioObra = acto.Para ?? pulso.Interlocutor?.Ref;
                        this.ObraEntregada?.Invoke(acto.Tipo, obraAfectada, destinatarioObra);
                        if (GestorPortafolio.EsFormatoTexto(obraAfectada.Formato))
                        {
                            this.ObraTextoEntregada?.Invoke(acto.Tipo, obraAfectada, destinatarioObra);
                        }
                    }
                }
            }

            if (respuesta.Memoria is not null)
            {
                var resMemoria = Consolidacion.AplicarMemoria(this.Estado, pulso, respuesta);
                if (!resMemoria.Aceptada && resMemoria.MotivoRechazo is not null)
                {
                    var rechazoMem = Resultado.Rechazar(resMemoria.MotivoRechazo);
                    this.telemetria?.RegistrarRechazo(this.Perfil.Id, respuesta.BasadaEn, rechazoMem, pulso.Epoca);
                    return rechazoMem;
                }
            }

            if (respuesta.Humor is not null)
            {
                var resHumor = GestorHumor.AplicarPropuesta(this.Estado, pulso, respuesta, this.Perfil.ObtenerConfigHumor());
                if (!resHumor.Aceptada && resHumor.MotivoRechazo is not null)
                {
                    var rechazoHumor = Resultado.Rechazar(resHumor.MotivoRechazo);
                    this.telemetria?.RegistrarRechazo(this.Perfil.Id, respuesta.BasadaEn, rechazoHumor, pulso.Epoca);
                    return rechazoHumor;
                }
            }

            if (respuesta.Relacion is not null)
            {
                var errorRelacion = GestorRelaciones.AplicarPropuesta(this.Estado, pulso, respuesta);
                if (errorRelacion is not null)
                {
                    var rechazoRelacion = Resultado.Rechazar(errorRelacion);
                    this.telemetria?.RegistrarRechazo(this.Perfil.Id, respuesta.BasadaEn, rechazoRelacion, pulso.Epoca);
                    return rechazoRelacion;
                }
            }

            if (respuesta.Semillas is { Count: > 0 })
            {
                GestorCuaderno.Anotar(this.Estado, respuesta.Semillas, diaMenciones, obsVigente.Hora);
            }

            string? obraCreadaId = null;
            if (respuesta.Obra is not null)
            {
                var obraCreada = GestorPortafolio.AplicarPropuesta(this.Estado, this.Perfil, pulso, respuesta.Obra);
                obraCreadaId = obraCreada.ObraId;
            }

            if (respuesta.Exposicion is { } exposicion
                && GestorExposicion.Validar(this.Estado, this.Perfil, exposicion) is null)
            {
                // Se revalida tras los actos: un regalo en la misma respuesta puede haber cambiado la obra.
                var obraExpuesta = GestorExposicion.Aplicar(this.Estado, exposicion);
                this.Estado.AgregarEpisodio(
                    diaMenciones,
                    obsVigente.Hora,
                    GestorExposicion.ProsaDiario(exposicion, obraExpuesta, GestorExposicion.BuscarHueco(this.Perfil, exposicion.Hueco)),
                    0.5);
                this.ExposicionActualizada?.Invoke();
            }

            if (respuesta.Talla != null)
            {
                if (string.Equals(respuesta.Talla, SesionTalla.OpcionArchivar, StringComparison.Ordinal))
                {
                    if (this.Talla.Archivar(this.Estado, diaMenciones, obsVigente.Hora))
                    {
                        this.EsculturaActualizada?.Invoke(this.Estado.Escultura);
                    }
                }
                else
                {
                    this.Talla.Elegir(respuesta.Talla, diaMenciones, respuesta.TallaNota);
                }

                this.ultimoPulsoTalla = pulso.Id;
            }

            this.telemetria?.RegistrarRespuesta(respuesta, this.Perfil.Id);

            if (respuesta.Dialogo is not null)
            {
                var preparado = this.Dialogo.AlmacenarPreparado(diaMenciones, respuesta.Dialogo, pulso.Interlocutor?.Ref);
                if (preparado is not null)
                {
                    this.DialogoPreparadoDisponible?.Invoke(diaMenciones, preparado);
                }
            }
            else if (pulso.Anticipado == true && !string.IsNullOrWhiteSpace(respuesta.Frase))
            {
                var preparadoFrase = this.Dialogo.AlmacenarPreparado(
                    diaMenciones,
                    new DialogoPreparado
                    {
                        Para = pulso.Interlocutor?.Ref,
                        Tipo = "afirmacion",
                        Texto = respuesta.Frase.Trim(),
                    },
                    pulso.Interlocutor?.Ref);
                if (preparadoFrase is not null)
                {
                    this.DialogoPreparadoDisponible?.Invoke(diaMenciones, preparadoFrase);
                }
            }

            if (!string.IsNullOrWhiteSpace(respuesta.Frase))
            {
                var ahoraDlgMs = ahoraRespuestaMs ?? 0;
                var presente = this.ComprobarInterlocutorPresenteEnUltimaObs(pulso.Interlocutor?.Ref);
                var resDialogo = this.Dialogo.ProcesarRespuesta(pulso, respuesta, presente, this.Estado, ahoraDlgMs);
                if (resDialogo.Desenlace != DesenlaceTurnoDialogo.Ninguno)
                {
                    if (resDialogo.Desenlace == DesenlaceTurnoDialogo.GuardadaLoQueIbaADecir)
                    {
                        this.telemetria?.RegistrarDialogo(
                            this.Perfil.Id,
                            pulso.Interlocutor?.Ref ?? string.Empty,
                            obsVigente.Dia,
                            obsVigente.Hora,
                            "alejado_memoria",
                            pulsoId: pulso.Id,
                            detalle: resDialogo.RecuerdoGuardado,
                            epoca: this.Epoca);
                    }

                    this.ResultadoDialogoDisponible?.Invoke(resDialogo);
                }
            }

            return new Resultado
            {
                Estado = Resultado.Aceptada,
                ObraId = obraCreadaId,
            };
        }

        /// <summary>
        /// Inicia un turno de diálogo interceptado (CP-503): genera el reflejo inmediato (&lt; 300 ms),
        /// emite o reutiliza el pulso de interlocución con <c>caduca_en_ms</c> y registra en telemetría.
        /// </summary>
        public ReaccionInmediataDialogo IniciarTurnoDialogo(
            Observacion observacion,
            string interlocutorRef,
            string nombreInterlocutor,
            long ahoraMs,
            double reaccionMs = 0,
            bool enEvento = false,
            bool valleyTalkActivo = false,
            int? caducaEnMs = null,
            HorarioDia? horario = null,
            AgendaDia? agendaDia = null)
        {
            if (observacion is null)
            {
                throw new ArgumentNullException(nameof(observacion));
            }

            if (enEvento)
            {
                throw new InvalidOperationException("No se puede iniciar un turno de interlocución durante un evento con guion (CP-503).");
            }

            var decision = GestorDialogo.EvaluarIntercepcion(new ContextoIntercepcionDialogo(
                this.MenteHabilitada,
                this.menteCaidaReportada,
                enEvento,
                valleyTalkActivo));

            if (!decision.Interceptar)
            {
                throw new InvalidOperationException($"Intercepción no permitida: {decision.Motivo}.");
            }

            var obs = NormalizarObservacion(observacion);
            var bandasInterlocucion = this.PrepararEscenaInterlocucion(obs, interlocutorRef, nombreInterlocutor, out var obsInterlocucion);
            this.UltimaObservacion = obsInterlocucion;
            var nombreEfectivo = this.ResolverNombrePersona(interlocutorRef, obsInterlocucion, nombreInterlocutor)
                ?? nombreInterlocutor;
            var efectivoCaducaMs = caducaEnMs ?? this.tiempoMaxRespuestaMs;

            var reaccion = this.Dialogo.IniciarTurno(
                interlocutorRef,
                nombreEfectivo,
                Math.Max(1, obsInterlocucion.Dia),
                this.Plantillas,
                ahoraMs,
                efectivoCaducaMs,
                refInterlocutor =>
                {
                    var disparo = this.Disparadores.Interlocucion(refInterlocutor, obsInterlocucion, ahoraMs);
                    var (pulso, _) = this.EmitirPulsoDesdeDisparo(
                        obsInterlocucion,
                        disparo,
                        bandasInterlocucion,
                        horario,
                        agendaDia,
                        this.EstadoAtencionActual,
                        this.IntencionActivaVigente?.PesosAtencionActivos,
                        this.ResolverObjetivoIntencionActiva(),
                        this.ObraEnCursoActual,
                        origenTelemetria: Motivos.Interlocucion);
                    return pulso;
                },
                ubicacion: obsInterlocucion.Ubicacion,
                clima: obsInterlocucion.Clima);

            this.Disparadores.LimpiarAnticipado(interlocutorRef);

            if (reaccion.ReutilizoAnticipado)
            {
                var anticipada = this.Dialogo.ConsumirRespuestaAnticipadaSiLista(interlocutorPresente: true, this.Estado);
                if (anticipada is { Desenlace: DesenlaceTurnoDialogo.MostrarFrasePensada } && !string.IsNullOrWhiteSpace(anticipada.Frase))
                {
                    reaccion = reaccion with { FraseAnticipada = anticipada.Frase };
                }
            }

            this.telemetria?.RegistrarDialogo(
                this.Perfil.Id,
                interlocutorRef,
                Math.Max(1, obs.Dia),
                Math.Clamp(obs.Hora, HoraJuego.InicioDia, HoraJuego.FinDia),
                reaccion.FraseAnticipada is null ? "reflejo" : "respuesta_pensada",
                pulsoId: reaccion.Pulso?.Id,
                reaccionMs: reaccionMs,
                detalle: reaccion.FraseAnticipada ?? reaccion.LineaBreve,
                epoca: this.Epoca);

            return reaccion;
        }

        /// <summary>
        /// Inicia un turno de diálogo tras recibir un regalo del jugador (ADR-0008, CP-413):
        /// registra el episodio y su reacción emocional en <see cref="GestorHumor"/>, enriquece la
        /// observación con objeto y gusto, y emite el pulso de interlocución con reflejo inmediato.
        /// </summary>
        public ReaccionInmediataDialogo IniciarTurnoRegalo(
            Observacion observacion,
            string interlocutorRef,
            string nombreInterlocutor,
            string? objetoId,
            string objetoNombre,
            string? gusto,
            long ahoraMs,
            double reaccionMs = 0,
            bool enEvento = false,
            bool valleyTalkActivo = false,
            int? caducaEnMs = null,
            HorarioDia? horario = null,
            AgendaDia? agendaDia = null)
        {
            if (observacion is null)
            {
                throw new ArgumentNullException(nameof(observacion));
            }

            var obsNormalizada = NormalizarObservacion(observacion);
            this.RegistrarNombresDeObservacion(obsNormalizada);
            this.RegistrarNombrePersona(interlocutorRef, nombreInterlocutor);
            var nombreLim = this.ResolverNombrePersona(interlocutorRef, obsNormalizada, nombreInterlocutor) ?? interlocutorRef;
            var objLim = string.IsNullOrWhiteSpace(objetoNombre) ? "un regalo" : objetoNombre.Trim();
            var gustoNorm = GustosRegalo.Normalizar(gusto) ?? GustosRegalo.Neutral;
            var sucesoRef = $"suceso:regalo:{obsNormalizada.Dia}:{interlocutorRef}:{objLim}:{ahoraMs}";
            var descripcion = TextosMotor.F("regalo recibido de {0}: {1} ({2})", nombreLim, objLim, GustosRegalo.AProsa(gustoNorm));

            var sucesos = (obsNormalizada.Sucesos ?? Array.Empty<SucesoObservado>())
                .Where(s => !string.Equals(s.Tipo, "regalo", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(s.ActorRef, interlocutorRef, StringComparison.Ordinal))
                .ToList();
            sucesos.Add(new SucesoObservado(
                sucesoRef,
                "regalo",
                descripcion,
                ActorRef: interlocutorRef,
                ObjetoId: string.IsNullOrWhiteSpace(objetoId) ? null : objetoId.Trim(),
                ObjetoNombre: objLim,
                Gusto: gustoNorm));

            var entidades = obsNormalizada.Entidades
                .Where(e => e.Categoria != CategoriaEntidad.Suceso || !e.Ref.StartsWith("suceso:regalo:", StringComparison.Ordinal))
                .ToList();
            entidades.Add(new EntidadObservada(
                sucesoRef,
                CategoriaEntidad.Suceso,
                descripcion,
                obsNormalizada.Ubicacion,
                obsNormalizada.X,
                obsNormalizada.Y,
                new[] { "regalo", "suceso", "persona" },
                Visible: true,
                Distancia: 1.0));

            var obsEnriquecida = obsNormalizada with { Sucesos = sucesos, Entidades = entidades };
            this.AplicarReaccionesRegaloDeObservacion(obsEnriquecida);

            return this.IniciarTurnoDialogo(
                obsEnriquecida,
                interlocutorRef,
                nombreLim,
                ahoraMs,
                reaccionMs,
                enEvento,
                valleyTalkActivo,
                caducaEnMs,
                horario,
                agendaDia);
        }

        public DesenlaceDialogoTurno EvaluarTickDialogo(long ahoraMs, bool interlocutorPresente, int dia, int hora, string interlocutorRef)
        {
            var anticipada = this.Dialogo.ConsumirRespuestaAnticipadaSiLista(interlocutorPresente, this.Estado);
            if (anticipada is not null)
            {
                return anticipada;
            }

            var res = this.Dialogo.EvaluarTick(ahoraMs, interlocutorPresente);
            if (res.Desenlace == DesenlaceTurnoDialogo.CaducadoCaerAVanilla)
            {
                this.menteCaidaReportada = true;
                this.telemetria?.RegistrarDialogo(
                    this.Perfil.Id,
                    interlocutorRef,
                    Math.Max(1, dia),
                    Math.Clamp(hora, HoraJuego.InicioDia, HoraJuego.FinDia),
                    "caducada",
                    detalle: GestorDialogo.TextoCaducado,
                    epoca: this.Epoca);
            }

            return res;
        }

        /// <summary>Genera las opciones de diálogo del jugador desde affordances reales y apertura (CP-504).</summary>
        public IReadOnlyList<OpcionJugador> ConstruirOpcionesJugador(
            int corazones,
            IReadOnlyList<ObjetoInventarioJugador> inventario,
            IReadOnlyList<PropuestaEncargo> encargosDisponibles,
            IReadOnlyList<Lugar>? lugaresCita = null,
            int maxOpciones = 3)
            => GeneradorOpcionesJugador.Generar(new ContextoOpcionesJugador(
                this.Perfil,
                corazones,
                inventario,
                encargosDisponibles,
                lugaresCita,
                maxOpciones,
                HayObraQueEnsenar: this.HayObraQueEnsenar()));

        /// <summary>
        /// El jugador pregunta por una obra expuesta, la pide o quiere comprarla (CP-418): emite un pulso de interlocución
        /// con esa petición; la transferencia, si la hay, la decide el personaje con <c>regala</c>/<c>vende</c>.
        /// </summary>
        public Pulso? PedirSobreObraExpuesta(
            Observacion observacion,
            string interlocutorRef,
            string obraId,
            string opcionId,
            long ahoraMs)
        {
            var obra = string.IsNullOrWhiteSpace(obraId) ? null : ValidadorActos.BuscarObra(this.Estado, obraId);
            if (!GestorExposicion.EstaExpuesta(obra))
            {
                return null;
            }

            var peticion = OpcionesObraExpuesta.PeticionJugador(opcionId, obra!);
            return peticion is null
                ? null
                : this.EnviarTextoLibreJugador(observacion, interlocutorRef, peticion, ahoraMs);
        }

        /// <summary>Indica si el portafolio tiene alguna obra que el personaje podría enseñar ahora (CP-417).</summary>
        public bool HayObraQueEnsenar()
            => this.Estado.Portafolio.Any(o => o is not null
                && !string.IsNullOrWhiteSpace(o.ObraId)
                && EstadosObra.EsEnsenable(o.Estado));

        /// <summary>
        /// El jugador pide «¿Me enseñas en qué trabajas?»: emite un pulso de interlocución con esa petición tal cual,
        /// para que la mente decida si responde con el acto <c>ensena</c> (CP-417). Devuelve <c>null</c> si nada que enseñar.
        /// </summary>
        public Pulso? PedirVerObra(
            Observacion observacion,
            string interlocutorRef,
            long ahoraMs,
            HorarioDia? horario = null,
            AgendaDia? agendaDia = null)
        {
            if (!this.HayObraQueEnsenar())
            {
                return null;
            }

            return this.EnviarTextoLibreJugador(
                observacion,
                interlocutorRef,
                GeneradorOpcionesJugador.EtiquetaPedirVerObra(),
                ahoraMs,
                horario,
                agendaDia);
        }

        /// <summary>
        /// Envía el texto libre o la etiqueta de opción elegida por el jugador hacia la mente tal cual,
        /// aplicando únicamente el recorte a <see cref="GeneradorOpcionesJugador.LongitudMaximaTextoLibre"/>.
        /// </summary>
        public Pulso? EnviarTextoLibreJugador(
            Observacion observacion,
            string interlocutorRef,
            string? textoLibre,
            long ahoraMs,
            HorarioDia? horario = null,
            AgendaDia? agendaDia = null)
        {
            if (observacion is null)
            {
                throw new ArgumentNullException(nameof(observacion));
            }

            var normalizado = GeneradorOpcionesJugador.NormalizarTextoLibre(textoLibre);
            if (normalizado is null)
            {
                return null;
            }

            var obs = NormalizarObservacion(observacion);
            var bandasInterlocucion = this.PrepararEscenaInterlocucion(obs, interlocutorRef, nombreInterlocutor: null, out var obsInterlocucion);
            this.UltimaObservacion = obsInterlocucion;
            var disparoBase = this.Disparadores.Interlocucion(interlocutorRef, obsInterlocucion, ahoraMs);
            var disparo = disparoBase with { Detalle = normalizado };
            var (pulso, _) = this.EmitirPulsoDesdeDisparo(
                obsInterlocucion,
                disparo,
                bandasInterlocucion,
                horario,
                agendaDia,
                this.EstadoAtencionActual,
                this.IntencionActivaVigente?.PesosAtencionActivos,
                this.ResolverObjetivoIntencionActiva(),
                this.ObraEnCursoActual,
                origenTelemetria: Motivos.Interlocucion);

            this.telemetria?.RegistrarDialogo(
                this.Perfil.Id,
                interlocutorRef,
                Math.Max(1, obs.Dia),
                Math.Clamp(obs.Hora, HoraJuego.InicioDia, HoraJuego.FinDia),
                "jugador_dice",
                pulsoId: pulso.Id,
                detalle: normalizado,
                epoca: this.Epoca);

            return pulso;
        }

        /// <summary>Consulta sin bloqueo el diálogo precalculado o la última vuelta del día para el jugador (CP-612).</summary>
        public DialogoInstantaneo ConsultarDialogoInstantaneo(int dia, string interlocutorRef, bool marcarSiEsAfirmacion = true)
            => this.Dialogo.ConsultarParaInterlocutor(dia, interlocutorRef, marcarSiEsAfirmacion);

        /// <summary>Registra en diálogo, búfer y diario una interacción precalculada o elección de opción (CP-612).</summary>
        public RegistroEleccionDialogo RegistrarConsumoDialogoInstantaneo(
            int dia,
            int hora,
            string interlocutorRef,
            string nombreInterlocutor,
            string? opcionId,
            string? textoMostrado,
            long ahoraMs)
        {
            var diaValido = Math.Max(1, dia);
            var horaValida = Math.Clamp(hora, HoraJuego.InicioDia, HoraJuego.FinDia);
            this.RegistrarNombrePersona(interlocutorRef, nombreInterlocutor);
            var nombre = this.ResolverNombrePersona(interlocutorRef, this.UltimaObservacion, nombreInterlocutor) ?? interlocutorRef;

            if (!string.IsNullOrWhiteSpace(interlocutorRef))
            {
                if (!this.Estado.Relaciones.TryGetValue(interlocutorRef, out var rel))
                {
                    rel = new RelacionEstado();
                    this.Estado.Relaciones[interlocutorRef] = rel;
                }

                if (GestorRelaciones.EsNombrePersonaValido(nombre))
                {
                    rel.Nombre = nombre;
                }

                rel.UltimaVez = new TiempoJuego { Dia = diaValido, Hora = horaValida };
            }

            if (!string.IsNullOrWhiteSpace(opcionId))
            {
                var eleccion = this.Dialogo.RegistrarEleccion(diaValido, interlocutorRef, opcionId);
                var respuestaEfectiva = eleccion.Aceptada
                    ? eleccion.Vuelta
                    : (textoMostrado?.Trim() ?? string.Empty);
                if (!eleccion.Aceptada && !string.IsNullOrWhiteSpace(respuestaEfectiva))
                {
                    this.Dialogo.RegistrarUltimoMensaje(diaValido, interlocutorRef, respuestaEfectiva);
                }

                var prosa = eleccion.Aceptada
                    ? TextosMotor.F("Hablé con {0}: «{1}» — eligió «{2}» y respondí «{3}».", nombre, eleccion.PreguntaTexto, eleccion.OpcionTexto, eleccion.Vuelta)
                    : TextosMotor.F("Hablé con {0}: «{1}».", nombre, respuestaEfectiva);

                this.Bufer.RegistrarPercepcion(diaValido, horaValida, Banda.Foco, 0.9, prosa, interlocutorRef);
                this.pendientesDiario.RegistrarPercepcion(diaValido, horaValida, Banda.Foco, 0.9, prosa, interlocutorRef);
                this.telemetria?.RegistrarDialogo(
                    this.Perfil.Id,
                    interlocutorRef,
                    diaValido,
                    horaValida,
                    "dialogo_opcion",
                    detalle: $"{opcionId} -> {respuestaEfectiva}",
                    epoca: this.Epoca);
                _ = ahoraMs;
                return eleccion.Aceptada
                    ? eleccion
                    : new RegistroEleccionDialogo(!string.IsNullOrWhiteSpace(respuestaEfectiva), string.Empty, opcionId.Trim(), respuestaEfectiva);
            }

            var mensaje = textoMostrado?.Trim() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(mensaje))
            {
                this.Dialogo.RegistrarUltimoMensaje(diaValido, interlocutorRef, mensaje);
                var prosa = TextosMotor.F("Hablé con {0}: «{1}».", nombre, mensaje);
                this.Bufer.RegistrarPercepcion(diaValido, horaValida, Banda.Foco, 0.85, prosa, interlocutorRef);
                this.pendientesDiario.RegistrarPercepcion(diaValido, horaValida, Banda.Foco, 0.85, prosa, interlocutorRef);
                this.telemetria?.RegistrarDialogo(
                    this.Perfil.Id,
                    interlocutorRef,
                    diaValido,
                    horaValida,
                    "dialogo_afirmacion",
                    detalle: mensaje,
                    epoca: this.Epoca);
            }

            _ = ahoraMs;
            return new RegistroEleccionDialogo(false, string.Empty, string.Empty, mensaje);
        }

        private bool ComprobarInterlocutorPresenteEnUltimaObs(string? interlocutorRef)
        {
            if (string.IsNullOrWhiteSpace(interlocutorRef) || this.UltimaObservacion is null)
            {
                return true;
            }

            return this.UltimaObservacion.Entidades.Any(e =>
                string.Equals(e.Ref, interlocutorRef, StringComparison.Ordinal));
        }

        /// <summary>Proyecta la instantánea de memoria para la API aplicando la atenuación vigente del humor.</summary>
        public InstantaneaMemoria ConstruirInstantaneaMemoria()
        {
            var obs = this.UltimaObservacion;
            TiempoJuego? ahora = obs is not null
                ? new TiempoJuego
                {
                    Dia = Math.Max(1, obs.Dia),
                    Hora = Math.Clamp(obs.Hora, HoraJuego.InicioDia, HoraJuego.FinDia),
                }
                : null;

            Dictionary<string, int>? corazones = null;
            if (obs is not null)
            {
                foreach (var ent in obs.Entidades)
                {
                    if (ent.Categoria == CategoriaEntidad.Granjero && ent.Corazones is int cor)
                    {
                        corazones ??= new Dictionary<string, int>(StringComparer.Ordinal);
                        corazones[ent.Ref] = cor;
                    }
                }
            }

            return Consolidacion.ProyectarInstantaneaMemoria(
                this.Estado,
                this.Perfil.Id,
                this.Epoca,
                ahora,
                this.Perfil.ObtenerConfigHumor(),
                diaActual: obs?.Dia ?? this.Estado.Contadores?.Dia,
                tallaPendienteHoy: this.Talla.Pendiente,
                tieneMesaTalla: this.Perfil.MesaTalla != null,
                corazonesObservados: corazones,
                regalosObservados: this.ultimosRegalosObservados.Count > 0 ? this.ultimosRegalosObservados : null,
                nombresConocidos: this.nombresPersonasConocidos.Count > 0 ? this.nombresPersonasConocidos : null);
        }

        private (Pulso Pulso, EscenaGenerada Escena) EmitirPulsoDesdeDisparo(
            Observacion obs,
            Disparo disparo,
            IReadOnlyList<EntidadEnBanda> bandas,
            HorarioDia? horario,
            AgendaDia? agendaDia,
            EstadoAtencion? estadoAtencion,
            IReadOnlyDictionary<string, double>? pesosIntencion,
            string? intencionActiva,
            string? obraEnCurso,
            string origenTelemetria)
        {
            this.RegistrarNombresDeObservacion(obs);
            var diaPulso = Math.Max(1, disparo.Dia);
            var horaPulso = Math.Clamp(disparo.Hora, HoraJuego.InicioDia, HoraJuego.FinDia);

            var contextoEscena = this.CrearContextoEscena(estadoAtencion, pesosIntencion, intencionActiva, obraEnCurso);
            var escena = GeneradorEscena.Generar(obs, bandas, this.LugaresOfrecidos, this.Plantillas, contextoEscena);
            this.UltimaEscena = escena;

            // Volcar entradas nuevas del búfer al diario sin duplicar entradas retenidas entre pulsos.
            var creados = Consolidacion.RegistrarDesdeBufer(this.Estado, this.pendientesDiario);
            this.pendientesDiario.Limpiar();
            if (creados.Count == 0 && !string.IsNullOrWhiteSpace(escena.Escena))
            {
                var entidadesMencionadas = bandas
                    .Where(b => b.Banda >= Banda.Mencion)
                    .Select(b => b.Ref)
                    .ToList();
                var salienciaEpisodio = bandas
                    .Where(b => b.Banda >= Banda.Mencion)
                    .Select(b => b.Saliencia)
                    .DefaultIfEmpty(0.5)
                    .Max();
                this.Estado.AgregarEpisodio(diaPulso, horaPulso, escena.Escena, salienciaEpisodio, entidadesMencionadas);
            }

            var motivoPulso = NormalizarMotivoPulso(disparo);
            var pulso = escena.CrearPulsoBase(id: 0, this.Epoca, this.Perfil.Id, motivoPulso);
            pulso.Idioma = string.IsNullOrWhiteSpace(this.Idioma) ? null : this.Idioma.Trim();
            pulso.TiempoJuego = new TiempoJuego { Dia = diaPulso, Hora = horaPulso };
            pulso.TiempoRealUtc = DateTimeOffset.UtcNow.ToString("O");
            if (this.Perfil.FormatosObra.Count > 0)
            {
                pulso.Hechos["formatos_obra"] = JsonSerializer.SerializeToElement(this.Perfil.FormatosObra);
                pulso.Hechos["acciones_obra"] = JsonSerializer.SerializeToElement(
                    GestorPortafolio.AccionesPermitidas(this.Estado, this.Perfil, diaPulso));
                if (GestorPortafolio.ProyectarObraEnTaller(this.Estado) is { } enTaller)
                {
                    pulso.Hechos["obra_en_taller"] = JsonSerializer.SerializeToElement(enTaller);
                }
            }

            if (GestorExposicion.Proyectar(this.Estado, this.Perfil) is { } exposicionPulso)
            {
                pulso.Hechos["exposicion"] = JsonSerializer.SerializeToElement(exposicionPulso);
            }

            if (this.Perfil.FormatosObra.Count > 0 || this.Perfil.MesaTalla != null)
            {
                var semillas = GestorCuaderno.Recientes(this.Estado);
                if (semillas.Count > 0)
                {
                    pulso.Hechos["cuaderno"] = JsonSerializer.SerializeToElement(semillas);
                }
            }

            if (this.Perfil.MesaTalla != null)
            {
                if (this.Estado.Escultura is { } pieza)
                    pulso.Hechos["pieza_en_mesa"] = JsonSerializer.SerializeToElement(new PiezaEnMesaPulso
                    {
                        Id = pieza.Id,
                        Motivo = pieza.Motivo,
                        Etapa = SesionTalla.Etapas[pieza.Etapa],
                        Inspiracion = string.IsNullOrWhiteSpace(pieza.Inspiracion) ? null : pieza.Inspiracion,
                        Intenciones = pieza.Intenciones is { Count: > 0 } ints ? ints : null,
                    });
                var opciones = SesionTalla.Opciones(this.Estado.Escultura, diaPulso);
                if (opciones.Length > 0 && motivoPulso != Motivos.Interlocucion)
                    pulso.Hechos["opciones_talla"] = JsonSerializer.SerializeToElement(opciones);
            }
            pulso.Bufer = this.Bufer.Consolidar(diaPulso, horaPulso).ToList();
            pulso.Huella = this.Huella.EmitirPulso(diaPulso, this.Plantillas);
            pulso.Agenda = this.ConstruirAgenda(disparo, horario, agendaDia);

            var idIntencion = this.ResolverIdIntencionActiva();
            if (!string.IsNullOrWhiteSpace(intencionActiva) || !string.IsNullOrWhiteSpace(idIntencion))
            {
                var id = string.IsNullOrWhiteSpace(idIntencion) ? intencionActiva! : idIntencion;
                var objetivo = string.IsNullOrWhiteSpace(intencionActiva) ? id : intencionActiva;
                pulso.IntencionActiva = new IntencionActiva { Id = id, Objetivo = objetivo };
            }

            var interlocutorRef = motivoPulso == Motivos.Interlocucion
                ? (string.IsNullOrWhiteSpace(disparo.Ref) ? "farmer:0" : disparo.Ref)
                : null;
            var compromisosActivos = GestorCompromisos.ProyectarParaPulso(
                this.Estado,
                obs.Entidades.Select(e => e.Ref),
                interlocutorRef,
                diaPulso,
                this.nombresPersonasConocidos.Count > 0 ? this.nombresPersonasConocidos : null);
            if (compromisosActivos.Count > 0)
            {
                pulso.CompromisosProximos = compromisosActivos;
            }

            var humorVigente = GestorHumor.ObtenerVigente(this.Estado, pulso.TiempoJuego, this.Perfil.ObtenerConfigHumor());
            if (humorVigente is not null)
            {
                pulso.Humor = humorVigente;
            }

            var relacionesPulso = GestorRelaciones.ProyectarParaPulso(
                this.Estado,
                obs.Entidades.Select(e => e.Ref),
                interlocutorRef,
                this.nombresPersonasConocidos.Count > 0 ? this.nombresPersonasConocidos : null);
            if (relacionesPulso.Count > 0)
            {
                pulso.Relaciones = relacionesPulso;
            }

            var sucesoRegalo = ResolverSucesoRegaloParaPulso(obs, interlocutorRef);
            if (sucesoRegalo is not null && !string.IsNullOrWhiteSpace(sucesoRegalo.ActorRef))
            {
                var hechoRegalo = new Dictionary<string, object?>
                {
                    ["de"] = sucesoRegalo.ActorRef,
                    ["objeto"] = string.IsNullOrWhiteSpace(sucesoRegalo.ObjetoNombre) ? sucesoRegalo.Descripcion : sucesoRegalo.ObjetoNombre.Trim(),
                    ["gusto"] = GustosRegalo.Normalizar(sucesoRegalo.Gusto) ?? GustosRegalo.Neutral,
                };
                if (this.ResolverNombrePersona(sucesoRegalo.ActorRef, obs) is string nombreRegalo)
                {
                    hechoRegalo["de_nombre"] = nombreRegalo;
                }

                if (!string.IsNullOrWhiteSpace(sucesoRegalo.ObjetoId))
                {
                    hechoRegalo["objeto_id"] = sucesoRegalo.ObjetoId;
                }

                pulso.Hechos["regalo_recibido"] = JsonSerializer.SerializeToElement(hechoRegalo);
            }

            if (motivoPulso == Motivos.Hito)
            {
                var hito = disparo.Hito ?? HitosRutina.DelMotor(HitosRutina.Despertar, this.Perfil.Rutina);
                pulso.Hito = new HitoPulso
                {
                    Id = hito.Id,
                    Origen = hito.Origen,
                    Forma = hito.Forma,
                };

                if (hito.Id == HitosRutina.Acostarse)
                {
                    Consolidacion.AplicarEpisodiosAlPulso(pulso, this.Estado, diaPulso);
                    Consolidacion.Consolidar(this.Estado, diaPulso, this.tamanoMaxMemoriaKB);
                }
                else if (hito.Id == HitosRutina.Despertar)
                {
                    var recuerdos = this.Estado.Recuerdos
                        .Select(r => r.Texto)
                        .Where(t => !string.IsNullOrWhiteSpace(t))
                        .ToList();
                    if (recuerdos.Count > 0)
                    {
                        pulso.Recuerdos = recuerdos;
                    }
                }
            }
            else if (motivoPulso == Motivos.Interlocucion)
            {
                var refFinalInterlocutor = string.IsNullOrWhiteSpace(disparo.Ref) ? "farmer:0" : disparo.Ref;
                pulso.Anticipado = disparo.Anticipado;
                pulso.Interlocutor = new Interlocutor
                {
                    Ref = refFinalInterlocutor,
                    Nombre = this.ResolverNombrePersona(refFinalInterlocutor, obs),
                    Texto = disparo.Detalle ?? string.Empty,
                };
                pulso.CaducaEnMs = this.tiempoMaxRespuestaMs;
                if (sucesoRegalo is not null && pulso.EpisodiosDiario is null && pulso.DiarioDia is null)
                {
                    var episodiosDia = Consolidacion.ProyectarEpisodiosDelDia(this.Estado, diaPulso);
                    if (episodiosDia.Count > 0)
                    {
                        pulso.EpisodiosDiario = episodiosDia;
                    }
                }
            }

            var ofrecidosAcercarse = new HashSet<string>(StringComparer.Ordinal);
            if (motivoPulso is Motivos.Interlocucion or Motivos.Pico or Motivos.Deriva)
            {
                var candidatos = EvaluadorIniciativaSocial.Evaluar(
                    obs,
                    this.Estado,
                    this.Perfil,
                    estadoAtencion ?? this.EstadoAtencionActual,
                    this.Dialogo.YaConsumioHoy);

                if (candidatos.Count > 0)
                {
                    var principal = candidatos[0];
                    foreach (var c in candidatos)
                    {
                        var etiqueta = $"acercarse_a({c.InterlocutorRef})";
                        if (!pulso.AccionesDisponibles.Contains(etiqueta))
                        {
                            pulso.AccionesDisponibles.Add(etiqueta);
                        }

                        ofrecidosAcercarse.Add(c.InterlocutorRef);
                    }

                    pulso.Hechos["impulso_social"] = JsonSerializer.SerializeToElement(principal.MotivoProsa);
                }
            }

            if (this.publicarPulso is not null)
            {
                pulso = this.publicarPulso(pulso);
            }
            else
            {
                pulso.Id = this.siguientePulsoId++;
            }

            if (ofrecidosAcercarse.Count > 0 && pulso.Id > 0)
            {
                this.iniciativasOfrecidasPorPulso[pulso.Id] = ofrecidosAcercarse;
            }

            this.telemetria?.RegistrarEscena(
                this.Perfil.Id,
                escena,
                pulso.Epoca,
                obs.Ubicacion,
                origen: origenTelemetria,
                pulsoId: pulso.Id);
            this.telemetria?.RegistrarPulso(pulso);

            return (pulso, escena);
        }

        /// <summary>
        /// Presencia natural de granjeros: se percibe cuando uno entra o sale del mismo mapa que el
        /// personaje (no al conectarse al servidor). Solo se narra lo que se ve (ADR-0002): la llegada
        /// exige línea de visión en ese paso y la marcha, que estuviera a la vista en el anterior. Si el
        /// personaje cambia de mapa no hay «llegadas»: quien ya estaba allí entra por la vía ordinaria de
        /// bandas. Un mismo granjero que vuelve antes de <see cref="EnfriamientoLlegadaMin"/> minutos de
        /// juego no se anuncia otra vez. Devuelve las referencias cuya llegada se ha registrado.
        /// </summary>
        private HashSet<string> PercibirLlegadasYMarchasGranjeros(Observacion obs, IReadOnlyList<EntidadEnBanda> bandas)
        {
            var llegadas = new HashSet<string>(StringComparer.Ordinal);
            var actuales = new Dictionary<string, GranjeroEnMapa>(StringComparer.Ordinal);
            foreach (var entidad in obs.Entidades)
            {
                if (entidad.Categoria == CategoriaEntidad.Granjero)
                {
                    actuales[entidad.Ref] = new GranjeroEnMapa(entidad.Nombre, entidad.Visible);
                }
            }

            var mismoMapa = !string.IsNullOrWhiteSpace(obs.Ubicacion)
                && string.Equals(this.ubicacionGranjeros, obs.Ubicacion, StringComparison.Ordinal);
            var ahora = (Math.Max(0, obs.Dia) * 1440) + HoraJuego.MinutosDesdeInicio(obs.Hora);

            if (mismoMapa)
            {
                foreach (var previo in this.granjerosEnMapa)
                {
                    if (actuales.ContainsKey(previo.Key))
                    {
                        continue;
                    }

                    this.ultimaMarchaGranjero[previo.Key] = ahora;
                    if (!previo.Value.Visible)
                    {
                        continue;
                    }

                    var prosa = GeneradorAccion.GenerarMovimientoGranjero(previo.Key, previo.Value.Nombre, llega: false, obs.Dia, this.Plantillas);
                    this.RegistrarMovimientoGranjero(obs, Banda.Mencion, this.Perfil.Umbrales.Mencion, prosa, previo.Key);
                }

                foreach (var actual in actuales)
                {
                    if (this.granjerosEnMapa.ContainsKey(actual.Key) || !actual.Value.Visible)
                    {
                        continue;
                    }

                    if (this.ultimaMarchaGranjero.TryGetValue(actual.Key, out var marcha)
                        && ahora - marcha < EnfriamientoLlegadaMin)
                    {
                        continue;
                    }

                    var enBanda = bandas.FirstOrDefault(b => string.Equals(b.Ref, actual.Key, StringComparison.Ordinal));
                    var banda = enBanda is null || enBanda.Banda < Banda.Mencion ? Banda.Mencion : enBanda.Banda;
                    var saliencia = Math.Max(enBanda?.Saliencia ?? 0.0, this.Perfil.Umbrales.Mencion);
                    var prosa = GeneradorAccion.GenerarMovimientoGranjero(actual.Key, actual.Value.Nombre, llega: true, obs.Dia, this.Plantillas);
                    if (this.RegistrarMovimientoGranjero(obs, banda, saliencia, prosa, actual.Key))
                    {
                        this.bandasRegistradasBufer[actual.Key] = banda;
                        llegadas.Add(actual.Key);
                    }
                }
            }

            this.granjerosEnMapa.Clear();
            foreach (var actual in actuales)
            {
                this.granjerosEnMapa[actual.Key] = actual.Value;
            }

            this.ubicacionGranjeros = string.IsNullOrWhiteSpace(obs.Ubicacion) ? null : obs.Ubicacion;
            return llegadas;
        }

        private bool RegistrarMovimientoGranjero(Observacion obs, Banda banda, double saliencia, string? prosa, string referencia)
        {
            if (string.IsNullOrWhiteSpace(prosa)
                || !this.Bufer.RegistrarPercepcion(obs.Dia, obs.Hora, banda, saliencia, prosa, referencia))
            {
                return false;
            }

            this.pendientesDiario.RegistrarPercepcion(obs.Dia, obs.Hora, banda, saliencia, prosa, referencia);
            return true;
        }

        private void ReiniciarGranjerosEnMapa()
        {
            this.granjerosEnMapa.Clear();
            this.ultimaMarchaGranjero.Clear();
            this.ubicacionGranjeros = null;
        }

        private void AlimentarBufer(Observacion obs, IReadOnlyList<EntidadEnBanda> bandas, IReadOnlyCollection<string> llegadas)
        {
            if (bandas.Count == 0 || obs.Entidades.Count == 0)
            {
                foreach (var clave in this.bandasRegistradasBufer.Keys.Where(k => !llegadas.Contains(k)).ToList())
                {
                    this.bandasRegistradasBufer.Remove(clave);
                }

                return;
            }

            var observadas = obs.Entidades.ToDictionary(e => e.Ref, StringComparer.Ordinal);
            var activas = new HashSet<string>(llegadas, StringComparer.Ordinal);

            foreach (var enBanda in bandas)
            {
                if (enBanda.Banda < Banda.Mencion || !observadas.TryGetValue(enBanda.Ref, out var entidad))
                {
                    continue;
                }

                activas.Add(enBanda.Ref);
                if (this.bandasRegistradasBufer.TryGetValue(enBanda.Ref, out var previa) && enBanda.Banda <= previa)
                {
                    continue;
                }

                if (entidad.Categoria == CategoriaEntidad.Objeto && !string.IsNullOrWhiteSpace(entidad.Nombre))
                {
                    var claveObjeto = $"{obs.Ubicacion}:{entidad.Nombre.Trim()}";
                    if (!this.objetosRegistradosBuferDia.Add(claveObjeto))
                    {
                        this.bandasRegistradasBufer[enBanda.Ref] = enBanda.Banda;
                        continue;
                    }
                }

                var prosa = GeneradorAccion.GenerarPercepcion(entidad, enBanda.Banda, obs.Dia, this.Plantillas);
                if (string.IsNullOrWhiteSpace(prosa))
                {
                    continue;
                }

                if (this.Bufer.RegistrarPercepcion(obs.Dia, obs.Hora, enBanda.Banda, enBanda.Saliencia, prosa, entidad.Ref))
                {
                    this.pendientesDiario.RegistrarPercepcion(obs.Dia, obs.Hora, enBanda.Banda, enBanda.Saliencia, prosa, entidad.Ref);
                    this.bandasRegistradasBufer[enBanda.Ref] = enBanda.Banda;
                }
            }

            foreach (var ausente in this.bandasRegistradasBufer.Keys.Where(k => !activas.Contains(k)).ToList())
            {
                this.bandasRegistradasBufer.Remove(ausente);
            }
        }

        private void AplicarCambiosRutinaEnCuerpoYMemoria(IReadOnlyList<CambioRutina> cambios, int dia)
        {
            if (this.AgendaActual is null)
            {
                return;
            }

            foreach (var cambio in cambios)
            {
                if (string.IsNullOrWhiteSpace(cambio.Hito))
                {
                    continue;
                }

                var entrada = this.AgendaActual.Buscar(cambio.Hito);
                if (entrada is null)
                {
                    continue;
                }

                this.hayCambiosRutinaActivos = true;
                this.EjecutorCuerpo?.Contexto.Medios.AplicarCambioHorario(entrada);

                var textoRecuerdo = $"Día {dia}: decidí {cambio.Cambio} «{entrada.Prosa}» ({entrada.Hito}).";
                if (!this.Estado.Recuerdos.Any(r => string.Equals(r.Texto, textoRecuerdo, StringComparison.Ordinal)))
                {
                    this.Estado.Recuerdos.Add(new Recuerdo
                    {
                        Id = $"rec-rutina-{dia}-{entrada.Hito}",
                        Texto = textoRecuerdo,
                        Importancia = 0.5,
                    });
                }
            }
        }

        private void GestorRutinaSustituidosEnPaso(Observacion obs, long ahoraMs)
        {
            if (!this.MenteHabilitada || this.AgendaActual is null || this.EjecutorCuerpo is null)
            {
                return;
            }

            foreach (var entrada in this.AgendaActual.Entradas)
            {
                if (entrada.Estado == EstadoHito.Sustituido
                    && entrada.PlanSustituto is { Count: > 0 }
                    && obs.Hora >= entrada.Hora
                    && !this.EjecutorCuerpo.Ocupado
                    && this.hitosSustituidosLanzados.Add(entrada.Hito))
                {
                    this.Disparadores.IniciarPlanIntencion(entrada.Hito, ahoraMs);
                    this.EjecutorCuerpo.EjecutarPlan(entrada.PlanSustituto, ahoraMs, entrada.Hito);
                    break;
                }
            }
        }

        private void SincronizarAgenda(
            int dia,
            HorarioDia? horario,
            AgendaDia? agendaExplicita,
            IReadOnlyCollection<string>? condicionesDia = null)
        {
            if (this.ultimoDiaAgenda is null)
            {
                if (condicionesDia is not null)
                {
                    this.ContextoRutina.AvanzarDia(dia, condicionesDia);
                }
            }
            else if (this.ultimoDiaAgenda != dia)
            {
                this.ContextoRutina.AvanzarDia(dia, condicionesDia);
                this.hayCambiosRutinaActivos = false;
                this.hitosSustituidosLanzados.Clear();
                if (agendaExplicita is null)
                {
                    this.AgendaActual = null;
                }
            }

            this.ultimoDiaAgenda = dia;

            if (agendaExplicita is not null)
            {
                this.AgendaActual = agendaExplicita;
                return;
            }

            if (horario is not null && (this.AgendaActual is null || !string.Equals(this.AgendaActual.ClaveHorario, horario.Clave, StringComparison.Ordinal)))
            {
                this.AgendaActual = AgendaDia.DesdeHorario(horario, this.Perfil);
            }
        }

        private List<EntradaAgenda> ConstruirAgenda(Disparo disparo, HorarioDia? horario, AgendaDia? agendaDia)
        {
            if (agendaDia is not null)
            {
                return agendaDia.Proyectar();
            }

            if (disparo.Agenda is not null && disparo.Agenda.Count > 0)
            {
                var fuente = this.AgendaActual ?? (horario is not null ? AgendaDia.DesdeHorario(horario, this.Perfil) : null);
                var mapa = fuente?.Entradas.ToDictionary(e => e.Hito, e => e, StringComparer.Ordinal);

                return disparo.Agenda.Select(p =>
                {
                    if (mapa is not null && mapa.TryGetValue(p.Hito, out var entrada))
                    {
                        return entrada.AEntradaContrato();
                    }

                    return new EntradaAgenda
                    {
                        Hito = p.Hito,
                        Prosa = p.Hito,
                        Estado = EstadoHito.Pendiente,
                    };
                }).ToList();
            }

            if (this.AgendaActual is not null)
            {
                return this.AgendaActual.Proyectar();
            }

            if (horario is not null)
            {
                return AgendaDia.DesdeHorario(horario, this.Perfil).Proyectar();
            }

            return new List<EntradaAgenda>();
        }

        private HashSet<string> RecopilarPlanesPermitidos(Pulso pulso, IntencionPersonaje? intencion)
        {
            var permitidos = new HashSet<string>(StringComparer.Ordinal);
            if (intencion is not null && !string.IsNullOrWhiteSpace(intencion.Id))
            {
                permitidos.Add(intencion.Id);
            }

            if (!string.IsNullOrWhiteSpace(pulso.IntencionActiva?.Id))
            {
                permitidos.Add(pulso.IntencionActiva.Id);
            }

            if (pulso.CompromisosProximos is not null)
            {
                foreach (var c in pulso.CompromisosProximos)
                {
                    if (!string.IsNullOrWhiteSpace(c.Id))
                    {
                        permitidos.Add(c.Id);
                    }
                }
            }

            foreach (var c in this.Estado.Compromisos)
            {
                if (!string.IsNullOrWhiteSpace(c.Id))
                {
                    permitidos.Add(c.Id);
                }
            }

            return permitidos;
        }

        private static void ValidarEstadosAlteradosEnAgendaDespertar(
            IReadOnlyList<EstadoAgenda> agendaPropuesta,
            AgendaDia agendaDelDia,
            IReadOnlyList<CambioRutina>? cambios,
            List<MotivoRechazo> motivos)
        {
            var estadoPorCambio = (cambios ?? Array.Empty<CambioRutina>())
                .Where(c => !string.IsNullOrWhiteSpace(c.Hito))
                .GroupBy(c => c.Hito, StringComparer.Ordinal)
                .ToDictionary(
                    g => g.Key,
                    g => g.Last().Cambio switch
                    {
                        TiposCambioRutina.Saltar => EstadoHito.Saltado,
                        TiposCambioRutina.Mover => EstadoHito.Movido,
                        TiposCambioRutina.Sustituir => EstadoHito.Sustituido,
                        _ => EstadoHito.Pendiente,
                    },
                    StringComparer.Ordinal);

            for (var i = 0; i < agendaPropuesta.Count; i++)
            {
                var item = agendaPropuesta[i];
                if (item is null || string.IsNullOrWhiteSpace(item.Hito))
                {
                    continue;
                }

                var entradaDia = agendaDelDia.Buscar(item.Hito);
                if (entradaDia is null)
                {
                    continue;
                }

                if (item.Estado is EstadoHito.Saltado or EstadoHito.Movido or EstadoHito.Sustituido
                    && entradaDia.Estado != item.Estado
                    && (!estadoPorCambio.TryGetValue(item.Hito, out var esperado) || esperado != item.Estado))
                {
                    motivos.Add(new MotivoRechazo(
                        "cambio_no_autorizado",
                        $"agenda[{i}].estado",
                        $"no puedes marcar «{item.Hito}» como «{item.Estado}» sin un cambio de rutina válido"));
                }
            }
        }

        private static Observacion CrearObservacionDesdePulso(Pulso pulso)
        {
            var dia = Math.Max(1, pulso.TiempoJuego?.Dia ?? 1);
            var hora = Math.Clamp(pulso.TiempoJuego?.Hora ?? HoraJuego.InicioDia, HoraJuego.InicioDia, HoraJuego.FinDia);
            var entidades = new List<EntidadObservada>();
            var refs = new HashSet<string>(StringComparer.Ordinal);

            if (pulso.Hechos is not null
                && pulso.Hechos.TryGetValue("cerca", out var cercaElem)
                && cercaElem.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in cercaElem.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    if (!item.TryGetProperty("ref", out var refProp) || refProp.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    var entRef = refProp.GetString();
                    if (string.IsNullOrWhiteSpace(entRef) || !refs.Add(entRef))
                    {
                        continue;
                    }

                    var nombre = item.TryGetProperty("nombre", out var nomProp) && nomProp.ValueKind == JsonValueKind.String
                        ? (nomProp.GetString() ?? entRef)
                        : entRef;
                    int? corazones = item.TryGetProperty("corazones", out var corProp) && corProp.TryGetInt32(out var corVal)
                        ? corVal
                        : null;
                    var categoria = entRef.StartsWith("farmer:", StringComparison.Ordinal)
                        ? CategoriaEntidad.Granjero
                        : entRef.StartsWith("npc:", StringComparison.Ordinal)
                            ? CategoriaEntidad.Npc
                            : CategoriaEntidad.Objeto;

                    entidades.Add(new EntidadObservada(entRef, categoria, nombre, string.Empty, 0, 0, Array.Empty<string>(), corazones));
                }
            }

            if (!string.IsNullOrWhiteSpace(pulso.Interlocutor?.Ref) && refs.Add(pulso.Interlocutor.Ref))
            {
                var interRef = pulso.Interlocutor.Ref;
                var interNombre = GestorRelaciones.EsNombrePersonaValido(pulso.Interlocutor.Nombre)
                    ? pulso.Interlocutor.Nombre!.Trim()
                    : interRef;
                var categoria = interRef.StartsWith("farmer:", StringComparison.Ordinal)
                    ? CategoriaEntidad.Granjero
                    : CategoriaEntidad.Npc;
                entidades.Add(new EntidadObservada(interRef, categoria, interNombre, string.Empty, 0, 0, Array.Empty<string>()));
            }

            return new Observacion(dia, hora, string.Empty, 0, 0, 1.0, "despejado", entidades);
        }

        private string? ResolverObjetivoIntencionActiva(string? overrideIntencion = null)
        {
            if (!string.IsNullOrWhiteSpace(overrideIntencion))
            {
                return overrideIntencion;
            }

            if (!string.IsNullOrWhiteSpace(this.IntencionActivaVigente?.Objetivo))
            {
                return this.IntencionActivaVigente.Objetivo;
            }

            return !string.IsNullOrWhiteSpace(this.Estado.IntencionActiva?.Objetivo)
                ? this.Estado.IntencionActiva.Objetivo
                : null;
        }

        private string? ResolverIdIntencionActiva()
            => !string.IsNullOrWhiteSpace(this.IntencionActivaVigente?.Id)
                ? this.IntencionActivaVigente.Id
                : this.Estado.IntencionActiva?.Id;

        private ContextoEscena CrearContextoEscena(
            EstadoAtencion? estadoAtencion,
            IReadOnlyDictionary<string, double>? pesosIntencion,
            string? intencionActiva,
            string? obraEnCurso)
            => new()
            {
                Estado = estadoAtencion ?? EstadoAtencion.Abierta,
                AccionesDisponibles = this.Perfil.Acciones
                    .Where(a => !string.Equals(a, "acercarse_a", StringComparison.Ordinal))
                    .ToList(),
                Obras = GestorPortafolio.ProyectarObrasCitables(this.Estado),
                ObraEnCurso = obraEnCurso,
                IntencionActiva = intencionActiva,
                PesosIntencion = pesosIntencion,
            };

        private static string NormalizarMotivoPulso(Disparo disparo) => disparo.Motivo switch
        {
            Motivos.Pico or Motivos.Interlocucion or Motivos.Deriva or Motivos.Hito
                or Motivos.FinIntencion or Motivos.Compromiso or Motivos.Transicion => disparo.Motivo,
            _ => Motivos.Deriva,
        };

        private void AplicarReaccionesRegaloDeObservacion(Observacion obs)
        {
            if (obs.Sucesos is null || obs.Sucesos.Count == 0)
            {
                return;
            }

            var configHumor = this.Perfil.ObtenerConfigHumor();
            foreach (var suceso in obs.Sucesos)
            {
                if (suceso is not null && EsSucesoRegalo(suceso.Tipo))
                {
                    GestorHumor.AplicarReaccionRegalo(this.Estado, obs, suceso, configHumor);
                    if (!string.IsNullOrWhiteSpace(suceso.ActorRef) && !string.IsNullOrWhiteSpace(suceso.ObjetoNombre))
                    {
                        this.ultimosRegalosObservados[suceso.ActorRef.Trim()] = (
                            suceso.ObjetoNombre.Trim(),
                            GustosRegalo.Normalizar(suceso.Gusto));
                    }
                }
            }
        }

        private IReadOnlyDictionary<string, double>? CalcularPesosAtencionConHumor(
            Observacion obs,
            IReadOnlyDictionary<string, double>? pesosBase)
        {
            var factor = GestorHumor.MultiplicadorSalienciaSocial(
                this.Estado,
                new TiempoJuego { Dia = obs.Dia, Hora = obs.Hora },
                this.Perfil.ObtenerConfigHumor());
            if (Math.Abs(factor - 1.0) < 0.0001)
            {
                return pesosBase;
            }

            var copia = pesosBase is null
                ? new Dictionary<string, double>(StringComparer.Ordinal)
                : new Dictionary<string, double>(pesosBase, StringComparer.Ordinal);
            var actual = copia.TryGetValue("persona", out var pesoPersona) ? pesoPersona : 1.0;
            copia["persona"] = Math.Max(0.1, actual * factor);
            return copia;
        }

        private static SucesoObservado? ResolverSucesoRegaloParaPulso(Observacion obs, string? interlocutorRef)
        {
            if (obs.Sucesos is null || obs.Sucesos.Count == 0)
            {
                return null;
            }

            for (var i = obs.Sucesos.Count - 1; i >= 0; i--)
            {
                var s = obs.Sucesos[i];
                if (s is null || !EsSucesoRegalo(s.Tipo))
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(interlocutorRef)
                    || string.Equals(s.ActorRef, interlocutorRef, StringComparison.Ordinal))
                {
                    return s;
                }
            }

            return null;
        }

        private static bool EsSucesoRegalo(string? tipo)
            => !string.IsNullOrWhiteSpace(tipo)
                && (string.Equals(tipo, "regalo", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(tipo, "regalo_ofrecido", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(tipo, "regalo_recibido", StringComparison.OrdinalIgnoreCase));

        private void RegistrarNombrePersona(string? referencia, string? nombre)
        {
            if (string.IsNullOrWhiteSpace(referencia) || !GestorRelaciones.EsNombrePersonaValido(nombre))
            {
                return;
            }

            var clave = referencia.Trim();
            var nombreLimpio = nombre!.Trim();
            this.nombresPersonasConocidos[clave] = nombreLimpio;
            if (this.Estado.Relaciones.TryGetValue(clave, out var rel))
            {
                rel.Nombre = nombreLimpio;
            }
        }

        private void RegistrarNombresDeObservacion(Observacion obs)
        {
            foreach (var ent in obs.Entidades)
            {
                if (ent.Categoria is CategoriaEntidad.Granjero or CategoriaEntidad.Npc)
                {
                    this.RegistrarNombrePersona(ent.Ref, ent.Nombre);
                }
            }
        }

        private string? ResolverNombrePersona(string? referencia, Observacion? obs = null, string? nombreExplicito = null)
            => GestorRelaciones.ResolverNombreConocido(
                referencia,
                this.Estado,
                obs,
                nombreExplicito,
                this.nombresPersonasConocidos.Count > 0 ? this.nombresPersonasConocidos : null);

        private IReadOnlyList<EntidadEnBanda> PrepararEscenaInterlocucion(
            Observacion obs,
            string interlocutorRef,
            string? nombreInterlocutor,
            out Observacion obsEfectiva)
        {
            this.RegistrarNombresDeObservacion(obs);
            this.RegistrarNombrePersona(interlocutorRef, nombreInterlocutor);

            var nombreReal = this.ResolverNombrePersona(interlocutorRef, obs, nombreInterlocutor);
            var entidades = obs.Entidades.ToList();
            var indiceInter = entidades.FindIndex(e => string.Equals(e.Ref, interlocutorRef, StringComparison.Ordinal));
            if (indiceInter >= 0)
            {
                if (!GestorRelaciones.EsNombrePersonaValido(entidades[indiceInter].Nombre) && nombreReal is not null)
                {
                    entidades[indiceInter] = entidades[indiceInter] with { Nombre = nombreReal };
                }
            }
            else if (!string.IsNullOrWhiteSpace(interlocutorRef) && nombreReal is not null)
            {
                var esGranjero = interlocutorRef.StartsWith("farmer:", StringComparison.Ordinal);
                entidades.Add(new EntidadObservada(
                    interlocutorRef,
                    esGranjero ? CategoriaEntidad.Granjero : CategoriaEntidad.Npc,
                    nombreReal,
                    obs.Ubicacion,
                    obs.X,
                    obs.Y,
                    esGranjero ? new[] { "persona", "granjero" } : new[] { "persona", "npc" },
                    Visible: true,
                    Distancia: 1.0));
            }

            obsEfectiva = ReferenceEquals(obs.Entidades, entidades)
                ? obs
                : obs with { Entidades = entidades };

            var estadoEfectivo = this.EstadoAtencionActual with { Energia = EstadoAtencion.EnergiaPorHora(obsEfectiva.Hora) };
            var pesosEfectivos = this.IntencionActivaVigente?.PesosAtencionActivos;
            var contextoSaliencia = new ContextoSaliencia(
                this.Perfil.Rasgos,
                estadoEfectivo,
                this.Perfil.Umbrales.Periferia,
                pesosEfectivos,
                this.FocoSensorioRef);
            var saliencias = Saliencia.Calcular(obsEfectiva, contextoSaliencia, this.Novedad);
            var bandas = new ClasificadorBandas(this.Perfil.Umbrales).Clasificar(saliencias).ToList();

            var porRef = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < bandas.Count; i++)
            {
                porRef[bandas[i].Ref] = i;
            }

            var refsEntidadesObs = new HashSet<string>(obsEfectiva.Entidades.Select(e => e.Ref), StringComparer.Ordinal);
            if (refsEntidadesObs.Contains(interlocutorRef))
            {
                PromoverAFoco(bandas, porRef, interlocutorRef, this.Perfil.Umbrales.Foco);
            }

            foreach (var ent in obsEfectiva.Entidades)
            {
                if (ent.Categoria == CategoriaEntidad.Suceso && ent.Ref.StartsWith("suceso:regalo:", StringComparison.Ordinal))
                {
                    PromoverAFoco(bandas, porRef, ent.Ref, this.Perfil.Umbrales.Foco);
                }
            }

            return bandas;
        }

        private static void PromoverAFoco(List<EntidadEnBanda> bandas, Dictionary<string, int> porRef, string referencia, double umbralFoco)
        {
            if (porRef.TryGetValue(referencia, out var idx))
            {
                var actual = bandas[idx];
                bandas[idx] = actual with
                {
                    Banda = Banda.Foco,
                    Saliencia = Math.Max(actual.Saliencia, umbralFoco),
                };
            }
            else
            {
                porRef[referencia] = bandas.Count;
                bandas.Add(new EntidadEnBanda(referencia, Banda.Foco, umbralFoco));
            }
        }

        private static Observacion NormalizarObservacion(Observacion observacion)
        {
            var dia = Math.Max(1, observacion.Dia);
            var hora = Math.Clamp(observacion.Hora, HoraJuego.InicioDia, HoraJuego.FinDia);
            return dia == observacion.Dia && hora == observacion.Hora
                ? observacion
                : observacion with { Dia = dia, Hora = hora };
        }

        private readonly record struct GranjeroEnMapa(string Nombre, bool Visible);
    }
}
