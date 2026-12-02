using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Intencion;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Tests.Simulacion;
using Newtonsoft.Json;

namespace CorazonPelican.Tests.Intencion;

/// <summary>
/// Pruebas de CP-910 (catálogo de hitos elegibles, variaciones y presupuesto en agenda)
/// y CP-911 (registro de habilidades SV-026/SV-028 y ejecutor determinista de objetivos sobre FakeWorld).
/// </summary>
public class CatalogoYArnesTests
{
    private static PerfilPersonaje CargarPerfil(string id = "leah")
        => JsonConvert.DeserializeObject<PerfilPersonaje>(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", $"{id}.json")))!;

    [Fact]
    public void CP910_PerfilesRealesConCatalogoHitos_PasanValidacion()
    {
        foreach (var id in new[] { "leah", "elliott" })
        {
            var perfil = CargarPerfil(id);
            Assert.NotNull(perfil.CatalogoHitos);
            Assert.NotEmpty(perfil.CatalogoHitos!);

            var res = PerfilValidator.Validar(perfil, ModoValidacion.Normal);
            Assert.True(res.EsValido, string.Join("; ", res.Errores));
        }
    }

    [Fact]
    public void CP910_CatalogoConLugarInvalido_EsRechazadoPorPerfilValidator()
    {
        var perfil = CargarPerfil("leah");
        perfil.CatalogoHitos!.Add(new CatalogoHito
        {
            Id = "hito_invalido",
            Titulo = "Hito fuera del léxico",
            LugarLexico = "lugar_que_no_existe",
            DesdeHora = 1800,
            HastaHora = 1600,
        });

        var res = PerfilValidator.Validar(perfil, ModoValidacion.Normal);
        Assert.False(res.EsValido);
        Assert.Contains(res.Errores, e => e.Campo.Contains("lugar_lexico"));
        Assert.Contains(res.Errores, e => e.Campo.Contains("desde_hora"));
    }

    [Fact]
    public void CP910_FiltrarElegiblesYProponerVariacion_RespetaEstacionClimaHoraYCorazones()
    {
        var perfil = CargarPerfil("leah");
        var elegiblesTarde = CatalogoHitos.FiltrarElegibles(
            perfil,
            new ContextoElegibilidadHito("fall", "soleado", Hora: 1700, Corazones: 2));

        Assert.Contains(elegiblesTarde, h => h.Id == "dibujar_pasarela_atardecer");
        Assert.DoesNotContain(elegiblesTarde, h => h.Id == "buscar_madera_bosque");

        var elegiblesLluvia = CatalogoHitos.FiltrarElegibles(
            perfil,
            new ContextoElegibilidadHito("fall", "lluvia", Hora: 1700, Corazones: 2));
        Assert.Empty(elegiblesLluvia);

        var hito = elegiblesTarde.First(h => h.Id == "dibujar_pasarela_atardecer");
        var var0 = CatalogoHitos.ProponerVariacion(hito, perfil, horaBase: 1700, semilla: 0);
        var var1 = CatalogoHitos.ProponerVariacion(hito, perfil, horaBase: 1700, semilla: 1);

        Assert.NotNull(var0);
        Assert.NotNull(var1);
        Assert.Equal("orilla_norte", var0!.LugarLexico);
        Assert.Equal(1630, var0.HoraAjustada);
        Assert.Equal("claro_del_bosque", var1!.LugarLexico);
        Assert.Equal(1730, var1.HoraAjustada);
    }

    [Fact]
    public void CP910_IntegrarEnAgenda_RespetaOrdenYReservaDeCadenas()
    {
        var perfil = CargarPerfil("leah");
        var horario = new HorarioDia("fall", new[]
        {
            new EntradaHorario(900, "LeahHouse", 8, 5, "leah_sculpt"),
            new EntradaHorario(1900, "Saloon", 2, 20),
        });
        var agenda = AgendaDia.DesdeHorario(horario, perfil);
        var hito = perfil.CatalogoHitos!.First(h => h.Id == "dibujar_pasarela_atardecer");

        // Presupuesto agotado hasta la reserva de cadenas -> rechazado
        var rechazo = CatalogoHitos.IntegrarEnAgenda(
            agenda,
            hito,
            perfil,
            new ContextoElegibilidadHito("fall", "soleado", 1700, 2, PulsosLibresRestantes: 2, ReservaCadenas: 2),
            horaObjetivo: 1700);
        Assert.False(rechazo.Aceptado);
        Assert.Equal("presupuesto_reservado_cadenas", rechazo.Motivo);

        // Con margen libre -> integrado en orden cronológico
        var ok = CatalogoHitos.IntegrarEnAgenda(
            agenda,
            hito,
            perfil,
            new ContextoElegibilidadHito("fall", "soleado", 1700, 2, PulsosLibresRestantes: 5, ReservaCadenas: 2),
            horaObjetivo: 1700);
        Assert.True(ok.Aceptado);
        Assert.Equal(3, agenda.Entradas.Count);
        Assert.Equal("catalogo:dibujar_pasarela_atardecer", agenda.Entradas[1].Hito);
        Assert.Equal(1700, agenda.Entradas[1].Hora);
    }

    [Fact]
    public void CP911_CapacidadesVoyager_ExcluyeInventarioHerramientasEnergiaYContextoCompartido()
    {
        var caps = RegistroHabilidadesNpc.Capacidades;
        Assert.True(caps.HabilidadesConContratoPrePost);
        Assert.True(caps.DiagnosticoPrecondiciones);
        Assert.True(caps.ResolucionAntesDeRechazo);
        Assert.True(caps.EjecutorObjetivosConPresupuesto);
        Assert.False(caps.UsaInventario);
        Assert.False(caps.UsaHerramientas);
        Assert.False(caps.UsaEnergia);
        Assert.False(caps.ContextoCompartidoConVoyager);
    }

    [Fact]
    public void CP911_SV026YSV028_DiagnosticaFaltaYResuelvePasoPrevioEnLugarDeRechazar()
    {
        var perfil = CargarPerfil("leah");
        var mundo = Escenario.Pasarela().ALas(68, 1600).Construir();
        var cuerpo = mundo.Cuerpo;
        var ctx = new ContextoEjecucionNpc(perfil, cuerpo);

        var pasoSentarse = new PasoPlan { Accion = "sentarse", Lugar = "pasarela_lago" };
        var diag = RegistroHabilidadesNpc.Diagnosticar(pasoSentarse, ctx);

        Assert.False(diag.PuedeActuar);
        Assert.Contains("fuera_del_lugar_para_sentarse", diag.QueFalta);
        Assert.NotNull(diag.PasoResolucionPrevio);
        Assert.Equal("ir_a", diag.PasoResolucionPrevio!.Accion);
        Assert.Equal("pasarela_lago", diag.PasoResolucionPrevio.Lugar);

        var planResuelto = RegistroHabilidadesNpc.ResolverPlan(new[] { pasoSentarse }, ctx, out var faltas);
        Assert.Empty(faltas);
        Assert.Equal(2, planResuelto.Count);
        Assert.Equal("ir_a", planResuelto[0].Accion);
        Assert.Equal("sentarse", planResuelto[1].Accion);
    }

    [Fact]
    public void CP911_EjecutorObjetivosNpc_PriorizaYRespetaReservaRutinaEnFakeWorld()
    {
        var perfil = CargarPerfil("leah");
        var mundo = Escenario.Pasarela().ALas(68, 1600).Construir();
        var cuerpo = mundo.Cuerpo;
        var ctx = new ContextoEjecucionNpc(perfil, cuerpo);

        var ejecutor = new EjecutorObjetivosNpc();
        var objetivoIntencion = new ObjetivoPriorizadoNpc(
            "intencion:paseo_lago",
            HitosRutina.OrigenIntencion,
            prioridad: 10,
            pasos: new[] { new PasoPlan { Accion = "sentarse", Lugar = "pasarela_lago" } },
            costePresupuesto: 2);
        var objetivoRutina = new ObjetivoPriorizadoNpc(
            "rutina:volver",
            HitosRutina.OrigenRutina,
            prioridad: 5,
            pasos: new[] { new PasoPlan { Accion = "volver_a_rutina" } },
            costePresupuesto: 1);

        ejecutor.Agregar(objetivoRutina);
        ejecutor.Agregar(objetivoIntencion);

        // Presupuesto total 3, reserva rutina 1 -> primero ejecuta intención (coste 2, quedan 1 para rutina)
        var presupuesto = new PresupuestoObjetivosNpc(totalUnidades: 3, reservaRutina: 1);
        var r1 = ejecutor.EjecutarSiguiente(presupuesto, ctx);
        Assert.Equal("completado", r1.Motivo);
        Assert.Equal(EstadoObjetivoNpc.Completado, objetivoIntencion.Estado);
        Assert.Equal(2, r1.PasosEjecutados.Count);
        Assert.Equal("Mountain", cuerpo.UbicacionActual);

        // Si añadimos otra intención con presupuesto restante=1 (reserva=1), debe omitirse por presupuesto
        var objetivoExtra = new ObjetivoPriorizadoNpc(
            "intencion:extra",
            HitosRutina.OrigenIntencion,
            prioridad: 8,
            pasos: new[] { new PasoPlan { Accion = "gesto", Tipo = "alegria" } },
            costePresupuesto: 1);
        ejecutor.Agregar(objetivoExtra);

        var r2 = ejecutor.EjecutarSiguiente(presupuesto, ctx);
        Assert.Equal("presupuesto_insuficiente", r2.Motivo);
        Assert.Equal(EstadoObjetivoNpc.OmitidoPorPresupuesto, objetivoExtra.Estado);

        // La rutina protegida sí puede consumir la reserva final
        var r3 = ejecutor.EjecutarSiguiente(presupuesto, ctx);
        Assert.Equal("completado", r3.Motivo);
        Assert.Equal(EstadoObjetivoNpc.Completado, objetivoRutina.Estado);
        Assert.Equal(0, presupuesto.Restantes);
    }
}
