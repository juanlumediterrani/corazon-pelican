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
/// CP-417: el jugador ve y recibe las obras. El plan de entrega es puro (Core) y el motor emite
/// <see cref="MotorHabitante.ObraEntregada"/> para obras literarias y visuales.
/// </summary>
public class EntregaObraTests
{
    // PNG 1×1 transparente: basta para que la obra tenga sprite.
    private const string PngMinimo =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=";

    private static PerfilPersonaje CargarPerfil(string id)
        => JsonConvert.DeserializeObject<PerfilPersonaje>(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", $"{id}.json")))!;

    private static PlantillasProsa CargarPlantillas(string id)
        => PlantillasProsa.DesdeJson(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", $"{id}.plantillas.json")));

    private static ObraPortafolio Poema(string estado, string id = "elliott-0001")
        => new()
        {
            ObraId = id,
            Formato = "poema",
            Estado = estado,
            Decision = new DecisionObra { Titulo = "Marea baja", Tema = "el mar", Composicion = "dos estrofas", Paleta = "sal", Nota = "lento" },
            Nota = "lento",
            Texto = "La marea se retira\ny deja la arena encendida.",
        };

    private static ObraPortafolio Cuadro(string estado, string? png = PngMinimo, string id = "leah-0001")
        => new()
        {
            ObraId = id,
            Formato = "cuadro_pequeno",
            Estado = estado,
            Decision = new DecisionObra { Titulo = "Robles en otoño", Tema = "el bosque", Composicion = "vertical", Paleta = "ocres", Nota = "luz baja" },
            Nota = "luz baja",
            PngBase64 = png,
        };

    private static Observacion ObservacionBosque(int corazones, int hora = 1200)
        => new(
            Dia: 12,
            Hora: hora,
            Ubicacion: "Forest",
            X: 33,
            Y: 25,
            Luz: 1.0,
            Clima: "soleado",
            Entidades: new[]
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
            Epoca = "epoca-cp417",
            MenteHabilitada = true,
        };
    }

    [Fact]
    public void Ensenar_una_obra_literaria_abre_su_lectura_y_un_borrador_se_marca_como_tal()
    {
        var terminada = PlanificadorEntregaObra.Planificar(TiposActo.Ensena, Poema(EstadosObra.Terminada));
        Assert.Equal(TipoEntregaObra.LecturaEnPantalla, terminada.Tipo);
        Assert.False(terminada.EsBorrador);
        Assert.Equal("Marea baja", terminada.Titulo);
        Assert.Equal(0, terminada.PrecioCobrar);

        var enCurso = Poema(EstadosObra.EnCurso);
        var borrador = PlanificadorEntregaObra.Planificar(TiposActo.Ensena, enCurso);
        Assert.Equal(TipoEntregaObra.LecturaEnPantalla, borrador.Tipo);
        Assert.True(borrador.EsBorrador);
        Assert.Equal("Marea baja (borrador)", borrador.Titulo);

        var lectura = GestorPortafolio.FormatearLecturaObraTexto(enCurso, "Elliott");
        Assert.StartsWith("«Marea baja (borrador)» (poema — Elliott)", lectura);
        Assert.Contains("La marea se retira", lectura);
        Assert.DoesNotContain("(borrador)", GestorPortafolio.FormatearLecturaObraTexto(Poema(EstadosObra.Terminada), "Elliott"));
    }

    [Fact]
    public void Regalar_o_vender_una_obra_literaria_sigue_siendo_una_carta()
    {
        var regalada = PlanificadorEntregaObra.Planificar(TiposActo.Regala, Poema(EstadosObra.Regalada));
        Assert.Equal(TipoEntregaObra.CartaTexto, regalada.Tipo);
        Assert.Equal(0, regalada.PrecioCobrar);

        var vendida = PlanificadorEntregaObra.Planificar(TiposActo.Vende, Poema(EstadosObra.Vendida));
        Assert.Equal(TipoEntregaObra.CartaTexto, vendida.Tipo);
        Assert.Equal(240, vendida.PrecioCobrar);
    }

    [Fact]
    public void Ensenar_un_cuadro_muestra_su_sprite_solo_si_lo_tiene()
    {
        Assert.Equal(TipoEntregaObra.SpriteEnPantalla, PlanificadorEntregaObra.Planificar(TiposActo.Ensena, Cuadro(EstadosObra.Terminada)).Tipo);
        Assert.Equal(TipoEntregaObra.Ninguna, PlanificadorEntregaObra.Planificar(TiposActo.Ensena, Cuadro(EstadosObra.EnCurso, png: null)).Tipo);
    }

    [Fact]
    public void Regalar_o_vender_un_cuadro_entrega_su_mueble_y_el_mueble_sigue_registrado()
    {
        var regalado = Cuadro(EstadosObra.Regalada);
        var planRegalo = PlanificadorEntregaObra.Planificar(TiposActo.Regala, regalado);
        Assert.Equal(TipoEntregaObra.MuebleObra, planRegalo.Tipo);
        Assert.Equal(0, planRegalo.PrecioCobrar);

        var planVenta = PlanificadorEntregaObra.Planificar(TiposActo.Vende, Cuadro(EstadosObra.Vendida));
        Assert.Equal(TipoEntregaObra.MuebleObra, planVenta.Tipo);
        Assert.Equal(300, planVenta.PrecioCobrar);

        // El ítem que recibe el jugador debe seguir existiendo en Data/Furniture tras cambiar de estado.
        Assert.True(PlanificadorEntregaObra.TieneMuebleRegistrable(regalado));
        Assert.True(PlanificadorEntregaObra.TieneMuebleRegistrable(Cuadro(EstadosObra.Vendida)));
        Assert.True(PlanificadorEntregaObra.TieneMuebleRegistrable(Cuadro(EstadosObra.Terminada)));
        Assert.False(PlanificadorEntregaObra.TieneMuebleRegistrable(Cuadro(EstadosObra.Descartada)));
        Assert.False(PlanificadorEntregaObra.TieneMuebleRegistrable(Cuadro(EstadosObra.EnCurso)));
        Assert.False(PlanificadorEntregaObra.TieneMuebleRegistrable(Cuadro(EstadosObra.Regalada, png: null)));
        Assert.False(PlanificadorEntregaObra.TieneMuebleRegistrable(Poema(EstadosObra.Regalada)));

        // Sin sprite no hay mueble que entregar.
        Assert.Equal(TipoEntregaObra.Ninguna, PlanificadorEntregaObra.Planificar(TiposActo.Regala, Cuadro(EstadosObra.Regalada, png: null)).Tipo);

        Assert.Equal("(F)CorazonPelican.Obra.leah-0001", PlanificadorEntregaObra.IdCualificadoMuebleObra("leah-0001"));
        var carta = PlanificadorEntregaObra.FormatearCartaMailMueble(regalado, "Leah");
        Assert.Contains("%item id (F)CorazonPelican.Obra.leah-0001 1 %%", carta);
        Assert.EndsWith("[#]Robles en otoño", carta);
        Assert.Contains("Leah", carta);
    }

    [Fact]
    public void El_motor_emite_ObraEntregada_tambien_para_cuadros_regalados()
    {
        var estado = new EstadoPersonaje();
        estado.Portafolio.Add(Cuadro(EstadosObra.Terminada));
        var motor = NuevoMotor("leah", estado);

        var entregas = new List<(string Tipo, string ObraId, string? Destinatario)>();
        var entregasTexto = new List<string>();
        motor.ObraEntregada += (tipo, obra, dest) => entregas.Add((tipo, obra.ObraId, dest));
        motor.ObraTextoEntregada += (_, obra, _) => entregasTexto.Add(obra.ObraId);

        var turno = motor.IniciarTurnoDialogo(ObservacionBosque(corazones: 10), "farmer:1", "Álex", ahoraMs: 1_000);
        var pulso = turno.Pulso!;
        var resultado = motor.AplicarRespuesta(
            pulso,
            new Respuesta
            {
                BasadaEn = pulso.Id,
                Epoca = pulso.Epoca,
                Frase = "Quédatelo, lo pinté pensando en ti.",
                Actos = new() { new Acto { Tipo = TiposActo.Regala, ObraId = "leah-0001", Para = "farmer:1" } },
            });

        Assert.Equal(Resultado.Aceptada, resultado.Estado);
        Assert.Equal(EstadosObra.Regalada, estado.Portafolio[0].Estado);
        Assert.Equal((TiposActo.Regala, "leah-0001", "farmer:1"), Assert.Single(entregas));
        Assert.Empty(entregasTexto);
        Assert.Equal(TipoEntregaObra.MuebleObra, PlanificadorEntregaObra.Planificar(entregas[0].Tipo, estado.Portafolio[0]).Tipo);
    }

    [Fact]
    public void Pedir_ver_su_obra_solo_se_ofrece_con_apertura_para_ensenar_y_algo_en_el_portafolio()
    {
        var perfil = CargarPerfil("leah");
        ContextoOpcionesJugador Contexto(int corazones, bool hayObra) => new(
            perfil,
            corazones,
            Array.Empty<ObjetoInventarioJugador>(),
            Array.Empty<PropuestaEncargo>(),
            LugaresCita: Array.Empty<Lugar>(),
            MaxOpciones: 3,
            HayObraQueEnsenar: hayObra);

        // Con 2 corazones Leah aún no enseña su trabajo (apertura del perfil).
        Assert.DoesNotContain(GeneradorOpcionesJugador.Generar(Contexto(2, hayObra: true)), o => o.Id == GeneradorOpcionesJugador.IdPedirVerObra);
        // Con apertura pero sin nada en el portafolio, no se ofrece.
        Assert.DoesNotContain(GeneradorOpcionesJugador.Generar(Contexto(4, hayObra: false)), o => o.Id == GeneradorOpcionesJugador.IdPedirVerObra);

        var opcion = Assert.Single(GeneradorOpcionesJugador.Generar(Contexto(4, hayObra: true)), o => o.Id == GeneradorOpcionesJugador.IdPedirVerObra);
        Assert.Equal(GeneradorOpcionesJugador.CategoriaObra, opcion.Categoria);
        Assert.Equal("¿Me enseñas en qué trabajas?", opcion.Etiqueta);
    }

    [Fact]
    public void Pedir_ver_su_obra_emite_un_pulso_de_interlocucion_con_la_peticion()
    {
        var vacio = NuevoMotor("leah", new EstadoPersonaje());
        Assert.False(vacio.HayObraQueEnsenar());
        Assert.Null(vacio.PedirVerObra(ObservacionBosque(corazones: 4), "farmer:1", ahoraMs: 1_000));

        var estado = new EstadoPersonaje();
        estado.Portafolio.Add(Cuadro(EstadosObra.EnCurso, png: null));
        var motor = NuevoMotor("leah", estado);
        Assert.True(motor.HayObraQueEnsenar());

        var opciones = motor.ConstruirOpcionesJugador(4, Array.Empty<ObjetoInventarioJugador>(), Array.Empty<PropuestaEncargo>(), Array.Empty<Lugar>());
        Assert.Contains(opciones, o => o.Id == GeneradorOpcionesJugador.IdPedirVerObra);

        var pulso = motor.PedirVerObra(ObservacionBosque(corazones: 4), "farmer:1", ahoraMs: 2_000);
        Assert.NotNull(pulso);
        Assert.Equal(Motivos.Interlocucion, pulso!.Motivo);
        Assert.Equal("¿Me enseñas en qué trabajas?", pulso.Interlocutor?.Texto);
    }
}
