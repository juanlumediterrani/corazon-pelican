using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Sensorio;
using CorazonPelican.Core.Sensorio.Prosa;
using CorazonPelican.Tests.Simulacion;
using Newtonsoft.Json;

namespace CorazonPelican.Tests.Atencion;

/// <summary>
/// La presencia de un granjero se percibe al entrar o salir del mismo mapa que el personaje, con prosa
/// natural de plantilla, nunca al conectarse al servidor.
/// </summary>
public class PresenciaGranjeroTests
{
    private const string Mapa = "Saloon";

    private static PerfilPersonaje CargarPerfil()
        => JsonConvert.DeserializeObject<PerfilPersonaje>(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", "leah.json")))!;

    private static PlantillasProsa CargarPlantillas()
        => PlantillasProsa.DesdeJson(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", "leah.plantillas.json")));

    private static MotorHabitante NuevoMotor()
        => new(CargarPerfil(), CargarPlantillas(), new EstadoPersonaje());

    private static EntidadObservada Granjero(string ubicacion = Mapa, bool visible = true, int x = 12, int y = 18)
        => new("farmer:77", CategoriaEntidad.Granjero, "mTx", ubicacion, x, y, new[] { "persona", "granjero" }, Corazones: 4, Visible: visible);

    private static Observacion Obs(int hora, string ubicacion = Mapa, params EntidadObservada[] entidades)
        => new(22, hora, ubicacion, 10, 18, 1.0, "lluvia", entidades);

    private static List<string> ProsaDe(MotorHabitante motor, string referencia = "farmer:77")
        => motor.Bufer.Entradas
            .Where(e => e.Entidades.Contains(referencia))
            .Select(e => e.Prosa)
            .ToList();

    private static bool EsLlegada(string prosa)
        => CargarPlantillas().PercepcionBufer["granjero_llega"]
            .Any(p => p.Replace("{nombre}", "mTx", StringComparison.Ordinal) == prosa);

    private static bool EsMarcha(string prosa)
        => CargarPlantillas().PercepcionBufer["granjero_se_va"]
            .Any(p => p.Replace("{nombre}", "mTx", StringComparison.Ordinal) == prosa);

    [Fact]
    public void Granjero_que_entra_al_mismo_mapa_se_percibe_como_llegada_una_sola_vez()
    {
        var motor = NuevoMotor();
        motor.ProcesarPaso(Obs(1700), null, 1_000, minutosJuego: 10);
        motor.ProcesarPaso(Obs(1710, Mapa, Granjero()), null, 2_000, minutosJuego: 10);
        motor.ProcesarPaso(Obs(1720, Mapa, Granjero(x: 11)), null, 3_000, minutosJuego: 10);

        var prosa = Assert.Single(ProsaDe(motor));
        Assert.True(EsLlegada(prosa), prosa);
        Assert.DoesNotContain("valle", prosa);
    }

    [Fact]
    public void Si_es_el_personaje_quien_cambia_de_mapa_no_hay_llegada()
    {
        var motor = NuevoMotor();
        motor.ProcesarPaso(Obs(1700, "Town"), null, 1_000, minutosJuego: 10);
        motor.ProcesarPaso(Obs(1710, Mapa, Granjero()), null, 2_000, minutosJuego: 10);

        Assert.DoesNotContain(ProsaDe(motor), EsLlegada);
    }

    [Fact]
    public void Granjero_en_otro_mapa_o_fuera_de_vista_no_se_anuncia()
    {
        var motor = NuevoMotor();
        motor.ProcesarPaso(Obs(1700), null, 1_000, minutosJuego: 10);
        motor.ProcesarPaso(Obs(1710, Mapa, Granjero(visible: false)), null, 2_000, minutosJuego: 10);

        Assert.DoesNotContain(ProsaDe(motor), EsLlegada);
    }

    [Fact]
    public void Granjero_que_sale_del_mapa_se_percibe_como_marcha_y_no_reaparece_como_llegada_enseguida()
    {
        var motor = NuevoMotor();
        motor.ProcesarPaso(Obs(1700), null, 1_000, minutosJuego: 10);
        motor.ProcesarPaso(Obs(1710, Mapa, Granjero()), null, 2_000, minutosJuego: 10);
        motor.ProcesarPaso(Obs(1720), null, 3_000, minutosJuego: 10);

        var prosas = ProsaDe(motor);
        Assert.Equal(2, prosas.Count);
        Assert.True(EsLlegada(prosas[0]), prosas[0]);
        Assert.True(EsMarcha(prosas[1]), prosas[1]);

        // Vuelve a los 10 minutos (p. ej. cruzó la puerta y regresó): no se anuncia otra llegada.
        motor.ProcesarPaso(Obs(1730, Mapa, Granjero()), null, 4_000, minutosJuego: 10);
        Assert.Single(ProsaDe(motor), EsLlegada);

        // Tras el enfriamiento, una nueva entrada sí se percibe como llegada.
        motor.ProcesarPaso(Obs(1740), null, 5_000, minutosJuego: 10);
        motor.ProcesarPaso(Obs(1900, Mapa, Granjero()), null, 6_000, minutosJuego: 80);
        Assert.Equal(2, ProsaDe(motor).Count(EsLlegada));
    }

    [Fact]
    public void Generador_sin_plantillas_de_movimiento_recurre_a_presencia_y_no_narra_la_marcha()
    {
        var plantillas = CargarPlantillas();
        plantillas.PercepcionBufer.Remove("granjero_llega");
        plantillas.PercepcionBufer.Remove("granjero_se_va");

        var llegada = GeneradorAccion.GenerarMovimientoGranjero("farmer:77", "mTx", llega: true, 22, plantillas);
        Assert.Contains("mTx", llegada);
        Assert.Contains(
            plantillas.PercepcionBufer["granjero"],
            p => p.Replace("{nombre}", "mTx", StringComparison.Ordinal) == llegada);
        Assert.Null(GeneradorAccion.GenerarMovimientoGranjero("farmer:77", "mTx", llega: false, 22, plantillas));
    }
}
