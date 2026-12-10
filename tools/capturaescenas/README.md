# CapturaEscenas (solo desarrollo, CP-416)

Mod SMAPI **separado** que captura escenas del juego para el dataset del pintor
(`docs/receta-minimodelos.md` §5.1 y §10). No está en `CorazonPelican.sln`, no entra en ninguna
release y nunca guarda la partida.

## Flujo

```bash
python3 tools/capturar_escenas.py compilar    # dotnet build con EnableModDeploy=false / EnableModZip=false
python3 tools/capturar_escenas.py preparar    # mods aislados + clona CorazonDev_454975123 -> CorazonDevCaptura_454975123
python3 tools/capturar_escenas.py lanzar --limite 4 --lugares Farm,Town --estaciones spring --momentos mediodia   # prueba de humo 🎮
python3 tools/capturar_escenas.py lanzar      # recorrido completo 🎮
python3 tools/capturar_escenas.py estado
```

`lanzar` arranca `StardewModdingAPI --no-terminal --mods-path ~/.local/share/corazon-pelican/minimodelos/mods-captura`,
así que **no se cargan los mods del jugador** (solo este mod y `ConsoleCommands`). Requiere sesión gráfica.
Es una prueba 🎮: necesita autorización expresa.

## Qué hace

1. Espera al título, carga `CAPTURA_PARTIDA` (por defecto `CorazonDevCaptura_454975123`; aborta si el slot no es `CorazonDev*`).
2. Orden: estación → clima → momento → lugar. Fija en memoria `Game1.season`, día 10, clima y hora
   (`manana`=0700, `mediodia`=1200, `atardecer`=1830, `noche`=2200); `Game1.setGraphicsForSeason()` recarga tilesheets,
   terrenos y color de atardecer; congela el reloj cada tick.
3. `Game1.warpFarmer` al lugar, `updateSeasonalTileSheets`, oculta granjero (`displayFarmer`), HUD y NPCs del lugar.
4. `Game1.game1.takeMapScreenshot(0.25, nombre, null)` (mapa completo; 0.25 = 16 px/tile = 1 píxel de juego nativo),
   valida el PNG (firma, IHDR, IEND) y lo mueve a la carpeta de salida con un JSON lateral.
5. Un lugar que falla se registra en `resumen.json` y se salta. Los lugares inexistentes o de estación fija
   (isla: siempre verano) se omiten. Al final escribe `resumen.json` y cierra con `Game1.quit`.

Salida: `~/.local/share/corazon-pelican/minimodelos/capturas/<lugar>__<estacion>__<momento>__<clima>.{png,json}`.
Reanuda por defecto: se saltan las combinaciones que ya tienen PNG y JSON.

## Configuración

`config.json` del mod (se genera en la primera ejecución) o variables de entorno `CAPTURA_PARTIDA`, `CAPTURA_SALIDA`,
`CAPTURA_LUGARES`, `CAPTURA_ESTACIONES`, `CAPTURA_MOMENTOS`, `CAPTURA_CLIMAS`, `CAPTURA_LIMITE`, `CAPTURA_ESCALA_API`,
`CAPTURA_REANUDAR=0` (el lanzador las rellena desde sus opciones).
