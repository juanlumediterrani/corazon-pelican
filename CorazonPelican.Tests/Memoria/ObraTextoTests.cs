using CorazonPelican.Core.Atencion;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Memoria;
using CorazonPelican.Core.Perfil;
using CorazonPelican.Core.Sensorio;
using CorazonPelican.Core.Sensorio.Prosa;
using Newtonsoft.Json;

namespace CorazonPelican.Tests.Memoria;

/// <summary>
/// Pruebas de CP-410 y CP-415: Elliott, obras en texto creadas por fases (cuaderno, borrador por partes,
/// reposo, revisión y cierre, ADR-0009), persistencia ligada a la partida (R-10), venta a precio fijo (P-13)
/// y menciones ancladas (R-15).
/// </summary>
public class ObraTextoTests
{
    private static PerfilPersonaje CargarPerfil(string personajeId)
        => JsonConvert.DeserializeObject<PerfilPersonaje>(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", $"{personajeId}.json")))!;

    private static PlantillasProsa CargarPlantillas(string personajeId)
        => PlantillasProsa.DesdeJson(
            File.ReadAllText(Repo.Ruta("CorazonPelican", "assets", "personajes", $"{personajeId}.plantillas.json")));

    private static Observacion ObservacionPlaya(
        int dia = 68,
        int hora = 1700,
        params EntidadObservada[] extras)
    {
        var entidades = new List<EntidadObservada>
        {
            new("agua:Beach:mar", CategoriaEntidad.Terreno, "el mar", "Beach", 49, 23, new[] { "agua", "luz" }),
        };
        entidades.AddRange(extras);

        return new Observacion(
            Dia: dia,
            Hora: hora,
            Ubicacion: "Beach",
            X: 49,
            Y: 19,
            Luz: 0.9,
            Clima: "soleado",
            Entidades: entidades);
    }

    private long reloj = 1_000;

    private static DecisionObra Decision(string titulo, string tema = "el mar al atardecer")
        => new()
        {
            Titulo = titulo,
            Tema = tema,
            Composicion = "dos estrofas breves",
            Paleta = "sal, ámbar y espuma",
            Nota = "que el ritmo baje como la marea",
        };

    private static List<PartePlanPropuesta> Plan(params string[] ids)
        => ids.Select(id => new PartePlanPropuesta { Id = id, Intencion = $"la parte {id} junto al mar" }).ToList();

    private static void SembrarCuaderno(EstadoPersonaje estado, int dia, int cuantas = 2)
    {
        estado.Cuaderno ??= new List<SemillaCuaderno>();
        for (var i = 0; i < cuantas; i++)
        {
            estado.Cuaderno.Add(new SemillaCuaderno { Dia = dia, Texto = $"la espuma del mar deja una línea blanca {estado.Cuaderno.Count}" });
        }
    }

    private (Pulso Pulso, Resultado Resultado) Responder(
        MotorHabitante motor,
        int dia,
        ObraPropuesta? obra = null,
        List<string>? semillas = null)
    {
        var emitido = motor.ForzarPulso(ObservacionPlaya(dia, 900), ahoraMs: this.reloj += 1_000);
        Assert.True(emitido.Emitido, emitido.MotivoRechazo);
        var pulso = emitido.Pulso!;
        var resultado = motor.AplicarRespuesta(pulso, new Respuesta
        {
            BasadaEn = pulso.Id,
            Epoca = pulso.Epoca,
            Pensamiento = "Vuelvo a lo que tengo entre manos junto al mar.",
            Obra = obra,
            Semillas = semillas,
        });
        return (pulso, resultado);
    }

    private static string[] AccionesOfrecidas(Pulso pulso)
        => pulso.Hechos.TryGetValue("acciones_obra", out var elem)
            ? elem.EnumerateArray().Select(e => e.GetString()!).ToArray()
            : Array.Empty<string>();

    [Fact]
    public void Elliott_abre_un_poema_y_su_proceso_persiste_al_guardar_cargar_y_desaparece_si_no_se_guarda()
    {
        var perfil = CargarPerfil("elliott");
        var plantillas = CargarPlantillas("elliott");
        var partida = new EstadoPartida();
        var estado = partida.ObtenerOIniciar(perfil.Id);
        var motor = new MotorHabitante(perfil, plantillas, estado) { Epoca = "ep-elliott-01" };
        SembrarCuaderno(estado, 67);

        const string primeraEstrofa = "En el mar frente a la orilla,\ncada ola escribe calma.";
        var (pulso, resultado) = this.Responder(motor, 68, new ObraPropuesta
        {
            Accion = AccionesObra.Abrir,
            Formato = "poema",
            Decision = Decision("Espuma en el mar"),
            Plan = Plan("orilla", "espuma"),
            Parte = "orilla",
            Texto = primeraEstrofa,
            NotaProximaSesion = "mañana la espuma",
            Intentos = 1,
        });
        Assert.Equal(Resultado.Aceptada, resultado.Estado);
        Assert.Equal(new[] { "apunte", "poema", "manuscrito" }, pulso.Hechos["formatos_obra"].EnumerateArray().Select(e => e.GetString()).ToArray());

        var obra = Assert.Single(estado.Portafolio);
        Assert.Equal("elliott-0001", obra.ObraId);
        Assert.Equal(EstadosObra.EnCurso, obra.Estado);
        Assert.Equal(FasesObra.Borrador, obra.Fase);
        Assert.Equal(240, obra.Precio);
        Assert.Equal(primeraEstrofa, obra.Texto);
        Assert.Equal(new[] { EstadosParteObra.Borrador, EstadosParteObra.Pendiente }, obra.Plan!.Select(p => p.Estado).ToArray());
        Assert.Single(obra.Versiones!);
        Assert.Equal(1, obra.Sesiones);
        Assert.Equal("mañana la espuma", obra.NotaProximaSesion);
        Assert.Empty(estado.Cuaderno!);
        Assert.Contains(estado.Diario, e => e.ResumenProsa.Contains("Espuma en el mar", StringComparison.Ordinal));

        // El siguiente pulso del mismo día expone el taller y ya no ofrece otra sesión hoy.
        var segundo = motor.ForzarPulso(ObservacionPlaya(68, 1000), ahoraMs: this.reloj += 1_000).Pulso!;
        var enTaller = segundo.Hechos["obra_en_taller"];
        Assert.Equal("elliott-0001", enTaller.GetProperty("id").GetString());
        Assert.Equal(FasesObra.Borrador, enTaller.GetProperty("fase").GetString());
        Assert.Equal(primeraEstrofa, enTaller.GetProperty("texto").GetString());
        Assert.Equal("mañana la espuma", enTaller.GetProperty("nota_proxima_sesion").GetString());
        Assert.Equal(new[] { AccionesObra.Abandonar }, AccionesOfrecidas(segundo));
        var citable = Assert.Single(segundo.Obras!);
        Assert.Equal(EstadosObra.EnCurso, citable.Estado);
        Assert.Contains("(borrador)", citable.Prosa, StringComparison.Ordinal);

        var gestor = new GestorPersistenciaPartida();
        Assert.True(gestor.Cargar("DEV", () => partida).Exito);
        string? checkpoint = null;
        Assert.True(gestor.Guardar(e => checkpoint = JsonConvert.SerializeObject(e)).Guardado);

        // La sesión del día siguiente, sin guardar, desaparece al recargar.
        var (_, resTrabajo) = this.Responder(motor, 69, new ObraPropuesta
        {
            Accion = AccionesObra.Trabajar,
            ObraId = "elliott-0001",
            Formato = "poema",
            Decision = Decision("Espuma en el mar"),
            Parte = "espuma",
            Texto = primeraEstrofa + "\n\nLa espuma del mar se borra\nantes de que llegue el sol.",
            Intentos = 1,
        });
        Assert.Equal(Resultado.Aceptada, resTrabajo.Estado);
        Assert.Equal(FasesObra.Reposo, obra.Fase);

        var recargado = gestor.Cargar("DEV", () => JsonConvert.DeserializeObject<EstadoPartida>(checkpoint!));
        Assert.True(recargado.Exito);
        var persistida = Assert.Single(recargado.Estado.ObtenerSiExiste(perfil.Id)!.Portafolio);
        Assert.Equal(FasesObra.Borrador, persistida.Fase);
        Assert.Equal(primeraEstrofa, persistida.Texto);
        Assert.Equal(2, persistida.Plan!.Count);
        Assert.Single(persistida.Versiones!);
        Assert.Equal(68, persistida.UltimaSesionDia);
        Assert.Equal("mañana la espuma", persistida.NotaProximaSesion);
    }

    [Fact]
    public void Obra_texto_puede_ensenarse_venderse_a_precio_fijo_o_regalarse_segun_apertura_y_oro()
    {
        var perfil = CargarPerfil("elliott");
        var plantillas = CargarPlantillas("elliott");
        var estado = new EstadoPersonaje();
        estado.Portafolio.Add(new ObraPortafolio
        {
            ObraId = "elliott-0001",
            Formato = "poema",
            Estado = EstadosObra.Terminada,
            Decision = new DecisionObra
            {
                Titulo = "Marea de otoño",
                Tema = "la orilla tranquila",
                Composicion = "dos estrofas",
                Paleta = "ámbar y sal",
                Nota = "verso de prueba",
            },
            Nota = "verso de prueba",
            Texto = "Sobre el mar sereno vuelve la calma.",
            Intentos = 1,
            Precio = 240,
        });
        estado.Portafolio.Add(new ObraPortafolio
        {
            ObraId = "elliott-0002",
            Formato = "apunte",
            Estado = EstadosObra.Terminada,
            Decision = new DecisionObra
            {
                Titulo = "Nota de viento",
                Tema = "luz en la arena",
                Composicion = "tres líneas",
                Paleta = "grafito claro",
                Nota = "apunte breve",
            },
            Nota = "apunte breve",
            Texto = "La luz en la arena marca el compás del mar.",
            Intentos = 1,
            Precio = 120,
        });

        Assert.Equal(120, GestorPortafolio.PrecioFijoPorFormato("apunte"));
        Assert.Equal(240, GestorPortafolio.PrecioFijoPorFormato("poema"));
        Assert.Equal(420, GestorPortafolio.PrecioFijoPorFormato("manuscrito"));

        var lugares = perfil.Lexico.OfrecerLugares(_ => true);

        // Con 2 corazones, enseñanza, venta y regalo están cerrados por apertura (R-07 / R-08).
        var obs2Corazones = ObservacionPlaya(
            68,
            1700,
            new EntidadObservada("farmer:1", CategoriaEntidad.Granjero, "Ana", "Beach", 49, 18, new[] { "persona", "granjero" }, Corazones: 2, Oro: 1000));
        foreach (var tipoActo in new[] { TiposActo.Ensena, TiposActo.Vende, TiposActo.Regala })
        {
            var respCerrado = new Respuesta
            {
                Frase = "Quiero compartir esto contigo.",
                Actos = new() { new Acto { Tipo = tipoActo, ObraId = "elliott-0001", Para = "farmer:1" } },
            };
            var resCerrado = AplicadorTurnoDialogo.Aplicar(
                respCerrado,
                new ContextoValidacionActos(obs2Corazones, perfil, lugares, estado, InterlocutorRef: "farmer:1"));
            Assert.False(resCerrado.Aceptado);
            Assert.Null(resCerrado.FraseVisible);
            Assert.Contains(resCerrado.Motivos, m => m.Codigo == "apertura_insuficiente");
        }

        // En flujo completo de MotorHabitante con 4 corazones y solo 100g:
        // enseñar funciona, vender falla por oro_insuficiente (100g < 240g) y con 500g vende y dispara evento.
        var motor = new MotorHabitante(perfil, plantillas, estado) { Epoca = "ep-elliott-02" };
        var entregas = new List<(string Tipo, string ObraId, string? Destinatario)>();
        motor.ObraTextoEntregada += (tipo, obraEntregada, dest) => entregas.Add((tipo, obraEntregada.ObraId, dest));

        var obsPobre = ObservacionPlaya(
            68,
            1710,
            new EntidadObservada("farmer:1", CategoriaEntidad.Granjero, "Ana", "Beach", 49, 18, new[] { "persona", "granjero" }, Corazones: 4, Oro: 100));
        var turno = motor.IniciarTurnoDialogo(obsPobre, "farmer:1", "Ana", ahoraMs: 1_000);
        var pulso = turno.Pulso!;

        var resVendeSinOro = motor.AplicarRespuesta(
            pulso,
            new Respuesta
            {
                BasadaEn = pulso.Id,
                Epoca = pulso.Epoca,
                Frase = "Esta copia cuesta doscientas cuarenta monedas.",
                Actos = new() { new Acto { Tipo = TiposActo.Vende, ObraId = "elliott-0001", Para = "farmer:1" } },
            });
        Assert.Equal(Resultado.Rechazada, resVendeSinOro.Estado);
        Assert.Contains(resVendeSinOro.Motivos!, m => m.Codigo == "oro_insuficiente");
        Assert.Equal(EstadosObra.Terminada, estado.Portafolio[0].Estado);
        Assert.Empty(entregas);

        // Enseñar sí pasa a 4 corazones y emite ObraTextoEntregada("ensena", ...).
        var resEnsena = AplicadorTurnoDialogo.Aplicar(
            new Respuesta
            {
                Frase = "Lee este pasaje conmigo.",
                Actos = new() { new Acto { Tipo = TiposActo.Ensena, ObraId = "elliott-0001", Para = "farmer:1" } },
            },
            new ContextoValidacionActos(obsPobre, perfil, lugares, estado, InterlocutorRef: "farmer:1"));
        Assert.True(resEnsena.Aceptado);

        // Regalar sigue bloqueado con 4 corazones (requiere 9 corazones en elliott.json).
        var resRegalaCerrado = AplicadorTurnoDialogo.Aplicar(
            new Respuesta
            {
                Frase = "Quédate este ejemplar.",
                Actos = new() { new Acto { Tipo = TiposActo.Regala, ObraId = "elliott-0001", Para = "farmer:1" } },
            },
            new ContextoValidacionActos(obsPobre, perfil, lugares, estado, InterlocutorRef: "farmer:1"));
        Assert.False(resRegalaCerrado.Aceptado);
        Assert.Contains(resRegalaCerrado.Motivos, m => m.Codigo == "apertura_insuficiente");

        // Con 500g en escena, MotorHabitante acepta la venta y dispara ObraTextoEntregada("vende", ...).
        var obsConOro = ObservacionPlaya(
            68,
            1720,
            new EntidadObservada("farmer:1", CategoriaEntidad.Granjero, "Ana", "Beach", 49, 18, new[] { "persona", "granjero" }, Corazones: 4, Oro: 500));
        motor.ProcesarPaso(obsConOro, null, 2_000, 10);

        var resVendeOk = motor.AplicarRespuesta(
            pulso,
            new Respuesta
            {
                BasadaEn = pulso.Id,
                Epoca = pulso.Epoca,
                Frase = "Aquí tienes mi edición cuidada.",
                Actos = new() { new Acto { Tipo = TiposActo.Vende, ObraId = "elliott-0001", Para = "farmer:1" } },
            });
        Assert.Equal(Resultado.Aceptada, resVendeOk.Estado);
        Assert.Equal(EstadosObra.Vendida, estado.Portafolio[0].Estado);
        Assert.Contains(entregas, e => e == (TiposActo.Vende, "elliott-0001", "farmer:1"));

        // Una obra ya vendida no puede volver a venderse ni regalarse ni siquiera a 9 corazones.
        var obs9Corazones = ObservacionPlaya(
            68,
            1730,
            new EntidadObservada("farmer:1", CategoriaEntidad.Granjero, "Ana", "Beach", 49, 18, new[] { "persona", "granjero" }, Corazones: 9, Oro: 900));
        var resReventa = AplicadorTurnoDialogo.Aplicar(
            new Respuesta
            {
                Frase = "Te la vuelvo a ofrecer.",
                Actos = new() { new Acto { Tipo = TiposActo.Vende, ObraId = "elliott-0001", Para = "farmer:1" } },
            },
            new ContextoValidacionActos(obs9Corazones, perfil, lugares, estado, InterlocutorRef: "farmer:1"));
        Assert.False(resReventa.Aceptado);
        Assert.Contains(resReventa.Motivos, m => m.Codigo == "obra_ya_vendida");

        // La segunda obra (elliott-0002) sí puede regalarse a 9 corazones y también dispara el evento en MotorHabitante.
        motor.ProcesarPaso(obs9Corazones, null, 3_000, 20);
        var pulsoNuevo = motor.ForzarPulso(obs9Corazones, ahoraMs: 4_000).Pulso!;
        pulsoNuevo.Interlocutor = new Interlocutor { Ref = "farmer:1", Texto = "Qué buen apunte." };
        var resRegaloOk = motor.AplicarRespuesta(
            pulsoNuevo,
            new Respuesta
            {
                BasadaEn = pulsoNuevo.Id,
                Epoca = pulsoNuevo.Epoca,
                Frase = "Guarda este apunte como recuerdo.",
                Actos = new()
                {
                    new Acto { Tipo = TiposActo.Ensena, ObraId = "elliott-0002", Para = "farmer:1" },
                    new Acto { Tipo = TiposActo.Regala, ObraId = "elliott-0002", Para = "farmer:1" },
                },
            });
        Assert.Equal(Resultado.Aceptada, resRegaloOk.Estado);
        Assert.Equal(EstadosObra.Regalada, estado.Portafolio[1].Estado);
        Assert.Contains(entregas, e => e == (TiposActo.Ensena, "elliott-0002", "farmer:1"));
        Assert.Contains(entregas, e => e == (TiposActo.Regala, "elliott-0002", "farmer:1"));
    }


    [Fact]
    public void Formato_ajeno_al_perfil_exceso_de_intentos_o_mencion_no_anclada_se_rechazan()
    {
        var perfilElliott = CargarPerfil("elliott");
        var plantillasElliott = CargarPlantillas("elliott");
        var estadoElliott = new EstadoPersonaje();
        SembrarCuaderno(estadoElliott, 67);
        var motorElliott = new MotorHabitante(perfilElliott, plantillasElliott, estadoElliott) { Epoca = "ep-elliott-03" };

        // 1. Formato pictórico ajeno a Elliott.
        var (_, resFormatoAjeno) = this.Responder(motorElliott, 68, new ObraPropuesta
        {
            Accion = AccionesObra.Abrir,
            Formato = "cuadro_pequeno",
            Decision = Decision("Lienzo marino"),
            Plan = Plan("horizonte"),
        });
        Assert.Equal(Resultado.Rechazada, resFormatoAjeno.Estado);
        Assert.Contains(resFormatoAjeno.Motivos!, m => m.Codigo == "formato_no_permitido" && m.Campo == "obra.formato");

        // 2. Formato literario ajeno a Leah.
        var perfilLeah = CargarPerfil("leah");
        var plantillasLeah = CargarPlantillas("leah");
        var motorLeah = new MotorHabitante(perfilLeah, plantillasLeah, new EstadoPersonaje()) { Epoca = "ep-leah-01" };
        var obsLeah = new Observacion(68, 1700, "Mountain", 40, 30, 1.0, "soleado", Array.Empty<EntidadObservada>());
        var pulsoLeah = motorLeah.ForzarPulso(obsLeah, ahoraMs: 1_000).Pulso!;
        var resPoemaEnLeah = motorLeah.AplicarRespuesta(
            pulsoLeah,
            new Respuesta
            {
                BasadaEn = pulsoLeah.Id,
                Epoca = pulsoLeah.Epoca,
                Pensamiento = "Un poema sobre el agua.",
                Obra = new ObraPropuesta
                {
                    Accion = AccionesObra.Abrir,
                    Formato = "poema",
                    Decision = Decision("Lago en calma", "agua"),
                    Plan = Plan("agua"),
                    Texto = "El agua refleja la tarde.",
                },
            });
        Assert.Equal(Resultado.Rechazada, resPoemaEnLeah.Estado);
        Assert.Contains(resPoemaEnLeah.Motivos!, m => m.Codigo == "formato_no_permitido" && m.Campo == "obra.formato");

        // 3. Exceso de intentos (> 2).
        var (_, resIntentosExcesivos) = this.Responder(motorElliott, 68, new ObraPropuesta
        {
            Accion = AccionesObra.Abrir,
            Formato = "poema",
            Decision = Decision("Verso largo"),
            Plan = Plan("verso"),
            Texto = "Sobre el mar calla la tarde.",
            Intentos = 3,
        });
        Assert.Equal(Resultado.Rechazada, resIntentosExcesivos.Estado);
        Assert.Contains(resIntentosExcesivos.Motivos!, m => m.Codigo == "intentos_invalidos" && m.Campo == "obra.intentos");

        // 4. Mención no anclada dentro de obra.texto y de una semilla (R-15).
        var (_, resMencionNoAnclada) = this.Responder(
            motorElliott,
            68,
            new ObraPropuesta
            {
                Accion = AccionesObra.Abrir,
                Formato = "manuscrito",
                Decision = Decision("Cuaderno de sal", "la espera"),
                Plan = Plan("espera", "regreso"),
                Parte = "espera",
                Texto = "Caminaba junto a Sebastián mirando el mar tranquilo.",
                Intentos = 1,
            });
        Assert.Equal(Resultado.Rechazada, resMencionNoAnclada.Estado);
        Assert.Contains(resMencionNoAnclada.Motivos!, m => m.Codigo == "mencion_no_anclada" && m.Campo == "obra.texto");

        var (_, resSemillaNoAnclada) = this.Responder(motorElliott, 68, semillas: new List<string> { "Miraba el mar junto a Sebastián." });
        Assert.Contains(resSemillaNoAnclada.Motivos!, m => m.Codigo == "mencion_no_anclada" && m.Campo == "semillas[0]");

        // 5. Sin accion no hay obra.
        var (_, resSinAccion) = this.Responder(motorElliott, 68, new ObraPropuesta
        {
            Formato = "poema",
            Decision = Decision("Sin paso"),
            Texto = "El mar.",
        });
        Assert.Contains(resSinAccion.Motivos!, m => m.Codigo == "accion_obra_invalida");

        Assert.Empty(estadoElliott.Portafolio);
    }

    [Fact]
    public void Poema_recorre_cuaderno_borrador_reposo_revision_y_cierre_con_un_solo_obra_id_ADR0009()
    {
        var perfil = CargarPerfil("elliott");
        var estado = new EstadoPersonaje();
        var motor = new MotorHabitante(perfil, CargarPlantillas("elliott"), estado) { Epoca = "ep-elliott-proceso" };
        var decision = Decision("Marea baja");

        // Día 66: cuaderno vacío, no se puede abrir; se anotan semillas (máx. 2 al día).
        var (p66, resSinCuaderno) = this.Responder(motor, 66, new ObraPropuesta
        {
            Accion = AccionesObra.Abrir,
            Formato = "poema",
            Decision = decision,
            Plan = Plan("orilla", "marea"),
        });
        Assert.Empty(AccionesOfrecidas(p66));
        Assert.Contains(resSinCuaderno.Motivos!, m => m.Codigo == "cuaderno_insuficiente");

        var (_, resSemillas) = this.Responder(motor, 66, semillas: new List<string>
        {
            "El mar retrocede y deja la arena brillante.",
            "La arena guarda la sal del mar bajo la luz.",
        });
        Assert.Equal(Resultado.Aceptada, resSemillas.Estado);
        Assert.Equal(2, estado.Cuaderno!.Count);
        Assert.Contains(estado.Diario, e => e.ResumenProsa.Contains("cuaderno", StringComparison.Ordinal));

        var (_, resCupoSemillas) = this.Responder(motor, 66, semillas: new List<string> { "Otra ola en el mar." });
        Assert.Contains(resCupoSemillas.Motivos!, m => m.Codigo == "cupo_semillas_dia");

        // Día 67: un apunte suelto no es obra; un poema con plan, sí.
        var (p67, resApunte) = this.Responder(motor, 67, new ObraPropuesta
        {
            Accion = AccionesObra.Abrir,
            Formato = "apunte",
            Decision = Decision("Nota suelta"),
            Plan = Plan("nota"),
            Texto = "El mar.",
        });
        Assert.Contains(AccionesObra.Abrir, AccionesOfrecidas(p67));
        Assert.Contains(resApunte.Motivos!, m => m.Codigo == "apunte_en_cuaderno");

        var (_, resAbrir) = this.Responder(motor, 67, new ObraPropuesta
        {
            Accion = AccionesObra.Abrir,
            Formato = "poema",
            Decision = decision,
            Plan = Plan("orilla", "marea"),
            Parte = "orilla",
            Texto = "El mar retrocede despacio en la orilla.",
            Intentos = 1,
        });
        Assert.Equal(Resultado.Aceptada, resAbrir.Estado);
        var obra = Assert.Single(estado.Portafolio);

        SembrarCuaderno(estado, 67);
        var (_, resSegundoProyecto) = this.Responder(motor, 67, new ObraPropuesta
        {
            Accion = AccionesObra.Abrir,
            Formato = "manuscrito",
            Decision = Decision("Otro proyecto"),
            Plan = Plan("a"),
        });
        Assert.Contains(resSegundoProyecto.Motivos!, m => m.Codigo == "proyecto_activo");

        var trabajarMarea = new ObraPropuesta
        {
            Accion = AccionesObra.Trabajar,
            ObraId = obra.ObraId,
            Formato = "poema",
            Decision = decision,
            Parte = "marea",
            Texto = "El mar retrocede despacio en la orilla.\n\nLa marea baja deja el muelle al aire.",
            Intentos = 1,
        };
        var (_, resMismoDia) = this.Responder(motor, 67, trabajarMarea);
        Assert.Contains(resMismoDia.Motivos!, m => m.Codigo == "sesion_obra_hoy");

        // Día 68: completa el borrador y entra en reposo.
        var (_, resTrabajo) = this.Responder(motor, 68, trabajarMarea);
        Assert.Equal(Resultado.Aceptada, resTrabajo.Estado);
        Assert.Equal(FasesObra.Reposo, obra.Fase);
        Assert.Equal(70, obra.ReposoHasta);

        var revision = new ObraPropuesta
        {
            Accion = AccionesObra.Revisar,
            ObraId = obra.ObraId,
            Formato = "poema",
            Decision = decision,
            Cambios = new List<string> { "orilla: quito «despacio», la marea ya es lenta" },
            Texto = "El mar retrocede en la orilla.\n\nLa marea baja deja el muelle al aire.",
            Intentos = 2,
        };
        var (_, resRevisarPronto) = this.Responder(motor, 69, revision);
        Assert.Contains(resRevisarPronto.Motivos!, m => m.Codigo == "obra_en_reposo");
        var (p69, resCerrarPronto) = this.Responder(motor, 69, new ObraPropuesta
        {
            Accion = AccionesObra.Cerrar,
            ObraId = obra.ObraId,
            Formato = "poema",
            Decision = decision,
        });
        Assert.Contains(resCerrarPronto.Motivos!, m => m.Codigo == "obra_sin_revisar");
        Assert.Equal(new[] { AccionesObra.Abandonar }, AccionesOfrecidas(p69));

        // Día 70: revisión con cambios concretos; sin cambios no cuenta como revisión.
        var (p70, resSinCambios) = this.Responder(motor, 70, new ObraPropuesta
        {
            Accion = AccionesObra.Revisar,
            ObraId = obra.ObraId,
            Formato = "poema",
            Decision = decision,
            Texto = obra.Texto,
        });
        Assert.Contains(AccionesObra.Revisar, AccionesOfrecidas(p70));
        Assert.Contains(resSinCambios.Motivos!, m => m.Codigo == "revision_sin_cambios");

        var (_, resRevisar) = this.Responder(motor, 70, revision);
        Assert.Equal(Resultado.Aceptada, resRevisar.Estado);
        Assert.Equal(FasesObra.Revision, obra.Fase);
        Assert.Equal(1, obra.Revisiones);
        Assert.All(obra.Plan!, p => Assert.Equal(EstadosParteObra.Revisada, p.Estado));
        Assert.Equal("orilla: quito «despacio», la marea ya es lenta", obra.Autocritica);

        var (_, resCerrar) = this.Responder(motor, 70, new ObraPropuesta
        {
            Accion = AccionesObra.Cerrar,
            ObraId = obra.ObraId,
            Formato = "poema",
            Decision = decision,
        });
        Assert.Equal(Resultado.Aceptada, resCerrar.Estado);
        var unica = Assert.Single(estado.Portafolio);
        Assert.Equal(EstadosObra.Terminada, unica.Estado);
        Assert.Null(unica.Fase);
        Assert.Equal("El mar retrocede en la orilla.\n\nLa marea baja deja el muelle al aire.", unica.Texto);
        Assert.Equal(3, unica.Versiones!.Count);
        Assert.Equal(3, unica.Sesiones);
        Assert.Equal(67, unica.CreadoEn!.Dia);

        // Terminada ya no se toca, y su título no se repite.
        var (_, resRetocar) = this.Responder(motor, 71, trabajarMarea);
        Assert.Contains(resRetocar.Motivos!, m => m.Codigo == "obra_no_continuable");
        var (_, resDuplicada) = this.Responder(motor, 71, new ObraPropuesta
        {
            Accion = AccionesObra.Abrir,
            Formato = "poema",
            Decision = Decision("marea baja"),
            Plan = Plan("otra"),
        });
        Assert.Contains(resDuplicada.Motivos!, m => m.Codigo == "obra_duplicada");
    }

    [Fact]
    public void Abandonar_devuelve_la_idea_al_cuaderno_y_libera_el_taller()
    {
        var perfil = CargarPerfil("elliott");
        var estado = new EstadoPersonaje();
        var motor = new MotorHabitante(perfil, CargarPlantillas("elliott"), estado) { Epoca = "ep-elliott-abandono" };
        SembrarCuaderno(estado, 60);
        Assert.Equal(Resultado.Aceptada, this.Responder(motor, 61, new ObraPropuesta
        {
            Accion = AccionesObra.Abrir,
            Formato = "manuscrito",
            Decision = Decision("Diario de la cabaña", "la cabaña junto al mar"),
            Plan = Plan("llegada", "invierno", "regreso"),
        }).Resultado.Estado);
        var obra = Assert.Single(estado.Portafolio);
        Assert.Equal(0, obra.Sesiones);
        Assert.Empty(estado.Cuaderno!);

        var (_, resAbandonar) = this.Responder(motor, 62, new ObraPropuesta
        {
            Accion = AccionesObra.Abandonar,
            ObraId = obra.ObraId,
            Formato = "manuscrito",
            Decision = Decision("Diario de la cabaña", "la cabaña junto al mar"),
        });
        Assert.Equal(Resultado.Aceptada, resAbandonar.Estado);
        Assert.Equal(EstadosObra.Descartada, obra.Estado);
        Assert.Null(GestorPortafolio.ProyectoActivo(estado));
        var semilla = Assert.Single(estado.Cuaderno!);
        Assert.Contains("Diario de la cabaña", semilla.Texto, StringComparison.Ordinal);
    }

    [Fact]
    public void Cuadro_de_Leah_estudia_por_sesiones_y_solo_acepta_sprite_tras_cerrar()
    {
        var perfil = CargarPerfil("leah");
        var estado = new EstadoPersonaje();
        SembrarCuaderno(estado, 10);
        var pulso = new Pulso { TiempoJuego = new TiempoJuego { Dia = 11, Hora = 1000 }, Escena = "La pasarela del lago." };
        var abrir = new ObraPropuesta
        {
            Accion = AccionesObra.Abrir,
            Formato = "cuadro_pequeno",
            Decision = Decision("Lago, otoño", "el lago gris"),
            Plan = new List<PartePlanPropuesta>
            {
                new() { Id = "estudio_luz", Intencion = "la luz baja sobre el agua" },
                new() { Id = "composicion", Intencion = "la pasarela entra desde la izquierda" },
            },
            Parte = "estudio_luz",
            InstruccionVisual = "agua gris con un único reflejo ocre",
        };
        Assert.Null(GestorPortafolio.ValidarPropuesta(abrir, perfil, estado, 11));
        var obra = GestorPortafolio.AplicarPropuesta(estado, perfil, pulso, abrir);
        Assert.Equal(new[] { "estudio_luz: agua gris con un único reflejo ocre" }, obra.InstruccionesVisuales);

        var png = Convert.ToBase64String(new byte[]
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
            0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
            0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41, 0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
            0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
            0x42, 0x60, 0x82,
        });
        Assert.Equal("obra_sin_cerrar", GestorPortafolio.AplicarSprite(estado, obra.ObraId, png, null, 512).Motivo);

        var trabajar = new ObraPropuesta
        {
            Accion = AccionesObra.Trabajar,
            ObraId = obra.ObraId,
            Formato = "cuadro_pequeno",
            Decision = abrir.Decision,
            Parte = "composicion",
        };
        Assert.Equal("instruccion_visual_vacia", GestorPortafolio.ValidarPropuesta(trabajar, perfil, estado, 12)!.Codigo);
        trabajar.InstruccionVisual = "la pasarela corta el tercio inferior";
        Assert.Null(GestorPortafolio.ValidarPropuesta(trabajar, perfil, estado, 12));
        GestorPortafolio.AplicarPropuesta(estado, perfil, new Pulso { TiempoJuego = new TiempoJuego { Dia = 12, Hora = 1000 } }, trabajar);
        Assert.Equal(FasesObra.Reposo, obra.Fase);

        var cerrar = new ObraPropuesta
        {
            Accion = AccionesObra.Cerrar,
            ObraId = obra.ObraId,
            Formato = "cuadro_pequeno",
            Decision = abrir.Decision,
        };
        Assert.Equal("obra_sin_revisar", GestorPortafolio.ValidarPropuesta(cerrar, perfil, estado, 13)!.Codigo);
        Assert.Null(GestorPortafolio.ValidarPropuesta(cerrar, perfil, estado, 14));
        GestorPortafolio.AplicarPropuesta(estado, perfil, new Pulso { TiempoJuego = new TiempoJuego { Dia = 14, Hora = 1000 } }, cerrar);
        Assert.Equal(FasesObra.Cierre, obra.Fase);
        Assert.Equal(EstadosObra.EnCurso, obra.Estado);
        Assert.Equal(new[] { AccionesObra.Cerrar, AccionesObra.Abandonar }, GestorPortafolio.AccionesPermitidas(estado, perfil, 14));

        var sprite = GestorPortafolio.AplicarSprite(estado, obra.ObraId, png, null, 512);
        Assert.True(sprite.Aceptado, sprite.Motivo);
        Assert.Equal(EstadosObra.Terminada, obra.Estado);
        Assert.Null(obra.Fase);
    }

    [Fact]
    public void Migracion_lleva_obras_literarias_en_curso_heredadas_al_proceso_por_fases()
    {
        var estado = new EstadoPersonaje();
        estado.Portafolio.Add(new ObraPortafolio
        {
            ObraId = "elliott-0001",
            Formato = "poema",
            Estado = EstadosObra.EnCurso,
            Decision = Decision("Huérfana"),
            Texto = "Un verso a medias.",
            Intentos = 0,
        });
        estado.Portafolio.Add(new ObraPortafolio
        {
            ObraId = "elliott-0002",
            Formato = "poema",
            Estado = EstadosObra.Terminada,
            Decision = Decision("Cerrada"),
            Texto = "Completa.",
        });

        Assert.True(MigradorEstado.Migrar(estado));
        var heredada = estado.Portafolio[0];
        Assert.Equal(FasesObra.Borrador, heredada.Fase);
        Assert.Equal(new[] { EstadosParteObra.Borrador, EstadosParteObra.Pendiente }, heredada.Plan!.Select(p => p.Estado).ToArray());
        Assert.Equal(1, heredada.Sesiones);
        Assert.Null(estado.Portafolio[1].Fase);
        Assert.Same(heredada, GestorPortafolio.ProyectoActivo(estado));
        Assert.False(MigradorEstado.Migrar(estado));
    }
}
