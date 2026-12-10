using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.Json.Serialization;
using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Tiempo;

namespace CorazonPelican.Core.Memoria
{
    /// <summary>Estado persistido por personaje junto con la partida (ADS §3.2, P-6).</summary>
    [DataContract]
    public sealed class EstadoPersonaje
    {
        public const int VersionActual = 2;

        [JsonPropertyName("version_esquema")]
        [DataMember(Name = "version_esquema")]
        public int VersionEsquema { get; set; } = VersionActual;

        [JsonPropertyName("siguiente_id_episodio")]
        [DataMember(Name = "siguiente_id_episodio")]
        public int SiguienteIdEpisodio { get; set; } = 1;

        [JsonPropertyName("diario")]
        [DataMember(Name = "diario")]
        public List<EpisodioDiario> Diario { get; set; } = new();

        [JsonPropertyName("recuerdos")]
        [DataMember(Name = "recuerdos")]
        public List<Recuerdo> Recuerdos { get; set; } = new();

        [JsonPropertyName("relaciones")]
        [DataMember(Name = "relaciones")]
        public Dictionary<string, RelacionEstado> Relaciones { get; set; } = new();

        [DataMember(Name = "escultura"), JsonPropertyName("escultura")] public PiezaTallada? Escultura { get; set; }

        [DataMember(Name = "esculturas_terminadas"), JsonPropertyName("esculturas_terminadas")]
        public List<PiezaTallada>? EsculturasTerminadas { get; set; }

        [JsonPropertyName("portafolio")]
        [DataMember(Name = "portafolio")]
        public List<ObraPortafolio> Portafolio { get; set; } = new();

        /// <summary>Cuaderno del artista: semillas sin usar que aún no son obra (ADR-0009).</summary>
        [JsonPropertyName("cuaderno")]
        [DataMember(Name = "cuaderno")]
        public List<SemillaCuaderno>? Cuaderno { get; set; }

        [JsonPropertyName("compromisos")]
        [DataMember(Name = "compromisos")]
        public List<CompromisoEstado> Compromisos { get; set; } = new();

        [JsonPropertyName("contadores")]
        [DataMember(Name = "contadores")]
        public ContadoresPulsos? Contadores { get; set; }

        [JsonPropertyName("intencion_activa")]
        [DataMember(Name = "intencion_activa")]
        public IntencionActiva? IntencionActiva { get; set; }

        [JsonPropertyName("humor")]
        [DataMember(Name = "humor")]
        public EstadoHumor? Humor { get; set; }

        [JsonPropertyName("iniciativa_social")]
        [DataMember(Name = "iniciativa_social")]
        public IniciativaSocialEstado? IniciativaSocial { get; set; }

        [JsonPropertyName("sucesos_humor_aplicados")]
        [DataMember(Name = "sucesos_humor_aplicados")]
        public List<string>? SucesosHumorAplicados { get; set; }

        /// <summary>
        /// Registra un nuevo episodio en el diario con identificador estable único para este personaje
        /// (referenciable en <c>episodios_diario</c> de CP-211 y persistido en CP-107).
        /// </summary>
        public EpisodioDiario AgregarEpisodio(
            int diaJuego,
            int hora,
            string resumenProsa,
            double saliencia,
            IEnumerable<string>? entidades = null)
        {
            if (diaJuego < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(diaJuego), "El día de juego debe ser ≥ 1.");
            }

            if (hora is < HoraJuego.InicioDia or > HoraJuego.FinDia)
            {
                throw new ArgumentOutOfRangeException(nameof(hora), $"La hora debe estar entre {HoraJuego.InicioDia} y {HoraJuego.FinDia}.");
            }

            if (string.IsNullOrWhiteSpace(resumenProsa))
            {
                throw new ArgumentException("El resumen del episodio no puede estar vacío.", nameof(resumenProsa));
            }

            if (saliencia < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(saliencia), "La saliencia no puede ser negativa.");
            }

            var existentes = new HashSet<string>(this.Diario.Select(e => e.Id), StringComparer.Ordinal);
            var numero = Math.Max(1, this.SiguienteIdEpisodio);
            string id;
            do
            {
                id = $"ep-{numero}";
                numero++;
            }
            while (!existentes.Add(id));

            this.SiguienteIdEpisodio = numero;

            var entidadesLista = entidades is null
                ? new List<string>()
                : entidades.Where(e => !string.IsNullOrWhiteSpace(e)).Distinct(StringComparer.Ordinal).ToList();

            var episodio = new EpisodioDiario
            {
                Id = id,
                DiaJuego = diaJuego,
                Hora = hora,
                ResumenProsa = resumenProsa,
                Saliencia = saliencia,
                Entidades = entidadesLista,
            };
            this.Diario.Add(episodio);
            return episodio;
        }

        /// <summary>
        /// Registra un nuevo recuerdo consolidado en el estado del personaje con identificador único
        /// y la lista deduplicada de episodios de origen (<c>origen_diario</c>).
        /// </summary>
        public Recuerdo AgregarRecuerdo(
            string texto,
            double importancia = 0.5,
            IEnumerable<string>? origenDiario = null)
        {
            if (string.IsNullOrWhiteSpace(texto))
            {
                throw new ArgumentException("El texto del recuerdo no puede estar vacío.", nameof(texto));
            }

            if (importancia < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(importancia), "La importancia no puede ser negativa.");
            }

            var existentes = new HashSet<string>(this.Recuerdos.Select(r => r.Id), StringComparer.Ordinal);
            var numero = Math.Max(1, this.Recuerdos.Count + 1);
            foreach (var r in this.Recuerdos)
            {
                if (r.Id.StartsWith("rec-", StringComparison.Ordinal)
                    && int.TryParse(r.Id.AsSpan(4), out var n)
                    && n >= numero)
                {
                    numero = n + 1;
                }
            }

            string id;
            do
            {
                id = $"rec-{numero}";
                numero++;
            }
            while (!existentes.Add(id));

            var origenLista = origenDiario is null
                ? new List<string>()
                : origenDiario.Where(o => !string.IsNullOrWhiteSpace(o)).Distinct(StringComparer.Ordinal).ToList();

            var recuerdo = new Recuerdo
            {
                Id = id,
                Texto = texto,
                Importancia = Math.Clamp(importancia, 0.0, 1.0),
                OrigenDiario = origenLista,
            };
            this.Recuerdos.Add(recuerdo);
            return recuerdo;
        }
    }

    [DataContract]
    public sealed class EpisodioDiario
    {
        [JsonPropertyName("id")]
        [DataMember(Name = "id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("dia_juego")]
        [DataMember(Name = "dia_juego")]
        public int DiaJuego { get; set; }

        [JsonPropertyName("hora")]
        [DataMember(Name = "hora")]
        public int Hora { get; set; }

        [JsonPropertyName("resumen_prosa")]
        [DataMember(Name = "resumen_prosa")]
        public string ResumenProsa { get; set; } = "";

        [JsonPropertyName("saliencia")]
        [DataMember(Name = "saliencia")]
        public double Saliencia { get; set; }

        [JsonPropertyName("entidades")]
        [DataMember(Name = "entidades")]
        public List<string> Entidades { get; set; } = new();
    }

    [DataContract]
    public sealed class Recuerdo
    {
        [JsonPropertyName("id")]
        [DataMember(Name = "id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("texto")]
        [DataMember(Name = "texto")]
        public string Texto { get; set; } = "";

        [JsonPropertyName("importancia")]
        [DataMember(Name = "importancia")]
        public double Importancia { get; set; }

        [JsonPropertyName("origen_diario")]
        [DataMember(Name = "origen_diario")]
        public List<string> OrigenDiario { get; set; } = new();
    }

    [DataContract]
    public sealed class RelacionEstado
    {
        [JsonPropertyName("nombre")]
        [DataMember(Name = "nombre")]
        public string? Nombre { get; set; }

        [JsonPropertyName("impresion")]
        [DataMember(Name = "impresion")]
        public string Impresion { get; set; } = "";

        [JsonPropertyName("ultima_vez")]
        [DataMember(Name = "ultima_vez")]
        public TiempoJuego? UltimaVez { get; set; }

        [JsonPropertyName("corazones")]
        [DataMember(Name = "corazones")]
        public int? Corazones { get; set; }

        [JsonPropertyName("ultimo_regalo")]
        [DataMember(Name = "ultimo_regalo")]
        public string? UltimoRegalo { get; set; }

        [JsonPropertyName("ultimo_gusto")]
        [DataMember(Name = "ultimo_gusto")]
        public string? UltimoGusto { get; set; }
    }

    [DataContract]
    public sealed class ObraPortafolio
    {
        [JsonPropertyName("obra_id")]
        [DataMember(Name = "obra_id")]
        public string ObraId { get; set; } = "";

        [JsonPropertyName("formato")]
        [DataMember(Name = "formato")]
        public string Formato { get; set; } = "";

        [JsonPropertyName("estado")]
        [DataMember(Name = "estado")]
        public string Estado { get; set; } = "";

        [JsonPropertyName("decision")]
        [DataMember(Name = "decision")]
        public DecisionObra? Decision { get; set; }

        [JsonPropertyName("nota")]
        [DataMember(Name = "nota")]
        public string Nota { get; set; } = "";

        [JsonPropertyName("texto")]
        [DataMember(Name = "texto")]
        public string? Texto { get; set; }

        [JsonPropertyName("intentos")]
        [DataMember(Name = "intentos")]
        public int Intentos { get; set; }

        [JsonPropertyName("precio")]
        [DataMember(Name = "precio")]
        public int? Precio { get; set; }

        /// <summary>Hueco de exposición del perfil donde está expuesta; solo con estado <c>colgada</c> (CP-418).</summary>
        [JsonPropertyName("hueco")]
        [DataMember(Name = "hueco", EmitDefaultValue = false)]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Hueco { get; set; }

        [JsonPropertyName("escena_origen")]
        [DataMember(Name = "escena_origen")]
        public string EscenaOrigen { get; set; } = "";

        [JsonPropertyName("png_base64")]
        [DataMember(Name = "png_base64")]
        public string? PngBase64 { get; set; }

        [JsonPropertyName("hash_sprite")]
        [DataMember(Name = "hash_sprite")]
        public string? HashSprite { get; set; }

        [JsonPropertyName("destinatario")]
        [DataMember(Name = "destinatario")]
        public string? Destinatario { get; set; }

        [JsonPropertyName("autocritica")]
        [DataMember(Name = "autocritica")]
        public string? Autocritica { get; set; }

        [JsonPropertyName("creado_en")]
        [DataMember(Name = "creado_en")]
        public TiempoJuego? CreadoEn { get; set; }

        /// <summary>Fase interna del proyecto (ADR-0009); <c>null</c> en obras cerradas o heredadas sin proceso.</summary>
        [JsonPropertyName("fase")]
        [DataMember(Name = "fase")]
        public string? Fase { get; set; }

        [JsonPropertyName("plan")]
        [DataMember(Name = "plan")]
        public List<ParteObra>? Plan { get; set; }

        [JsonPropertyName("versiones")]
        [DataMember(Name = "versiones")]
        public List<VersionObra>? Versiones { get; set; }

        [JsonPropertyName("nota_proxima_sesion")]
        [DataMember(Name = "nota_proxima_sesion")]
        public string? NotaProximaSesion { get; set; }

        [JsonPropertyName("reposo_hasta")]
        [DataMember(Name = "reposo_hasta")]
        public int? ReposoHasta { get; set; }

        [JsonPropertyName("sesiones")]
        [DataMember(Name = "sesiones")]
        public int Sesiones { get; set; }

        [JsonPropertyName("revisiones")]
        [DataMember(Name = "revisiones")]
        public int Revisiones { get; set; }

        [JsonPropertyName("ultima_sesion_dia")]
        [DataMember(Name = "ultima_sesion_dia")]
        public int? UltimaSesionDia { get; set; }

        [JsonPropertyName("instrucciones_visuales")]
        [DataMember(Name = "instrucciones_visuales")]
        public List<string>? InstruccionesVisuales { get; set; }

        /// <summary>El proyecto sigue vivo en el taller: tiene fase y está en curso.</summary>
        public bool EsProyectoActivo()
            => !string.IsNullOrWhiteSpace(this.Fase)
               && string.Equals(this.Estado, "en_curso", StringComparison.Ordinal);
    }

    [DataContract]
    public sealed class CompromisoEstado
    {
        [JsonPropertyName("id")]
        [DataMember(Name = "id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("tipo")]
        [DataMember(Name = "tipo")]
        public string Tipo { get; set; } = "";

        [JsonPropertyName("destinatario")]
        [DataMember(Name = "destinatario")]
        public string Destinatario { get; set; } = "";

        [JsonPropertyName("objeto")]
        [DataMember(Name = "objeto")]
        public string Objeto { get; set; } = "";

        [JsonPropertyName("plazo_vigente")]
        [DataMember(Name = "plazo_vigente")]
        public TiempoJuego PlazoVigente { get; set; } = new();

        [JsonPropertyName("estado")]
        [DataMember(Name = "estado")]
        public string Estado { get; set; } = "";

        [JsonPropertyName("plazo_propuesto")]
        [DataMember(Name = "plazo_propuesto")]
        public TiempoJuego? PlazoPropuesto { get; set; }

        [JsonPropertyName("prorroga")]
        [DataMember(Name = "prorroga")]
        public PeticionProrrogaEstado? Prorroga { get; set; }
    }

    /// <summary>Petición de prórroga de un compromiso persistida en la partida (P-12, CP-502, CP-509).</summary>
    [DataContract]
    public sealed class PeticionProrrogaEstado
    {
        [JsonPropertyName("id")]
        [DataMember(Name = "id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("compromiso_id")]
        [DataMember(Name = "compromiso_id")]
        public string CompromisoId { get; set; } = "";

        [JsonPropertyName("destinatario")]
        [DataMember(Name = "destinatario")]
        public string Destinatario { get; set; } = "";

        [JsonPropertyName("objeto")]
        [DataMember(Name = "objeto")]
        public string Objeto { get; set; } = "";

        [JsonPropertyName("plazo_original")]
        [DataMember(Name = "plazo_original")]
        public TiempoJuego PlazoOriginal { get; set; } = new();

        [JsonPropertyName("plazo_propuesto")]
        [DataMember(Name = "plazo_propuesto")]
        public TiempoJuego PlazoPropuesto { get; set; } = new();

        [JsonPropertyName("estado")]
        [DataMember(Name = "estado")]
        public string Estado { get; set; } = "";

        [JsonPropertyName("creada_en")]
        [DataMember(Name = "creada_en")]
        public TiempoJuego CreadaEn { get; set; } = new();

        [JsonPropertyName("resuelta_en")]
        [DataMember(Name = "resuelta_en")]
        public TiempoJuego? ResueltaEn { get; set; }

        [JsonPropertyName("carta_id")]
        [DataMember(Name = "carta_id")]
        public string? CartaId { get; set; }

        [JsonPropertyName("entregada")]
        [DataMember(Name = "entregada")]
        public bool Entregada { get; set; }
    }

    /// <summary>Estado persistido de la impresión emocional vigente del personaje (P-9, CP-210).</summary>
    [DataContract]
    public sealed class EstadoHumor
    {
        [JsonPropertyName("resumen")]
        [DataMember(Name = "resumen")]
        public string Resumen { get; set; } = "";

        [JsonPropertyName("intensidad_inicial")]
        [DataMember(Name = "intensidad_inicial")]
        public double IntensidadInicial { get; set; }

        [JsonPropertyName("valencia")]
        [DataMember(Name = "valencia")]
        public string? Valencia { get; set; }

        [JsonPropertyName("origen_diario")]
        [DataMember(Name = "origen_diario")]
        public List<string> OrigenDiario { get; set; } = new();

        [JsonPropertyName("creado_en")]
        [DataMember(Name = "creado_en")]
        public TiempoJuego CreadoEn { get; set; } = new();

        [JsonPropertyName("epoca")]
        [DataMember(Name = "epoca")]
        public string? Epoca { get; set; }

        [JsonPropertyName("basada_en_pulso")]
        [DataMember(Name = "basada_en_pulso")]
        public long? BasadaEnPulso { get; set; }
    }

    /// <summary>Registro persistido de enfriamientos de iniciativa social del personaje (CP-613).</summary>
    [DataContract]
    public sealed class IniciativaSocialEstado
    {
        [JsonPropertyName("ultimo_dia_global")]
        [DataMember(Name = "ultimo_dia_global")]
        public int UltimoDiaGlobal { get; set; }

        [JsonPropertyName("ultimos_por_jugador")]
        [DataMember(Name = "ultimos_por_jugador")]
        public Dictionary<string, int> UltimosPorJugador { get; set; } = new();
    }
}
