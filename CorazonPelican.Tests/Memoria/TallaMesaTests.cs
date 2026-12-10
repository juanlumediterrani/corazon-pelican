using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Sensorio.Prosa;
using CorazonPelican.Tests.Simulacion;
using Newtonsoft.Json;

namespace CorazonPelican.Tests.Memoria;

public class TallaMesaTests
{
    [Fact]
    public void La_eleccion_del_pulso_necesita_un_corte_y_sobrevive_al_checkpoint()
    {
        var perfil = JsonConvert.DeserializeObject<PerfilPersonaje>(File.ReadAllText(
            Repo.Ruta("CorazonPelican", "assets", "personajes", "leah.json")))!;
        var plantillas = PlantillasProsa.DesdeJson(File.ReadAllText(
            Repo.Ruta("CorazonPelican", "assets", "personajes", "leah.plantillas.json")));
        var partida = new EstadoPartida();
        string? identidad = null;
        for (var etapa = 0; etapa < 3; etapa++)
        {
            var dia = 68 + etapa;
            var estado = partida.ObtenerOIniciar(perfil.Id);
            var mundo = Escenario.Pasarela().ALas(dia, 600).Construir();
            var motor = new MotorHabitante(perfil, plantillas, estado) { Epoca = $"e-{dia}" };
            var paso = motor.ProcesarPaso(mundo.Observar(), null, 0, 0);
            var pulso = Assert.Single(paso.Pulsos);
            var opciones = pulso.Hechos["opciones_talla"].EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Contains("ola", opciones);
            if (etapa > 0)
            {
                Assert.DoesNotContain("hoja", opciones);
                Assert.Equal(identidad, pulso.Hechos["pieza_en_mesa"].GetProperty("id").GetString());
            }
            var respuesta = new Respuesta { Pensamiento = "Me quedo con la curva.", Epoca = pulso.Epoca, BasadaEn = pulso.Id, Talla = "ola" };
            var episodios = estado.Diario.Count;
            Assert.Equal(Resultado.Aceptada, motor.AplicarRespuesta(pulso, respuesta).Estado);
            Assert.Equal(Resultado.Rechazada, motor.AplicarRespuesta(pulso, respuesta).Estado);
            Assert.False(motor.Talla.Observar(estado, dia, 900, null));
            Assert.False(motor.Talla.Observar(estado, dia, 900, 16));
            Assert.False(motor.Talla.Observar(estado, dia, 900, 16));
            Assert.Equal(episodios, estado.Diario.Count);
            Assert.True(motor.Talla.Observar(estado, dia, 900, 17));
            Assert.False(motor.Talla.Observar(estado, dia, 900, 18));
            Assert.Equal(episodios + 1, estado.Diario.Count);
            Assert.Empty(SesionTalla.Opciones(estado.Escultura, dia));
            var gestor = new GestorPersistenciaPartida();
            Assert.True(gestor.Cargar("DEV", () => partida).Exito);
            string? checkpoint = null;
            Assert.True(gestor.Guardar(e => checkpoint = JsonConvert.SerializeObject(e)).Guardado);
            partida = gestor.Cargar("DEV", () => JsonConvert.DeserializeObject<EstadoPartida>(checkpoint!)).Estado;
            var pieza = partida.ObtenerOIniciar(perfil.Id).Escultura!;
            identidad ??= pieza.Id;
            Assert.Equal((identidad, "ola", etapa, dia), (pieza.Id, pieza.Motivo, pieza.Etapa, pieza.UltimoDia));
        }
        Assert.Empty(SesionTalla.Opciones(partida.ObtenerOIniciar(perfil.Id).Escultura, 71));
    }

    [Fact]
    public void Interrumpir_pausar_o_cambiar_de_dia_no_deja_obra_ni_episodio()
    {
        var sesion = new SesionTalla();
        var estado = new EstadoPersonaje();
        sesion.Elegir("hoja", 1);
        sesion.Observar(estado, 1, 900, 16);
        sesion.Observar(estado, 1, 900, null);
        Assert.False(sesion.Observar(estado, 1, 900, 17));
        sesion.Elegir("arco", 1);
        sesion.Observar(estado, 1, 900, 16);
        sesion.Elegir("pausar", 1);
        Assert.False(sesion.Observar(estado, 1, 900, 17));
        sesion.Elegir("ola", 1);
        sesion.Observar(estado, 1, 900, 16);
        Assert.False(sesion.Observar(estado, 2, 900, 17));
        Assert.Null(estado.Escultura);
        Assert.Empty(estado.Diario);
    }

    [Fact]
    public void Pausar_tras_elegir_cancela_la_sesion_y_restablecer_off_role_limpia_pendiente()
    {
        var perfil = JsonConvert.DeserializeObject<PerfilPersonaje>(File.ReadAllText(
            Repo.Ruta("CorazonPelican", "assets", "personajes", "leah.json")))!;
        var plantillas = PlantillasProsa.DesdeJson(File.ReadAllText(
            Repo.Ruta("CorazonPelican", "assets", "personajes", "leah.plantillas.json")));
        var estado = new EstadoPersonaje
        {
            Escultura = new PiezaTallada
            {
                Id = "talla-ep-1",
                Motivo = "ola",
                Etapa = 0,
                UltimoDia = 68,
            },
            Humor = new EstadoHumor
            {
                Resumen = "serena y concentrada tras el paseo",
                IntensidadInicial = 0.7,
                OrigenDiario = new List<string> { "ep-1" },
                CreadoEn = new TiempoJuego { Dia = 68, Hora = 1800 },
            },
        };
        var mundo = Escenario.Pasarela().ALas(69, 600).Construir();
        var motor = new MotorHabitante(perfil, plantillas, estado) { Epoca = "e-talla-pausa" };

        var paso1 = motor.ProcesarPaso(mundo.Observar(), null, ahoraMs: 0, minutosJuego: 1.0);
        var pulso1 = Assert.Single(paso1.Pulsos);
        Assert.NotNull(pulso1.Humor);
        Assert.Equal("talla-ep-1", pulso1.Hechos["pieza_en_mesa"].GetProperty("id").GetString());
        Assert.Equal(new[] { "ola", "pausar" },
            pulso1.Hechos["opciones_talla"].EnumerateArray().Select(e => e.GetString()).ToArray());

        var elegirOla = new Respuesta
        {
            Pensamiento = "Retomo la curva de la ola esta mañana.",
            Epoca = pulso1.Epoca,
            BasadaEn = pulso1.Id,
            Talla = "ola",
        };
        Assert.Equal(Resultado.Aceptada, motor.AplicarRespuesta(pulso1, elegirOla).Estado);
        Assert.True(motor.Talla.Pendiente);

        var pulso2 = motor.ForzarPulso(mundo.Observar(), ahoraMs: 1_000).Pulso!;
        var pausar = new Respuesta
        {
            Pensamiento = "Mejor dejar reposar la madera hoy.",
            Epoca = pulso2.Epoca,
            BasadaEn = pulso2.Id,
            Talla = "pausar",
        };
        var episodiosAntes = estado.Diario.Count;
        Assert.Equal(Resultado.Aceptada, motor.AplicarRespuesta(pulso2, pausar).Estado);
        Assert.False(motor.Talla.Pendiente);
        Assert.False(motor.Talla.Observar(estado, 69, 930, 16));
        Assert.False(motor.Talla.Observar(estado, 69, 930, 17));
        Assert.Equal(0, estado.Escultura!.Etapa);
        Assert.Equal(episodiosAntes, estado.Diario.Count);

        var pulso3 = motor.ForzarPulso(mundo.Observar(), ahoraMs: 2_000).Pulso!;
        Assert.Equal(Resultado.Aceptada, motor.AplicarRespuesta(pulso3, new Respuesta
        {
            Pensamiento = "Vuelvo a intentarlo antes de comer.",
            Epoca = pulso3.Epoca,
            BasadaEn = pulso3.Id,
            Talla = "ola",
        }).Estado);
        Assert.True(motor.Talla.Pendiente);

        Assert.True(motor.RestablecerOffRole(69, 1400, 5_000));
        Assert.False(motor.Talla.Pendiente);
        Assert.False(motor.Talla.Observar(estado, 69, 1410, 16));
        Assert.False(motor.Talla.Observar(estado, 69, 1410, 17));
    }

    [Fact]
    public void Tras_exhibicion_de_dos_dias_ofrece_archivar_y_despeja_la_mesa_para_nueva_pieza_CP414()
    {
        var perfil = JsonConvert.DeserializeObject<PerfilPersonaje>(File.ReadAllText(
            Repo.Ruta("CorazonPelican", "assets", "personajes", "leah.json")))!;
        var plantillas = PlantillasProsa.DesdeJson(File.ReadAllText(
            Repo.Ruta("CorazonPelican", "assets", "personajes", "leah.plantillas.json")));
        var estado = new EstadoPersonaje
        {
            Escultura = new PiezaTallada
            {
                Id = "talla-ep-9",
                Motivo = "arco",
                Etapa = 2,
                UltimoDia = 70,
            },
        };

        // Día 71 (< 2 días): sigue en exhibición y no ofrece rotación todavía.
        Assert.Empty(SesionTalla.Opciones(estado.Escultura, 71));

        // Día 72 (último día + 2): ofrece ["archivar", "pausar"].
        Assert.Equal(new[] { "archivar", "pausar" }, SesionTalla.Opciones(estado.Escultura, 72));

        var mundo = Escenario.Pasarela().ALas(72, 600).Construir();
        var motor = new MotorHabitante(perfil, plantillas, estado) { Epoca = "e-archivar" };
        PiezaTallada? eventoEscultura = new PiezaTallada { Id = "centinela" };
        var invocacionesEvento = 0;
        motor.EsculturaActualizada += p =>
        {
            invocacionesEvento++;
            eventoEscultura = p;
        };

        var paso = motor.ProcesarPaso(mundo.Observar(), null, ahoraMs: 0, minutosJuego: 1.0);
        var pulso = Assert.Single(paso.Pulsos);
        Assert.Equal(
            new[] { "archivar", "pausar" },
            pulso.Hechos["opciones_talla"].EnumerateArray().Select(e => e.GetString()).ToArray());

        var respuestaArchivar = new Respuesta
        {
            Pensamiento = "La pieza lleva días acabada; voy a guardarla para empezar otra.",
            Epoca = pulso.Epoca,
            BasadaEn = pulso.Id,
            Talla = "archivar",
        };
        Assert.Equal(Resultado.Aceptada, motor.AplicarRespuesta(pulso, respuestaArchivar).Estado);
        Assert.Null(estado.Escultura);
        Assert.Equal(1, invocacionesEvento);
        Assert.Null(eventoEscultura);
        var archivada = Assert.Single(estado.EsculturasTerminadas!);
        Assert.Equal("talla-ep-9", archivada.Id);
        Assert.Contains(estado.Diario, e => e.ResumenProsa.Contains("arco", StringComparison.Ordinal));
        Assert.Contains("ola", SesionTalla.Opciones(estado.Escultura, 72));
    }

    [Fact]
    public void Cada_etapa_guarda_su_intencion_y_la_pieza_nace_de_una_semilla_del_cuaderno_ADR0009()
    {
        var sesion = new SesionTalla();
        var estado = new EstadoPersonaje
        {
            Cuaderno = new List<SemillaCuaderno>
            {
                new() { Dia = 1, Texto = "el agua del lago rompe en curvas lentas" },
            },
        };

        sesion.Elegir("ola", 2, "buscar la curva que vi en el lago");
        sesion.Observar(estado, 2, 900, 16);
        Assert.True(sesion.Observar(estado, 2, 900, 17));
        Assert.Equal("el agua del lago rompe en curvas lentas", estado.Escultura!.Inspiracion);
        Assert.Empty(estado.Cuaderno);

        sesion.Elegir("ola", 3, "la cresta quedó rígida: rebajarla");
        sesion.Observar(estado, 3, 900, 16);
        Assert.True(sesion.Observar(estado, 3, 900, 17));

        sesion.Elegir("ola", 4);
        sesion.Observar(estado, 4, 900, 16);
        Assert.True(sesion.Observar(estado, 4, 900, 17));

        Assert.Equal(
            new[] { "bloque: buscar la curva que vi en el lago", "desbaste: la cresta quedó rígida: rebajarla" },
            estado.Escultura.Intenciones);

        var copia = JsonConvert.DeserializeObject<EstadoPersonaje>(JsonConvert.SerializeObject(estado))!;
        Assert.Equal(estado.Escultura.Intenciones, copia.Escultura!.Intenciones);
        Assert.Equal(estado.Escultura.Inspiracion, copia.Escultura.Inspiracion);
    }
}
