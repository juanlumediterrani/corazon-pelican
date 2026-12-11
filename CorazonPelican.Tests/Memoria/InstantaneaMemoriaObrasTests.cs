using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Memoria;
using Xunit;

namespace CorazonPelican.Tests.Memoria;

/// <summary>0.3.1 · la instantánea de memoria lleva cuaderno, exposición y sprites para los paneles externos.</summary>
public class InstantaneaMemoriaObrasTests
{
    [Fact]
    public void Proyecta_cuaderno_reciente_exposicion_y_sprites()
    {
        var estado = new EstadoPersonaje();
        for (var i = 1; i <= 14; i++)
        {
            (estado.Cuaderno ??= new()).Add(new SemillaCuaderno { Dia = i, Texto = $"idea {i}" });
        }
        estado.Portafolio.Add(new ObraPortafolio { ObraId = "leah-0001", Formato = "cuadro_pequeno", Estado = "colgada", Hueco = "salon", PngBase64 = "iVBORw0KGgo=", HashSprite = "abc" });
        estado.Portafolio.Add(new ObraPortafolio { ObraId = "leah-0002", Formato = "boceto", Estado = "en_curso", Fase = "borrador" });

        var mem = Consolidacion.ProyectarInstantaneaMemoria(estado, "leah", "ep");

        Assert.Equal(Consolidacion.MaxCuadernoMemoria, mem.Cuaderno!.Count);
        Assert.Equal("idea 14", mem.Cuaderno.Last().Texto);
        var expuesta = Assert.Single(mem.Exposicion!);
        Assert.Equal(("leah-0001", "salon"), (expuesta.ObraId, expuesta.Hueco));
        var sprite = Assert.Single(mem.Sprites!);
        Assert.Equal(("leah-0001", "abc", "iVBORw0KGgo="), (sprite.ObraId, sprite.HashSprite, sprite.PngBase64));
        Assert.Equal("borrador", mem.Portafolio.Single(o => o.ObraId == "leah-0002").Fase);
    }

    [Fact]
    public void Sin_datos_nuevos_omite_los_campos_en_json()
    {
        var mem = Consolidacion.ProyectarInstantaneaMemoria(new EstadoPersonaje(), "elliott", "ep");
        var json = JsonSerializer.Serialize(mem, new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });
        Assert.DoesNotContain("\"cuaderno\"", json);
        Assert.DoesNotContain("\"exposicion\"", json);
        Assert.DoesNotContain("\"sprites\"", json);
    }
}
