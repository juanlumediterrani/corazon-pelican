using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Sensorio;
using CorazonPelican.Core.Sensorio.Prosa;
using CorazonPelican.Core.Tiempo;
using CorazonPelican.Tests.Simulacion;
using Newtonsoft.Json;

namespace CorazonPelican.Tests.Sensorio;

public class SucesosPelicanTests
{
    private static PerfilPersonaje CargarPerfil()
        => JsonConvert.DeserializeObject<PerfilPersonaje>(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", "leah.json")))!;

    private static PlantillasProsa CargarPlantillas()
        => PlantillasProsa.DesdeJson(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", "leah.plantillas.json")));

    [Fact]
    public void Sin_Pelican_configurado_no_se_habilita_integracion()
    {
        Assert.False(ConversorSucesosPelican.EsConfigurado(null));
        Assert.False(ConversorSucesosPelican.EsConfigurado(""));
        Assert.False(ConversorSucesosPelican.EsConfigurado("   "));
        Assert.True(ConversorSucesosPelican.EsConfigurado("http://127.0.0.1:8085"));
    }

    [Fact]
    public void Conexion_y_desconexion_al_servidor_no_son_diegeticas()
    {
        const string json = """
        {
          "SinceId": 0,
          "LastEventId": 43,
          "Events": [
            {
              "Id": 42,
              "Type": "player.connected",
              "Summary": "Álex se ha conectado al servidor.",
              "Data": { "playerName": "Álex", "playerId": "123456" }
            },
            {
              "Id": 43,
              "Type": "player.disconnected",
              "Summary": "Álex se ha desconectado.",
              "Data": { "playerName": "Álex", "playerId": "123456" }
            }
          ]
        }
        """;

        var eventos = ConversorSucesosPelican.ParsearRespuestaJson(json, out var lastId);
        Assert.Equal(43, lastId);
        Assert.Equal(2, eventos.Count);

        // Un habitante no sabe quién entra al servidor: la presencia se percibe al llegar al mismo mapa.
        var cola = new ColaSucesosPelican();
        foreach (var evento in eventos)
        {
            Assert.False(ConversorSucesosPelican.EsTipoDiegetico(evento.Type));
            Assert.Null(ConversorSucesosPelican.Convertir(evento, "Forest", 33, 25));
            cola.Encolar(evento);
        }

        Assert.Equal(0, cola.CantidadPendiente);

        var obsBase = new Observacion(10, 1000, "Forest", 33, 25, 1.0, "soleado", Array.Empty<EntidadObservada>());
        var obs = cola.AplicarAObservacion(obsBase, "leah");
        Assert.Same(obsBase, obs);

        var motor = new MotorHabitante(CargarPerfil(), CargarPlantillas(), new EstadoPersonaje(), ModoReloj.Pelican);
        Assert.DoesNotContain("Álex", motor.PrevisualizarEscena(obs).Escena);
    }

    [Fact]
    public void Festival_de_Pelican_aparece_como_suceso_en_la_siguiente_escena()
    {
        var cola = new ColaSucesosPelican();
        cola.Encolar(new EventoHostPelican { Id = 7, Type = "festival.run.started", Summary = "Comienza la Danza de las Flores." });

        var obsBase = new Observacion(10, 1000, "Forest", 33, 25, 1.0, "soleado", Array.Empty<EntidadObservada>());
        var obsConSuceso = cola.AplicarAObservacion(obsBase);
        Assert.Equal(0, cola.CantidadPendiente);

        var sucesoObs = Assert.Single(obsConSuceso.Sucesos!);
        Assert.Equal("festival.run.started", sucesoObs.Tipo);
        Assert.Equal(CategoriaEntidad.Suceso, Assert.Single(obsConSuceso.Entidades).Categoria);

        var motor = new MotorHabitante(CargarPerfil(), CargarPlantillas(), new EstadoPersonaje(), ModoReloj.Pelican)
        {
            Epoca = "epoca-cp602",
        };
        Assert.Contains("Danza de las Flores", motor.PrevisualizarEscena(obsConSuceso).Escena);
    }

    [Fact]
    public void Filtra_ruido_administrativo_y_entrega_sucesos_a_multiples_personajes_CP607()
    {
        var obsBase = new Observacion(10, 1000, "Forest", 33, 25, 1.0, "soleado", Array.Empty<EntidadObservada>());

        // Eventos internos de administración/seguridad/telemetría no deben entrar como entidades en escena.
        foreach (var tipoRuido in new[] { "checkpoint.created", "economy.daily", "rollover.started", "host.lockdown", "host.test.command", "player.pairing.invited" })
        {
            Assert.Null(ConversorSucesosPelican.Convertir(
                new EventoHostPelican { Id = 1, Type = tipoRuido, Summary = $"Resumen interno {tipoRuido}" },
                "Forest",
                33,
                25));
        }

        var cola = new ColaSucesosPelican();
        cola.Encolar(new EventoHostPelican { Id = 10, Type = "checkpoint.created", Summary = "Checkpoint completado." });
        cola.Encolar(new EventoHostPelican
        {
            Id = 11,
            Type = "player.connected",
            Summary = "Marta llegó al valle.",
            Data = new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["playerName"] = System.Text.Json.JsonDocument.Parse("\"Marta\"").RootElement,
                ["playerId"] = System.Text.Json.JsonDocument.Parse("\"77\"").RootElement,
            },
        });
        cola.Encolar(new EventoHostPelican { Id = 12, Type = "festival.run.started", Summary = "Comienza la Danza de las Flores." });

        var obsLeah = cola.AplicarAObservacion(obsBase, "leah");
        var obsElliott = cola.AplicarAObservacion(obsBase, "elliott");
        // Solo el festival: la conexión de Marta no es diegética.
        Assert.Single(obsLeah.Sucesos!);
        Assert.Single(obsElliott.Sucesos!);

        // Una segunda lectura del mismo personaje no duplica los eventos ya consumidos.
        var obsLeahSegunda = cola.AplicarAObservacion(obsBase, "leah");
        Assert.Null(obsLeahSegunda.Sucesos);
    }
}
