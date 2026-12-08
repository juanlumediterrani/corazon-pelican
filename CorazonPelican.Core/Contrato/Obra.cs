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
    }
}
