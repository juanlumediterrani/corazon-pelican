using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using CorazonPelican.Core.Api;
using CorazonPelican.Core.Contrato;
using CorazonPelican.Core.Dialogo;
using CorazonPelican.Core.Memoria;

namespace CorazonPelican.Tests.Memoria;

/// <summary>
/// Pruebas de CP-403 (portafolio visual, endpoint <c>POST /api/v1/obras/{id}/sprite</c>,
/// idempotencia por hash, presupuesto de memoria, R-10) y helpers puros de CP-405.
/// </summary>
public class ObrasVisualesTests
{
    private static readonly byte[] PngMinimoValido =
    {
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82,
    };

    private static string PngMinimoBase64 => Convert.ToBase64String(PngMinimoValido);

    private static EstadoPersonaje EstadoConObraVisual(string obraId = "obra-leah-01", string formato = "cuadro_pequeno")
    {
        var estado = new EstadoPersonaje();
        estado.Portafolio.Add(new ObraPortafolio
        {
            ObraId = obraId,
            Formato = formato,
            Estado = EstadosObra.EnCurso,
            Nota = "El muelle al amanecer",
            EscenaOrigen = "Forest",
            Decision = new DecisionObra
            {
                Titulo = "Muelle en calma",
                Tema = "Muelle del lago",
                Composicion = "horizontal",
                Paleta = "tierra_suave",
                Nota = "El muelle al amanecer",
            },
        });
        return estado;
    }

    private static int ObtenerPuertoLibre()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [Fact]
    public void AplicarSprite_PersisteEnCheckpointYDesapareceSiNoSeGuarda_R10()
    {
        var partida = new EstadoPartida();
        var estado = partida.ObtenerOIniciar("leah");
        estado.Portafolio.Add(new ObraPortafolio
        {
            ObraId = "obra-leah-01",
            Formato = "cuadro_pequeno",
            Estado = EstadosObra.EnCurso,
            Nota = "El muelle al amanecer",
            EscenaOrigen = "Forest",
        });

        var resultado = GestorPortafolio.AplicarSprite(
            estado,
            "obra-leah-01",
            PngMinimoBase64,
            hashContenido: null,
            tamanoMaxMemoriaKb: 512);

        Assert.True(resultado.Aceptado);
        Assert.False(resultado.Idempotente);
        Assert.NotNull(resultado.Obra);
        Assert.Equal(EstadosObra.Terminada, resultado.Obra!.Estado);
        Assert.Equal(PngMinimoBase64, resultado.Obra.PngBase64);
        Assert.False(string.IsNullOrWhiteSpace(resultado.Hash));

        // Checkpoint A (con la primera obra guardada)
        var serializado = PersistenciaEstado.Serializar(partida);

        // Mutación posterior no guardada en checkpoint A
        estado.Portafolio.Add(new ObraPortafolio
        {
            ObraId = "obra-sin-guardar",
            Formato = "boceto",
            Estado = EstadosObra.EnCurso,
            Nota = "Boceto efímero",
            EscenaOrigen = "Forest",
        });
        GestorPortafolio.AplicarSprite(estado, "obra-sin-guardar", PngMinimoBase64, null, 512);

        // Recarga desde checkpoint A -> R-10
        var restaurado = PersistenciaEstado.Deserializar(serializado);
        var estadoRestaurado = restaurado.ObtenerSiExiste("leah");
        Assert.NotNull(estadoRestaurado);
        var obraRestaurada = Assert.Single(estadoRestaurado!.Portafolio);
        Assert.Equal("obra-leah-01", obraRestaurada.ObraId);
        Assert.Equal(EstadosObra.Terminada, obraRestaurada.Estado);
        Assert.Equal(PngMinimoBase64, obraRestaurada.PngBase64);
        Assert.Equal(resultado.Hash, obraRestaurada.HashSprite);
    }

    [Fact]
    public void AplicarSprite_EsIdempotenteConMismoHash()
    {
        var estado = EstadoConObraVisual("obra-leah-02");
        var r1 = GestorPortafolio.AplicarSprite(estado, "obra-leah-02", PngMinimoBase64, "abc123", 512);
        var r2 = GestorPortafolio.AplicarSprite(estado, "obra-leah-02", PngMinimoBase64, "ABC123", 512);

        Assert.True(r1.Aceptado);
        Assert.False(r1.Idempotente);
        Assert.True(r2.Aceptado);
        Assert.True(r2.Idempotente);
        Assert.Equal("abc123", r2.Hash);
    }

    [Fact]
    public void AplicarSprite_SuperaTamanoMaxMemoria_RechazaSinCorromperEstado()
    {
        var estado = EstadoConObraVisual("obra-pesada");
        var bytesPesados = new byte[4096];
        Array.Copy(PngMinimoValido, bytesPesados, PngMinimoValido.Length);
        var base64Pesado = Convert.ToBase64String(bytesPesados);

        var resultado = GestorPortafolio.AplicarSprite(
            estado,
            "obra-pesada",
            base64Pesado,
            hashContenido: null,
            tamanoMaxMemoriaKb: 2);

        Assert.False(resultado.Aceptado);
        Assert.Equal("memoria_llena", resultado.Motivo);
        var obra = Assert.Single(estado.Portafolio);
        Assert.Null(obra.PngBase64);
        Assert.Null(obra.HashSprite);
        Assert.Equal(EstadosObra.EnCurso, obra.Estado);
    }

    [Fact]
    public void AplicarSprite_RechazaBase64InvalidoOPngSinCabecera()
    {
        var estado = EstadoConObraVisual("obra-invalida");

        var rBase64 = GestorPortafolio.AplicarSprite(estado, "obra-invalida", "!!!no-base64!!!", null, 512);
        Assert.False(rBase64.Aceptado);
        Assert.Equal("base64_invalido", rBase64.Motivo);

        var noPng = Convert.ToBase64String(Encoding.UTF8.GetBytes("GIF89a..."));
        var rPng = GestorPortafolio.AplicarSprite(estado, "obra-invalida", noPng, null, 512);
        Assert.False(rPng.Aceptado);
        Assert.Equal("png_invalido", rPng.Motivo);
    }

    [Fact]
    public async Task EndpointSprite_PostValidaEpocaYEjecutaEnHiloPrincipal()
    {
        var motor = new ApiMotor();
        motor.IniciarEpoca("epoca-viva", new[] { "leah" });

        var estado = EstadoConObraVisual("obra-api-01");
        var hiloEjecucionId = 0;

        motor.RegistrarAplicadorSprite((obraId, solicitud) =>
        {
            hiloEjecucionId = Environment.CurrentManagedThreadId;
            var res = GestorPortafolio.AplicarSprite(estado, obraId, solicitud.PngBase64, solicitud.Hash, 512);
            return new ResultadoSpriteApi
            {
                Estado = res.Aceptado ? "aceptada" : "rechazada",
                ObraId = obraId,
                Hash = res.Hash,
                Idempotente = res.Idempotente,
                Motivo = res.Aceptado ? null : res.Motivo,
            };
        });

        var puerto = ObtenerPuertoLibre();
        const string token = "tok-sprite-test";
        using var servidor = new ServidorApiMotor(motor, puerto, token);
        servidor.Iniciar();

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{puerto}/api/v1/") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 1) Época obsoleta -> 409 Conflict
        var bodyObsoleto = new StringContent(
            JsonSerializer.Serialize(new SolicitudSpriteObra { Epoca = "epoca-vieja", PngBase64 = PngMinimoBase64 }),
            Encoding.UTF8,
            "application/json");
        var resp409 = await http.PostAsync("obras/obra-api-01/sprite", bodyObsoleto);
        Assert.Equal(HttpStatusCode.Conflict, resp409.StatusCode);

        // 2) Época vigente -> 200 OK drenando en el hilo principal
        var bodyValido = new StringContent(
            JsonSerializer.Serialize(new SolicitudSpriteObra { Epoca = "epoca-viva", Personaje = "leah", PngBase64 = PngMinimoBase64 }),
            Encoding.UTF8,
            "application/json");
        var tarea200 = http.PostAsync("obras/obra-api-01/sprite", bodyValido);

        var hilosDrenado = new HashSet<int>();
        var crono = Stopwatch.StartNew();
        while (!tarea200.IsCompleted && crono.Elapsed < TimeSpan.FromSeconds(5))
        {
            hilosDrenado.Add(Environment.CurrentManagedThreadId);
            motor.DrenarCola();
            await Task.Delay(2);
        }
        hilosDrenado.Add(Environment.CurrentManagedThreadId);
        motor.DrenarCola();

        var resp200 = await tarea200;
        Assert.Equal(HttpStatusCode.OK, resp200.StatusCode);
        Assert.NotEqual(0, hiloEjecucionId);
        Assert.Contains(hiloEjecucionId, hilosDrenado);
        Assert.Equal(EstadosObra.Terminada, estado.Portafolio[0].Estado);
        Assert.Equal(PngMinimoBase64, estado.Portafolio[0].PngBase64);

        // 3) Obra inexistente -> 404 NotFound
        var body404 = new StringContent(
            JsonSerializer.Serialize(new SolicitudSpriteObra { Epoca = "epoca-viva", PngBase64 = PngMinimoBase64 }),
            Encoding.UTF8,
            "application/json");
        var tarea404 = http.PostAsync("obras/no-existe/sprite", body404);
        crono.Restart();
        while (!tarea404.IsCompleted && crono.Elapsed < TimeSpan.FromSeconds(5))
        {
            motor.DrenarCola();
            await Task.Delay(2);
        }
        motor.DrenarCola();

        var resp404 = await tarea404;
        Assert.Equal(HttpStatusCode.NotFound, resp404.StatusCode);
    }

    [Fact]
    public void HelpersDesinstalacion_NombreArchivoSeguroYIdMuebleVanilla()
    {
        var obra = new ObraPortafolio { ObraId = "obra/leah:01*?" };
        Assert.Equal("obra_leah_01", GestorPortafolio.NombreArchivoSeguro(obra));

        Assert.Equal("1282", GestorPortafolio.IdMuebleVanillaPorFormato("cuadro_mediano"));
        Assert.Equal("1280", GestorPortafolio.IdMuebleVanillaPorFormato("cuadro_pequeno"));
        Assert.Equal("1280", GestorPortafolio.IdMuebleVanillaPorFormato("boceto"));
        Assert.Equal("1280", GestorPortafolio.IdMuebleVanillaPorFormato(null));
    }
}
