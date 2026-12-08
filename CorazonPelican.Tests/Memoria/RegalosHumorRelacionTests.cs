using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Intencion;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Sensorio;
using CorazonPelican.Core.Sensorio.Prosa;
using CorazonPelican.Core.Tiempo;
using CorazonPelican.Tests.Contrato;
using Newtonsoft.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CorazonPelican.Tests.Memoria;

/// <summary>
/// Pruebas de ADR-0008 y CP-413: regalos enriquecidos, humor con valencia,
/// modulación corporal (saliencia, iniciativa social y reflejos) e impresión relacional persistida.
/// </summary>
public class RegalosHumorRelacionTests
{
    private static PerfilPersonaje CargarPerfil(string id)
        => JsonConvert.DeserializeObject<PerfilPersonaje>(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", $"{id}.json")))!;

    private static PlantillasProsa CargarPlantillas(string id)
        => PlantillasProsa.DesdeJson(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", $"{id}.plantillas.json")));

    private static Observacion ObservacionPlayaConAna(int dia = 69, int hora = 1410, int corazones = 6)
        => new(
            Dia: dia,
            Hora: hora,
            Ubicacion: "Beach",
            X: 49,
            Y: 19,
            Luz: 0.9,
            Clima: "soleado",
            Entidades: new[]
            {
                new EntidadObservada(
                    "farmer:1",
                    CategoriaEntidad.Granjero,
                    "Ana",
                    "Beach",
                    49,
                    17,
                    new[] { "persona", "granjero" },
                    Corazones: corazones,
                    Visible: true,
                    Distancia: 2.0),
            });

    [Fact]
    public void Regalo_enriquece_suceso_pondera_rasgo_suceso_y_siembra_humor_con_episodio_real()
    {
        var perfil = CargarPerfil("elliott"); // rasgo "suceso": 1.4 > "persona": 1.2
        var plantillas = CargarPlantillas("elliott");
        var estado = new EstadoPersonaje();
        var motor = new MotorHabitante(perfil, plantillas, estado) { Epoca = "ep-regalo-01" };
        var obs = ObservacionPlayaConAna();

        var reaccion = motor.IniciarTurnoRegalo(
            obs,
            "farmer:1",
            "Ana",
            "(O)814",
            "Tinta de calamar",
            GustosRegalo.Encanta,
            ahoraMs: 1_000);

        Assert.NotNull(reaccion.Pulso);
        var pulso = reaccion.Pulso!;
        Assert.True(pulso.Hechos.TryGetValue("regalo_recibido", out var regaloJson));
        Assert.Equal("farmer:1", regaloJson.GetProperty("de").GetString());
        Assert.Equal("Tinta de calamar", regaloJson.GetProperty("objeto").GetString());
        Assert.Equal("(O)814", regaloJson.GetProperty("objeto_id").GetString());
        Assert.Equal("encanta", regaloJson.GetProperty("gusto").GetString());

        Assert.NotNull(pulso.Humor);
        Assert.Equal(ValenciasHumor.Positivo, pulso.Humor!.Valencia);
        Assert.Contains("Tinta de calamar", pulso.Humor.Resumen, StringComparison.Ordinal);
        var epId = Assert.Single(pulso.Humor.OrigenDiario);
        Assert.NotNull(pulso.EpisodiosDiario);
        Assert.Contains(epId, pulso.EpisodiosDiario!.Keys);

        // El rasgo "suceso" (1.4) pondera el suceso de regalo por encima de "persona" (1.2).
        var contexto = new ContextoSaliencia(perfil.Rasgos, EstadoAtencion.Abierta, perfil.Umbrales.Periferia);
        var conEtiquetaSuceso = Saliencia.Calcular(
            new EntidadObservada("suceso:regalo:1", CategoriaEntidad.Suceso, "regalo", "Beach", 49, 18, new[] { "regalo", "suceso", "persona" }),
            49,
            19,
            contexto,
            1.0);
        var sinEtiquetaSuceso = Saliencia.Calcular(
            new EntidadObservada("suceso:regalo:1", CategoriaEntidad.Suceso, "regalo", "Beach", 49, 18, new[] { "regalo", "persona" }),
            49,
            19,
            contexto,
            1.0);
        Assert.True(conEtiquetaSuceso.Total > sinEtiquetaSuceso.Total);
    }

    [Fact]
    public void Humor_modula_saliencia_iniciativa_social_y_reflejos_de_saludo()
    {
        var perfil = CargarPerfil("elliott");
        var obs = new Observacion(
            Dia: 69,
            Hora: 1500,
            Ubicacion: "Beach",
            X: 49,
            Y: 19,
            Luz: 0.9,
            Clima: "soleado",
            Entidades: new[]
            {
                new EntidadObservada("farmer:1", CategoriaEntidad.Granjero, "Ana", "Beach", 49, 13, new[] { "persona", "granjero" }, Corazones: 6, Visible: true, Distancia: 6.0),
            });

        var estadoPositivo = new EstadoPersonaje
        {
            Humor = new EstadoHumor
            {
                Resumen = "contento tras un gran detalle",
                IntensidadInicial = 0.85,
                Valencia = ValenciasHumor.Positivo,
                OrigenDiario = new List<string> { "ep-1" },
                CreadoEn = new TiempoJuego { Dia = 69, Hora = 1400 },
            },
        };
        var estadoNegativo = new EstadoPersonaje
        {
            Humor = new EstadoHumor
            {
                Resumen = "molesto y apagado tras un mal rato",
                IntensidadInicial = 0.85,
                Valencia = ValenciasHumor.Negativo,
                OrigenDiario = new List<string> { "ep-1" },
                CreadoEn = new TiempoJuego { Dia = 69, Hora = 1400 },
            },
        };

        var ahora = new TiempoJuego { Dia = 69, Hora = 1500 };
        var multPos = GestorHumor.MultiplicadorSalienciaSocial(estadoPositivo, ahora, perfil.ObtenerConfigHumor());
        var multNeg = GestorHumor.MultiplicadorSalienciaSocial(estadoNegativo, ahora, perfil.ObtenerConfigHumor());
        Assert.True(multPos > 1.0);
        Assert.True(multNeg < 1.0);

        var iniPos = EvaluadorIniciativaSocial.Evaluar(obs, estadoPositivo, perfil, EstadoAtencion.Abierta);
        var iniNeg = EvaluadorIniciativaSocial.Evaluar(obs, estadoNegativo, perfil, EstadoAtencion.Abierta);
        var candPos = Assert.Single(iniPos);
        if (iniNeg.Count > 0)
        {
            Assert.True(candPos.Disposicion > iniNeg[0].Disposicion);
            Assert.Contains("pide distancia", iniNeg[0].MotivoProsa, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(iniNeg);
        }

        // Reflejo de saludo: con humor positivo entra en foco y saluda; con humor negativo intenso se inhibe aunque esté en foco.
        var obsReflejo = new Observacion(
            Dia: 69,
            Hora: 1500,
            Ubicacion: "Beach",
            X: 49,
            Y: 19,
            Luz: 0.9,
            Clima: "soleado",
            Entidades: new[]
            {
                new EntidadObservada("farmer:1", CategoriaEntidad.Granjero, "Ana", "Beach", 49, 18, new[] { "persona", "granjero" }, Corazones: 8, Visible: true, Distancia: 1.0),
            });
        var contextoPos = new ContextoSaliencia(
            perfil.Rasgos,
            EstadoAtencion.Abierta,
            perfil.Umbrales.Periferia,
            new Dictionary<string, double> { ["persona"] = multPos });
        var bandas = new ClasificadorBandas(perfil.Umbrales)
            .Clasificar(Saliencia.Calcular(obsReflejo, contextoPos, new Novedad()));

        var mundoPos = Simulacion.Escenario.Pasarela().Construir(perfil.Lexico);
        var reflejosPos = new EvaluadorReflejos(perfil);
        var humorPosVigente = GestorHumor.ObtenerVigente(estadoPositivo, ahora, perfil.ObtenerConfigHumor());
        var dispPos = reflejosPos.EvaluarYEjecutar(obsReflejo, bandas, mundoPos.Cuerpo.Ejecutor, 1_000, humorPosVigente);
        Assert.NotNull(dispPos);
        Assert.Equal("saludar_amistad", dispPos!.ReglaId);

        var mundoNeg = Simulacion.Escenario.Pasarela().Construir(perfil.Lexico);
        var reflejosNeg = new EvaluadorReflejos(perfil);
        var humorNegVigente = GestorHumor.ObtenerVigente(estadoNegativo, ahora, perfil.ObtenerConfigHumor());
        var dispNeg = reflejosNeg.EvaluarYEjecutar(obsReflejo, bandas, mundoNeg.Cuerpo.Ejecutor, 1_000, humorNegVigente);
        Assert.Null(dispNeg);
    }

    [Fact]
    public void Mente_acepta_regalo_menciona_objeto_y_guarda_impresion_relacional_persistida()
    {
        var perfil = CargarPerfil("elliott");
        var plantillas = CargarPlantillas("elliott");
        var partida = new EstadoPartida();
        var estado = partida.ObtenerOIniciar(perfil.Id);
        var motor = new MotorHabitante(perfil, plantillas, estado) { Epoca = "ep-regalo-02" };
        var obs = ObservacionPlayaConAna();

        var reaccion = motor.IniciarTurnoRegalo(
            obs,
            "farmer:1",
            "Ana",
            "(O)814",
            "Tinta de calamar",
            GustosRegalo.Encanta,
            ahoraMs: 1_000);
        var pulso = reaccion.Pulso!;
        var epId = pulso.Humor!.OrigenDiario.Single();

        var respuesta = new Respuesta
        {
            BasadaEn = pulso.Id,
            Epoca = pulso.Epoca,
            Pensamiento = "Ana acertó por completo con la Tinta de calamar.",
            Actos = new()
            {
                new Acto { Tipo = TiposActo.AceptaRegalo, Objeto = "Tinta de calamar", Gusto = GustosRegalo.Encanta },
            },
            Frase = "Gracias por la Tinta de calamar, Ana.",
            Relacion = new ImpresionRelacionPropuesta
            {
                Con = "farmer:1",
                Impresion = "Atenta con mi oficio: trajo Tinta de calamar a la playa.",
                OrigenDiario = new() { epId },
            },
        };

        var res = motor.AplicarRespuesta(pulso, respuesta);
        Assert.Equal(Resultado.Aceptada, res.Estado);
        Assert.True(estado.Relaciones.TryGetValue("farmer:1", out var rel));
        Assert.Equal("Atenta con mi oficio: trajo Tinta de calamar a la playa.", rel!.Impresion);

        // El siguiente pulso proyecta la impresión relacional en pulso.Relaciones.
        var siguiente = motor.ForzarPulso(obs, ahoraMs: 2_000);
        Assert.True(siguiente.Emitido);
        var relPulso = Assert.Single(siguiente.Pulso!.Relaciones!);
        Assert.Equal("farmer:1", relPulso.Con);
        Assert.Equal(rel.Impresion, relPulso.Impresion);

        // Checkpoint + recarga sin guardar (R-10).
        var gestor = new GestorPersistenciaPartida();
        Assert.True(gestor.Cargar("DEV", () => partida).Exito);
        string? checkpoint = null;
        Assert.True(gestor.Guardar(e => checkpoint = JsonConvert.SerializeObject(e)).Guardado);

        estado.Relaciones["farmer:1"].Impresion = "Cambio temporal sin guardar";
        var recargado = gestor.Cargar("DEV", () => JsonConvert.DeserializeObject<EstadoPartida>(checkpoint!));
        Assert.True(recargado.Exito);
        var estadoRestaurado = recargado.Estado.ObtenerSiExiste(perfil.Id)!;
        Assert.Equal("Atenta con mi oficio: trajo Tinta de calamar a la playa.", estadoRestaurado.Relaciones["farmer:1"].Impresion);
        Assert.Equal(ValenciasHumor.Positivo, estadoRestaurado.Humor!.Valencia);
    }

    [Fact]
    public void Impresion_relacional_con_episodio_inventado_persona_desconocida_o_valencia_invalida_se_rechaza()
    {
        var perfil = CargarPerfil("elliott");
        var plantillas = CargarPlantillas("elliott");
        var estado = new EstadoPersonaje();
        var motor = new MotorHabitante(perfil, plantillas, estado) { Epoca = "ep-regalo-03" };
        var obs = ObservacionPlayaConAna();

        var pulso = motor.IniciarTurnoRegalo(
            obs,
            "farmer:1",
            "Ana",
            "(O)814",
            "Tinta de calamar",
            GustosRegalo.Encanta,
            ahoraMs: 1_000).Pulso!;

        var resEpInventado = motor.AplicarRespuesta(
            pulso,
            new Respuesta
            {
                BasadaEn = pulso.Id,
                Epoca = pulso.Epoca,
                Pensamiento = "Invento un episodio que no viví.",
                Relacion = new ImpresionRelacionPropuesta
                {
                    Con = "farmer:1",
                    Impresion = "Me trajo algo ayer.",
                    OrigenDiario = new() { "ep-9999" },
                },
            });
        Assert.Equal(Resultado.Rechazada, resEpInventado.Estado);
        Assert.Contains(resEpInventado.Motivos!, m => m.Codigo == "episodio_desconocido");

        var resPersonaDesconocida = motor.AplicarRespuesta(
            pulso,
            new Respuesta
            {
                BasadaEn = pulso.Id,
                Epoca = pulso.Epoca,
                Pensamiento = "Anoto sobre alguien ausente.",
                Relacion = new ImpresionRelacionPropuesta
                {
                    Con = "farmer:999",
                    Impresion = "No está aquí.",
                    OrigenDiario = pulso.Humor!.OrigenDiario.ToList(),
                },
            });
        Assert.Equal(Resultado.Rechazada, resPersonaDesconocida.Estado);
        Assert.Contains(resPersonaDesconocida.Motivos!, m => m.Codigo == "relacion_desconocida");

        var resValenciaInvalida = motor.AplicarRespuesta(
            pulso,
            new Respuesta
            {
                BasadaEn = pulso.Id,
                Epoca = pulso.Epoca,
                Pensamiento = "Uso una valencia fuera del contrato.",
                Humor = new HumorPropuesto
                {
                    Resumen = "contento",
                    Intensidad = 0.7,
                    Valencia = "euforico",
                    OrigenDiario = pulso.Humor!.OrigenDiario.ToList(),
                },
            });
        Assert.Equal(Resultado.Rechazada, resValenciaInvalida.Estado);
        Assert.Contains(resValenciaInvalida.Motivos!, m => m.Codigo == "valencia_invalida");

        Assert.Empty(estado.Relaciones);
    }

    [Fact]
    public void Multijugador_propaga_nombre_real_del_farmhand_en_escena_regalo_relacion_compromiso_y_memoria()
    {
        const string refFarmhand = "farmer:-1375562964767351794";
        const string nombreFarmhand = "mTx";
        var perfil = CargarPerfil("leah");
        var plantillas = CargarPlantillas("leah");
        var estado = new EstadoPersonaje();
        var motor = new MotorHabitante(perfil, plantillas, estado)
        {
            Epoca = "ep-mp-nombre",
            MenteHabilitada = true,
        };

        // Incluso si la observación aún no incluía al jugador en cerca, el turno de regalo lo proyecta con su nombre real.
        var obsSinJugador = new Observacion(
            Dia: 23,
            Hora: 1600,
            Ubicacion: "Forest",
            X: 30,
            Y: 20,
            Luz: 0.9,
            Clima: "soleado",
            Entidades: Array.Empty<EntidadObservada>());

        var reaccion = motor.IniciarTurnoRegalo(
            obsSinJugador,
            refFarmhand,
            nombreFarmhand,
            "(O)SmokedFish",
            "Smoked Halibut",
            GustosRegalo.Gusta,
            ahoraMs: 1_000);

        var pulsoRegalo = reaccion.Pulso!;
        Assert.Contains(nombreFarmhand, pulsoRegalo.Escena, StringComparison.Ordinal);
        Assert.Equal(refFarmhand, pulsoRegalo.Interlocutor?.Ref);
        Assert.Equal(nombreFarmhand, pulsoRegalo.Interlocutor?.Nombre);
        Assert.True(pulsoRegalo.Hechos.TryGetValue("regalo_recibido", out var regaloJson));
        Assert.Equal(refFarmhand, regaloJson.GetProperty("de").GetString());
        Assert.Equal(nombreFarmhand, regaloJson.GetProperty("de_nombre").GetString());
        Assert.True(pulsoRegalo.Hechos.TryGetValue("cerca", out var cercaJson));
        Assert.Contains(cercaJson.EnumerateArray(), e =>
            e.GetProperty("ref").GetString() == refFarmhand
            && e.GetProperty("nombre").GetString() == nombreFarmhand);

        var jsonOpts = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        var nodoRegalo = System.Text.Json.JsonSerializer.SerializeToNode(pulsoRegalo, jsonOpts);
        Assert.True(Esquemas.EsValido("pulso", nodoRegalo));

        var epId = pulsoRegalo.Humor!.OrigenDiario.Single();
        var resAplicada = motor.AplicarRespuesta(pulsoRegalo, new Respuesta
        {
            Epoca = pulsoRegalo.Epoca,
            BasadaEn = pulsoRegalo.Id,
            Pensamiento = $"{nombreFarmhand} me sorprendió con un detalle.",
            Frase = $"Gracias por el detalle, {nombreFarmhand}.",
            Actos = new List<Acto>
            {
                new() { Tipo = TiposActo.AceptaRegalo, Objeto = "Smoked Halibut", Gusto = GustosRegalo.Gusta },
                new() { Tipo = TiposActo.Cita, Para = refFarmhand, Lugar = "tu_casa", Cuando = new TiempoJuego { Dia = 24, Hora = 1200 } },
            },
            Relacion = new ImpresionRelacionPropuesta
            {
                Con = refFarmhand,
                Impresion = $"{nombreFarmhand} me trajo Smoked Halibut.",
                OrigenDiario = new List<string> { epId },
            },
        });
        Assert.True(
            resAplicada.Estado == Resultado.Aceptada,
            string.Join("; ", resAplicada.Motivos?.Select(m => $"{m.Codigo}:{m.Campo}={m.Prosa}") ?? Array.Empty<string>()));
        Assert.Equal(nombreFarmhand, estado.Relaciones[refFarmhand].Nombre);

        // El diálogo en el mismo día o en pulso nuevo conserva Nombre en relaciones, compromisos e instantánea de memoria.
        var pulsoSiguiente = motor.IniciarTurnoDialogo(
            obsSinJugador with { Dia = 23, Hora = 1800 },
            refFarmhand,
            string.Empty,
            ahoraMs: 2_000).Pulso!;

        Assert.Equal(nombreFarmhand, pulsoSiguiente.Interlocutor?.Nombre);
        var relPulso = Assert.Single(pulsoSiguiente.Relaciones!);
        Assert.Equal(refFarmhand, relPulso.Con);
        Assert.Equal(nombreFarmhand, relPulso.Nombre);
        var compPulso = Assert.Single(pulsoSiguiente.CompromisosProximos!);
        Assert.Equal(refFarmhand, compPulso.Con);
        Assert.Equal(nombreFarmhand, compPulso.Nombre);
        var nodoSig = System.Text.Json.JsonSerializer.SerializeToNode(pulsoSiguiente, jsonOpts);
        Assert.True(Esquemas.EsValido("pulso", nodoSig));

        var memoriaApi = motor.ConstruirInstantaneaMemoria();
        Assert.Equal(nombreFarmhand, memoriaApi.Relaciones[refFarmhand].Nombre);
        Assert.Equal(nombreFarmhand, Assert.Single(memoriaApi.Compromisos).Nombre);

        // Al vencer el compromiso, diario y recuerdo nombran a "mTx" en vez del ref técnico crudo.
        var compromiso = Assert.Single(estado.Compromisos);
        Assert.True(GestorCompromisos.MarcarIncumplido(estado, compromiso, new TiempoJuego { Dia = 24, Hora = 1210 }));
        Assert.Contains(estado.Diario, ep => ep.ResumenProsa.Contains(nombreFarmhand, StringComparison.Ordinal) && !ep.ResumenProsa.Contains(refFarmhand, StringComparison.Ordinal));
        Assert.Contains(estado.Recuerdos, rec => rec.Texto.Contains(nombreFarmhand, StringComparison.Ordinal) && !rec.Texto.Contains(refFarmhand, StringComparison.Ordinal));
    }
}
