# Decisiones
Aprobadas por el Product Owner el 2026-12-22, en conversación.

| ID | Decisión | Estado |
|---|---|---|
| D001 | Adoptar ADF, candidata sin release, revisión `962a22a1bc8ae5b1ec8ea7ddd63c0616ffd9da9b` | APPROVED |
| D002 | App nativa en C# / .NET con WPF para Windows | APPROVED |
| D003 | Orden de entregas 1 a 4 según ROADMAP | APPROVED |
| D004 | Repositorio privado del proyecto | APPROVED |
| D005 | Hora relativa por cue, mostrando también el SMPTE completo | APPROVED |
| D006 | Al entrar a mitad de canción, dejar todo como debería estar en ese punto | APPROVED |
| D007 | Autorizada la implementación de la entrega 1 | APPROVED |
| D008 | Entrega 2 dividida en 2A (canciones) y 2B (acciones), con Transform y "volver al valor original" | APPROVED |
| D009 | Menú de acciones: grupo, capa o video → efecto u opción → parámetro. Incluye los efectos puestos dentro del video | APPROVED, para 2B |
| D010 | App instalable y actualizable desde la misma app. Solo se actualiza cuando el usuario lo pide | APPROVED, en 2A |
| D011 | No se borran videos desde la app | APPROVED |
| D012 | Repositorio público, para que la app descargue sus versiones de ahí (sustituye a D004) | APPROVED |
| D013 | La entrega 2A quedó correcta según el Product Owner (2026-12-22) | APPROVED |
| D014 | Una versión se publica cuando el Product Owner integra su solicitud en main | APPROVED |
| D015 | Cualquier cambio de reloj devuelve los controles a su estado inicial | APPROVED |
| D016 | Escena = todas las canciones y cues de un show. Se guardan varias y una está en uso; puede tener un deck asociado | APPROVED |
| D017 | Al lanzar un video se puede marcar que se cierre al terminar la canción | APPROVED |
| D018 | Vista acoplada: bloqueo, hora, canciones con sus cues, actual y siguiente, desactivar cue; tamaño ajustable. Mismo monitor que Arena | APPROVED |
| D019 | Señal perdida: a los 5 segundos los controles y los videos marcados vuelven al estado inicial. Cambio de hora: de inmediato. Reemplaza la espera de 2 segundos | APPROVED |
| D020 | Las escenas se guardan solo a mano. Desactivar un cue también cuenta como cambio | APPROVED |
| D021 | La vista acoplada no se arrastra; para moverla se desacopla | APPROVED |
| D022 | La canción que suena se despliega y sube; a los 10 segundos sin reloj vuelve la vista general como estaba | APPROVED |
| D023 | El cue se llena de izquierda a derecha en lo que dure su cambio, mínimo 0,5 s. Amarillo si estaba bloqueado | APPROVED |
| D024 | La app se llama CueLine y sigue su guía de línea gráfica. El repositorio, el identificador de instalación y la carpeta de datos no cambian, para conservar actualizaciones y escenas | APPROVED |
| D025 | Precisiones a la guía: el borde de cada canción conserva su color; reloj blanco en la ventana y verde en la vista; sin señal en gris, rojo solo para fallas; brillo solo en reloj, botón AUTOMÁTICO y destello del cue | APPROVED |
| D026 | Llenado mínimo de un cue: 1 segundo. Reemplaza los 0,5 s de D023 | APPROVED |
| D027 | Animación de entrada a 1,5x. La app ya trabaja debajo; se cierra con clic, tecla, al terminar o si llega SMPTE | APPROVED |
| D028 | La entrada se guarda como imágenes, no como video: Windows mostraba gris el fondo negro. Fondo #000000; el brillo queda pegado a las líneas y se conservan las chispas | APPROVED |
| D029 | Al abrir, la app corrige el nombre y el ícono de sus propios accesos directos. No toca los de otros programas | APPROVED |
| D030 | La 1.0 es la versión que pase todas las pruebas, sin funciones nuevas. Lo nuevo va a la 1.1 | APPROVED |
| D031 | Control completo desde una tablet Android por la red local, después de una 1.0 estable | APPROVED |
| D032 | Adelantar la app de tablet en la rama `android-tablet`, solo en modo demo: sin servidor, sin red y sin cambiar el programa de Windows. Se une después de la 1.0, junto con el servidor. Precisa D031 | APPROVED |
| D033 | Línea gráfica de la tablet: distribución y colores de la propuesta A, efecto de vidrio y esquinas poco redondeadas | APPROVED |
| D034 | Pantalla completa «En vivo»: hora SMPTE, cue actual y siguiente, línea de tiempo con los cues, y bloqueo. Sin tarjeta ni simulador | APPROVED |
| D035 | En «En vivo», lanzar un cue a mano exige mantener presionado, para evitar toques accidentales | APPROVED |
| D036 | Tablet 0.2: las ventanas salen del botón tocado y quedan cerca de él; el editor de cues queda grande y centrado. Las pestañas deslizan su recuadro | APPROVED |
| D037 | Tablet 0.2, «En vivo»: al deslizar se encogen reloj y línea y aparece la lista de cues. Sin nada sonando se puede tocar una canción, ver sus cues y lanzarlos sosteniendo; si llega SMPTE, pasa a la que suena | APPROVED |
| D038 | Tablet 0.2: el registro se guarda completo por día y se puede exportar | APPROVED |
| D039 | Tablet 0.2: la entrada conserva su animación sobre el degradado de la app, no sobre negro | APPROVED |
| D040 | Tablet 0.2: el color de cada canción es una luz difusa en su borde izquierdo; las listas se desvanecen arriba y abajo al deslizar | APPROVED |
| D041 | Tablet 0.3: el botón del servidor lleva su nombre y permite cambiarlo. Demo aparece como un servidor más, también en la versión final | APPROVED |
| D042 | Tablet 0.3, «En vivo»: los cues de una canción que no suena se ven en una ventana con scroll. Reemplaza la vista completa de D037 | APPROVED |
| D043 | Tablet 0.3: las listas se desvanecen solo en el espacio libre que las rodea, nunca dentro de su zona. Precisa D040 | APPROVED |
| D044 | Tablet 0.3: modo grabación, desde las opciones de cada canción. Marca cues con un botón mientras corre el reloj | APPROVED |
| D045 | Un cue grabado queda sin acciones, «por completar», y no lanza ni cuenta para el show hasta tenerlas. El programa del PC hoy exige al menos una acción: hay que admitirlo al hacer el servidor | APPROVED |
| D046 | Tablet 0.3: al cortar el simulador se vuelve sola a la tarjeta que estaba en uso. En el PC hoy hay que elegirla de nuevo a mano | APPROVED |
| D047 | Lo probado en la tablet, funciones y línea gráfica (D033 a D046), se llevará también a la versión de PC. No se toca el PC antes de la 1.0 | APPROVED |
| D052 | Ajustes de la línea gráfica (2026-12-25): la cuenta regresiva lleva el color de la canción, aclarado, y queda blanca si la canción es roja, naranja o amarilla; barra sólida del color junto al nombre y luz más ancha; etiqueta verde «Sonando»; «+ Canción» y «Usar esta entrada» en vidrio. El verde lleno queda para lo activo. Precisa D033 y D040 | APPROVED |
| D053 | La app de tablet y la beta del PC buscan versiones nuevas solas, al abrir y cada seis horas, y con el botón «Buscar actualizaciones». Avisan, pero nunca descargan ni instalan sin que se lo pidan. Las versiones de prueba se publican como previas (`tablet` y `beta`), aparte de la publicada. Cambia D049: la beta ya se actualiza | APPROVED |
| D048 | La renovación del PC empieza antes de la 1.0, porque la prueba con SoundGrid se demora. Va en la rama `renovacion-pc`, en una sola entrega. La 0.6.1 queda congelada en `main` para esa prueba | APPROVED |
| D049 | La versión de prueba es «CueLine Beta»: se instala aparte, empieza con una copia del show, no se actualiza sola y no abre si la publicada está abierta. No cambian el motor, la lectura del SMPTE ni la tarjeta | IN_PROGRESS |
| D050 | Los vidrios reflejan una copia pequeña y ya difuminada del fondo, y las ventanas una foto tomada una sola vez: nada trabaja en cada cuadro. Se pueden apagar en App, porque Arena usa la misma tarjeta de video | IN_PROGRESS |
| D051 | El simulador se puede usar con una tarjeta elegida: la reemplaza mientras suena y al cortarlo vuelve. Si está llegando SMPTE, pregunta antes | IN_PROGRESS |
| D054 | «En vivo» se abre en la ventana como esté. Pantalla completa solo con su botón, o con F11 estando en «En vivo» | APPROVED |
| D055 | El reloj muestra un cuadro más que el último leído, que es el que ya suena. Los lanzamientos siguen usando la hora leída | APPROVED |
| D056 | Cada salto pequeño dice su causa: el audio llegó tarde, se perdió dentro de CueLine o ya venía cortado. El arranque de una canción no cuenta como salto. Cambia D049: la beta ya toca el motor | APPROVED |
| D057 | Con una tarjeta ASIO se abre solo el canal del SMPTE y ninguna salida. El modo anterior, con todos los canales, queda en Entrada para comparar | APPROVED |
| D058 | La tarjeta ASIO se lee en un programa aparte, para que las pausas de memoria de CueLine no le hagan perder audio. Es el mismo ejecutable con `--lector`; si se cae, CueLine lo abre de nuevo, y si se cae CueLine, se cierra solo | APPROVED |
| D059 | La salida de audio existe solo para el simulador: se abre al reproducir y se cierra al cortar. En show, CueLine solo recibe SMPTE por la tarjeta y le habla a Arena por su API; Arena recibe el SMPTE directo de SoundGrid | APPROVED |
| D060 | Un cuadro de SMPTE que no tenga 80 bits justos se descarta: es la unión de dos pedazos | APPROVED |
| D061 | Cada salto pequeño se investiga un segundo después: el registro dice si la tarjeta no entregó audio, si se perdió en CueLine o si ya venía dañado, y guarda medio segundo de audio. Reemplaza la causa inmediata de D056 | APPROVED |
| D062 | El registro dice qué pasó con cada video al terminar su canción: cerrado, ya no estaba activo, no está en Arena o su cue no pide cerrarlo | APPROVED |
| D063 | Cada acción de video o control dice cuánto queda activa: hasta que otra la cambie, durante unos segundos o hasta el final de la canción. Al cumplirse, el video en piano se suelta, el normal se quita y el control vuelve al valor que tenía, de golpe o en unos segundos. Los segundos los cuenta el SMPTE; a mano, el computador | APPROVED |
| D064 | Lo que ya está activo por un tiempo se suelta también en BLOQUEADO. Los cues existentes quedan igual | APPROVED |
| D065 | No se avisa de canciones sin cue al pasar a AUTOMÁTICO | APPROVED |
| D066 | Ctrl+Z y Ctrl+Y deshacen y rehacen los últimos 100 cambios de canciones y cues, y las acciones dentro del editor. Solo editan: nunca lanzan. Se olvidan al cambiar de escena o cerrar | APPROVED |
| D067 | Se puede salir de la grabación descartando: la canción queda como al entrar. Con Esc, si hubo cambios, pregunta. Los cues se corren arrastrándolos en la línea | APPROVED |
| D068 | Un cue se copia a una o varias canciones y queda activo. Las acciones se duplican por grupo y se pasan a otro video de una vez; si le falta ese control, avisa y no duplica | APPROVED |
| D069 | El modo anterior de la tarjeta sale de la app. Queda solo para las pruebas automáticas. Cambia D057 | APPROVED |
| D070 | Un video en piano con «Hasta que otra la cambie» queda presionado hasta que CueLine lance otro en su capa. Si no llega, se suelta al salir de la canción o a los 5 segundos de detenerse el SMPTE. Cambia D064 para esos cues | APPROVED |
| D071 | Las 2 horas seguidas de SMPTE por SoundGrid dejan de ser requisito de la 1.0: los shows van por canciones de menos de 6 minutos, con pausas. Queda anotado como no probado | APPROVED |
| D072 | La lista de canciones se busca escribiendo, sin abrir nada, y la ventana de copiar un cue trae buscador. La lista se ordena por hora SMPTE (por defecto), nombre o duración. En vivo y la vista acoplada siguen por hora | APPROVED |
| D073 | La 0.7.11 fue aprobada y es la base de la 1.0, sin funciones nuevas. El servidor, sus opciones en la pestaña App y la conexión de la tablet van en la 1.1 | APPROVED |
| D074 | La primera vez, la 1.0 trae las escenas y ajustes de CueLine Beta y guarda una copia de lo que había. La beta no se toca. Las dos no pueden estar abiertas a la vez | APPROVED |
| D075 | El cue que suena queda en la parte de arriba de las listas (vista acoplada, En vivo y panel), para ver los que siguen | APPROVED |
| T01 | Tablet 0.4.2: se iguala a la beta del PC 0.7.5 en cues por completar, protección al mantener presionado y conteo de saltos del arranque. La lectura de la tarjeta, la pantalla completa a pedido y el apagado de efectos quedan solo en el PC | APPROVED |
| T02 | Para la 1.1, el PC envía a la tablet la hora que muestra (un cuadro más, D055) y las entregas de audio tarde | APPROVED |
| T03 | La firma de la tablet se guarda cifrada en la publicación `tablet`. La clave es el secreto `CLAVE_FIRMA`, que crea el Product Owner en GitHub | APPROVED |
| T04 | Tablet 0.5.0: se iguala a la 1.0 del PC (D063, D064, D066, D067, D068 y D072). La búsqueda se abre con un botón, porque la tablet no tiene teclado. No aplican a la tablet el diagnóstico de audio, la prueba de piano con Arena ni el modo anterior de la tarjeta. Las decisiones propias de la tablet llevan T: T01 a T03 eran D061 a D063 en esta rama | APPROVED |
| T05 | La conexión de la tablet con el computador se hace en la rama `android-tablet`, como tablet 0.6.1, y se prueba contra el servidor de la rama `servidor` | APPROVED |
| T06 | La tablet pregunta por la red solo en la lista de servidores: tres mensajes pequeños cada vez, cada 12 segundos. Usa el wifi aunque no tenga internet | IN_PROGRESS |
| T07 | Una orden sin respuesta no se repite sola: se avisa que no se sabe si se hizo. Sin la hora por 2 segundos se apagan los controles, y se insiste en volver cada segundo | IN_PROGRESS |
| T08 | El orden de la lista de canciones es de cada tablet, no del show | IN_PROGRESS |
| T09 | La app pasa a llamarse «CueLine Beta» y sale de la lista el PC inventado. Sigue siendo la misma app, para poder actualizarla | IN_PROGRESS |
| T10 | Tablet 0.7.0, para el PC 1.1: el PIN se pide en el computador con «Agregar tablet» (D085) y la tablet respeta «Solo ver»: apaga sus controles y sigue mostrando todo (D086) | APPROVED |
| T11 | Tablet 0.7.1: la tablet completa los cuadros entre avisos del computador para que la hora corra pareja. Solo cambia lo que se ve. En vivo, cada cue tiene «Desactivar» o «Activar» al lado de «Lanzar» (D089) | APPROVED |
| T12 | Tablet 0.7.2: usa la misma entrada nueva del PC (D076), dibujada con trazos y sin archivo de video. Los resplandores se dibujan una sola vez al abrir y cada cuadro solo los descubre, para no exigirle a la tablet | APPROVED |
| T13 | Tablet 0.7.3: busca versiones nuevas cada 20 minutos y se publica sin repetir pruebas (D090) | APPROVED |
| T14 | Tablet 0.8.0: cada conexión sale por la red donde está el computador, así el anclaje USB funciona con el wifi encendido. Se prefiere el cable USB, luego el cable de red y luego el wifi. Si se va la red en uso, busca el computador por las otras enseguida; a una mejor solo vuelve con el SMPTE quieto y sin órdenes en camino. Muestra por dónde está conectada | APPROVED |
