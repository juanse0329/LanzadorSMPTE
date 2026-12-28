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

## Tablet, demo 0.4.2 (rama `android-tablet`)
Todo simulado, en emulador: 17 pruebas del núcleo y el recorrido completo.
- Un toque corto no lanza aunque la pantalla se congele segundo y medio; un cue sin acciones no se puede lanzar desde la línea.
- La firma quedó guardada, cifrada, en la publicación `tablet` (2026-12-26). Cada compilación la recupera de ahí y se detiene si no puede abrirla.
- [ ] En la tablet del Product Owner.

## Tablet, demo 0.5.0 (rama `android-tablet`)
Todo simulado, en emulador: 22 pruebas del núcleo y el recorrido completo, que ahora incluye tiempo activo, duplicar acciones a otro video, copiar a otra canción, deshacer y rehacer, arrastrar un cue, descartar una grabación, y buscar y ordenar canciones.
- El modo demo no sabe qué videos están en piano: no simula que se suelten al salir de la canción (D070).
- El comportamiento de los clips en piano y de los controles que regresan se probó con Arena real solo en el PC.
- [x] Versión aprobada por el Product Owner (2026-12-27).

## Tablet, beta 0.6.1 (rama `android-tablet`)
Por red de verdad contra el servidor de la rama `servidor`, con Arena y tarjetas simuladas (`android/pc-de-prueba`).
- 28 pruebas del núcleo: encontrarlo, PIN, volver sin PIN, lanzar, bloquear, simulador, editar sin pisar un cambio del computador, deshacer, escenas, red congelada, red cortada, servidor apagado y tablet olvidada.
- Un cue que la red retuvo no se lanza al volver.
- Recorrido en el emulador contra ese mismo servidor.
- Sin probar: wifi real, una tablet y un computador de verdad, Arena real, y encontrarlo solo desde Android (el emulador no deja preguntar a toda la red).
- [ ] En la tablet del Product Owner. Hace falta un CueLine de PC con el servidor.

## Tablet, beta 0.7.0 (rama `tablet-solo-ver`)
La 0.6.1 más el permiso «Solo ver» y el PIN a pedido, contra el servidor de la rama `entrega-1.1`. Todo simulado, igual que la 0.6.1.
- [ ] En la tablet del Product Owner, con CueLine 1.1 en el PC.

## Tablet, beta 0.7.1 (rama `tablet-0.7.1`)
- La 0.7.0, en la tablet del Product Owner por wifi: encontró sola el computador, órdenes rápidas, volvió al recuperar el wifi. La hora se detenía un poco en los cuadros: en su grabación, unas 16 horas distintas por segundo de 30.
- [ ] Revisión del Product Owner: hora pareja y botón de desactivar en En vivo.

## Tablet, beta 0.7.2 (rama `tablet-0.7.2`)
La 0.7.1 más la entrada nueva del PC. Dibujo revisado en instantes fijos en el emulador; la fluidez no se puede medir ahí.
- [ ] Revisión del Product Owner en su tablet: que corra fluida y se vea nítida.
