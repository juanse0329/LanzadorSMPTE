# Validación
## Comprobaciones con equipo real
Viable. Puntos por comprobar con el equipo real:

- **E1:** tamaño y tiempo de respuesta de la composición real.
- **E2:** app y Arena leyendo SoundGrid al mismo tiempo.
- **E3:** qué pasa con el identificador de un clip al moverlo, cambiar de deck y reabrir Arena.
- **E4:** ventana compacta siguiendo a la ventana de Arena.

## Evidencia vigente
- VB-CABLE: Arena recibió el SMPTE generado por el prototipo (Product Owner, 2026-12-22).
- Prototipo: pruebas de lectura, motor y lanzamientos con audio y Arena simulados. No cubren equipo real.
- Entrega 1, compilación 51168039213 en Windows: 77 de 77 pruebas. Resistencia de 60 s con 1.482 espacios y 8 MB leídos 288 veces: 0 pérdidas y 0 saltos. Arena y audio simulados.

## Pendiente en la entrega 1, con equipo real
- [ ] ASIO SoundGrid: abrir, leer y no alterar la frecuencia de la red.
- [ ] App y Arena leyendo la misma entrada a la vez (E2).
- [x] VB-CABLE: Arena sincroniza (Product Owner, 2026-12-22).
- [ ] Mover un clip antes de su cue (E3). **Falló en la 0.1** con un nombre repetido. Corregido en la 0.2; falta repetirla.
- [x] Columnas (Product Owner, 2026-12-22). Columnas de grupo confirmadas el mismo día.
- [ ] 2 horas con la composición real, 0 cortes y 0 saltos (R1).
- [ ] Una canción completa sin saltos de video. **Falló en la 0.1**: 2 o 3 saltos con 0 saltos en el contador, que no medía la salida. En la 0.2 hay más reserva de audio, prioridad alta y un contador de cortes de salida. Causa probable, sin confirmar.

SoundGrid y la prueba de 2 horas quedan pendientes: el Product Owner no tiene equipo ni tiempo por ahora. Siguen siendo condición para usar la app en un show.

## Entrega 2A
- Compilación 51219551574 en Windows: 95 de 95 pruebas, 60 s de resistencia sin pérdidas, instalación de la 0.2.0 y actualización a una versión de prueba con reinicio. Arena y audio simulados.
- [x] Prueba del Product Owner: "todo correcto" (2026-12-22). Sin detalle por punto.

## Entrega 2B
- Compilación 51222558486 en Windows: 114 de 114 pruebas, resistencia de 60 s sin pérdidas, instalación y actualización. Arena y audio simulados.
- [x] Con Arena real: opacidad de un efecto dentro de un video (Product Owner, 2026-12-22).
- [ ] Con Arena real: Transform, un efecto dentro de un video, una transición y volver al valor original.
- [x] La app descargó la 0.3.0 desde GitHub (registro de descargas, 2026-12-22).
- [ ] 0.3.1 con Arena real: cortar, reiniciar y saltar el reloj devuelve los controles.

## Entrega 3
- Compilación en Windows de la rama `entrega-3`: 143 de 143 pruebas. La vista siguió a otra ventana al moverla, cambiarle el tamaño, minimizarla y restaurarla (Bloc de notas en lugar de Arena).
- [ ] Vista acoplada sobre Arena real.
- [ ] Dos escenas con sus canciones, y cerrar un video al terminar, con Arena real.

## 0.5.0
- 158 de 158 pruebas en Windows y revisión visual de la animación, el bloqueo, las pestañas y la vista general.
- [ ] Con Arena real: todo lo anterior.

## 0.6.0
- 158 de 158 pruebas en Windows, 60 s sin pérdidas, actualización real de la 0.5.0 publicada a la 0.6.0, y revisión visual contra los previews aprobados. Arena y audio simulados.
- La prueba de resistencia falló una vez por leer el tiempo dos veces; se corrigió la prueba, con el mismo límite.
- [ ] En el equipo del Product Owner: apariencia, animación de entrada y avisos.
- [x] 0.6.0 con Arena real: funcionando (Product Owner, 2026-12-23). Cierra lo pendiente de las entregas 2B, 3 y 0.5.0, sin detalle por punto.
- [x] Una canción completa sin saltos de video (Product Owner, 2026-12-23).

## 0.6.1
- 158 de 158 pruebas en Windows. Arena y audio simulados.
- Reemplazo de video en una acción de lanzar y en una de control: correcto.
- Llenado: un solo inicio por ventana aunque el show cambie y Arena avise en la mitad.
- Entrada: fondo medido en 0, 0, 0 dentro de la app.
- Accesos directos: nombre e ícono corregidos en escritorio, inicio y barra; uno ajeno quedó igual.
- [x] En el equipo del Product Owner: "4 puntos andando" (2026-12-23), que eran reemplazar elementos, llenado, íconos y otra canción completa.

## Tablet, demo 0.1 (rama `android-tablet`)
Todo simulado: sin red, sin computador y sin Arena.
- 14 pruebas del núcleo y un recorrido completo en un emulador de Android 14, a 1280x800 y 960x600.
- [x] Instalada en la tablet del Product Owner (2026-12-25). Pidió correcciones, hechas en la 0.2.

## Tablet, demo 0.2 (rama `android-tablet`)
Todo simulado. El recorrido en el emulador incluye lista de cues en vivo, revisar una canción sin que suene, exportar el registro y el rebote de las listas.
- Sin probar: el aspecto en Android 12 o anterior.
- [x] En la tablet del Product Owner: "todos los cambios bien" (2026-12-25).

## Tablet, demo 0.3 (rama `android-tablet`)
Todo simulado: 15 pruebas del núcleo y recorrido en emulador, con grabación de cues por botón y por barra espaciadora.
- [x] En la tablet del Product Owner: "todo funcionando" (2026-12-25).

## Tablet, demo 0.4.1 (rama `android-tablet`)
Todo simulado, en emulador: 16 pruebas del núcleo, el recorrido completo y las actualizaciones.
- Encuentra sola una versión nueva, no instala una descarga dañada y entrega la buena al instalador de Android. La búsqueda en GitHub también responde.
- Hasta la 0.3 cada compilación tenía una firma distinta: para pasar a la 0.4 hay que desinstalar la anterior una vez.
- La firma vive en la memoria temporal de GitHub, que la borra tras 7 días sin compilar. Falta guardarla en un lugar permanente.
- [ ] En la tablet del Product Owner: instalar, y después actualizar desde la app.

## CueLine Beta 0.7.2 (rama `renovacion-pc`)
Audio y Arena simulados, en Windows sin tarjeta de video real.
- 178 de 178 pruebas del núcleo: las 158 anteriores más grabación, cues por completar y exportar el registro.
- Se instala junto a la 0.6.1: cada una abre con lo suyo y el show publicado queda igual.
- Con mouse y teclado reales: un toque corto no lanza, sostenido sí; Esc cierra solo la ventana; la barra espaciadora marca.
- Recorrido con imágenes de todas las pantallas, con y sin efectos. El llenado sigue empezando una sola vez.
- El simulador reemplaza a una tarjeta y al cortarlo vuelve.
- Una beta instalada se actualiza desde la app, con la versión nueva en una carpeta y también por internet desde GitHub.
- Sin probar: consumo de la tarjeta de video junto a Arena, pantalla completa con varias pantallas, y rebote de listas a la vista.
- [ ] En el equipo del Product Owner.

## Primer show real con la beta (0.7.0, 2026-12-26)
SoundGrid con LV1 Classic, canal 1, 48 kHz, Arena en el mismo PC. Casi todo en BLOQUEADO y de fondo. Datos de su registro y de su reporte.
- [x] Lee SMPTE de SoundGrid al mismo tiempo que Arena: 26 tramos, 59 minutos de señal en total, el más largo de casi 6 minutos.
- [x] Reconoció todas las canciones (reporte del Product Owner).
- [ ] **27 saltos de 1 o 2 cuadros con la señal en marcha**, uno cada 2 minutos en promedio. Causa sin confirmar.
- [ ] **18 errores de red en la LV1 provenientes de este PC.** El Product Owner informa que con Arena sola no hay errores: CueLine es la principal sospechosa.
- [ ] En pausa, CueLine muestra 3 cuadros menos que Arena. En simulación CueLine se queda siempre 1 cuadro atrás; el resto no se ha explicado.
- [ ] Lanzamiento automático: estuvo en AUTOMÁTICO 7 minutos y en el registro no hay ningún lanzamiento. Las canciones no tenían cues, así que los lanzamientos con SoundGrid siguen sin probarse.
- Otros 10 saltos ocurrieron en el primer instante de una canción, antes de tener señal estable, y 2 fueron cambios de canción.

## CueLine Beta 0.7.4 (rama `renovacion-pc`)
Audio y Arena simulados.
- El registro distingue en pruebas un audio cortado que llega puntual de uno que llega tarde.
- [ ] Comparación con la LV1: 20 minutos con Arena sola, 20 con CueLine y 20 con CueLine sin efectos.

Hallazgos al revisar cómo se abre la tarjeta, sin corregir:
- NAudio 2.2.1 pide al driver ASIO todos los canales de entrada y de salida, aunque CueLine usa uno de entrada. Los de salida nunca se escriben. Confirmado en su código; falta probar si causa los errores de la LV1.
- Leer la composición de Arena detiene todo el programa unos milisegundos (hasta 21 ms en la simulación de 8 MB), también el hilo que atiende la tarjeta.
- Un corte a mitad de cuadro puede dar una hora falsa por un instante. No lanza nada: se exigen 0,3 s de horas seguidas.

## CueLine Beta 0.7.5 (rama `renovacion-pc`)
En Windows, con una tarjeta ASIO de mentira de 128 x 128 canales en bloques de 2,7 ms (`tests/AsioFalso`) y un Arena simulado de tamaño real que avisa cambios sin parar. No es SoundGrid. Unos 50 segundos por modo:

| | Modo anterior | Modo nuevo |
|---|---|---|
| Canales abiertos | 128 entradas y 128 salidas | 1 entrada y 0 salidas |
| Bloques de audio perdidos | 5, en 3 ocasiones | 0 |
| Mayor demora en contestarle a la tarjeta | 8,91 ms | 0,31 ms |
| Saltos del SMPTE | 2, de 1 y 2 cuadros | 0 |

- El modo anterior reproduce los saltos del show, y el registro los atribuye a pausas de CueLine.
- Si se cae el lector, CueLine lo abre de nuevo; si se cae CueLine, el lector se cierra.
- Horas falsas en 4.000 cortes de audio: de 912 a 12. Las que quedan son cortes que miden casi justo un cuadro.
- 190 de 190 pruebas, y actualización por internet correcta.
- [x] Con la LV1 en el modo nuevo: ver abajo. El modo anterior no se probó.

### Prueba con SoundGrid y Arena reales (Product Owner, 2026-12-26, desde las 18:00)
Datos de su registro y de su reporte. Bloques de 512 muestras a 48 kHz, 69 minutos de señal en 32 tramos.
- [x] LV1 sin errores de red (reporte). Antes de la prueba la tarjeta pasó de 64 a 4 canales, así que no se puede separar cuánto ayudó eso y cuánto la 0.7.5.
- [x] 30 lanzamientos automáticos, todos bien, y ninguna falla.
- [x] Corte, regreso y cambio de canción con el SMPTE en marcha.
- [x] La tarjeta cambió su configuración y CueLine la abrió de nuevo en menos de medio segundo.
- [x] Grabar cues con la barra espaciadora (reporte).
- [x] En pausa, 1 cuadro de diferencia con Arena; eran 3 (reporte).
- [ ] **7 saltos de 1 o 2 cuadros**, uno cada 10 minutos; en el show eran 27, uno cada 2 minutos. No afectaron ningún lanzamiento. El registro dice que el audio ya venía cortado, pero con bloques de 10,7 ms el aviso de entrega tarde empieza en 23 ms y no detecta la pérdida de un solo bloque: la causa sigue sin confirmar.
- [ ] **Cierre al terminar:** el mismo video se cerró en unas pasadas y en otras no. El registro no dice por qué cuando no lo cierra. Puede que ya no estuviera activo o que se cambiara la opción.

## CueLine Beta 0.7.6 (rama `renovacion-pc`)
Audio, tarjeta y Arena simulados. 202 de 202 pruebas en Windows.
- Con una tarjeta de mentira que pierde un bloque a propósito cada 4 segundos: 5 saltos, los 5 bien explicados y con su audio guardado.
- Se distinguen tres casos: la tarjeta no entregó un bloque, llegó con un hueco y llegó con un pedazo de menos. También con entregas irregulares de hasta 4 ms.
- El modo nuevo volvió a dar 0 saltos y 0 bloques perdidos en 45 segundos; el anterior, 4 saltos y 13 bloques.
- [ ] Con la LV1: causa de los saltos que quedan.
- El Product Owner cree que cerró a mano los videos que no aparecían cerrados, sin estar seguro. Desde esta versión lo dice el registro.

## CueLine Beta 0.7.7 (rama `renovacion-pc`)
Arena y SMPTE simulados. 236 de 236 pruebas en Windows, y 238 de 238 fuera de Windows con dos agregadas después. Ventana del editor revisada en capturas.
- Piano, normal y control: a los segundos pedidos por el SMPTE, con pausa, corte, salto, regreso, entrada a mitad y BLOQUEADO.
- Un show con el formato de la 0.7.6 abre con las mismas acciones.
- Corregido: al volver la señal después de un corte largo se podía relanzar un video que otro cue ya había reemplazado.
- [x] Con Arena real: ver abajo.

### Prueba con SoundGrid y Arena reales (Product Owner, 2026-12-27, de 00:00 a 02:00)
Datos de su registro y de su reporte. 55 minutos de SMPTE por SoundGrid en 22 tramos, el más largo de 16 minutos, y 5 minutos con el simulador.
- [x] Piano: se presiona y se suelta a su tiempo, a mano y con SMPTE, también en BLOQUEADO. Nunca hubo que limpiar la capa.
- [x] Clip normal por 6 s y opacidad con regreso suave.
- [x] Al detenerse el SMPTE, lo activo se quita a los 5 segundos.
- [x] Ningún lanzamiento falló.
- [x] Cerrar y abrir Arena, cerrar y abrir CueLine, desconectar el cable: todo volvió (reporte). El registro muestra a Arena reconectada en 8 s.
- [x] LV1 sin errores, salvo los provocados por las pruebas (reporte).
- **Saltos pequeños:** 4. Dos coinciden con la apertura de Arena. Los otros dos, aislados, sin afectar lanzamientos. En los 4 audios el hueco es silencio digital exacto, siempre en múltiplos de 32 muestras, y la tarjeta entrega de a 512: el audio ya llegaba incompleto a CueLine, desde SoundGrid o su driver.
- [ ] **2 horas seguidas** de SMPTE por SoundGrid.

## CueLine Beta 0.7.9 (rama `renovacion-pc`)
Incluye la 0.7.8, que solo se publicó unos minutos. Arena, tarjeta y SMPTE simulados. 257 de 257 pruebas.
- En Windows, con teclado y mouse de verdad: Ctrl+Z y Ctrl+Y, arrastrar un cue, cancelar con Esc, descartar, copiar entre canciones y duplicar dos acciones en otro video.
- «En vivo» muestra las canciones recién abierta la app.
- [ ] Revisión corta del Product Owner con su show.

## Show real con la Beta 0.7.7 (Product Owner, 2026-12-27, de 02:39 a 03:52)
Datos de su registro. CueLine en AUTOMÁTICO todo el tiempo, con SoundGrid y Arena reales.
- [x] 21 canciones, 20 con cues: 39 acciones automáticas enviadas sin error. Corrección: al menos 2 en modo piano probablemente no se vieron, por la falla que se describe en la 0.7.10. Ningún lanzamiento a mano desde CueLine y ningún error.
- [x] 58 minutos de SMPTE en 19 tramos, el más largo de 5,8 minutos. Cada vez que la señal volvió, fue al inicio de otra canción: no hubo cortes a mitad de canción.
- [ ] Modo piano en secuencias rápidas de medio segundo: falló, ver 0.7.10.
- [x] Cambios y escenas guardadas durante el show, sin efecto en los lanzamientos.
- Saltos pequeños: 2, sin cue cerca. Otra vez silencio digital exacto en múltiplos de 32 muestras, antes de llegar a CueLine.
- El Product Owner decidió que con esto basta para la 1.0 (D071). SoundGrid por 2 horas sin pausas queda sin probar.

## CueLine Beta 0.7.10 (rama `renovacion-pc`)
- Falla reportada por el Product Owner con la 0.7.9 y Arena real: en una capa de efectos en piano, algunos clips dejaban de lanzarse hasta activarlos a mano. En su registro aparecen como «no hubo que soltarlo, ya no estaba activo».
- Reproducida con Arena simulado: respondían 4 de 8 lanzamientos seguidos. Corregida: 8 de 8. 263 de 263 pruebas.
- [x] Con Arena real: funciona (reporte del Product Owner, 2026-12-27).

## CueLine Beta 0.7.11 (rama `renovacion-pc`)
Arena simulado. 270 de 270 pruebas. Buscar y ordenar, probados en Windows con teclado de verdad.
- [x] Versión aprobada por el Product Owner (2026-12-27).

## CueLine 1.0.0 (rama `entrega-1.0`)
La misma 0.7.11, más el traspaso del show desde la beta.
- [x] En el equipo del Product Owner: se actualizó, trajo su show y corre bien (2026-12-27).
- Sin probar: SoundGrid por 2 horas sin pausas (D071).

## CueLine 1.0.1 (rama `entrega-1.0.1`)
Solo cambia cómo se mueven las listas. Comprobado en Windows en las tres, a mitad y al final de la canción.
- [ ] Revisión del Product Owner.

## Servidor para tablets (rama `servidor`)
Tablets y Arena simuladas, en el mismo computador. 89 pruebas propias en `tests/Pruebas/PruebasServidor.cs`.
- Entrar con PIN, volver sin él, olvidar una tablet, cinco PIN equivocados y datos dañados.
- Órdenes tardías rechazadas; bloquear no espera a Arena.
- Cuatro tablets con SMPTE sonando y Arena avisando cambios: 0 cortes y 0 saltos.
- Perder una tablet no cambia el show. Puerto ocupado o red desconectada: lo dice y sigue intentando.
- En Windows: 359 de 359 pruebas. Con el programa abierto, sin `--servidor` no contesta nada; con él, se deja encontrar y saluda.
- [x] Por wifi, con la tablet real (Product Owner, 2026-12-27).
- [ ] Con SoundGrid y la LV1: que no aparezcan errores de red con una tablet conectada.

## CueLine 1.1.0 (rama `entrega-1.1`)
La 1.0.1 más el servidor y sus opciones en la pestaña App. 373 de 373 pruebas del núcleo, con Arena y tablets simuladas.
- PIN solo al pulsar «Agregar tablet», vence y sirve una vez. «Solo ver» lo impide el computador, no la tablet.
- [x] Con la tablet real por wifi: encontró sola el computador, entró, lanzó y volvió al recuperar el wifi (Product Owner, 2026-12-27).
- [ ] Con la LV1 y SoundGrid funcionando: que no aparezcan errores con la tablet conectada.
- [ ] Revisión del Product Owner.

## CueLine 1.0.2 (rama `entrega-1.0.2`)
Solo cambia la animación de entrada (D076). No toca el SMPTE, el motor ni los lanzamientos.
- [ ] Revisión del Product Owner en su equipo: nitidez, velocidad y que corra fluida.

## CueLine 1.1.1 (rama `entrega-1.1.1`)
Trae la entrada de la 1.0.2, el nivel del simulador con el volumen y activar o desactivar cues desde En vivo. Arena simulado.
- [ ] Revisión del Product Owner.
