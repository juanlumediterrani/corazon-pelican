using System.Text.RegularExpressions;
using CorazonPelican.Core.Api;
using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Config;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Idioma;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Sensorio;
using CorazonPelican.Core.Sensorio.Prosa;
using CorazonPelican.Tests.Simulacion;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CorazonPelican.Tests.Idioma;

/// <summary>
/// La variante inglesa del mundo interior es una traducción derivada del español:
/// mismos personajes, mismas claves y placeholders, y cobertura de todos los literales del motor.
/// </summary>
public class IdiomaInglesTests
{
    private static readonly string[] Personajes = { "leah", "elliott" };

    private static string Personaje(string fichero) => Repo.Ruta("CorazonPelican", "assets", "personajes", fichero);

    private static IEnumerable<string> FuentesMotor()
        => Directory.GetFiles(Repo.Ruta("CorazonPelican.Core"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Repo.Ruta("CorazonPelican"), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));

    private static List<string> Placeholders(string s)
        => Regex.Matches(s, @"\{[^{}]*\}").Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal).ToList();

    [Fact]
    public void Config_anterior_con_idioma_se_puede_seguir_cargando()
    {
        var config = JsonConvert.DeserializeObject<CorazonConfig>("""{"Personajes":["leah"],"Idioma":"en"}""");
        Assert.NotNull(config);
        Assert.Empty(config.Validate());
    }

    [Theory]
    [InlineData("en", "es")]
    [InlineData("es", "en")]
    [InlineData("fr", "en")]
    public void El_idioma_del_anfitrion_llega_a_salud_y_a_los_pulsos_sin_cambiar_el_dialogo(string anfitrion, string cliente)
    {
        var api = new ApiMotor();
        api.IniciarEpoca("ep-1", new[] { "leah" }, anfitrion);

        var pulso = api.EmitirPulso(new Pulso { Personaje = "leah", Idioma = cliente });

        Assert.Equal(cliente, pulso.Idioma);
        Assert.Equal(anfitrion, pulso.IdiomaInterior);
        Assert.Equal(anfitrion, api.ObtenerSalud().IdiomaInterior);
        api.MarcarSinMundo();
        Assert.Null(api.ObtenerSalud().IdiomaInterior);
    }

    [Fact]
    public void La_tabla_inglesa_del_motor_cubre_todos_los_literales_con_sus_placeholders()
    {
        var tabla = TablaTextos.DesdeJson("en", File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "i18n", "motor.en.json")));
        var faltan = new List<string>();
        foreach (var fuente in FuentesMotor())
        {
            foreach (Match m in Regex.Matches(File.ReadAllText(fuente), @"TextosMotor\.[TF]\(""((?:[^""\\]|\\.)*)"""))
            {
                var clave = Regex.Unescape(m.Groups[1].Value);
                if (!tabla.Traducciones.TryGetValue(clave, out var en) || string.IsNullOrWhiteSpace(en))
                {
                    faltan.Add($"{Path.GetFileName(fuente)}: {clave}");
                    continue;
                }

                Assert.Equal(Placeholders(clave), Placeholders(en));
            }
        }

        Assert.Empty(faltan);
    }

    [Fact]
    public void Tabla_traduce_formatea_y_cae_al_espanol_sin_traduccion()
    {
        var tabla = new TablaTextos("en", new Dictionary<string, string>
        {
            ["regalo recibido de {0}"] = "gift received from {0}",
        });
        Assert.Equal("gift received from mTx", tabla.F("regalo recibido de {0}", "mTx"));
        Assert.Equal("al norte", tabla.T("al norte"));
        Assert.Equal("es", TablaTextos.Espanol.Idioma);
        Assert.Equal("regalo recibido de mTx", TablaTextos.Espanol.F("regalo recibido de {0}", "mTx"));
    }

    [Theory]
    [InlineData("leah")]
    [InlineData("elliott")]
    public void Perfil_ingles_valida_y_conserva_todo_salvo_la_prosa(string id)
    {
        var es = JObject.Parse(File.ReadAllText(Personaje($"{id}.json")));
        var en = JObject.Parse(File.ReadAllText(Personaje($"{id}.en.json")));
        foreach (var prop in es.Properties())
        {
            if (prop.Name is "lexico" or "catalogo_hitos" or "plantillas" or "voz")
            {
                continue;
            }

            if (prop.Name is "huecos_exposicion")
            {
                // CP-418: solo cambia la prosa de cada hueco; id, ubicación, casilla y formatos son idénticos.
                static JToken SinProsa(JToken? t)
                {
                    var copia = t!.DeepClone();
                    foreach (var hueco in copia.Children<JObject>())
                    {
                        hueco.Remove("prosa");
                    }

                    return copia;
                }

                Assert.True(JToken.DeepEquals(SinProsa(prop.Value), SinProsa(en[prop.Name])), $"{id}: «{prop.Name}» difiere fuera de la prosa");
                continue;
            }

            Assert.True(JToken.DeepEquals(prop.Value, en[prop.Name]), $"{id}: «{prop.Name}» difiere");
        }

        Assert.Equal($"assets/personajes/{id}.en.plantillas.json", (string?)en["plantillas"]);
        Assert.Equal($"assets/personajes/{id}.en.voz.md", (string?)en["voz"]);
        Assert.True(File.Exists(Personaje($"{id}.en.voz.md")));

        var perfilEs = JsonConvert.DeserializeObject<PerfilPersonaje>(es.ToString())!;
        var perfilEn = JsonConvert.DeserializeObject<PerfilPersonaje>(en.ToString())!;
        var resultadoEs = PerfilValidator.Validar(perfilEs, ModoValidacion.Normal);
        var resultadoEn = PerfilValidator.Validar(perfilEn, ModoValidacion.Normal);
        Assert.Equal(resultadoEs.EsValido, resultadoEn.EsValido);
        Assert.Equal(resultadoEs.Errores.Count, resultadoEn.Errores.Count);
    }

    [Theory]
    [InlineData("leah")]
    [InlineData("elliott")]
    public void Plantillas_inglesas_validan_y_conservan_claves_y_placeholders(string id)
    {
        var es = JToken.Parse(File.ReadAllText(Personaje($"{id}.plantillas.json")));
        var en = JToken.Parse(File.ReadAllText(Personaje($"{id}.en.plantillas.json")));
        Comparar(es, en, id);

        var plantillas = PlantillasProsa.DesdeJson(File.ReadAllText(Personaje($"{id}.en.plantillas.json")));
        var validacion = PlantillasProsa.Validar(plantillas);
        Assert.True(validacion.EsValido, string.Join("; ", validacion.Errores));
    }

    [Fact]
    public void Escena_con_plantillas_inglesas_sale_en_ingles()
    {
        var perfil = JsonConvert.DeserializeObject<PerfilPersonaje>(File.ReadAllText(Personaje("leah.en.json")))!;
        var plantillas = PlantillasProsa.DesdeJson(File.ReadAllText(Personaje("leah.en.plantillas.json")));
        var motor = new MotorHabitante(perfil, plantillas, new EstadoPersonaje());
        var mtx = new EntidadObservada("farmer:77", CategoriaEntidad.Granjero, "mTx", "Forest", 34, 24, new[] { "persona" }, Corazones: 4);
        var escena = motor.PrevisualizarEscena(new Observacion(10, 1000, "Forest", 33, 25, 1.0, "soleado", new[] { mtx })).Escena;

        Assert.Contains("mTx", escena);
        Assert.Matches(@"\b(You|you|the)\b", escena);
        Assert.DoesNotMatch(@"\b(Estás|Tienes|delante|primavera)\b", escena);
    }

    private static void Comparar(JToken es, JToken en, string ruta)
    {
        Assert.Equal(es.Type, en.Type);
        switch (es)
        {
            case JObject o:
                Assert.Equal(o.Properties().Select(p => p.Name), ((JObject)en).Properties().Select(p => p.Name));
                foreach (var p in o.Properties())
                {
                    Comparar(p.Value, en[p.Name]!, $"{ruta}.{p.Name}");
                }

                break;
            case JArray a:
                Assert.Equal(a.Count, ((JArray)en).Count);
                for (var i = 0; i < a.Count; i++)
                {
                    Comparar(a[i], en[i]!, $"{ruta}[{i}]");
                }

                break;
            case JValue { Type: JTokenType.String } v:
                Assert.True(
                    Placeholders((string)v!).SequenceEqual(Placeholders((string)en!)),
                    $"{ruta}: placeholders distintos");
                break;
        }
    }
}
