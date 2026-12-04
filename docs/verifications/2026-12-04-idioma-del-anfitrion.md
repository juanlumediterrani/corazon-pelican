# Idioma del anfitrión en Corazón Pelican 0.2.1

4 de diciembre de 2026, Europe/Madrid. Partida aislada `CorazonDev_454975123`, Stardew Valley 1.6.15, SMAPI 4.5.2, Pelican4Ever 0.5.8 y Bedrock Nova 2 Lite. Anfitrión y cliente en dos instancias locales, con red confinada a loopback. La mente recibió los pulsos reales desde la API y su idioma de respaldo se configuró en castellano.

## Anfitrión inglés y cliente castellano

La API publicó `idioma_interior: en` para Leah y Elliott. El anfitrión recibió `es-es` del cliente. La mente y el motor aceptaron estos pulsos anticipados:

| Personaje | Pulso | Del pulso al registro de respuesta | Pensamiento y recuerdo nuevos | Diálogo preparado |
| --- | --- | --- | --- | --- |
| Leah | 2 | 8,1 s | Inglés | Castellano |
| Elliott | 4 | 8,7 s | Inglés | Castellano |

La época fue `01M90V6QP079PZSBG20AKDS9VM`. Ambos diálogos se generaron dentro del plazo configurado de 10 s. En el cliente se abrió el diálogo de Leah, se escogió la opción de saludo y apareció la contestación en castellano. El motor registró `dialogo_opcion` a las 16:41:15.

La vista de Yuki se renderizó localmente con `salud` y `memoria` de la partida. El pie mostró `Current thought language: en` y las entradas conservaron el texto recibido.

## Anfitrión castellano

Tras volver a abrir el escenario con el juego en castellano, la API publicó `idioma_interior: es-es` en la época `01M90VJHM5BKRHP148282HPFB4`. La escena y el pensamiento y recuerdo aceptados de Elliott para el pulso 1 salieron en castellano.

## Comprobación pendiente en AWS

Producción sigue en 0.2.0. Tras desplegar el mod, ambas mentes y el cambio en Yuki, comprobar con un vecino real el idioma del pensamiento y del recuerdo generados, el diálogo dentro de 10 s y el pie del diario de Discord. Dos turnos directos con reintento en una reproducción previa con Bedrock superaron el plazo, por lo que también hay que observar la latencia en producción.
