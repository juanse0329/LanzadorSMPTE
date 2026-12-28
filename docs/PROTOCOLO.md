# Protocolo entre CueLine y las tablets
Versión 1. Lo atiende `src/Nucleo/Servidor.cs`. La tablet solo muestra y pide: el SMPTE, los cues y Arena siguen en el computador.

## Reglas
- Puerto 47810, en UDP para encontrarlo y en TCP para todo lo demás.
- Cada mensaje es un JSON en un solo renglón, en UTF-8, terminado en `\n`, con su `tipo`.
- **El computador nunca habla primero en la red:** solo contesta. Así no agrega tráfico a la red de SoundGrid.
- Una tablet no repite sola una orden que quedó sin respuesta: se le dice a la persona.
- Los campos que la tablet no conozca se devuelven tal como llegaron (`capa`, `otros`, `activa`, `vuelve`…). Si se pierden, se daña el cue.

## Encontrarlo
La tablet manda `CUELINE?` por UDP a toda la red. Cada computador contesta solo a ella:
`{"app":"CueLine","protocolo":1,"id":"…","equipo":"…","puerto":47810,"version":"…"}`. La IP es la de quien contesta. Si no aparece, se escribe a mano.

## Entrar
1. Al conectarse, el computador manda `hola`, con `id`, `equipo`, `version`, `protocolo` y `reto`.
2. La primera vez: `{"tipo":"vincular","protocolo":1,"tablet":"<id fijo, de 8 a 64 letras>","nombre":"…","pin":"123456"}`.
3. Contesta `{"tipo":"adentro","clave":"…"}`. La tablet guarda la clave junto al `id` del computador.
4. Las demás veces: `{"tipo":"entrar", …, "prueba":"…"}`, sin PIN. `prueba` es HMAC-SHA256 en hexadecimal: la llave son los 32 bytes de la clave y el texto es el `reto` tal como llegó.
5. Si no entra: `{"tipo":"no","motivo":"…","texto":"…"}`. Motivos: `pin`, `espera`, `clave` (hay que vincular), `version`, `lleno` (máximo 4), `datos`, `apagado`, `cerrado` (nadie pulsó «Agregar tablet» en el computador, o el PIN venció).

El PIN solo existe después de pulsar «Agregar tablet» en el computador. Dura 2 minutos y sirve una sola vez. A los cinco errores cambia y hay que esperar 30 segundos.

## Mantenerse conectada
La tablet manda `{"tipo":"latido"}` cada 2 segundos. Si calla 8, el computador la suelta. El `reloj` llega unas 20 veces por segundo: si pasan 2 segundos sin él, la tablet muestra que perdió la conexión, apaga sus controles y vuelve a entrar.

## Lo que cuenta el computador
Cada mensaje llega completo al entrar y después solo cuando cambia.

| Tipo | Contenido |
|---|---|
| `permiso` | `soloVer`. Llega al entrar y cuando cambia. Si es verdadero, el computador contesta `no` a toda orden y la tablet apaga sus controles |
| `reloj` | `ms`, `hora` (la que ya suena), `sinSenal`, `fps`, `automatico`, `cancion`, `cue`, `vuelta`, `cueBloqueado`, `cueHace`, `siguiente {nombre, id, falta}`, `enPausa`, `nivel`, `perdidas`, `saltos`, `midiendo`, `tardes`, `mayorTardanza` |
| `show` | `canciones`, `escenas`, `escenaActual`, `sinGuardar`, `entrada`, `salida`, `arenaHost`, `arenaPuerto`, `estableMs`, `maximoMinutos`. Los nombres son los del archivo del show |
| `tarjetas` | `entradas`, `salidas`, `estadoEntrada`, `estadoSalida`, `huecos`, `simulador {encendido, db, silencio}` |
| `arena` | `conectado`, `estado`, `deck`, `elementos [{kind, id, name, visible, donde, parent, capa}]` |
| `revision` | `fallas`: por cue, qué le pasa a cada acción. `fines`: segundo en que termina cada canción |
| `ultimo` | `nombre`, `bien`, `hora` |
| `notas` | Solo los renglones nuevos, el más reciente primero: `numero`, `hora`, `nivel` (`Info`, `Bien`, `Aviso`, `Error`), `texto` |

## Lo que pide la tablet
`{"tipo":"<orden>","n":7, …}`. El `n` lo pone la tablet y vuelve en la respuesta, que es una de estas:
- `{"tipo":"respuesta","n":7,"hecho":true,"dato":…}`
- `{"tipo":"respuesta","n":7,"no":"por qué"}`
- `{"tipo":"respuesta","n":7,"confirmar":{"pregunta":"…","detalle":"…"}}`: se le pregunta a la persona y se repite la orden con `"confirmado":true`.

`hecho` en `lanzar` quiere decir que el computador la recibió. Si Arena obedeció, lo dice `ultimo`.

| Orden | Campos |
|---|---|
| `automatico` | `si`, `visto` |
| `lanzar` | `cue`, `visto` |
| `probar` | `destino`, `visto` |
| `guardarCancion` | `cancion`, `antes` |
| `guardarCue` | `cancion` (id), `cue`, `antes` |
| `borrarCancion`, `duplicarCancion`, `borrarCue`, `duplicarCue`, `alternarCue` | `id` |
| `moverCue` | `id`, `desfase` |
| `copiarCue` | `id`, `canciones` (ids) |
| `marcar` | `cancion`, `marcados` (ids de esta grabación). `dato`: id del cue nuevo, o nulo si no sonaba |
| `deshacer`, `rehacer` | `dato`: qué se deshizo, o nulo. La lista es una sola, compartida con el computador |
| `importar` | `canciones`, `escenas`. `dato`: `{nuevas, omitidas}` |
| `guardarEscena`, `descartarCambios`, `alternarDeck` | |
| `crearEscena` | `nombre`, `copia` |
| `llamarEscena`, `borrarEscena` | `id` |
| `nombrarEscena` | `nombre` |
| `usarEntrada` / `usarSalida` | `entrada` / `salida`: `{api, nombre, canal}`. Salida nula = solo dentro de la app |
| `reproducir` | `desde`, `fps`, `visto` |
| `cortar`, `buscarTarjetas`, `reiniciarConteo`, `leerArena`, `devolverControles` | |
| `volumen` / `silencio` | `db` de -60 a 0 / `si` |
| `ajustes` | `host`, `puerto`, `estableMs`, `maximoMinutos` |
| `controles` | `kind`, `id`, `name`, `parent`. `dato`: los controles de ese elemento |

### `visto`: cuándo se dio la orden
Si la red retiene una orden que mueve el show más de 1,5 segundos, no se hace. `visto` es la hora del computador en el momento del toque: la mayor diferencia observada entre el `ms` de un `reloj` y el reloj propio de la tablet, más la hora propia. Al reconectarse se calcula de nuevo. Bloquear se acepta siempre, aunque llegue tarde.

### `antes`: editar los dos a la vez
Es la canción o el cue tal como llegó cuando se abrió el editor. Si en el computador ya es distinto, o lo borraron, contesta `confirmar` en vez de pisarlo. En uno nuevo no se manda.

## Seguridad
- Pensado para una red propia o con clave. Lo que viaja no va cifrado: quien ya esté en la misma red y la espíe puede leer el show, el PIN y la clave al vincular. No abrir el puerto a internet.
- Las claves de las tablets quedan en `servidor.json`, junto al show pero fuera de él, para que no viajen al compartirlo.

## Para las pantallas del computador
`App.Servidor` tiene lo que hace falta y se puede mirar en cada pintada: `Abierto`, `Estado`, `Pin`, `Conectadas`, `Ajustes` (`Encendido`, `Puerto`, `Red`, `Tablets`) y `Servidor.Redes()`. Se maneja con `Encender`, `Agregar`, `DejarDeAgregar`, `Nombrar`, `Permitir`, `Configurar` y `Olvidar`. Las opciones están en la pestaña App (`PanelServidor`). `--servidor` al abrir el programa también lo enciende.

La primera vez que se enciende, Windows pregunta si lo deja pasar por el firewall: hay que hacerlo antes del show, nunca durante.
