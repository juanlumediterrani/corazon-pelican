using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CorazonPelican.Core.Contrato
{
    /// <summary>
    /// Respuesta (mente → motor), ADS §3.4. Espejo de <c>schemas/respuesta.schema.json</c>.
    /// Pensar en prosa, decidir en léxico (P-11): <see cref="Pensamiento"/> y los demás campos de
    /// prosa nunca se ejecutan; solo los campos efectivos llegan al cuerpo.
    /// </summary>
    public sealed class Respuesta
    {
        [JsonPropertyName("pensamiento")] public string Pensamiento { get; set; } = "";
        [JsonPropertyName("epoca")] public string Epoca { get; set; } = "";
        [JsonPropertyName("basada_en")] public long BasadaEn { get; set; }
        [JsonPropertyName("intencion")] public IntencionPropuesta? Intencion { get; set; }
        [JsonPropertyName("frase")] public string? Frase { get; set; }
        [JsonPropertyName("dialogo")] public DialogoPreparado? Dialogo { get; set; }
        [JsonPropertyName("actos")] public List<Acto>? Actos { get; set; }
        [JsonPropertyName("memoria")] public MemoriaPropuesta? Memoria { get; set; }
        [JsonPropertyName("humor")] public HumorPropuesto? Humor { get; set; }
        [JsonPropertyName("relacion")] public ImpresionRelacionPropuesta? Relacion { get; set; }
        [JsonPropertyName("talla")] public string? Talla { get; set; }
        [JsonPropertyName("exposicion")] public DecisionExposicion? Exposicion { get; set; }
        [JsonPropertyName("obra")] public ObraPropuesta? Obra { get; set; }
        [JsonPropertyName("semillas")] public List<string>? Semillas { get; set; }
        [JsonPropertyName("talla_nota")] public string? TallaNota { get; set; }
        [JsonPropertyName("agenda")] public List<EstadoAgenda>? Agenda { get; set; }
    }

    /// <summary>Exponer o retirar una obra en un hueco de la casa (CP-418).</summary>
    public sealed class DecisionExposicion
    {
        public const string Expone = "expone";
        public const string Retira = "retira";

        [JsonPropertyName("accion")] public string Accion { get; set; } = "";
        [JsonPropertyName("obra_id")] public string ObraId { get; set; } = "";
        [JsonPropertyName("hueco"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Hueco { get; set; }
    }

    public sealed class IntencionPropuesta
    {
        [JsonPropertyName("objetivo")] public string Objetivo { get; set; } = "";
        [JsonPropertyName("porque")] public string Porque { get; set; } = "";
        [JsonPropertyName("plazo_juego")] public TiempoJuego? PlazoJuego { get; set; }
        [JsonPropertyName("pesos_atencion")] public Dictionary<string, double>? PesosAtencion { get; set; }
        [JsonPropertyName("plan")] public List<PasoPlan> Plan { get; set; } = new();
        [JsonPropertyName("cambios_rutina")] public List<CambioRutina>? CambiosRutina { get; set; }
    }

    /// <summary>Cambio sobre una entrada del horario de hoy (GSS §5.3, R-16).</summary>
    public sealed class CambioRutina
    {
        [JsonPropertyName("hito")] public string Hito { get; set; } = "";
        [JsonPropertyName("cambio")] public string Cambio { get; set; } = "";
        [JsonPropertyName("hora")] public int? Hora { get; set; }
        [JsonPropertyName("plan")] public List<PasoPlan>? Plan { get; set; }
    }

    /// <summary>
    /// Acto de habla (GSS §8.2). Un solo tipo con los campos de todos los actos; qué campos exige
    /// cada uno lo fija el esquema y lo comprueba el validador de actos (CP-501).
    /// </summary>
    public sealed class Acto
    {
        [JsonPropertyName("acto")] public string Tipo { get; set; } = "";
        [JsonPropertyName("obra")] public string? Obra { get; set; }
        [JsonPropertyName("obra_id")] public string? ObraId { get; set; }
        [JsonPropertyName("tema")] public string? Tema { get; set; }
        [JsonPropertyName("para")] public string? Para { get; set; }
        [JsonPropertyName("lugar")] public string? Lugar { get; set; }
        [JsonPropertyName("cuando")] public TiempoJuego? Cuando { get; set; }
        [JsonPropertyName("motivo")] public string? Motivo { get; set; }
        [JsonPropertyName("objeto")] public string? Objeto { get; set; }
        [JsonPropertyName("gusto")] public string? Gusto { get; set; }
    }

    public sealed class MemoriaPropuesta
    {
        private List<string> recordar = new();

        [JsonPropertyName("recordar")]
        public List<string>? Recordar
        {
            get => this.Reflexiones == null ? this.recordar : null;
            set => this.recordar = value ?? new();
        }

        [JsonPropertyName("reflexiones")] public List<ReflexionPropuesta>? Reflexiones { get; set; }
    }

    public sealed class ReflexionPropuesta
    {
        [JsonPropertyName("texto")] public string Texto { get; set; } = "";
        [JsonPropertyName("origen_diario")] public List<string> OrigenDiario { get; set; } = new();
    }

    public sealed class ObraPropuesta
    {
        [JsonPropertyName("accion")] public string Accion { get; set; } = "";
        [JsonPropertyName("obra_id")] public string? ObraId { get; set; }
        [JsonPropertyName("formato")] public string Formato { get; set; } = "";
        [JsonPropertyName("decision")] public DecisionObra Decision { get; set; } = new();
        [JsonPropertyName("plan")] public List<PartePlanPropuesta>? Plan { get; set; }
        [JsonPropertyName("parte")] public string? Parte { get; set; }
        [JsonPropertyName("texto")] public string? Texto { get; set; }
        [JsonPropertyName("instruccion_visual")] public string? InstruccionVisual { get; set; }
        [JsonPropertyName("cambios")] public List<string>? Cambios { get; set; }
        [JsonPropertyName("nota_proxima_sesion")] public string? NotaProximaSesion { get; set; }
        [JsonPropertyName("autocritica")] public string? Autocritica { get; set; }
        [JsonPropertyName("intentos")] public int? Intentos { get; set; }
    }

    public sealed class DialogoPreparado
    {
        [JsonPropertyName("para")] public string? Para { get; set; }
        [JsonPropertyName("tipo")] public string Tipo { get; set; } = "afirmacion";
        [JsonPropertyName("texto")] public string Texto { get; set; } = "";
        [JsonPropertyName("opciones")] public List<OpcionDialogoPreparado>? Opciones { get; set; }
    }

    public sealed class OpcionDialogoPreparado
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("texto")] public string Texto { get; set; } = "";
        [JsonPropertyName("respuesta")] public string Respuesta { get; set; } = "";
    }

    public sealed class EstadoAgenda
    {
        [JsonPropertyName("hito")] public string Hito { get; set; } = "";
        [JsonPropertyName("estado")] public string Estado { get; set; } = "";
    }
}
