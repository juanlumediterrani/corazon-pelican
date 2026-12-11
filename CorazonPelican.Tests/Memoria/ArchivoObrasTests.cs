using System.Linq;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Memoria;
using Xunit;

namespace CorazonPelican.Tests.Memoria;

/// <summary>ADR-0011 · obras archivadas: fuera del portafolio activo, dentro de la partida y de /memoria.</summary>
public class ArchivoObrasTests
{
    private static EstadoPersonaje Estado()
    {
        var e = new EstadoPersonaje();
        e.Portafolio.Add(new ObraPortafolio { ObraId = "elliott-0001", Formato = "apunte", Estado = EstadosObra.Terminada, Decision = new DecisionObra { Titulo = "Primavera en la playa" } });
        e.Portafolio.Add(new ObraPortafolio { ObraId = "elliott-0002", Formato = "manuscrito", Estado = EstadosObra.Terminada, Decision = new DecisionObra { Titulo = "Clarity After the Storm" } });
        e.Portafolio.Add(new ObraPortafolio { ObraId = "elliott-0003", Formato = "manuscrito", Estado = EstadosObra.Colgada, Hueco = "salon" });
        e.Portafolio.Add(new ObraPortafolio { ObraId = "elliott-0004", Formato = "poema", Estado = EstadosObra.EnCurso, Fase = "borrador" });
        return e;
    }

    [Fact]
    public void Archiva_solo_terminadas_y_es_idempotente()
    {
        var e = Estado();
        var r = GestorPortafolio.Archivar(e, new[] { "elliott-0001", "elliott-0003", "elliott-0004", "elliott-0099", " elliott-0001 " });

        Assert.Equal(new[] { "elliott-0001" }, r.Archivadas);
        Assert.Equal(new[] { "elliott-0099" }, r.NoEncontradas);
        Assert.Equal(new[] { "elliott-0003 (colgada)", "elliott-0004 (en_curso)" }, r.NoArchivables);
        Assert.Equal(EstadosObra.Archivada, e.Portafolio[0].Estado);

        var otra = GestorPortafolio.Archivar(e, new[] { "elliott-0001" });
        Assert.Empty(otra.Archivadas);
        Assert.Equal(new[] { "elliott-0001" }, otra.YaArchivadas);
    }

    [Fact]
    public void La_mente_no_ve_las_archivadas_pero_memoria_si()
    {
        var e = Estado();
        GestorPortafolio.Archivar(e, new[] { "elliott-0001" });

        var citables = GestorPortafolio.ProyectarObrasCitables(e);
        Assert.DoesNotContain(citables, c => c.Id == "elliott-0001");
        Assert.Contains(citables, c => c.Id == "elliott-0002");

        var mem = Consolidacion.ProyectarInstantaneaMemoria(e, "elliott", "ep");
        Assert.Equal(EstadosObra.Archivada, mem.Portafolio.Single(o => o.ObraId == "elliott-0001").Estado);
        Assert.Equal(1, mem.ResumenPortafolio!.PorEstado[EstadosObra.Archivada]);
    }

    [Fact]
    public void Una_archivada_no_se_regala_vende_ni_ensena()
    {
        Assert.False(EstadosObra.EsRegalable(EstadosObra.Archivada));
        Assert.False(EstadosObra.EsVendible(EstadosObra.Archivada));
        Assert.False(EstadosObra.EsEnsenable(EstadosObra.Archivada));
    }
}
