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

## Verificación en AWS

Corazón Pelican 0.2.1 se activó a las 17:31 (Madrid) después de un checkpoint verificado. El anfitrión siguió en inglés y la API confirmó `idioma_interior: en` con los dos personajes activos. La versión desplegada de Yuki se reconectó a Discord. El diario, renderizado con datos de AWS, mostró `Current thought language: en`.

Se repitió la prueba con un cliente en castellano (`es-es`) en la partida Preview. Ambos personajes generaron pensamientos y recuerdos nuevos en inglés y prepararon diálogo en castellano.

| Personaje | Pulso | Del pulso al registro de respuesta |
| --- | --- | --- |
| Leah | 6 | 4,37 s |
| Elliott | 11 | 3,85 s |

A las 19:50 se abrió en el cliente la afirmación generada para Leah y el anfitrión registró `dialogo_afirmacion`. Los dos turnos anticipados se prepararon dentro del plazo de 10 s. La latencia en turnos con reintento queda en observación. En dos reproducciones previas con Bedrock, estos turnos superaron el plazo.
