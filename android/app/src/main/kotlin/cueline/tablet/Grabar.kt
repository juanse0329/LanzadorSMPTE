package cueline.tablet

import androidx.activity.compose.BackHandler
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.focusable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.displayCutoutPadding
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import cueline.nucleo.Cancion
import cueline.nucleo.Cue
import cueline.nucleo.Enlace
import cueline.nucleo.Estado
import cueline.nucleo.Falla
import cueline.nucleo.Orden
import cueline.nucleo.Servidor
import cueline.nucleo.Tc
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlin.math.abs

/**
 * Modo grabación: se escucha la canción y se marca cada cue con un botón. Cada marca se guarda en la canción al
 * instante, sin acciones: no lanza nada hasta que se le pongan.
 */
@Composable
fun Grabar(servidor: Servidor, sesion: Sesion, e: Estado, c: Cancion, alSalir: () -> Unit) {
    val capas = LocalCapas.current
    PantallaCompleta()
    // la canción al entrar, y el último cambio de antes: de ahí para atrás no se deshace desde aquí
    val alEntrar = remember { c }
    val desde = remember { e.paso }
    fun igual(x: Cancion) = x.copy(cues = x.cues.sortedBy { it.id })
    val hayCambios = igual(c) != igual(alEntrar)
    fun descartar() = sesion.pedir(Orden.Restaurar(alEntrar)) { alSalir() }
    BackHandler {
        if (!hayCambios) alSalir()
        else capas.abrir(520.dp) {
            Titulo("¿Guardar lo grabado?"); Espacio(8.dp)
            Texto("Si lo descartas, «${alEntrar.nombre}» queda como estaba al entrar.", color = Tono.suave, lineas = 4); Espacio(20.dp)
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Boton("Seguir grabando", Modifier.weight(1.3f)) { capas.cerrar() }
                Boton("Descartar", Modifier.weight(1f), Estilo.Peligro) { capas.cerrar(); descartar() }
                Boton("Guardar", Modifier.weight(1f), Estilo.Lleno) { capas.cerrar(); alSalir() }
            }
        }
    }
    val conectado = e.manda
    val inicio = Tc.leer(c.inicio)
    val marcados = remember { mutableStateListOf<String>() }      // lo marcado en esta grabación, en orden
    val nuevos = marcados.filter { id -> c.cues.any { it.id == id } }      // uno puede haberse borrado o deshecho
    val fin = e.fines[c.id]
    val sin by servidor.ver { it.sinSenal }
    val dentro by remember(servidor, c.inicio, fin) {
        servidor.reloj.map { r -> !r.sinSenal && r.hora?.let { Tc.leer(it).segundos(r.fps) }?.let { it >= inicio.segundos(r.fps) && (fin == null || it < fin) } == true }.distinctUntilChanged()
    }.collectAsState(false)
    val puede = conectado && dentro

    // siempre con lo último que se sabe: el botón y el teclado guardan esta función desde antes de que llegue la señal
    val puedeYa by rememberUpdatedState(puede)
    val cancion by rememberUpdatedState(c)
    fun marcar() {
        val r = servidor.reloj.value
        val hora = r.hora
        if (!puedeYa || hora == null) return
        val desde = Tc.leer(cancion.inicio)
        val s = Tc.leer(hora).segundos(r.fps) - desde.segundos(r.fps)
        // dos toques casi juntos son uno solo
        if (cancion.cues.any { it.id in marcados && abs(Tc.leer(it.desfase).segundos(r.fps) - s) < .15 }) return
        val n = (cancion.cues.mapNotNull { Regex("""Cue (\d+)""").matchEntire(it.nombre)?.groupValues?.get(1)?.toIntOrNull() }.maxOrNull() ?: 0) + 1
        val q = Cue(nombre = "Cue $n", desfase = Tc.leer(hora).menos(desde, r.fps).toString())
        sesion.pedir(Orden.GuardarCue(cancion.id, q)) { marcados.add(q.id) }
    }
    val foco = remember { FocusRequester() }
    LaunchedEffect(capas.hay) { if (!capas.hay) foco.requestFocus() }

    // con teclado, la barra espaciadora también marca
    BoxWithConstraints(Modifier.fillMaxSize().displayCutoutPadding().onPreviewKeyEvent { t ->
        if (t.key != Key.Spacebar || capas.hay) return@onPreviewKeyEvent false
        if (t.type == KeyEventType.KeyDown && t.nativeKeyEvent.repeatCount == 0) marcar()
        true
    }.focusRequester(foco).focusable()) {
        val bajo = maxHeight < 560.dp
        val angosto = maxWidth < 1100.dp
        val hueco = if (bajo) 10.dp else 16.dp
        val alto = if (bajo) 54.dp else 72.dp
        val anchoBoton = maxWidth * .34f
        val altoLinea = maxHeight * if (bajo) .26f else .3f
        Column(Modifier.fillMaxSize().padding(if (bajo) 12.dp else 28.dp, if (bajo) 10.dp else 24.dp), Arrangement.spacedBy(hueco)) {
            Row(Modifier.fillMaxWidth().height(alto), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
                Column(Modifier.weight(1f).padding(start = 4.dp)) {
                    Texto(c.nombre, if (bajo) 22 else 29, FontWeight.Bold)
                    Texto(if (nuevos.isEmpty()) "Grabar cues" else "Grabar cues, ${cuenta(nuevos.size, "marcado", "marcados")}", 16, color = Tono.ambar)
                }
                if (e.simulador.encendido) Boton("Cortar simulador", alto = alto) { sesion.pedir(Orden.Cortar) }
                else if (sin) Boton("Reproducir con simulador", alto = alto, activo = conectado) { sesion.pedir(Orden.Reproducir(c.inicio, servidor.reloj.value.fps)) }
                if (!angosto) BotonesDeshacer(sesion, e, conectado, desde, 56.dp)
                BotonArmar(servidor, sesion, if (angosto) 150.dp else 190.dp, alto, conectado)
                Boton("Descartar", alto = alto, activo = hayCambios && conectado) { capas.preguntar("¿Descartar lo grabado?", "«${alEntrar.nombre}» queda como estaba al entrar.", "Descartar", true) { descartar() } }
                Boton("Listo", alto = alto, estilo = Estilo.Marcado, alTocar = alSalir)
            }
            if (e.enlace != Enlace.Conectado) AvisoEnlace(e, servidor.equipo.nombre)
            Row(Modifier.fillMaxWidth().vidrio().luz(color(c.color), ancho = 220.dp).padding(if (bajo) 16.dp else 28.dp, if (bajo) 4.dp else 10.dp), Arrangement.spacedBy(28.dp), Alignment.CenterVertically) {
                HoraSmpte(servidor, if (bajo) 38 else 62)
                Box(Modifier.weight(1f))
                Senal(servidor, e, 18)
            }
            Box(Modifier.fillMaxWidth().height(altoLinea).vidrio().padding(if (bajo) 16.dp else 28.dp, if (bajo) 8.dp else 16.dp)) {
                LineaDeTiempo(servidor, e, c, puede, 0f, altoLinea - 32.dp, if (conectado) { q, cuadros -> sesion.pedir(Orden.MoverCue(q.id, Tc.deCuadros(cuadros, servidor.reloj.value.fps).toString())) } else null) { q -> capas.abrir { AjustarCue(servidor, sesion, c.id, q) } }
            }
            Row(Modifier.fillMaxWidth().weight(1f), Arrangement.spacedBy(hueco)) {
                Marcados(servidor, sesion, c, nuevos, Modifier.weight(1f).fillMaxHeight())
                Column(Modifier.width(anchoBoton).fillMaxHeight(), Arrangement.spacedBy(10.dp)) {
                    BotonMarcar(puede, if (puede) "También con la barra espaciadora" else if (e.soloVer) "Esta tablet solo puede ver" else if (!conectado) "Sin conexión" else if (sin) "Esperando SMPTE" else "El reloj está fuera de esta canción", Modifier.weight(1f).fillMaxWidth()) { marcar() }
                    Boton("Deshacer la última marca", Modifier.fillMaxWidth(), activo = nuevos.isNotEmpty() && conectado) { nuevos.lastOrNull()?.let { x -> sesion.pedir(Orden.BorrarCue(x)) } }
                }
            }
        }
    }
}

/** Marca al apoyar el dedo, no al levantarlo: así la hora es la del golpe. */
@Composable
private fun BotonMarcar(activo: Boolean, detalle: String, modifier: Modifier, alMarcar: () -> Unit) {
    val destello = remember { Animatable(0f) }
    val ambito = rememberCoroutineScope()
    val tacto = LocalHapticFeedback.current
    val puede by rememberUpdatedState(activo)
    val marcar by rememberUpdatedState(alMarcar)
    fun golpe() { if (!puede) return; marcar(); tacto.performHapticFeedback(HapticFeedbackType.LongPress); ambito.launch { destello.snapTo(1f); destello.animateTo(0f, tween(380)) } }
    Column(modifier.semantics { role = Role.Button; contentDescription = "Marcar cue"; onClick { golpe(); true } }
        .pointerInput(Unit) { awaitEachGesture { awaitFirstDown().consume(); golpe() } }
        .vidrioFino(if (activo) Color(0xFFE5484D) else Color(0xFF5A2E33), Radio.panel)
        .drawBehind { drawRoundRect(Color.White.copy(alpha = .55f * destello.value), cornerRadius = CornerRadius(Radio.panel.toPx())) }, Arrangement.Center, Alignment.CenterHorizontally) {
        Texto("Marcar cue", 30, FontWeight.Bold, Color.White)
        Espacio(4.dp)
        Texto(detalle, 15, color = Color.White, modifier = Modifier.padding(horizontal = 14.dp), lineas = 2, centro = true)
    }
}

/** Los cues de la canción mientras se graba. El último marcado queda siempre a la vista. */
@Composable
private fun Marcados(servidor: Servidor, sesion: Sesion, c: Cancion, nuevos: List<String>, modifier: Modifier) = Column(modifier.vidrio().padding(horizontal = 12.dp)) {
    val capas = LocalCapas.current
    val cues = remember(c.cues) { c.cues.sortedBy { Tc.leer(it.desfase).segundos(30) } }
    val estado = rememberLazyListState()
    val ultimo = nuevos.lastOrNull()
    LaunchedEffect(ultimo, cues.size) { val i = cues.indexOfFirst { it.id == ultimo }; if (i >= 0) estado.animateScrollToItem(maxOf(0, i - 1)) }
    if (cues.isEmpty()) Texto("Dale play a la canción y toca Marcar cue en cada momento. Después tocas cada uno para ponerle nombre y acciones, o lo arrastras en la línea para correrlo.", 17, color = Tono.suave, modifier = Modifier.padding(12.dp, 18.dp), lineas = 5)
    LazyColumn(Modifier.fillMaxSize().desvanecido(12.dp).rebote(), estado, PaddingValues(vertical = 12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
        items(cues, { it.id }) { q ->
            val nuevo = q.id in nuevos
            Row(Modifier.fillMaxWidth().heightIn(min = 56.dp).toque("Ajustar ${q.nombre.ifEmpty { "Cue" }}") { capas.abrir { AjustarCue(servidor, sesion, c.id, q) } }
                .then(if (nuevo) Modifier.vidrioFino(Color(0x33E5484D)) else Modifier).padding(14.dp, 6.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
                Texto("+" + q.desfase.drop(3), 17, FontWeight.SemiBold, if (nuevo) Tono.texto else Tono.suave, Modifier.width(112.dp), mono = true)
                Column(Modifier.weight(1f)) {
                    Texto(q.nombre.ifEmpty { "Cue" }, 18, FontWeight.Bold)
                    Texto(if (q.pendiente) "Sin acciones, por completar" else cuenta(q.targets.size, "acción", "acciones"), 14, color = if (q.pendiente) Tono.ambar else Tono.suave)
                }
                Icono(Trazo.derecha, 20.dp, Tono.suave)
            }
        }
    }
}

/** Afinar una marca: nombre, hora cuadro a cuadro y acciones. */
@Composable
private fun AjustarCue(servidor: Servidor, sesion: Sesion, cancion: String, antes: Cue) {
    val capas = LocalCapas.current
    val fps = servidor.reloj.value.fps
    var nombre by remember { mutableStateOf(antes.nombre) }
    var hora by remember { mutableStateOf(antes.desfase) }
    var falla by remember { mutableStateOf("") }
    fun mover(cuadros: Int) = try { hora = Tc.deCuadros((Tc.leer(hora).cuadros(fps) + cuadros).coerceAtLeast(0), fps).toString(); falla = "" } catch (x: Falla) { falla = x.message!! }
    fun guardar(despues: (Cue) -> Unit) = try {
        val q = antes.copy(nombre = nombre.trim(), desfase = Tc.leer(hora).toString())
        sesion.pedir(Orden.GuardarCue(cancion, q, antes), { falla = it }) { capas.cerrar(); despues(q) }
    } catch (x: Falla) { falla = x.message!! }
    Titulo("Ajustar cue")
    Espacio(12.dp)
    Campo("Nombre", nombre) { nombre = it }
    Espacio(12.dp)
    Campo("Desde el inicio de la canción", hora, mono = true) { hora = it }
    Espacio(8.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        listOf("−1 s" to -fps, "−1 cuadro" to -1, "+1 cuadro" to 1, "+1 s" to fps).forEach { (t, n) -> Box(Modifier.weight(if (t.length > 5) 1.5f else 1f).height(46.dp).toque(t) { mover(n) }.vidrioFino(), Alignment.Center) { Texto(t, 14, FontWeight.SemiBold) } }
    }
    if (falla != "") { Espacio(8.dp); Texto(falla, 15, color = Tono.falla, lineas = 3) }
    Espacio(14.dp)
    Boton(if (antes.pendiente) "Ponerle acciones…" else "Cambiar acciones…", Modifier.fillMaxWidth(), Estilo.Marcado) { guardar { q -> capas.abrir(1080.dp, true) { EditorCue(servidor, sesion, cancion, q) } } }
    Espacio(10.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Boton("Borrar", Modifier.weight(1f), Estilo.Peligro) { sesion.pedir(Orden.BorrarCue(antes.id), { falla = it }) { capas.cerrar() } }
        Boton("Cancelar", Modifier.weight(1f)) { capas.cerrar() }
        Boton("Guardar", Modifier.weight(1f), Estilo.Lleno) { guardar { } }
    }
}
