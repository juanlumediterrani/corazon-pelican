using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Memoria;

namespace CorazonPelican.Core.Api
{
    /// <summary>Respuesta de <c>GET /api/v1/pulsos</c> (ADS §5).</summary>
    public sealed class RespuestaPulsos
    {
        [JsonPropertyName("epoca")] public string Epoca { get; set; } = string.Empty;
        [JsonPropertyName("pulsos")] public List<Pulso> Pulsos { get; set; } = new();
    }

    /// <summary>Entrada de solo añadir del registro de sucesos del motor (ADS §5).</summary>
    public sealed class EventoMotor
    {
        [JsonPropertyName("id")] public long Id { get; set; }
        [JsonPropertyName("epoca")] public string Epoca { get; set; } = string.Empty;
        [JsonPropertyName("tipo")] public string Tipo { get; set; } = string.Empty;
        [JsonPropertyName("personaje")] public string? Personaje { get; set; }
        [JsonPropertyName("tiempo_real_utc")] public string TiempoRealUtc { get; set; } = string.Empty;
        [JsonPropertyName("resumen")] public string Resumen { get; set; } = string.Empty;
        [JsonPropertyName("datos")] public Dictionary<string, object?>? Datos { get; set; }
    }

    /// <summary>Respuesta paginada por cursor de <c>GET /api/v1/eventos?since=N</c> (ADS §5).</summary>
    public sealed class RespuestaEventos
    {
        [JsonPropertyName("epoca")] public string? Epoca { get; set; }
        [JsonPropertyName("since")] public long Since { get; set; }
        [JsonPropertyName("ultimo_id")] public long UltimoId { get; set; }
        [JsonPropertyName("eventos")] public List<EventoMotor> Eventos { get; set; } = new();
    }

    /// <summary>Instantánea de memoria de trabajo para <c>GET /api/v1/memoria/{personaje}</c> (ADS §5, CP-614).</summary>
    public sealed class InstantaneaMemoria
    {
        [JsonPropertyName("epoca")] public string Epoca { get; set; } = string.Empty;
        [JsonPropertyName("personaje")] public string Personaje { get; set; } = string.Empty;
        [JsonPropertyName("diario")] public List<EntradaDiarioMemoria> Diario { get; set; } = new();
        [JsonPropertyName("recuerdos")] public List<RecuerdoMemoria> Recuerdos { get; set; } = new();
        [JsonPropertyName("relaciones")] public Dictionary<string, RelacionMemoria> Relaciones { get; set; } = new();
        [JsonPropertyName("compromisos")] public List<CompromisoMemoria> Compromisos { get; set; } = new();
        [JsonPropertyName("portafolio")] public List<Obra> Portafolio { get; set; } = new();
        [JsonPropertyName("humor")] public HumorVigente? Humor { get; set; }
        [JsonPropertyName("talla")] public TallaMemoria? Talla { get; set; }
        [JsonPropertyName("resumen_portafolio")] public ResumenPortafolioApi? ResumenPortafolio { get; set; }

        /// <summary>Últimas semillas del cuaderno del artista, la más reciente al final (ADR-0009, 0.3.1).</summary>
        [JsonPropertyName("cuaderno")] public List<SemillaCuaderno>? Cuaderno { get; set; }

        /// <summary>Obras colgadas en casa con su hueco de exposición (ADR-0010, 0.3.1).</summary>
        [JsonPropertyName("exposicion")] public List<ObraExpuestaMemoria>? Exposicion { get; set; }

        /// <summary>Sprites de las obras visuales, separados de <c>portafolio</c> para no tocar el contrato <c>Obra</c> (0.3.1).</summary>
        [JsonPropertyName("sprites")] public List<SpriteObraMemoria>? Sprites { get; set; }
    }

    public sealed class ObraExpuestaMemoria
    {
        [JsonPropertyName("obra_id")] public string ObraId { get; set; } = string.Empty;
        [JsonPropertyName("hueco")] public string Hueco { get; set; } = string.Empty;
    }

    public sealed class SpriteObraMemoria
    {
        [JsonPropertyName("obra_id")] public string ObraId { get; set; } = string.Empty;
        [JsonPropertyName("hash_sprite")] public string? HashSprite { get; set; }
        [JsonPropertyName("png_base64")] public string PngBase64 { get; set; } = string.Empty;
    }

    public sealed class TallaMemoria
    {
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("motivo")] public string? Motivo { get; set; }
        [JsonPropertyName("etapa")] public string? Etapa { get; set; }
        [JsonPropertyName("etapa_indice")] public int? EtapaIndice { get; set; }
        [JsonPropertyName("etapas_totales")] public int EtapasTotales { get; set; } = 3;
        [JsonPropertyName("ultimo_dia")] public int? UltimoDia { get; set; }
        [JsonPropertyName("pendiente_hoy")] public bool PendienteHoy { get; set; }
        [JsonPropertyName("opciones")] public List<string> Opciones { get; set; } = new();
        [JsonPropertyName("terminadas_total")] public int TerminadasTotal { get; set; }
        [JsonPropertyName("ultimas_terminadas")] public List<PiezaTallada>? UltimasTerminadas { get; set; }
    }

    public sealed class ResumenPortafolioApi
    {
        [JsonPropertyName("total")] public int Total { get; set; }
        [JsonPropertyName("por_estado")] public Dictionary<string, int> PorEstado { get; set; } = new();
        [JsonPropertyName("por_formato")] public Dictionary<string, int> PorFormato { get; set; } = new();
        [JsonPropertyName("ultima_obra_id")] public string? UltimaObraId { get; set; }
    }

    public sealed class CompromisoMemoria
    {
        [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
        [JsonPropertyName("con")] public string Con { get; set; } = string.Empty;
        [JsonPropertyName("nombre")] public string? Nombre { get; set; }
        [JsonPropertyName("prosa")] public string Prosa { get; set; } = string.Empty;
        [JsonPropertyName("plazo_juego")] public TiempoJuego PlazoJuego { get; set; } = new();
        [JsonPropertyName("estado")] public string? Estado { get; set; }
        [JsonPropertyName("prorroga_estado")] public string? ProrrogaEstado { get; set; }
        [JsonPropertyName("plazo_propuesto")] public TiempoJuego? PlazoPropuesto { get; set; }
    }

    public sealed class EntradaDiarioMemoria
    {
        [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
        [JsonPropertyName("dia_juego")] public int DiaJuego { get; set; }
        [JsonPropertyName("hora")] public int Hora { get; set; }
        [JsonPropertyName("resumen_prosa")] public string ResumenProsa { get; set; } = string.Empty;
        [JsonPropertyName("saliencia")] public double Saliencia { get; set; }
        [JsonPropertyName("entidades")] public List<string> Entidades { get; set; } = new();
    }

    public sealed class RecuerdoMemoria
    {
        [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
        [JsonPropertyName("texto")] public string Texto { get; set; } = string.Empty;
        [JsonPropertyName("importancia")] public double Importancia { get; set; }
        [JsonPropertyName("origen_diario")] public List<string> OrigenDiario { get; set; } = new();
    }

    public sealed class RelacionMemoria
    {
        [JsonPropertyName("nombre")] public string? Nombre { get; set; }
        [JsonPropertyName("impresion")] public string Impresion { get; set; } = string.Empty;
        [JsonPropertyName("ultima_vez")] public TiempoJuego? UltimaVez { get; set; }
        [JsonPropertyName("corazones")] public int? Corazones { get; set; }
        [JsonPropertyName("etiqueta")] public string? Etiqueta { get; set; }
        [JsonPropertyName("ultimo_regalo")] public string? UltimoRegalo { get; set; }
        [JsonPropertyName("ultimo_gusto")] public string? UltimoGusto { get; set; }
    }

    /// <summary>Respuesta de depuración y estado extendido (<c>GET /api/v1/escena/{personaje}</c> y <c>GET /api/v1/estado/{personaje}</c>, ADS §5, CP-614).</summary>
    public sealed class EscenaActual
    {
        [JsonPropertyName("epoca")] public string Epoca { get; set; } = string.Empty;
        [JsonPropertyName("personaje")] public string Personaje { get; set; } = string.Empty;
        [JsonPropertyName("observacion_disponible")] public bool ObservacionDisponible { get; set; }
        [JsonPropertyName("tiempo_juego")] public TiempoJuego? TiempoJuego { get; set; }
        [JsonPropertyName("ubicacion")] public string? Ubicacion { get; set; }
        [JsonPropertyName("escena")] public string Escena { get; set; } = string.Empty;
        [JsonPropertyName("hechos")] public Dictionary<string, JsonElement>? Hechos { get; set; }
        [JsonPropertyName("fecha")] public FechaJuegoApi? Fecha { get; set; }
        [JsonPropertyName("cuerpo")] public EstadoCuerpoApi? Cuerpo { get; set; }
        [JsonPropertyName("rutina")] public RutinaActualApi? Rutina { get; set; }
        [JsonPropertyName("presupuesto")] public PresupuestoApi? Presupuesto { get; set; }
        [JsonPropertyName("apertura")] public List<NivelAperturaApi>? Apertura { get; set; }
    }

    public sealed class FechaJuegoApi
    {
        [JsonPropertyName("estacion")] public string Estacion { get; set; } = string.Empty;
        [JsonPropertyName("dia_estacion")] public int DiaEstacion { get; set; }
        [JsonPropertyName("anio")] public int Anio { get; set; }
        [JsonPropertyName("dia_semana")] public string DiaSemana { get; set; } = string.Empty;
        [JsonPropertyName("hora_texto")] public string HoraTexto { get; set; } = string.Empty;
        [JsonPropertyName("franja")] public string Franja { get; set; } = string.Empty;
        [JsonPropertyName("clima")] public string Clima { get; set; } = string.Empty;
        [JsonPropertyName("nivel_luz")] public string NivelLuz { get; set; } = string.Empty;
    }

    public sealed class EstadoCuerpoApi
    {
        [JsonPropertyName("controlado")] public bool Controlado { get; set; }
        [JsonPropertyName("ocupado")] public bool Ocupado { get; set; }
        [JsonPropertyName("sentada")] public bool Sentada { get; set; }
        [JsonPropertyName("accion_continua")] public string? AccionContinua { get; set; }
        [JsonPropertyName("obra_en_curso")] public string? ObraEnCurso { get; set; }
        [JsonPropertyName("intencion_activa_id")] public string? IntencionActivaId { get; set; }
        [JsonPropertyName("intencion_activa_objetivo")] public string? IntencionActivaObjetivo { get; set; }
        [JsonPropertyName("energia")] public double Energia { get; set; }
        [JsonPropertyName("atencion")] public string Atencion { get; set; } = string.Empty;
        [JsonPropertyName("mente_habilitada")] public bool MenteHabilitada { get; set; }
        [JsonPropertyName("mente_caida")] public bool MenteCaida { get; set; }
        [JsonPropertyName("ultimo_motivo_degradacion")] public string? UltimoMotivoDegradacion { get; set; }
        [JsonPropertyName("total_degradaciones")] public int TotalDegradaciones { get; set; }
    }

    public sealed class RutinaActualApi
    {
        [JsonPropertyName("clave_horario")] public string? ClaveHorario { get; set; }
        [JsonPropertyName("night_hold")] public bool NightHold { get; set; }
        [JsonPropertyName("festival")] public bool Festival { get; set; }
        [JsonPropertyName("agenda")] public List<EntradaAgendaEstadoApi> Agenda { get; set; } = new();
    }

    public sealed class EntradaAgendaEstadoApi
    {
        [JsonPropertyName("hito")] public string Hito { get; set; } = string.Empty;
        [JsonPropertyName("hora")] public int Hora { get; set; }
        [JsonPropertyName("prosa")] public string Prosa { get; set; } = string.Empty;
        [JsonPropertyName("estado")] public string Estado { get; set; } = string.Empty;
        [JsonPropertyName("anotacion")] public string? Anotacion { get; set; }
    }

    public sealed class PresupuestoApi
    {
        [JsonPropertyName("dia")] public int Dia { get; set; }
        [JsonPropertyName("ordinarios_gastados")] public int OrdinariosGastados { get; set; }
        [JsonPropertyName("ordinarios_max")] public int OrdinariosMax { get; set; }
        [JsonPropertyName("extras_compromisos_gastados")] public int ExtrasCompromisosGastados { get; set; }
        [JsonPropertyName("extras_compromisos_max")] public int ExtrasCompromisosMax { get; set; }
        [JsonPropertyName("despertar_emitido")] public bool DespertarEmitido { get; set; }
        [JsonPropertyName("acostarse_emitido")] public bool AcostarseEmitido { get; set; }
        [JsonPropertyName("interlocuciones")] public int Interlocuciones { get; set; }
        [JsonPropertyName("anticipaciones")] public int Anticipaciones { get; set; }
    }

    public sealed class NivelAperturaApi
    {
        [JsonPropertyName("desde_corazones")] public int DesdeCorazones { get; set; }
        [JsonPropertyName("ensenar")] public bool Ensenar { get; set; }
        [JsonPropertyName("encargos")] public bool Encargos { get; set; }
        [JsonPropertyName("regalar")] public bool Regalar { get; set; }
    }

    /// <summary>Resumen agregado del motor para <c>GET /api/v1/resumen</c> (CP-614).</summary>
    public sealed class ResumenMotorApi
    {
        [JsonPropertyName("epoca")] public string? Epoca { get; set; }
        [JsonPropertyName("idioma_interior")] public string? IdiomaInterior { get; set; }
        [JsonPropertyName("mundo_cargado")] public bool MundoCargado { get; set; }
        [JsonPropertyName("fecha")] public FechaJuegoApi? Fecha { get; set; }
        [JsonPropertyName("night_hold")] public bool NightHold { get; set; }
        [JsonPropertyName("festival")] public bool Festival { get; set; }
        [JsonPropertyName("personajes")] public List<ResumenPersonajeApi> Personajes { get; set; } = new();
        [JsonPropertyName("ultimos_eventos")] public List<EventoMotor> UltimosEventos { get; set; } = new();
    }

    public sealed class ResumenPersonajeApi
    {
        [JsonPropertyName("personaje")] public string Personaje { get; set; } = string.Empty;
        [JsonPropertyName("ubicacion")] public string? Ubicacion { get; set; }
        [JsonPropertyName("humor_resumen")] public string? HumorResumen { get; set; }
        [JsonPropertyName("humor_intensidad")] public double? HumorIntensidad { get; set; }
        [JsonPropertyName("humor_valencia")] public string? HumorValencia { get; set; }
        [JsonPropertyName("controlado")] public bool Controlado { get; set; }
        [JsonPropertyName("mente_habilitada")] public bool MenteHabilitada { get; set; }
        [JsonPropertyName("mente_caida")] public bool MenteCaida { get; set; }
        [JsonPropertyName("intencion_activa")] public string? IntencionActiva { get; set; }
        [JsonPropertyName("pulsos_gastados")] public int PulsosGastados { get; set; }
        [JsonPropertyName("pulsos_max")] public int PulsosMax { get; set; }
        [JsonPropertyName("obras_total")] public int ObrasTotal { get; set; }
        [JsonPropertyName("obras_terminadas")] public int ObrasTerminadas { get; set; }
        [JsonPropertyName("talla_resumen")] public string? TallaResumen { get; set; }
        [JsonPropertyName("compromisos_activos")] public int CompromisosActivos { get; set; }
        [JsonPropertyName("total_degradaciones")] public int TotalDegradaciones { get; set; }
    }

    /// <summary>Carga útil estándar de error HTTP (p. ej. 401, 403, 404, 409).</summary>
    public sealed class ErrorApi
    {
        [JsonPropertyName("error")] public string Error { get; set; } = string.Empty;
        [JsonPropertyName("epoca")] public string? Epoca { get; set; }
        [JsonPropertyName("mundo_cargado")] public bool? MundoCargado { get; set; }
    }

    /// <summary>Solicitud <c>POST /api/v1/obras/{obra_id}/sprite</c> para adjuntar un PNG en base64 a una obra visual.</summary>
    public sealed class SolicitudSpriteObra
    {
        [JsonPropertyName("epoca")] public string? Epoca { get; set; }
        [JsonPropertyName("personaje")] public string? Personaje { get; set; }
        [JsonPropertyName("png_base64")] public string PngBase64 { get; set; } = string.Empty;
        [JsonPropertyName("hash")] public string? Hash { get; set; }
    }

    /// <summary>Respuesta de <c>POST /api/v1/obras/{obra_id}/sprite</c>.</summary>
    public sealed class ResultadoSpriteApi
    {
        [JsonPropertyName("estado")] public string Estado { get; set; } = string.Empty;
        [JsonPropertyName("obra_id")] public string ObraId { get; set; } = string.Empty;
        [JsonPropertyName("hash")] public string? Hash { get; set; }
        [JsonPropertyName("idempotente")] public bool? Idempotente { get; set; }
        [JsonPropertyName("motivo")] public string? Motivo { get; set; }
    }
}
