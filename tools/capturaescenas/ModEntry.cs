using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;

namespace CapturaEscenas
{
    /// <summary>Configuración (config.json del mod; las variables de entorno CAPTURA_* la sobrescriben).</summary>
    public sealed class Configuracion
    {
        /// <summary>Carpeta de guardado a cargar (nombre de carpeta, p. ej. CorazonDevCaptura_454975123).</summary>
        public string Partida { get; set; } = "CorazonDevCaptura_454975123";

        /// <summary>Carpeta de salida de PNG + JSON. Vacío = ~/.local/share/corazon-pelican/minimodelos/capturas.</summary>
        public string Salida { get; set; } = "";

        public List<string> Lugares { get; set; } = new()
        {
            "Farm", "Town", "Beach", "Forest", "Mountain", "BusStop", "Backwoods", "Railroad",
            "Desert", "Woods", "Summit", "WitchSwamp", "Tunnel", "BugLand",
            "IslandSouth", "IslandSouthEast", "IslandWest", "IslandNorth", "IslandEast", "IslandHut",
            "Caldera", "IslandFarmCave", "IslandFieldOffice", "Sewer", "Club", "Backwoods",
            "SkullCave", "CommunityCenter", "FarmCave"
        };

        public List<string> Estaciones { get; set; } = new() { "spring", "summer", "fall", "winter" };

        /// <summary>manana=0700, mediodia=1200, atardecer=1830, noche=2200.</summary>
        public List<string> Momentos { get; set; } = new() { "manana", "mediodia", "atardecer", "noche" };

        /// <summary>soleado, lluvia (no en invierno), nieve (solo invierno).</summary>
        public List<string> Climas { get; set; } = new() { "soleado" };

        /// <summary>Día del mes usado (10: sin festivales en ninguna estación).</summary>
        public int Dia { get; set; } = 10;

        /// <summary>Escala de la API del juego. 0.25 = 1 píxel nativo (16 px/tile); 1.0 = 64 px/tile.</summary>
        public float EscalaApi { get; set; } = 0.25f;

        public int TicksEspera { get; set; } = 40;
        public int TicksTimeoutWarp { get; set; } = 900;
        public bool OcultarNpcs { get; set; } = true;
        public bool Reanudar { get; set; } = true;

        /// <summary>Máximo de capturas (0 = sin límite). Útil para pruebas de humo.</summary>
        public int Limite { get; set; } = 0;
    }

    internal sealed class Trabajo
    {
        public string Lugar = "";
        public string Estacion = "";
        public string Momento = "";
        public string Clima = "";
        public string Nombre => $"{Lugar}__{Estacion}__{Momento}__{Clima}";
    }

    /// <summary>
    /// Mod SOLO de desarrollo. Carga una copia del slot DEV, recorre lugares x estaciones x momentos x clima,
    /// captura el mapa completo con la API del propio juego y cierra. Nunca guarda la partida.
    /// </summary>
    public sealed class ModEntry : Mod
    {
        private enum Fase { Titulo, Cargando, Listo, Calentando, Warp, Espera, Captura, Fin }

        private static readonly Dictionary<string, int> Horas = new()
        {
            ["manana"] = 700, ["mediodia"] = 1200, ["atardecer"] = 1830, ["noche"] = 2200,
        };

        private Configuracion _cfg = new();
        private string _salida = "";
        private Fase _fase = Fase.Titulo;
        private int _ticksFase;
        private int _ticksTotal;
        private int _ticksSinProgreso;
        private List<Trabajo> _trabajos = new();
        private int _i;
        private Trabajo? _actual;
        private string? _estacionAplicada;
        private string? _climaAplicado;
        private string? _momentoAplicado;
        private int _horaObjetivo = 700;
        private readonly List<(NPC npc, bool invisible)> _npcsOcultos = new();
        private string? _pngTemporal;

        private int _ok;
        private int _omitidos;
        private readonly List<string> _fallos = new();
        private readonly List<string> _omitidosLista = new();
        private readonly DateTime _inicio = DateTime.UtcNow;
        private bool _resumenEscrito;

        public override void Entry(IModHelper helper)
        {
            _cfg = helper.ReadConfig<Configuracion>();
            AplicarEntorno(_cfg);
            _salida = string.IsNullOrWhiteSpace(_cfg.Salida)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".local", "share", "corazon-pelican", "minimodelos", "capturas")
                : _cfg.Salida;
            Directory.CreateDirectory(_salida);

            helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
            helper.Events.GameLoop.SaveLoaded += (_, _) =>
            {
                Monitor.Log($"Partida cargada: {Constants.SaveFolderName}", LogLevel.Info);
                if (!string.Equals(Constants.SaveFolderName, _cfg.Partida, StringComparison.Ordinal)
                    && !(Constants.SaveFolderName ?? "").StartsWith("CorazonDev", StringComparison.Ordinal))
                {
                    Monitor.Log("La partida cargada no es un slot CorazonDev*: se aborta por seguridad.", LogLevel.Error);
                    Terminar("slot no DEV");
                }
            };
            // Salvaguarda: la captura nunca debe guardar.
            helper.Events.GameLoop.Saving += (_, _) =>
            {
                Monitor.Log("Se intentó guardar la partida durante la captura: se cierra el juego.", LogLevel.Error);
                _fallos.Add("el juego intentó guardar");
                Terminar("intento de guardado");
            };
            Monitor.Log($"CapturaEscenas listo. Partida='{_cfg.Partida}', salida='{_salida}'. NO se guarda nada.", LogLevel.Info);
        }

        private static void AplicarEntorno(Configuracion c)
        {
            static List<string>? Lista(string v) =>
                string.IsNullOrWhiteSpace(v) ? null
                : v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

            var partida = Environment.GetEnvironmentVariable("CAPTURA_PARTIDA");
            if (!string.IsNullOrWhiteSpace(partida)) c.Partida = partida.Trim();
            var salida = Environment.GetEnvironmentVariable("CAPTURA_SALIDA");
            if (!string.IsNullOrWhiteSpace(salida)) c.Salida = salida.Trim();
            c.Lugares = Lista(Environment.GetEnvironmentVariable("CAPTURA_LUGARES") ?? "") ?? c.Lugares;
            c.Estaciones = Lista(Environment.GetEnvironmentVariable("CAPTURA_ESTACIONES") ?? "") ?? c.Estaciones;
            c.Momentos = Lista(Environment.GetEnvironmentVariable("CAPTURA_MOMENTOS") ?? "") ?? c.Momentos;
            c.Climas = Lista(Environment.GetEnvironmentVariable("CAPTURA_CLIMAS") ?? "") ?? c.Climas;
            if (int.TryParse(Environment.GetEnvironmentVariable("CAPTURA_LIMITE"), out var lim)) c.Limite = lim;
            if (float.TryParse(Environment.GetEnvironmentVariable("CAPTURA_ESCALA_API"),
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var esc)
                && esc > 0f) c.EscalaApi = esc;
            if (Environment.GetEnvironmentVariable("CAPTURA_REANUDAR") is "0" or "false") c.Reanudar = false;
        }

        // ---------------------------------------------------------------- bucle principal

        private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
        {
            _ticksTotal++;
            _ticksFase++;
            try
            {
                Paso();
            }
            catch (Exception ex)
            {
                Monitor.Log($"Excepción en fase {_fase}: {ex}", LogLevel.Error);
                if (_actual != null)
                {
                    RegistrarFallo(_actual, "excepción: " + ex.Message);
                    SiguienteTrabajo();
                }
                else
                {
                    Terminar("excepción fuera de trabajo");
                }
            }
        }

        private void Paso()
        {
            if (_fase == Fase.Fin)
            {
                // Si el juego no sale por Game1.quit, forzamos tras un rato.
                if (_ticksFase > 300) Game1.game1.Exit();
                return;
            }

            // Vigilante: si en ~90 s de juego no hay progreso, se aborta.
            if (++_ticksSinProgreso > 5400 && _fase != Fase.Titulo)
            {
                Monitor.Log($"Sin progreso en fase {_fase}: se aborta.", LogLevel.Error);
                _fallos.Add($"sin progreso en fase {_fase}");
                Terminar("vigilante");
                return;
            }

            if (_fase == Fase.Titulo)
            {
                if (_ticksTotal > 7200)
                {
                    Terminar("el título no estuvo listo");
                    return;
                }
                if (Game1.activeClickableMenu is TitleMenu && _ticksFase > 120)
                {
                    if (!Directory.Exists(Path.Combine(Constants.SavesPath, _cfg.Partida)))
                    {
                        Monitor.Log($"No existe la partida {_cfg.Partida} en {Constants.SavesPath}.", LogLevel.Error);
                        Terminar("falta la partida");
                        return;
                    }
                    Monitor.Log($"Cargando partida {_cfg.Partida}...", LogLevel.Info);
                    SaveGame.Load(_cfg.Partida);
                    Game1.exitActiveMenu();
                    CambiarFase(Fase.Cargando);
                }
                return;
            }

            if (_fase == Fase.Cargando)
            {
                if (Context.IsWorldReady && !Game1.isWarping && Game1.locationRequest == null && _ticksFase > 60)
                {
                    Monitor.Log("Mundo listo. Preparando recorrido.", LogLevel.Info);
                    // El juego corre en segundo plano: sin esto se pausa al perder el foco y el warp nunca avanza.
                    Game1.options.pauseWhenOutOfFocus = false;
                    PrepararTrabajos();
                    CambiarFase(Fase.Listo);
                }
                else if (_ticksFase > 7200)
                {
                    _fallos.Add("la partida no terminó de cargar");
                    Terminar("carga");
                }
                return;
            }

            // A partir de aquí el mundo existe: despeja eventos y menús que se cuelen.
            DespejarInterrupciones();
            MantenerEstado();

            switch (_fase)
            {
                case Fase.Listo:
                    SiguienteTrabajo(primera: true);
                    break;
                case Fase.Calentando:
                    // Deja que setGraphicsForSeason y el reloj asienten antes de moverse.
                    if (_ticksFase > 20) IniciarWarp();
                    break;
                case Fase.Warp:
                    EsperarWarp();
                    break;
                case Fase.Espera:
                    if (_ticksFase >= _cfg.TicksEspera) CambiarFase(Fase.Captura);
                    break;
                case Fase.Captura:
                    Capturar();
                    break;
            }
        }

        private void CambiarFase(Fase f)
        {
            _fase = f;
            _ticksFase = 0;
            _ticksSinProgreso = 0;
        }

        // ---------------------------------------------------------------- planificación

        private void PrepararTrabajos()
        {
            var lugares = _cfg.Lugares.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var existentes = new List<string>();
            foreach (var l in lugares)
            {
                var loc = Game1.getLocationFromName(l);
                if (loc == null)
                {
                    _omitidosLista.Add($"{l}: no existe en esta partida");
                    continue;
                }
                if (!loc.IsOutdoors && l != "Summit")
                {
                    _omitidosLista.Add($"{l}: no es de exterior");
                    continue;
                }
                existentes.Add(l);
            }
            Monitor.Log($"Lugares a capturar ({existentes.Count}): {string.Join(", ", existentes)}", LogLevel.Info);

            var trabajos = new List<Trabajo>();
            foreach (var est in _cfg.Estaciones)
            foreach (var clima in _cfg.Climas)
            {
                if (clima == "nieve" && est != "winter") continue;
                if (clima == "lluvia" && est == "winter") continue;
                foreach (var mom in _cfg.Momentos)
                {
                    if (!Horas.ContainsKey(mom)) continue;
                    foreach (var lugar in existentes)
                        trabajos.Add(new Trabajo { Lugar = lugar, Estacion = est, Momento = mom, Clima = clima });
                }
            }
            if (_cfg.Limite > 0) trabajos = trabajos.Take(_cfg.Limite).ToList();
            _trabajos = trabajos;
            _i = -1;
            Monitor.Log($"Trabajos planificados: {_trabajos.Count}", LogLevel.Info);
        }

        private void SiguienteTrabajo(bool primera = false)
        {
            RestaurarNpcs();
            _actual = null;
            while (true)
            {
                _i++;
                if (_i >= _trabajos.Count)
                {
                    Monitor.Log("Recorrido terminado.", LogLevel.Info);
                    Terminar("completo");
                    return;
                }
                var t = _trabajos[_i];
                if (_cfg.Reanudar && File.Exists(Path.Combine(_salida, t.Nombre + ".png"))
                    && File.Exists(Path.Combine(_salida, t.Nombre + ".json")))
                {
                    _omitidos++;
                    continue; // ya capturado en una ejecución anterior
                }
                _actual = t;
                break;
            }

            var cambiaEntorno = _estacionAplicada != _actual.Estacion
                                || _climaAplicado != _actual.Clima
                                || _momentoAplicado != _actual.Momento;
            if (_estacionAplicada != _actual.Estacion) AplicarEstacion(_actual.Estacion);
            if (_climaAplicado != _actual.Clima) AplicarClima(_actual.Clima);
            _horaObjetivo = Horas[_actual.Momento];
            _momentoAplicado = _actual.Momento;
            MantenerEstado();
            Monitor.Log($"[{_i + 1}/{_trabajos.Count}] {_actual.Nombre}", LogLevel.Info);
            CambiarFase(cambiaEntorno ? Fase.Calentando : Fase.Warp);
            if (!cambiaEntorno) IniciarWarp();
        }

        // ---------------------------------------------------------------- estado global (estación, clima, hora)

        private static Season ParsearEstacion(string s) => s switch
        {
            "spring" => Season.Spring,
            "summer" => Season.Summer,
            "fall" => Season.Fall,
            "winter" => Season.Winter,
            _ => throw new ArgumentException("estación desconocida: " + s),
        };

        private void AplicarEstacion(string estacion)
        {
            Game1.season = ParsearEstacion(estacion);
            Game1.dayOfMonth = _cfg.Dia;
            // Recarga hojas de tilesheet por estación, terrenos y color de atardecer en todas las ubicaciones cargadas.
            Game1.setGraphicsForSeason();
            _estacionAplicada = estacion;
            Monitor.Log($"Estación aplicada: {estacion}, día {_cfg.Dia}", LogLevel.Debug);
        }

        private void AplicarClima(string clima)
        {
            bool lluvia = clima == "lluvia";
            bool nieve = clima == "nieve";
            var contextos = new HashSet<string>(StringComparer.Ordinal) { "Default", "Island" };
            if (Game1.currentLocation != null) contextos.Add(Game1.currentLocation.GetLocationContextId());
            foreach (var ctx in contextos)
            {
                var w = Game1.netWorldState.Value.GetWeatherForLocation(ctx);
                w.IsRaining = lluvia;
                w.IsSnowing = nieve;
                w.IsLightning = false;
                w.IsDebrisWeather = false;
                w.IsGreenRain = false;
                w.Weather = lluvia ? "Rain" : nieve ? "Snow" : "Sun";
            }
            Game1.isRaining = lluvia;
            Game1.isSnowing = nieve;
            Game1.isLightning = false;
            Game1.isDebrisWeather = false;
            Game1.isGreenRain = false;
            Game1.updateWeatherIcon();
            _climaAplicado = clima;
            Monitor.Log($"Clima aplicado: {clima}", LogLevel.Debug);
        }

        /// <summary>Se llama cada tick: congela el reloj y oculta granjero e interfaz.</summary>
        private void MantenerEstado()
        {
            Game1.timeOfDay = _horaObjetivo;
            Game1.gameTimeInterval = 0;
            Game1.displayHUD = false;
            Game1.displayFarmer = false;
            if (_estacionAplicada != null) Game1.season = ParsearEstacion(_estacionAplicada);
            Game1.dayOfMonth = _cfg.Dia;
        }

        private void DespejarInterrupciones()
        {
            if (Game1.eventUp && Game1.currentLocation?.currentEvent != null)
            {
                Monitor.Log("Evento interrumpido durante la captura: se salta.", LogLevel.Debug);
                Game1.currentLocation.currentEvent.skipEvent();
            }
            if (Game1.activeClickableMenu != null && Game1.activeClickableMenu is not TitleMenu)
                Game1.exitActiveMenu();
            if (Game1.dialogueUp) Game1.dialogueUp = false;
        }

        // ---------------------------------------------------------------- warp

        private void IniciarWarp()
        {
            var t = _actual!;
            var loc = Game1.getLocationFromName(t.Lugar);
            if (loc == null)
            {
                RegistrarFallo(t, "ubicación inexistente");
                SiguienteTrabajo();
                return;
            }
            // Una estación fija (p. ej. la isla) solo se captura en la estación que realmente muestra.
            var efectiva = loc.GetSeason();
            if (efectiva != ParsearEstacion(t.Estacion))
            {
                _omitidosLista.Add($"{t.Nombre}: estación fija {efectiva}");
                _omitidos++;
                SiguienteTrabajo();
                return;
            }
            var tile = BuscarTileLibre(loc);
            Game1.warpFarmer(t.Lugar, tile.X, tile.Y, 2);
            ForzarFundidoCompleto();
            CambiarFase(Fase.Warp);
        }

        /// <summary>
        /// Igual que hace el propio juego tras <c>warpFarmer</c> al despertar: el fundido salta a negro
        /// completo y el siguiente <c>UpdateOther</c> ejecuta el cambio de lugar sin esperar animación.
        /// </summary>
        private static void ForzarFundidoCompleto()
        {
            Game1.pauseTime = 0f;
            Game1.fadeToBlackAlpha = 1.2f;
            Game1.fadeToBlack = true;
            Game1.nonWarpFade = false;
        }

        private static Point BuscarTileLibre(GameLocation loc)
        {
            int w = loc.Map.Layers[0].LayerWidth, h = loc.Map.Layers[0].LayerHeight;
            for (int r = 0; r < Math.Max(w, h) / 2; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    int x = w / 2 + dx, y = h / 2 + dy;
                    if (x < 1 || y < 1 || x >= w - 1 || y >= h - 1) continue;
                    if (loc.isTileLocationOpen(new Vector2(x, y)) && loc.isTilePassable(new Vector2(x, y)))
                        return new Point(x, y);
                }
            }
            return new Point(w / 2, h / 2);
        }

        private void EsperarWarp()
        {
            var t = _actual!;
            var loc = Game1.currentLocation;
            bool enDestino = loc != null
                           && string.Equals(loc.NameOrUniqueName, t.Lugar, StringComparison.OrdinalIgnoreCase)
                           && Game1.locationRequest == null
                           && !Game1.isWarping;
            // Con el juego sin interacción el fundido de entrada puede quedarse a medias: se despeja a mano.
            if (!enDestino && Game1.isWarping && _ticksFase % 60 == 30)
                ForzarFundidoCompleto();
            // Petición perdida (sin warp en curso ni pendiente): se vuelve a pedir el viaje.
            if (!enDestino && !Game1.isWarping && Game1.locationRequest == null && _ticksFase % 120 == 60)
            {
                var destino = Game1.getLocationFromName(t.Lugar);
                if (destino != null)
                {
                    var tile = BuscarTileLibre(destino);
                    Game1.warpFarmer(t.Lugar, tile.X, tile.Y, 2);
                    ForzarFundidoCompleto();
                }
            }
            if (enDestino && _ticksFase > 30 && (Game1.fadeToBlack || Game1.globalFade))
            {
                Game1.fadeToBlack = false;
                Game1.globalFade = false;
                Game1.fadeToBlackAlpha = 0f;
            }
            bool llegado = enDestino && !Game1.fadeToBlack && !Game1.globalFade;
            if (llegado)
            {
                // Tilesheets de la estación y limpieza de la ubicación concreta.
                loc!.updateSeasonalTileSheets();
                OcultarNpcs(loc);
                CambiarFase(Fase.Espera);
                return;
            }
            if (_ticksFase > _cfg.TicksTimeoutWarp)
            {
                RegistrarFallo(t, $"timeout esperando el warp (en {loc?.NameOrUniqueName ?? "null"}, request={Game1.locationRequest?.Name ?? "null"}, warping={Game1.isWarping}, fade={Game1.fadeToBlack}/{Game1.globalFade}, activo={Game1.game1.IsActive})");
                SiguienteTrabajo();
            }
        }

        private void OcultarNpcs(GameLocation loc)
        {
            RestaurarNpcs();
            if (!_cfg.OcultarNpcs) return;
            foreach (var npc in loc.characters.ToList())
            {
                _npcsOcultos.Add((npc, npc.IsInvisible));
                npc.IsInvisible = true;
            }
        }

        private void RestaurarNpcs()
        {
            foreach (var (npc, inv) in _npcsOcultos)
            {
                try { npc.IsInvisible = inv; } catch { /* el NPC pudo cambiar de ubicación */ }
            }
            _npcsOcultos.Clear();
        }

        // ---------------------------------------------------------------- captura

        private void Capturar()
        {
            var t = _actual!;
            var loc = Game1.currentLocation;
            if (_pngTemporal == null)
            {
                // Reaplica ocultación por si algún NPC apareció en la espera.
                if (_cfg.OcultarNpcs) foreach (var n in loc.characters) n.IsInvisible = true;

                string nombreJuego = "CapturaEscenas_" + t.Nombre;
                string? resultado = Game1.game1.takeMapScreenshot(_cfg.EscalaApi, nombreJuego, null);
                if (resultado == null)
                {
                    RegistrarFallo(t, "takeMapScreenshot devolvió null");
                    SiguienteTrabajo();
                    return;
                }
                _pngTemporal = Path.Combine(Game1.game1.GetScreenshotFolder(), resultado);
                // El juego no cierra el FileStream del PNG: forzamos finalizadores para volcar a disco.
                GC.Collect();
                GC.WaitForPendingFinalizers();
                _ticksFase = 0;
                return;
            }

            if (!PngCompleto(_pngTemporal, out int ancho, out int alto))
            {
                if (_ticksFase > 300)
                {
                    RegistrarFallo(t, "el PNG no se completó en disco");
                    _pngTemporal = null;
                    SiguienteTrabajo();
                }
                return;
            }

            string destinoPng = Path.Combine(_salida, t.Nombre + ".png");
            File.Move(_pngTemporal, destinoPng, overwrite: true);
            _pngTemporal = null;

            var json = new Dictionary<string, object?>
            {
                ["lugar"] = t.Lugar,
                ["estacion"] = t.Estacion,
                ["momento"] = t.Momento,
                ["clima"] = t.Clima,
                ["dia"] = _cfg.Dia,
                ["hora"] = _horaObjetivo,
                ["escala"] = _cfg.EscalaApi * 4f,   // 1.0 = 1 píxel de juego (nativo 16 px/tile) = 1 píxel
                ["escala_api"] = _cfg.EscalaApi,
                ["mapa_px"] = new[] { ancho, alto },
                ["clima_efectivo"] = new Dictionary<string, bool>
                {
                    ["lluvia"] = loc.IsRainingHere(),
                    ["nieve"] = loc.IsSnowingHere(),
                },
                ["estacion_efectiva"] = loc.GetSeason().ToString().ToLowerInvariant(),
                ["npcs_ocultos"] = _cfg.OcultarNpcs,
                ["version_juego"] = Game1.version,
            };
            File.WriteAllText(Path.Combine(_salida, t.Nombre + ".json"),
                JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true }));
            _ok++;
            SiguienteTrabajo();
        }

        /// <summary>Valida firma PNG, cabecera IHDR y chunk IEND final; devuelve dimensiones.</summary>
        private static bool PngCompleto(string ruta, out int ancho, out int alto)
        {
            ancho = alto = 0;
            try
            {
                var info = new FileInfo(ruta);
                if (!info.Exists || info.Length < 57) return false;
                using var fs = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var cab = new byte[24];
                if (fs.Read(cab, 0, 24) < 24) return false;
                byte[] firma = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
                for (int i = 0; i < 8; i++) if (cab[i] != firma[i]) return false;
                ancho = (cab[16] << 24) | (cab[17] << 16) | (cab[18] << 8) | cab[19];
                alto = (cab[20] << 24) | (cab[21] << 16) | (cab[22] << 8) | cab[23];
                fs.Seek(-12, SeekOrigin.End);
                var cola = new byte[12];
                if (fs.Read(cola, 0, 12) < 12) return false;
                byte[] iend = { 0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 };
                for (int i = 0; i < 12; i++) if (cola[i] != iend[i]) return false;
                return ancho > 0 && alto > 0;
            }
            catch (IOException)
            {
                return false;
            }
        }

        // ---------------------------------------------------------------- cierre

        private void RegistrarFallo(Trabajo t, string motivo)
        {
            Monitor.Log($"FALLO {t.Nombre}: {motivo}", LogLevel.Warn);
            _fallos.Add($"{t.Nombre}: {motivo}");
        }

        private void Terminar(string motivo)
        {
            if (_fase == Fase.Fin) return;
            RestaurarNpcs();
            EscribirResumen(motivo);
            Monitor.Log($"Cierre ({motivo}). ok={_ok}, fallos={_fallos.Count}, omitidos={_omitidos}", LogLevel.Info);
            CambiarFase(Fase.Fin);
            Game1.quit = true;
        }

        private void EscribirResumen(string motivo)
        {
            if (_resumenEscrito) return;
            _resumenEscrito = true;
            var resumen = new Dictionary<string, object?>
            {
                ["motivo_cierre"] = motivo,
                ["partida"] = _cfg.Partida,
                ["salida"] = _salida,
                ["trabajos_planificados"] = _trabajos.Count,
                ["capturas_ok"] = _ok,
                ["fallos"] = _fallos,
                ["omitidos"] = _omitidos,
                ["omitidos_detalle"] = _omitidosLista,
                ["segundos"] = (int)(DateTime.UtcNow - _inicio).TotalSeconds,
                ["escala_api"] = _cfg.EscalaApi,
            };
            try
            {
                File.WriteAllText(Path.Combine(_salida, "resumen.json"),
                    JsonSerializer.Serialize(resumen, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                Monitor.Log("No se pudo escribir resumen.json: " + ex.Message, LogLevel.Error);
            }
        }
    }
}
