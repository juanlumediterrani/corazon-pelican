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
/// Pruebas de CP-410: Elliott, obras en texto (<c>apunte</c>, <c>poema</c>, <c>manuscrito</c>),
/// persistencia ligada a la partida (R-10), venta a precio fijo (P-13) y autocrítica / menciones (R-15).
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

    [Fact]
    public void Elliott_decide_obra_texto_persiste_al_guardar_cargar_y_desaparece_si_no_se_guarda()
    {
        var perfil = CargarPerfil("elliott");
        var plantillas = CargarPlantillas("elliott");
        var partida = new EstadoPartida();
        var estado = partida.ObtenerOIniciar(perfil.Id);
        var motor = new MotorHabitante(perfil, plantillas, estado) { Epoca = "ep-elliott-01" };

        var obs = ObservacionPlaya();
        var emitido = motor.ForzarPulso(obs, ahoraMs: 1_000);
        Assert.True(emitido.Emitido, emitido.MotivoRechazo);
        var pulso = emitido.Pulso!;

        Assert.True(pulso.Hechos.TryGetValue("formatos_obra", out var elemFormatos));
        var formatosEnPulso = elemFormatos.EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Equal(new[] { "apunte", "poema", "manuscrito" }, formatosEnPulso);

        const string poemaTexto = "En el mar frente a la orilla,\ncada ola escribe calma.";
        var respuesta = new Respuesta
        {
            BasadaEn = pulso.Id,
            Epoca = pulso.Epoca,
            Pensamiento = "La luz sobre el mar pide un poema breve.",
            Obra = new ObraPropuesta
            {
                Formato = "poema",
                Decision = new DecisionObra
                {
                    Titulo = "Espuma en el mar",
                    Tema = "el mar al atardecer",
                    Composicion = "dos versos breves",
                    Paleta = "sal, ámbar y espuma",
                    Nota = "verso sereno junto al mar",
                },
                Texto = poemaTexto,
                Estado = EstadosObra.Terminada,
                Intentos = 2,
            },
        };

        var resultado = motor.AplicarRespuesta(pulso, respuesta);
        Assert.Equal(Resultado.Aceptada, resultado.Estado);

        var obra = Assert.Single(estado.Portafolio);
        Assert.Equal("elliott-0001", obra.ObraId);
        Assert.Equal("poema", obra.Formato);
        Assert.Equal(EstadosObra.Terminada, obra.Estado);
        Assert.Equal(2, obra.Intentos);
        Assert.Equal(240, obra.Precio);
        Assert.Equal(poemaTexto, obra.Texto);
        Assert.Equal("Espuma en el mar", obra.Decision!.Titulo);
        Assert.Contains(estado.Diario, e => e.ResumenProsa.Contains("Espuma en el mar", StringComparison.Ordinal));

        var lectura = GestorPortafolio.FormatearLecturaObraTexto(obra, perfil.Npc);
        Assert.Contains("«Espuma en el mar» (poema — Elliott)", lectura);
        Assert.Contains(poemaTexto, lectura);

        var cartaMail = GestorPortafolio.FormatearCartaMail(obra, perfil.Npc);
        Assert.Contains("En el mar frente a la orilla,^cada ola escribe calma.", cartaMail);
        Assert.EndsWith("[#]Espuma en el mar", cartaMail);

        // El siguiente pulso proyecta la obra citable al portafolio del pulso.
        var segundo = motor.ForzarPulso(obs, ahoraMs: 2_000);
        Assert.True(segundo.Emitido, segundo.MotivoRechazo);
        var obraPulso = Assert.Single(segundo.Pulso!.Obras!);
        Assert.Equal("elliott-0001", obraPulso.Id);
        Assert.Equal(EstadosObra.Terminada, obraPulso.Estado);

        // Checkpoint persistido con Newtonsoft y validado por GestorPersistenciaPartida (R-10).
        var gestor = new GestorPersistenciaPartida();
        Assert.True(gestor.Cargar("DEV", () => partida).Exito);
        string? checkpoint = null;
        Assert.True(gestor.Guardar(e => checkpoint = JsonConvert.SerializeObject(e)).Guardado);
        Assert.False(string.IsNullOrWhiteSpace(checkpoint));

        // Otra obra creada después de guardar desaparece si se recarga sin volver a guardar.
        var respuestaSinGuardar = new Respuesta
        {
            BasadaEn = segundo.Pulso.Id,
            Epoca = segundo.Pulso.Epoca,
            Pensamiento = "Un apunte rápido antes de caer la luz.",
            Obra = new ObraPropuesta
            {
                Formato = "apunte",
                Decision = new DecisionObra
                {
                    Titulo = "Cadencia en el mar",
                    Tema = "el ritmo del mar",
                    Composicion = "nota de tres líneas",
                    Paleta = "tinta azul",
                    Nota = "bajo la luz del mar",
                },
                Texto = "Sobre el mar cae la luz en silencio.",
                Intentos = 1,
            },
        };
        Assert.Equal(Resultado.Aceptada, motor.AplicarRespuesta(segundo.Pulso, respuestaSinGuardar).Estado);
        Assert.Equal(2, estado.Portafolio.Count);

        var recargado = gestor.Cargar("DEV", () => JsonConvert.DeserializeObject<EstadoPartida>(checkpoint!));
        Assert.True(recargado.Exito);
        var estadoRecargado = recargado.Estado.ObtenerSiExiste(perfil.Id)!;
        var unicaPersistida = Assert.Single(estadoRecargado.Portafolio);
        Assert.Equal("elliott-0001", unicaPersistida.ObraId);
        Assert.Equal("poema", unicaPersistida.Formato);
        Assert.Equal(poemaTexto, unicaPersistida.Texto);
        Assert.Equal(2, unicaPersistida.Intentos);
        Assert.Equal(240, unicaPersistida.Precio);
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
        var motorElliott = new MotorHabitante(perfilElliott, plantillasElliott, estadoElliott) { Epoca = "ep-elliott-03" };
        var obs = ObservacionPlaya();
        var pulsoElliott = motorElliott.ForzarPulso(obs, ahoraMs: 1_000).Pulso!;

        // 1. Formato pictórico ajeno a Elliott.
        var respFormatoAjeno = new Respuesta
        {
            BasadaEn = pulsoElliott.Id,
            Epoca = pulsoElliott.Epoca,
            Pensamiento = "Un lienzo pequeño de la orilla.",
            Obra = new ObraPropuesta
            {
                Formato = "cuadro_pequeno",
                Decision = new DecisionObra
                {
                    Titulo = "Lienzo marino",
                    Tema = "el mar",
                    Composicion = "horizonte abierto",
                    Paleta = "azul y sal",
                    Nota = "solo pictórico",
                },
            },
        };
        var resFormatoAjeno = motorElliott.AplicarRespuesta(pulsoElliott, respFormatoAjeno);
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
                    Formato = "poema",
                    Decision = new DecisionObra
                    {
                        Titulo = "Lago en calma",
                        Tema = "agua",
                        Composicion = "cuatro versos",
                        Paleta = "tinta",
                        Nota = "fuera de su repertorio",
                    },
                    Texto = "El agua refleja la tarde.",
                    Intentos = 1,
                },
            });
        Assert.Equal(Resultado.Rechazada, resPoemaEnLeah.Estado);
        Assert.Contains(resPoemaEnLeah.Motivos!, m => m.Codigo == "formato_no_permitido" && m.Campo == "obra.formato");

        // 3. Exceso de intentos (> 2).
        var resIntentosExcesivos = motorElliott.AplicarRespuesta(
            pulsoElliott,
            new Respuesta
            {
                BasadaEn = pulsoElliott.Id,
                Epoca = pulsoElliott.Epoca,
                Pensamiento = "Intento tras tres vueltas.",
                Obra = new ObraPropuesta
                {
                    Formato = "poema",
                    Decision = new DecisionObra
                    {
                        Titulo = "Verso largo",
                        Tema = "el mar",
                        Composicion = "dos líneas",
                        Paleta = "tinta seca",
                        Nota = "exceso de intentos",
                    },
                    Texto = "Sobre el mar calla la tarde.",
                    Intentos = 3,
                },
            });
        Assert.Equal(Resultado.Rechazada, resIntentosExcesivos.Estado);
        Assert.Contains(resIntentosExcesivos.Motivos!, m => m.Codigo == "intentos_invalidos" && m.Campo == "obra.intentos");

        // 4. Mención no anclada dentro de obra.texto (R-15).
        var resMencionNoAnclada = motorElliott.AplicarRespuesta(
            pulsoElliott,
            new Respuesta
            {
                BasadaEn = pulsoElliott.Id,
                Epoca = pulsoElliott.Epoca,
                Pensamiento = "Cito la escena sin inventar nombres en voz alta.",
                Obra = new ObraPropuesta
                {
                    Formato = "manuscrito",
                    Decision = new DecisionObra
                    {
                        Titulo = "Cuaderno de sal",
                        Tema = "la espera",
                        Composicion = "nota breve",
                        Paleta = "sepia",
                        Nota = "sobre el mar",
                    },
                    Texto = "Caminaba junto a Sebastián mirando el mar tranquilo.",
                    Intentos = 1,
                },
            });
        Assert.Equal(Resultado.Rechazada, resMencionNoAnclada.Estado);
        Assert.Contains(resMencionNoAnclada.Motivos!, m => m.Codigo == "mencion_no_anclada" && m.Campo == "obra.texto");

        Assert.Empty(estadoElliott.Portafolio);
    }

    [Fact]
    public void Continuacion_por_obra_id_cupo_diario_titulo_duplicado_y_autocritica_separada_CP414()
    {
        var perfil = CargarPerfil("elliott");
        var plantillas = CargarPlantillas("elliott");
        var estado = new EstadoPersonaje();
        var motor = new MotorHabitante(perfil, plantillas, estado) { Epoca = "ep-elliott-cp414" };
        var obs = ObservacionPlaya(dia: 68, hora: 900);

        // 1. Primera obra en_curso en el día 68.
        var p1 = motor.ForzarPulso(obs, ahoraMs: 1_000).Pulso!;
        var res1 = motor.AplicarRespuesta(p1, new Respuesta
        {
            BasadaEn = p1.Id,
            Epoca = p1.Epoca,
            Pensamiento = "Empiezo un apunte en la orilla.",
            Obra = new ObraPropuesta
            {
                Formato = "apunte",
                Estado = EstadosObra.EnCurso,
                Decision = new DecisionObra
                {
                    Titulo = "Marea baja",
                    Tema = "el mar retrocediendo",
                    Composicion = "dos párrafos",
                    Paleta = "tinta azul",
                    Nota = "capturar el ritmo del mar",
                },
                Texto = "El mar retrocede despacio en la orilla.",
                Intentos = 1,
            },
        });
        Assert.Equal(Resultado.Aceptada, res1.Estado);
        Assert.Equal("elliott-0001", res1.ObraId);

        // 2. Continuar esa obra por obra_id la actualiza in-place y guarda autocritica aparte de decision.nota.
        var p2 = motor.ForzarPulso(obs, ahoraMs: 2_000).Pulso!;
        var resCont = motor.AplicarRespuesta(p2, new Respuesta
        {
            BasadaEn = p2.Id,
            Epoca = p2.Epoca,
            Pensamiento = "Termino el apunte iniciado.",
            Obra = new ObraPropuesta
            {
                ObraId = "elliott-0001",
                Formato = "apunte",
                Estado = EstadosObra.Terminada,
                Decision = new DecisionObra
                {
                    Titulo = "Marea baja",
                    Tema = "el mar retrocediendo",
                    Composicion = "dos párrafos",
                    Paleta = "tinta azul",
                    Nota = "capturar el ritmo del mar",
                },
                Texto = "El mar deja líneas claras sobre la arena.",
                Autocritica = "Fiel a la voz de Elliott sin exceso retórico.",
                Intentos = 1,
            },
        });
        Assert.Equal(Resultado.Aceptada, resCont.Estado);
        var unica = Assert.Single(estado.Portafolio);
        Assert.Equal("elliott-0001", unica.ObraId);
        Assert.Equal(EstadosObra.Terminada, unica.Estado);
        Assert.Equal("capturar el ritmo del mar", unica.Decision!.Nota);
        Assert.Equal("Fiel a la voz de Elliott sin exceso retórico.", unica.Autocritica);
        Assert.Equal(68, unica.CreadoEn!.Dia);

        // 3. Reintentar continuar una obra ya terminada se rechaza.
        var p3 = motor.ForzarPulso(obs, ahoraMs: 3_000).Pulso!;
        var resNoCont = motor.AplicarRespuesta(p3, new Respuesta
        {
            BasadaEn = p3.Id,
            Epoca = p3.Epoca,
            Pensamiento = "Intento editar obra terminada.",
            Obra = new ObraPropuesta
            {
                ObraId = "elliott-0001",
                Formato = "apunte",
                Estado = EstadosObra.Terminada,
                Decision = unica.Decision,
                Texto = "El mar otra vez.",
                Intentos = 1,
            },
        });
        Assert.Equal(Resultado.Rechazada, resNoCont.Estado);
        Assert.Contains(resNoCont.Motivos!, m => m.Codigo == "obra_no_continuable");

        // 4. Título duplicado en obra nueva se rechaza (obra_duplicada).
        var resDup = motor.AplicarRespuesta(p3, new Respuesta
        {
            BasadaEn = p3.Id,
            Epoca = p3.Epoca,
            Pensamiento = "Otro texto con el mismo título.",
            Obra = new ObraPropuesta
            {
                Formato = "poema",
                Estado = EstadosObra.Terminada,
                Decision = new DecisionObra
                {
                    Titulo = "marea baja",
                    Tema = "el mar",
                    Composicion = "dos versos",
                    Paleta = "sal",
                    Nota = "otra toma",
                },
                Texto = "El mar calma la tarde.",
                Intentos = 1,
            },
        });
        Assert.Equal(Resultado.Rechazada, resDup.Estado);
        Assert.Contains(resDup.Motivos!, m => m.Codigo == "obra_duplicada");

        // 5. Segunda obra nueva del día 68 entra; la tercera se rechaza por cupo_obras_dia (máx 2/día).
        var res2Nueva = motor.AplicarRespuesta(p3, new Respuesta
        {
            BasadaEn = p3.Id,
            Epoca = p3.Epoca,
            Pensamiento = "Segunda obra del día.",
            Obra = new ObraPropuesta
            {
                Formato = "poema",
                Estado = EstadosObra.Terminada,
                Decision = new DecisionObra
                {
                    Titulo = "Viento del sur",
                    Tema = "el mar tranquilo",
                    Composicion = "terceto",
                    Paleta = "ámbar",
                    Nota = "tarde en la orilla",
                },
                Texto = "Sobre el mar pasa el viento del sur.",
                Intentos = 1,
            },
        });
        Assert.Equal(Resultado.Aceptada, res2Nueva.Estado);

        var p4 = motor.ForzarPulso(obs, ahoraMs: 4_000).Pulso!;
        var resCupo = motor.AplicarRespuesta(p4, new Respuesta
        {
            BasadaEn = p4.Id,
            Epoca = p4.Epoca,
            Pensamiento = "Tercera obra en el mismo día.",
            Obra = new ObraPropuesta
            {
                Formato = "manuscrito",
                Estado = EstadosObra.Terminada,
                Decision = new DecisionObra
                {
                    Titulo = "Obra sobrante",
                    Tema = "el mar",
                    Composicion = "nota",
                    Paleta = "sepia",
                    Nota = "tarde",
                },
                Texto = "El mar vuelve al papel.",
                Intentos = 1,
            },
        });
        Assert.Equal(Resultado.Rechazada, resCupo.Estado);
        Assert.Contains(resCupo.Motivos!, m => m.Codigo == "cupo_obras_dia");
    }
}
