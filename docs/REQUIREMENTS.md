# Requisitos
| ID | Requisito | Se acepta cuando |
|---|---|---|
| R1 | SMPTE sin caídas | 2 horas continuas con la composición real abierta y 0 pérdidas causadas por la app |
| R2 | Aplicación nativa | Se instala y abre con doble clic, sin Python, navegador ni consola |
| R3 | Volumen del emulador | Control en dB y silencio, sin cortar el timecode. Arranca en un nivel moderado |
| R4 | Más acciones | Se elige tipo de acción, luego elemento y luego valor. Ver catálogo |
| R5 | Vista compacta | Siempre visible abajo a la derecha: timecode, canción, cue actual, siguiente, cuenta regresiva y AUTO/BLOQUEADO |
| R6 | Integración visual con Arena | La vista compacta se acopla al área elegida sobre Arena, la sigue al moverse y se oculta al minimizarla |
| R7 | Cues por canción | Canción con nombre, color, inicio y fin; contiene varios cues y se puede plegar, mover, duplicar y desactivar |
| R8 | Conservar lo existente | Importa los cues del prototipo y mantiene lanzamiento por nombre, bloqueo y reglas de contingencia |

### Catálogo de acciones propuesto

| Elemento | Acciones |
|---|---|
| Video | Lanzar, seleccionar, opacidad, velocidad, vaciar el espacio* |
| Columna | Lanzar, seleccionar |
| Capa | Limpiar (quitar lo que suena), opacidad, master, bypass, solo, duración de transición |
| Grupo | Lanzar columna, limpiar, opacidad, master, velocidad, bypass, solo |
| Deck | Cambiar de deck |
| Composición | Apagar todo, opacidad, master, velocidad, tempo |
| Efectos | Activar o desactivar, cambiar un parámetro |
| App | Esperar un tiempo, ejecutar otro cue, bloquear el automático |

\* Vaciar un espacio borra contenido de la composición. Se propone dejarlo fuera de los cues automáticos, igual que cualquier acción de eliminar.

Los valores podrán cambiar de golpe o en un tiempo definido (fade).

### Reglas de tiempo
- Cada cue guarda su hora relativa al inicio de la canción. La pantalla muestra también el SMPTE completo.
- Al mover el inicio de una canción, todos sus cues se mueven igual.
- El desfase SMPTE de cada clip se configura en Arena. La app no lo cambia y debe avisarlo al mover una canción.

### Entrada a mitad de canción
Se reconstruye el estado que debería haber en ese punto:
- Por cada elemento y propiedad, vale la última acción anterior a esa hora.
- Un fade ya terminado aplica su valor final; uno en curso continúa desde el valor que corresponde.
- No se relanza lo que ya está activo.
- No se repiten acciones pasadas intermedias.

### Nombres repetidos
Se busca por nombre. Si hay varios iguales se usa, en orden: el identificador, el único que apareció nuevo y el único en la misma capa. Sin certeza no se lanza y se avisa.

### Límite conocido de 2A
Al volver atrás en una canción no se apagan las capas que encendió un cue posterior. Requiere la acción "limpiar capa", de 2B.

### Acciones (2B)
- El control se guarda por su lugar (efecto y nombre), no por su identificador, para seguirlo si el video se mueve.
- Después de escribir un valor se lee de nuevo; si Arena no lo tomó, se avisa.
- El valor original se recuerda mientras la app está abierta. Al cerrarla con normalidad se devuelve; si se cierra de golpe, no.
- Bloqueado: tampoco se devuelven valores ni continúan las esperas. Hay un botón para devolverlos a mano.
- No hay acciones que borren videos ni que agreguen o quiten efectos.

### Cambio de reloj (0.3.1)
Si el SMPTE se detiene, salta, se devuelve o pasa a otra canción, los controles que cambió la app vuelven a su valor original y quedan como corresponde a la hora nueva.
- Señal detenida: se espera 5 segundos, para que un corte breve no se note en pantalla. Los videos siguen como están.
- Si vuelve en el mismo punto, se ponen otra vez los controles sin relanzar videos.
- Al llegar al final natural de una canción solo vuelven los controles marcados.

### Editar acciones (0.3.1)
Una acción ya cargada se puede abrir, cambiar y guardar en su mismo lugar, sin borrarla.

### Entrega 3 (0.4.0)
- **Escenas:** se guardan a mano (0.5.0). Lo no guardado queda en una copia de trabajo, para no perderlo si el computador se apaga. Al cambiar de escena los controles vuelven a su original y no se lanza nada.
- **Cerrar el video al terminar:** ocurre al salir de la canción o al devolverla antes de su cue. Si se pierde la señal, a los 5 segundos (0.5.0); si vuelve en el mismo punto, se lanza de nuevo. Si la canción que sigue ocupa esa capa, o ya la reemplazó otro video, no se toca.
- **Vista acoplada:** sigue la esquina inferior derecha de Arena, se esconde al minimizarla o al pasar a otro programa y no toma el teclado. Suelta, queda fija siempre visible. No es un panel dentro de Arena: tapa lo que tenga debajo.

### Queda activa (0.7.7)
- Los segundos cuentan desde que empieza la acción, incluida su transición. Una pausa corta del SMPTE no cuenta como tiempo.
- Entrar a mitad de canción: se activa por lo que falta; si ya pasó, no se activa y el registro lo dice.
- Señal detenida 5 segundos, salto, cambio de canción o de escena, o cierre normal de CueLine: se suelta. Nada queda presionado.
- Si otro video ya ocupó la capa, u otra acción cambió el control, no se toca.
- Piano: se presiona y se suelta con `connect` en `true` y `false`. El modo se lee del video o, si no tiene propio, de la composición. Si al soltarlo sigue activo, se limpia su capa.
- Arena no hace caso a un video en piano que quedó presionado, aunque otro haya ocupado su capa. Por eso CueLine lo suelta antes de poner otro en la misma capa, y si no sabe cómo quedó, lo suelta antes de presionarlo. Después confirma que quedó activo: si no, insiste una vez y lo anota (0.7.10).
- Un video en piano con «Hasta que otra la cambie» también queda presionado. Al volver la señal a mitad de canción no se presiona de nuevo (0.7.11).
- Un video en piano marcado «Hasta el final de la canción» queda presionado hasta ese momento.
- Si Arena no responde al soltar, se avisa y se reintenta cuando responda.
- No aplica a columnas, grupos ni otras acciones.

### CueLine (0.6.0)
- **Línea gráfica:** colores, tipografías y movimientos de la guía, definidos en `src/App/Tema.xaml` y `Efectos.cs`. Tipografías incluidas en el programa (licencia OFL). Logo vectorial en `docs/cueline.svg`.
- **Avisos propios:** al salir de una escena con cambios se elige Guardar, No guardar o Cancelar. Esc cancela.
- **Entrada:** si Windows no puede reproducir el video, la app sigue sin él.

### 0.6.1
- **Reemplazar en una acción:** al elegir otro video, capa o grupo se conserva la opción y sus valores. Si el nuevo no tiene ese control, la app lo dice y no elige otro por su cuenta.
- **Llenado:** corre una sola vez por cue en cada ventana. Las listas se actualizan en su sitio, sin volver a crearse.

### Control desde tablet (1.1)
Pedido por el Product Owner el 2026-12-23. El servidor del computador se empezó el 2026-12-27 en la rama `servidor` (D080). La app de la tablet se adelanta en modo demo, en la rama `android-tablet` (2026-12-25). La usaría él mismo para operar lejos del computador.

- **Alcance:** todos los controles de la app del computador: canciones, cues y escenas, lanzar, AUTOMÁTICO/BLOQUEADO, simulador, cambio de tarjeta y canal, conexión con Arena, estabilidad y registro.
- **Reparto:** el computador sigue leyendo el SMPTE, decidiendo y lanzando. La tablet muestra y ordena. El sonido del simulador sale por la tarjeta del computador.
- **Recorrido al abrir:**
  1. La misma animación de entrada de CueLine.
  2. Una pantalla que busca servidores CueLine en la red.
  3. Al encontrarlos, muestra la información de red de cada uno (nombre del equipo, IP, puerto y versión).
  4. Al tocar uno, entra al panel de control completo.
- **Entrega:** APK para Android, instalado a mano.

Aprobado por el Product Owner (2026-12-23):
- PIN la primera vez que se conecta cada tablet.
- Escribir la IP a mano si la red no deja encontrar el computador.
- Si se pierde la conexión: aviso claro, controles inactivos y reconexión sola. El show sigue en el computador.
- Confirmar antes de cambiar de tarjeta o encender el simulador si está llegando SMPTE.

Si la tablet y el computador editan lo mismo a la vez: la tablet pregunta antes de pisar un cambio que no había visto (D083). Falta lo mismo en los editores del computador, que hoy guardan sin preguntar.
