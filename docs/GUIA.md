# Guía de uso de CueLine

Para la versión 0.6.1.

CueLine lee el SMPTE por audio y lanza en Resolume Arena lo que toca en cada momento. Arena mantiene los videos sincronizados con ese mismo SMPTE.

## Preparar el equipo

Se hace una sola vez por computador.

1. **Instala CueLine.** Descarga el archivo que termina en `Setup.exe` desde [la página de versiones](https://github.com/juanse0329/LanzadorSMPTE/releases/latest) y ábrelo.
2. **Activa el webserver de Arena.** Está en [las preferencias, pestaña Webserver](https://resolume.com/support/en/websocket-api). Anota el puerto.
3. **Conecta CueLine con Arena.** En la pestaña Arena escribe la IP y el puerto. Si están en el mismo computador, la IP es `127.0.0.1`. Pulsa **Guardar ajustes**.
4. **Elige la entrada del SMPTE.** En la pestaña Entrada escoge la tarjeta y el canal, y pulsa **Usar esta entrada**.
5. **Comprueba la señal.** Bajo el reloj debe decir «Señal estable», con los cuadros por segundo correctos.

Arena también debe recibir el SMPTE, y cada video debe tener su hora configurada en Arena. CueLine lanza los videos, pero no cambia esa hora.

## Armar el show

Una escena es un show completo. Contiene canciones, y cada canción contiene cues.

### Escenas

En el botón **Escena** se crea una vacía, se copia la actual, se cambia el nombre o se borra. También puede cambiar al deck de Arena que elijas cuando la llames.

### Canciones

1. Pulsa **+ Agregar canción**.
2. Escribe el nombre y la hora SMPTE en que empieza. La hora final es opcional.
3. Elige un color y guarda.

Si mueves el inicio de una canción, sus cues se mueven con ella. La hora SMPTE de sus videos hay que cambiarla en Arena.

### Cues

1. En la canción, pulsa **Agregar cue** y escribe a cuánto tiempo del inicio va.
2. Elige en orden: **dónde** (video, columna, capa, grupo…), **efecto u opción** y **control**.
3. Pulsa **Probar ahora** para verlo en Arena. Lo hace de verdad, así que no lo uses en pleno show.
4. Pulsa **Añadir al cue**. Un cue puede hacer varias cosas, en el orden de la lista.
5. Pulsa **Guardar cue**.

Para cambiar una acción, elígela en la lista, pulsa **Editar**, haz el cambio y pulsa **Guardar cambio**. Si eliges otro video, capa o grupo, conserva lo que hacía la acción.

Para repetir acciones en otro video, elígelas en la lista (con Ctrl o Shift, varias) y pulsa **Duplicar**. Escoges el video una sola vez y todas las copias quedan en él, con los mismos valores y tiempos.

Para llevar un cue a otras canciones, abre su menú y elige **Copiar a otra canción…**. Queda a la misma distancia del inicio.

### Buscar y ordenar canciones

- **Buscar:** con el panel a la vista, escribe parte del nombre o la hora de inicio. La lista se filtra sola. **Esc** o **Ver todas** la devuelve completa, y también se quita cuando empieza a sonar otra canción. No busca mientras escribes en un campo.
- **Ordenar:** el botón de las tres líneas, junto a «Importar…». Por hora SMPTE, orden alfabético o duración. Las canciones sin hora final quedan de últimas al ordenar por duración.
- «En vivo» y la vista acoplada siempre van por hora.

### Deshacer

**Ctrl+Z** deshace el último cambio en canciones y cues, y **Ctrl+Y** lo rehace. En el editor de un cue, deshace los cambios de su lista de acciones. No deshace lo que ya pasó en Arena y nunca lanza nada. Se olvida al cambiar de escena o cerrar CueLine.

### Grabar cues

- Arrastra el nombre de un cue en la línea para correrlo, o su marca si el nombre no se ve porque hay otro muy cerca. Con un toque abres su ajuste, cuadro a cuadro.
- **Listo** conserva lo grabado. **Descartar** deja la canción como estaba al entrar. **Esc** pregunta, si hubo cambios.

### Opciones útiles

- **Queda activa:** cuánto dura la acción. Aparece al lanzar un video o al cambiar un control.
  - **Hasta que otra la cambie:** se queda así. Un video en modo piano queda presionado hasta que entre otro en su capa o termine la canción.
  - **Durante unos segundos:** al cumplirse, un video en modo piano se suelta, uno normal se quita y un control vuelve al valor que tenía antes. Los segundos los cuenta el SMPTE desde que empieza la acción; si lanzas a mano, los cuenta el computador.
  - **Hasta el final de la canción:** lo mismo, al salir de la canción.
- **Vuelve en (segundos):** el control vuelve poco a poco. Con 0 vuelve de golpe.
- **En (segundos):** el cambio ocurre poco a poco durante ese tiempo.
- Si entras a mitad de canción, lo que dura unos segundos se activa solo por lo que le falta. Si su tiempo ya pasó, no se activa.
- En BLOQUEADO, lo que ya estaba activo termina a su tiempo.
- **Desactivar:** el cue se queda en la lista, pero no se lanza.

## Ensayar con el simulador

El simulador genera SMPTE para probar el show sin la consola.

1. En la pestaña Simulador elige a dónde enviar el sonido. «Solo dentro de la app» prueba los cues, pero Arena no recibe la hora.
2. Para que Arena también la reciba en el mismo computador, envíalo a VB-CABLE y elige ese cable como entrada SMPTE en Arena.
3. Escribe desde qué hora empezar y los cuadros por segundo, y pulsa **Reproducir**.
4. Pulsa **AUTOMÁTICO** para que los cues se lancen.
5. Al terminar pulsa **Cortar** y vuelve a elegir tu tarjeta en Entrada.

**Cuidado:** el SMPTE suena como un chillido fuerte. Confirma que ese canal no salga por los parlantes.

## Operar en vivo

CueLine siempre abre en **BLOQUEADO**. Mientras siga así, ningún cue sale solo.

### Antes de empezar

- [ ] La escena correcta está abierta y guardada
- [ ] Ninguna canción dice «por revisar»
- [ ] La pestaña Entrada muestra la tarjeta real, no el simulador
- [ ] Llega SMPTE y dice «Señal estable»
- [ ] La pestaña Arena dice que está conectado
- [ ] El botón grande está en **AUTOMÁTICO**

### Durante el show

- La canción que suena sube y se abre sola. Su cue se llena de verde.
- Si el SMPTE entra en la mitad de una canción, CueLine pone lo que debería haber en ese punto.
- Para detener los lanzamientos, pulsa **AUTOMÁTICO** y queda en **BLOQUEADO**. Al volver a activarlo, sigue desde el próximo cue.
- Para lanzar un cue a mano, pulsa **Lanzar**. Funciona aunque esté bloqueado.

### Vista acoplada

Es una ventana pequeña que sigue la esquina inferior derecha de Arena. Muestra la hora, los cues y el botón de bloqueo. Con **A−** y **A+** cambias la letra, y con **Desacoplar** la dejas donde quieras.

### Qué significa cada color

| Color | Qué indica |
| --- | --- |
| Verde | Señal estable, automático activo o cue lanzado |
| Ámbar | Bloqueado, simulador encendido, cambios sin guardar o un salto del SMPTE |
| Rojo | Falla: un cue que no encuentra su video, o Arena sin conexión |
| Reloj gris | No llega SMPTE |

## Guardar, copiar y actualizar

- **Guardar:** pulsa **Guardar** o Ctrl+S. Nada queda en la escena hasta que lo hagas. Si cierras con cambios, CueLine pregunta qué hacer.
- **Copiar a otro equipo:** usa **Exportar…** en un computador e **Importar…** en el otro. Guarda también una copia en una USB antes de cada show.
- **Actualizar:** en la pestaña App pulsa **Actualizar y reiniciar** cuando aparezca. Hazlo sin show en curso y ensaya después.

Si algo falla en vivo, sigue la [hoja de contingencia](CONTINGENCIA.md).
