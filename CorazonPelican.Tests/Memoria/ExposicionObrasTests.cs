using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Config;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Sensorio;
using CorazonPelican.Core.Sensorio.Prosa;
using CorazonPelican.Core.Tiempo;
using Newtonsoft.Json;

namespace CorazonPelican.Tests.Memoria;

/// <summary>
/// CP-418: el personaje expone y retira obras terminadas en los huecos de su casa; el motor valida contra
/// los huecos del perfil y el estado, y el jugador interactúa con lo expuesto a través del personaje.
/// </summary>
public class ExposicionObrasTests
{
    private const string PngMinimo =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=";

    private static PerfilPersonaje CargarPerfil(string id)
        => JsonConvert.DeserializeObject<PerfilPersonaje>(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", $"{id}.json")))!;

    private static PlantillasProsa CargarPlantillas(string id)
        => PlantillasProsa.DesdeJson(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", $"{id}.plantillas.json")));

    private static ObraPortafolio Cuadro(string id, string formato = "cuadro_pequeno", string estado = EstadosObra.Terminada, string? png = PngMinimo)
        => new()
        {
            ObraId = id,
            Formato = formato,
            Estado = estado,
            Decision = new DecisionObra { Titulo = $"Cuadro {id}", Tema = "el bosque", Composicion = "vertical", Paleta = "ocres", Nota = "luz" },
            PngBase64 = png,
        };

    private static Observacion ObservacionBosque(int corazones, int hora = 1200)
        => new(12, hora, "Forest", 33, 25, 1.0, "soleado", new[]
        {
            new EntidadObservada("farmer:1", CategoriaEntidad.Granjero, "Álex", "Forest", 33, 26, new[] { "vecino" }, corazones, Oro: 2000),
        });

    private static MotorHabitante NuevoMotor(string id, EstadoPersonaje estado)
    {
        long nextId = 1;
        return new MotorHabitante(CargarPerfil(id), CargarPlantillas(id), estado, ModoReloj.Vanilla, publicarPulso: p =>
        {
            p.Id = nextId++;
            return p;
        })
        {
            Epoca = "epoca-cp418",
            MenteHabilitada = true,
        };
    }

    [Fact]
    public void Los_perfiles_declaran_pocos_huecos_validos()
    {
        var leah = CargarPerfil("leah");
        var elliott = CargarPerfil("elliott");
        Assert.Equal(2, GestorExposicion.Huecos(leah).Count);
        Assert.Single(GestorExposicion.Huecos(elliott));
        Assert.All(GestorExposicion.Huecos(elliott), h => Assert.DoesNotContain("apunte", h.Formatos));
        Assert.True(PerfilValidator.Validar(leah, ModoValidacion.Normal).EsValido);

        leah.HuecosExposicion![1].Formatos = new List<string> { "poema" };
        var invalido = PerfilValidator.Validar(leah, ModoValidacion.Normal);
        Assert.Contains(invalido.Errores, e => e.Campo == "huecos_exposicion[1].formatos");
    }

    [Fact]
    public void Proyecta_lo_expuesto_los_huecos_libres_y_lo_exponible()
    {
        var perfil = CargarPerfil("leah");
        var estado = new EstadoPersonaje();
        estado.Portafolio.Add(Cuadro("leah-0001"));
        estado.Portafolio.Add(Cuadro("leah-0002", formato: "cuadro_mediano"));
        estado.Portafolio.Add(Cuadro("leah-0003", estado: EstadosObra.EnCurso, png: null));
        estado.Portafolio.Add(Cuadro("leah-0004", png: null));

        var inicial = GestorExposicion.Proyectar(estado, perfil)!;
        Assert.Empty(inicial.Expuestas);
        Assert.Equal(new[] { "pared_ventana", "pared_taller" }, inicial.HuecosLibres.Select(h => h.Id));
        Assert.Equal(new[] { "leah-0001", "leah-0002" }, inicial.Exponibles);

        Assert.Null(GestorExposicion.Validar(estado, perfil, new DecisionExposicion { Accion = "expone", ObraId = "leah-0002", Hueco = "pared_ventana" }));
        GestorExposicion.Aplicar(estado, new DecisionExposicion { Accion = "expone", ObraId = "leah-0002", Hueco = "pared_ventana" });

        var tras = GestorExposicion.Proyectar(estado, perfil)!;
        var expuesta = Assert.Single(tras.Expuestas);
        Assert.Equal(("pared_ventana", "leah-0002"), (expuesta.Hueco, expuesta.ObraId));
        Assert.Equal(new[] { "pared_taller" }, tras.HuecosLibres.Select(h => h.Id));
        // El mediano ya está colgado y el hueco libre no admite medianos: solo queda leah-0001.
        Assert.Equal(new[] { "leah-0001" }, tras.Exponibles);
        Assert.Equal(EstadosObra.Colgada, estado.Portafolio[1].Estado);

        // Viaja como hechos.exposicion y valida contra el esquema del pulso (estructura snake_case).
        var json = System.Text.Json.JsonSerializer.SerializeToElement(tras);
        Assert.True(json.TryGetProperty("huecos_libres", out _));
        Assert.True(json.TryGetProperty("exponibles", out _));
    }

    [Theory]
    [InlineData("expone", "leah-0003", "pared_ventana", "obra_no_exponible")]
    [InlineData("expone", "leah-0004", "pared_ventana", "obra_no_exponible")]
    [InlineData("expone", "leah-0009", "pared_ventana", "obra_inexistente")]
    [InlineData("expone", "leah-0001", "sotano", "hueco_inexistente")]
    [InlineData("expone", "leah-0002", "pared_taller", "hueco_no_admite_formato")]
    [InlineData("expone", "leah-0001", "pared_ventana", "hueco_ocupado")]
    [InlineData("expone", "leah-0005", "pared_taller", "obra_ya_expuesta")]
    [InlineData("retira", "leah-0001", null, "obra_no_expuesta")]
    public void Rechaza_exposiciones_imposibles(string accion, string obraId, string? hueco, string codigo)
    {
        var perfil = CargarPerfil("leah");
        var estado = new EstadoPersonaje();
        estado.Portafolio.Add(Cuadro("leah-0001"));
        estado.Portafolio.Add(Cuadro("leah-0002", formato: "cuadro_mediano"));
        estado.Portafolio.Add(Cuadro("leah-0003", estado: EstadosObra.EnCurso, png: null));
        estado.Portafolio.Add(Cuadro("leah-0004", png: null));
        var colgada = Cuadro("leah-0005");
        colgada.Estado = EstadosObra.Colgada;
        colgada.Hueco = "pared_ventana";
        estado.Portafolio.Add(colgada);

        var motivo = GestorExposicion.Validar(estado, perfil, new DecisionExposicion { Accion = accion, ObraId = obraId, Hueco = hueco });
        Assert.Equal(codigo, motivo?.Codigo);
    }

    [Fact]
    public void El_motor_ofrece_la_exposicion_en_el_pulso_aplica_la_decision_y_avisa_al_host()
    {
        var estado = new EstadoPersonaje();
        estado.Portafolio.Add(Cuadro("leah-0001"));
        var motor = NuevoMotor("leah", estado);
        var avisos = 0;
        motor.ExposicionActualizada += () => avisos++;

        var emitido = motor.ForzarPulso(ObservacionBosque(corazones: 2), ahoraMs: 1_000);
        Assert.True(emitido.Emitido, emitido.MotivoRechazo);
        var pulso = emitido.Pulso!;
        Assert.True(pulso.Hechos.ContainsKey("exposicion"));

        var res = motor.AplicarRespuesta(pulso, new Respuesta
        {
            BasadaEn = pulso.Id,
            Epoca = pulso.Epoca,
            Pensamiento = "Quiero verlo cada mañana.",
            Exposicion = new DecisionExposicion { Accion = "expone", ObraId = "leah-0001", Hueco = "pared_ventana" },
        });

        Assert.Equal(Resultado.Aceptada, res.Estado);
        Assert.Equal(EstadosObra.Colgada, estado.Portafolio[0].Estado);
        Assert.Equal("pared_ventana", estado.Portafolio[0].Hueco);
        Assert.Equal(1, avisos);
        Assert.Contains(estado.Diario, e => e.ResumenProsa.Contains("Has expuesto «Cuadro leah-0001»", StringComparison.Ordinal));

        // Una exposición imposible rechaza la respuesta entera (todos válidos o ninguno).
        var pulso2 = motor.ForzarPulso(ObservacionBosque(corazones: 2, hora: 1300), ahoraMs: 50_000).Pulso!;
        var rechazo = motor.AplicarRespuesta(pulso2, new Respuesta
        {
            BasadaEn = pulso2.Id,
            Epoca = pulso2.Epoca,
            Pensamiento = "Otra vez el mismo.",
            Exposicion = new DecisionExposicion { Accion = "expone", ObraId = "leah-0001", Hueco = "pared_taller" },
        });
        Assert.Equal(Resultado.Rechazada, rechazo.Estado);
        Assert.Contains(rechazo.Motivos!, m => m.Codigo == "obra_ya_expuesta");
        Assert.Equal(1, avisos);
    }

    [Fact]
    public void Regalar_una_obra_expuesta_libera_su_hueco_y_avisa_al_host()
    {
        var estado = new EstadoPersonaje();
        var colgada = Cuadro("leah-0001");
        colgada.Estado = EstadosObra.Colgada;
        colgada.Hueco = "pared_ventana";
        estado.Portafolio.Add(colgada);
        var motor = NuevoMotor("leah", estado);
        var avisos = 0;
        motor.ExposicionActualizada += () => avisos++;

        var pulso = motor.IniciarTurnoDialogo(ObservacionBosque(corazones: 10), "farmer:1", "Álex", ahoraMs: 1_000).Pulso!;
        var res = motor.AplicarRespuesta(pulso, new Respuesta
        {
            BasadaEn = pulso.Id,
            Epoca = pulso.Epoca,
            Frase = "Llévatelo, ya lo he mirado bastante.",
            Actos = new() { new Acto { Tipo = TiposActo.Regala, ObraId = "leah-0001", Para = "farmer:1" } },
        });

        Assert.Equal(Resultado.Aceptada, res.Estado);
        Assert.Equal(EstadosObra.Regalada, colgada.Estado);
        Assert.Null(colgada.Hueco);
        Assert.Equal(1, avisos);
        Assert.Empty(GestorExposicion.Expuestas(estado, motor.Perfil));
    }

    [Fact]
    public void El_menu_de_una_obra_expuesta_respeta_presencia_y_apertura()
    {
        var perfil = CargarPerfil("leah");
        var colgada = Cuadro("leah-0001");
        colgada.Estado = EstadosObra.Colgada;
        colgada.Hueco = "pared_ventana";

        var ausente = OpcionesObraExpuesta.Generar(colgada, perfil, corazones: 10, autorPresente: false);
        Assert.Equal(new[] { OpcionesObraExpuesta.IdMirar, OpcionesObraExpuesta.IdDejar }, ausente.Select(o => o.Id));

        var pocaConfianza = OpcionesObraExpuesta.Generar(colgada, perfil, corazones: 1, autorPresente: true);
        Assert.Equal(new[] { OpcionesObraExpuesta.IdMirar, OpcionesObraExpuesta.IdPreguntar, OpcionesObraExpuesta.IdDejar }, pocaConfianza.Select(o => o.Id));

        var amigos = OpcionesObraExpuesta.Generar(colgada, perfil, corazones: 4, autorPresente: true);
        Assert.Contains(amigos, o => o.Id == OpcionesObraExpuesta.IdComprar && o.Etiqueta == "Comprarla (300g)");
        Assert.DoesNotContain(amigos, o => o.Id == OpcionesObraExpuesta.IdPedir);

        var intimos = OpcionesObraExpuesta.Generar(colgada, perfil, corazones: 9, autorPresente: true);
        Assert.Contains(intimos, o => o.Id == OpcionesObraExpuesta.IdPedir && o.Etiqueta == "Pedírsela a Leah");

        Assert.Equal("Leer", OpcionesObraExpuesta.Generar(new ObraPortafolio { ObraId = "elliott-0001", Formato = "poema", Estado = EstadosObra.Colgada }, CargarPerfil("elliott"), 0, false)[0].Etiqueta);
    }

    [Fact]
    public void Pedir_una_obra_expuesta_habla_con_el_personaje_y_no_transfiere_nada()
    {
        var estado = new EstadoPersonaje();
        var colgada = Cuadro("leah-0001");
        colgada.Estado = EstadosObra.Colgada;
        colgada.Hueco = "pared_ventana";
        estado.Portafolio.Add(colgada);
        estado.Portafolio.Add(Cuadro("leah-0002"));
        var motor = NuevoMotor("leah", estado);

        var pulso = motor.PedirSobreObraExpuesta(ObservacionBosque(corazones: 9), "farmer:1", "leah-0001", OpcionesObraExpuesta.IdPedir, ahoraMs: 1_000);
        Assert.NotNull(pulso);
        Assert.Equal(Motivos.Interlocucion, pulso!.Motivo);
        Assert.Equal("¿Me regalarías «Cuadro leah-0001»?", pulso.Interlocutor?.Texto);
        Assert.Equal(EstadosObra.Colgada, colgada.Estado);

        // Solo sobre obras expuestas, y «mirar» no habla con nadie.
        Assert.Null(motor.PedirSobreObraExpuesta(ObservacionBosque(corazones: 9), "farmer:1", "leah-0002", OpcionesObraExpuesta.IdPedir, ahoraMs: 2_000));
        Assert.Null(motor.PedirSobreObraExpuesta(ObservacionBosque(corazones: 9), "farmer:1", "leah-0001", OpcionesObraExpuesta.IdMirar, ahoraMs: 3_000));
    }

    [Fact]
    public void Las_obras_expuestas_siguen_teniendo_mueble_registrado()
    {
        var colgada = Cuadro("leah-0001");
        colgada.Estado = EstadosObra.Colgada;
        colgada.Hueco = "pared_ventana";
        Assert.True(PlanificadorEntregaObra.TieneMuebleRegistrable(colgada));
        Assert.Equal("(F)CorazonPelican.ObraLibro.elliott-0001", PlanificadorEntregaObra.IdCualificadoMuebleExpuesto(new ObraPortafolio { ObraId = "elliott-0001", Formato = "poema" }));
        Assert.Equal("(F)CorazonPelican.Obra.leah-0001", PlanificadorEntregaObra.IdCualificadoMuebleExpuesto(colgada));
    }
}
