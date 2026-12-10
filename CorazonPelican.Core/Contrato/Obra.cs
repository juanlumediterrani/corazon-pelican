using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CorazonPelican.Core.Contrato
{
    /// <summary>Obra del portafolio, ADS §3.5. Espejo de <c>schemas/obra.schema.json</c>.</summary>
    public sealed class Obra
    {
        [JsonPropertyName("obra_id")] public string ObraId { get; set; } = "";
        [JsonPropertyName("formato")] public string Formato { get; set; } = "";
        [JsonPropertyName("decision")] public DecisionObra Decision { get; set; } = new();
        [JsonPropertyName("estado")] public string Estado { get; set; } = "";
        [JsonPropertyName("intentos")] public int Intentos { get; set; }
        [JsonPropertyName("texto")] public string? Texto { get; set; }
        [JsonPropertyName("precio")] public int? Precio { get; set; }
        [JsonPropertyName("autocritica")] public string? Autocritica { get; set; }
        [JsonPropertyName("creado_en")] public TiempoJuego? CreadoEn { get; set; }
        [JsonPropertyName("fase")] public string? Fase { get; set; }
        [JsonPropertyName("plan")] public List<ParteObra>? Plan { get; set; }
        [JsonPropertyName("versiones")] public List<VersionObra>? Versiones { get; set; }
        [JsonPropertyName("nota_proxima_sesion")] public string? NotaProximaSesion { get; set; }
        [JsonPropertyName("reposo_hasta")] public int? ReposoHasta { get; set; }
        [JsonPropertyName("sesiones")] public int? Sesiones { get; set; }
        [JsonPropertyName("revisiones")] public int? Revisiones { get; set; }
        [JsonPropertyName("ultima_sesion_dia")] public int? UltimaSesionDia { get; set; }
        [JsonPropertyName("instrucciones_visuales")] public List<string>? InstruccionesVisuales { get; set; }
    }
}
