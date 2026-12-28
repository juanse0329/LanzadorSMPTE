package cueline.tablet

import kotlin.math.abs
import androidx.compose.ui.unit.coerceIn
import androidx.compose.ui.geometry.Rect
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.boundsInRoot
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import kotlinx.coroutines.launch
import kotlinx.coroutines.delay
import kotlinx.coroutines.Job
import androidx.compose.ui.unit.lerp
import androidx.compose.ui.unit.Velocity
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.ui.input.nestedscroll.NestedScrollSource
import androidx.compose.ui.input.nestedscroll.NestedScrollConnection
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.runtime.setValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.layout.wrapContentSize
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.interaction.collectIsDraggedAsState
import androidx.compose.foundation.gestures.rememberDraggableState
import androidx.compose.foundation.gestures.draggable
import androidx.compose.foundation.gestures.Orientation
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.animate
import android.app.Activity
import androidx.activity.compose.BackHandler
import androidx.compose.animation.core.Animatable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.displayCutoutPadding
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.coerceAtLeast
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.min
import androidx.compose.ui.unit.sp
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import cueline.nucleo.Cancion
import cueline.nucleo.Cue
import cueline.nucleo.Enlace
import cueline.nucleo.Estado
import cueline.nucleo.Orden
import cueline.nucleo.Servidor
import cueline.nucleo.Tc
import cueline.nucleo.colorDeCuenta
import kotlin.math.ceil
import kotlin.math.max

/**
 * Pantalla completa para el show: hora, canción, cues en la línea de tiempo y bloqueo. Sin tarjetas ni simulador.
 * Al deslizar hacia arriba, el reloj y la línea se encogen y aparece la lista de cues.
 */
@Composable
fun EnVivo(servidor: Servidor, sesion: Sesion, e: Estado, avance: Animatable<Float, *>, alSalir: () -> Unit) {
    val capas = LocalCapas.current
    PantallaCompleta()
    val id by servidor.ver { it.cancion }
    val c = e.show.canciones.find { it.id == id }
    val lista = remember(e.show.canciones) { orden(e.show.canciones.filter { it.activa }) }
    val conectado = e.manda

    // 0 = línea de tiempo grande; 1 = encogida, con la lista de cues
    var pliegue by remember { mutableFloatStateOf(0f) }
    val ambito = rememberCoroutineScope()
    val tarea = remember { arrayOfNulls<Job>(1) }
    fun plegar(meta: Float) { tarea[0]?.cancel(); tarea[0] = ambito.launch { animate(pliegue, meta, animationSpec = spring(.9f, 300f)) { v, _ -> pliegue = v.coerceIn(0f, 1f) } } }
    BackHandler(onBack = alSalir)

    BoxWithConstraints(Modifier.fillMaxSize().displayCutoutPadding()) {
        val bajo = maxHeight < 560.dp
        val hueco = if (bajo) 10.dp else 18.dp
        val escalaLetra = LocalDensity.current.fontScale
        // la hora ocupa lo que quepa: once cifras de seis décimas de ancho
        val letra = min(maxWidth * .102f, maxHeight * .165f)
        val altoBarra = if (bajo) 56.dp else 72.dp
        val anchoArmar = if (maxWidth < 1100.dp) 190.dp else 220.dp
        Column(Modifier.fillMaxSize().padding(if (bajo) 12.dp else 28.dp, if (bajo) 10.dp else 24.dp), Arrangement.spacedBy(hueco)) {
            Row(Modifier.fillMaxWidth().height(altoBarra), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
                if (c != null) MarcaCancion(color(c.color), if (bajo) 40.dp else 54.dp, Modifier.padding(start = 4.dp, end = 4.dp))
                Column(Modifier.weight(1f).padding(start = if (c == null) 4.dp else 0.dp)) {
                    val pausa by servidor.ver { it.enPausa }
                    Texto(c?.nombre ?: if (pausa) "Esperando SMPTE" else "Fuera de las canciones", if (bajo) 22 else 29, FontWeight.Bold)
                    val hora by servidor.ver { it.hora }
                    val despues = if (c != null) lista.getOrNull(lista.indexOf(c) + 1) else hora?.let { h -> lista.firstOrNull { Tc.leer(it.inicio).segundos(30) > Tc.leer(h).segundos(30) } }
                    if (despues != null) Texto("Después, ${despues.nombre}", 16, color = Tono.suave)
                }
                if (c != null) Boton(if (pliegue < .5f) "Ver cues" else "Ver línea", alto = altoBarra) { plegar(if (pliegue < .5f) 1f else 0f) }
                BotonArmar(servidor, sesion, anchoArmar, altoBarra, conectado)
                Boton("Salir", alto = altoBarra, alTocar = alSalir)
            }
            if (e.enlace != Enlace.Conectado) AvisoEnlace(e, servidor.equipo.nombre)
            BoxWithConstraints(Modifier.fillMaxWidth().weight(1f)) {
                val f = if (c == null) 0f else pliegue
                val relojLleno = min(maxHeight * .62f, letra * 1.32f + if (bajo) 32.dp + 52.dp * escalaLetra else 54.dp + 88.dp * escalaLetra)
                val relojChico = if (bajo) 60.dp else 84.dp
                val lineaChica = if (bajo) 60.dp else 92.dp
                val altoReloj = lerp(relojLleno, relojChico, f)
                val altoLista = (maxHeight - relojChico - lineaChica - hueco * 2).coerceAtLeast(0.dp)
                val yLista = maxHeight + hueco - (altoLista + hueco) * f
                val yLinea = altoReloj + hueco

                val largo = with(LocalDensity.current) { (maxHeight * .5f).toPx() }
                val hayCancion = c != null
                fun mover(dy: Float): Float { tarea[0]?.cancel(); val antes = pliegue; pliegue = (antes - dy / largo).coerceIn(0f, 1f); return (antes - pliegue) * largo }
                fun asentar(v: Float) = plegar(if (v < -400) 1f else if (v > 400) 0f else if (pliegue > .5f) 1f else 0f)
                val union = remember(largo, hayCancion) {
                    object : NestedScrollConnection {
                        override fun onPreScroll(available: Offset, source: NestedScrollSource) = if (hayCancion && source == NestedScrollSource.UserInput && available.y < 0 && pliegue < 1f) Offset(0f, mover(available.y)) else Offset.Zero
                        override fun onPostScroll(consumed: Offset, available: Offset, source: NestedScrollSource) = if (hayCancion && source == NestedScrollSource.UserInput && available.y > 0) Offset(0f, mover(available.y)) else Offset.Zero
                        override suspend fun onPreFling(available: Velocity): Velocity { if (!hayCancion || pliegue == 0f || pliegue == 1f) return Velocity.Zero; asentar(available.y); return available }
                    }
                }
                Box(Modifier.fillMaxSize().nestedScroll(union).draggable(rememberDraggableState { mover(it) }, Orientation.Vertical, enabled = hayCancion, onDragStopped = { asentar(it) })) {
                    RelojVivo(servidor, e, avance, bajo, letra, f, c?.let { color(it.color) }, c?.let { color(colorDeCuenta(it.color)) } ?: Tono.verdeClaro, Modifier.fillMaxWidth().height(altoReloj))
                    Box(Modifier.offset(y = yLinea).fillMaxWidth().height((yLista - hueco - yLinea).coerceAtLeast(0.dp)).vidrio().padding(if (bajo) 16.dp else 28.dp, lerp(if (bajo) 10.dp else 20.dp, 10.dp, f))) {
                        if (c != null) LineaDeTiempo(servidor, e, c, true, f, this@BoxWithConstraints.maxHeight - relojLleno - hueco - 40.dp) { q -> capas.abrir { FichaCue(sesion, e, q, conectado) } }
                        else ListaDeCanciones(e, lista, if (bajo) 10.dp else 20.dp) { x -> capas.abrir(680.dp, suelta = true) { CuesDeCancion(servidor, sesion, e, x) } }
                    }
                    if (c != null && f > .02f) ListaDeCues(servidor, sesion, e, c, avance, conectado, Modifier.offset(y = yLista).fillMaxWidth().height(altoLista).alpha(f))
                }
            }
        }
    }
}

/** El reloj es uno solo y se encoge; lo demás cambia de lugar con un fundido. */
@Composable
private fun RelojVivo(servidor: Servidor, e: Estado, avance: Animatable<Float, *>, bajo: Boolean, letra: Dp, f: Float, tono: Color?, cuenta: Color, modifier: Modifier) = Box(modifier.vidrio().then(if (tono != null) Modifier.luz(tono, ancho = 360.dp) else Modifier)) {
    val lado = if (bajo) 16.dp else 28.dp
    val chica = if (bajo) 30.dp else 44.dp
    val den = LocalDensity.current
    val altoChico = if (bajo) 60.dp else 84.dp
    val y = lerp(if (bajo) 6.dp else 14.dp, (altoChico - chica * 1.32f) / 2, f)
    HoraSmpte(servidor, (letra.value / den.fontScale).toInt(), Modifier.wrapContentSize(Alignment.TopStart, unbounded = true).offset { IntOffset(lado.roundToPx(), y.roundToPx()) }
        .graphicsLayer { val s = 1f + (chica / letra - 1f) * f; scaleX = s; scaleY = s; transformOrigin = TransformOrigin(0f, 0f) })
    val grande = (1f - f * 2.4f).coerceIn(0f, 1f)
    val compacta = ((f - .55f) * 2.3f).coerceIn(0f, 1f)
    if (grande > 0f) {
        Column(Modifier.align(Alignment.TopEnd).padding(top = letra * .5f, end = lado).alpha(grande), horizontalAlignment = Alignment.End) {
            Senal(servidor, e, 18)
            e.ultimo?.takeIf { !it.bien }?.let { Texto("Falló: ${it.nombre}", 16, FontWeight.SemiBold, Tono.falla) }
        }
        Box(Modifier.align(Alignment.BottomStart).padding(lado, if (bajo) 8.dp else 18.dp).alpha(grande)) { AhoraYSigue(servidor, e, avance, bajo, cuenta) }
    }
    if (compacta > 0f) Row(Modifier.align(Alignment.CenterEnd).padding(start = lado + chica * 7.3f, end = lado).fillMaxWidth().alpha(compacta), Arrangement.spacedBy(20.dp), Alignment.CenterVertically) {
        val cueId by servidor.ver { it.cue }
        val sigueId by servidor.ver { it.siguiente?.id }
        val cuentaAtras by servidor.ver { r -> r.siguiente?.let { falta(it.falta) } }
        val sin by servidor.ver { it.sinSenal }
        @Composable fun Lado(t: String, id: String?) = Column(Modifier.weight(1f)) { Texto(t, 14, color = Tono.suave); Texto(id?.let(e.show::cue)?.let { it.nombre.ifEmpty { "Cue" } } ?: "Nada", if (bajo) 18 else 22, FontWeight.Bold) }
        if (sin) Box(Modifier.weight(1f)) { Senal(servidor, e, 17) }
        else { Lado("Ahora", cueId); Lado("Sigue", sigueId); Texto(cuentaAtras ?: "", if (bajo) 22 else 30, FontWeight.Bold, cuenta) }
    }
}

/** Los cues de la canción. Sigue sola al actual, salvo que se esté moviendo a mano. */
@Composable
private fun ListaDeCues(servidor: Servidor, sesion: Sesion, e: Estado, c: Cancion, avance: Animatable<Float, *>, conectado: Boolean, modifier: Modifier) {
    val actual by servidor.ver { it.cue }
    val bloqueado by servidor.ver { it.cueBloqueado }
    val estado = rememberLazyListState()
    val arrastrando by estado.interactionSource.collectIsDraggedAsState()
    var aMano by remember { mutableStateOf(false) }
    val cues = remember(c.cues) { c.cues.sortedBy { Tc.leer(it.desfase).segundos(30) } }
    LaunchedEffect(actual, arrastrando) {
        if (arrastrando) { aMano = true; return@LaunchedEffect }
        if (aMano) { delay(5000); aMano = false }
        val i = cues.indexOfFirst { it.id == actual }
        // el que suena queda arriba, para ver los que siguen
        if (i >= 0) estado.animateScrollToItem(i)
    }
    Column(modifier.vidrio().padding(start = 12.dp, end = 12.dp, top = 10.dp)) {
        if (cues.isEmpty()) Texto("Esta canción no tiene cues.", 17, color = Tono.suave, modifier = Modifier.padding(12.dp))
        else Texto("Mantén presionado Lanzar para hacerlo a mano", 14, color = Tono.suave, modifier = Modifier.padding(12.dp, 2.dp))
        // con espacio al final, los últimos también alcanzan a subir
        BoxWithConstraints {
            LazyColumn(Modifier.fillMaxSize().desvanecido(8.dp, 12.dp), estado, PaddingValues(top = 8.dp, bottom = if (actual == null) 12.dp else maxOf(12.dp, maxHeight - 80.dp)), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                items(cues, { it.id }) { q -> RenglonCue(sesion, e, q, q.id == actual, bloqueado, avance, conectado) }
            }
        }
    }
}

@Composable
private fun RenglonCue(sesion: Sesion, e: Estado, q: Cue, es: Boolean, bloqueado: Boolean, avance: Animatable<Float, *>?, conectado: Boolean) {
    val nombre = q.nombre.ifEmpty { "Cue" }
    Row(Modifier.fillMaxWidth().heightIn(min = 64.dp).then(if (avance != null) Modifier.llenado(es, if (bloqueado) Tono.ambar else Tono.verde, avance) else Modifier).padding(14.dp, 7.dp, 8.dp, 7.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
        val a = Modifier.alpha(if (q.activo) 1f else .5f)
        Texto("+" + q.desfase.drop(3), 17, FontWeight.SemiBold, if (es) Tono.texto else Tono.suave, a.width(112.dp), mono = true)
        Column(a.weight(1f)) { Texto(if (q.activo) nombre else "$nombre (desactivado)", 20, FontWeight.Bold); Acciones(e, q, if (es) Color(0xFFD9EEE2) else Tono.suave, 15) }
        Boton(if (q.activo) "Desactivar" else "Activar", Modifier.width(124.dp).semantics { contentDescription = (if (q.activo) "Desactivar " else "Activar ") + nombre }, activo = conectado, alto = 50.dp) { sesion.pedir(Orden.AlternarCue(q.id)) }
        BotonSostenido("Lanzar", Modifier.width(120.dp), conectado && !q.pendiente, 50.dp, "Mantener para lanzar $nombre") { sesion.pedir(Orden.Lanzar(q.id)) }
    }
}

/** Los cues de una canción que no está sonando. Si empieza a sonar algo, la ventana se cierra sola: manda el show. */
@Composable
private fun CuesDeCancion(servidor: Servidor, sesion: Sesion, antes: Estado, elegida: Cancion) {
    val capas = LocalCapas.current
    val suena by servidor.ver { it.cancion != null }
    LaunchedEffect(suena) { if (suena) capas.cerrar() }
    val e by servidor.estado.collectAsState(antes)
    val c = e.show.canciones.find { it.id == elegida.id } ?: elegida
    val cues = c.cues.sortedBy { Tc.leer(it.desfase).segundos(30) }
    val alto = LocalConfiguration.current.screenHeightDp.dp * .6f
    Titulo(c.nombre)
    Espacio(4.dp)
    Texto("No está sonando. Empieza en ${c.inicio}", 15, color = Tono.ambar)
    if (cues.isEmpty()) Texto("Esta canción no tiene cues.", 17, color = Tono.suave, modifier = Modifier.padding(vertical = 16.dp))
    else {
        Texto("Mantén presionado Lanzar para hacerlo a mano", 14, color = Tono.suave)
        LazyColumn(Modifier.heightIn(max = alto).fillMaxWidth().desvanecido(12.dp).rebote(), contentPadding = PaddingValues(vertical = 12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            items(cues, { it.id }) { q -> RenglonCue(sesion, e, q, false, false, null, e.manda) }
        }
    }
    Boton("Cerrar", Modifier.fillMaxWidth()) { capas.cerrar() }
}

/** Esconde las barras de Android mientras esta pantalla está abierta. */
@Composable
fun PantallaCompleta() {
    val actividad = LocalContext.current as Activity
    DisposableEffect(Unit) {
        val barras = WindowCompat.getInsetsController(actividad.window, actividad.window.decorView)
        barras.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        barras.hide(WindowInsetsCompat.Type.systemBars())
        onDispose { barras.show(WindowInsetsCompat.Type.systemBars()) }
    }
}

@Composable
private fun AhoraYSigue(servidor: Servidor, e: Estado, avance: Animatable<Float, *>, bajo: Boolean, cuenta: Color) {
    val cueId by servidor.ver { it.cue }
    val bloqueado by servidor.ver { it.cueBloqueado }
    val sigueId by servidor.ver { it.siguiente?.id }
    val falta by servidor.ver { r -> r.siguiente?.let { ceil(it.falta).toInt() } }
    val grande = if (bajo) 24 else 34
    Row(horizontalArrangement = Arrangement.spacedBy(28.dp), verticalAlignment = Alignment.Top) {
        @Composable fun Lado(titulo: String, q: Cue?, m: Modifier) = Column(m) {
            Texto(titulo, 16, color = Tono.suave)
            Texto(q?.let { it.nombre.ifEmpty { "Cue" } } ?: "Nada", grande, FontWeight.Bold, if (q == null) Tono.suave else Tono.texto)
            if (!bajo) Texto(q?.targets?.joinToString(", ") { it.frase() } ?: "", 16, color = Tono.suave)
        }
        val q = cueId?.let(e.show::cue)
        Column(Modifier.weight(1f)) {
            Lado(if (q != null && bloqueado) "Ahora, no se lanzó: estaba bloqueado" else "Ahora", q, Modifier.fillMaxWidth())
            Espacio(8.dp)
            Barra({ if (q == null) 0f else avance.value }, if (bloqueado) Tono.ambar else Tono.verde, 8.dp)
        }
        Lado("Sigue", sigueId?.let(e.show::cue), Modifier.weight(1f))
        Row(Modifier.width(if (bajo) 110.dp else 170.dp), Arrangement.End, Alignment.Bottom) {
            val f = falta ?: return@Row
            Texto(if (f >= 60) "${f / 60}:${"%02d".format(f % 60)}" else "$f", if (bajo) 44 else 72, FontWeight.Bold, cuenta)
            if (f < 60) Texto(" s", 22, color = Tono.suave, modifier = Modifier.padding(bottom = if (bajo) 6.dp else 12.dp))
        }
    }
}

/** El cue que se está corriendo con el dedo y hasta dónde va, en segundos desde el inicio. */
private class Arrastre(val cue: String, val total: Double, val seg: Double)
private class Linea(val fichas: List<Ficha>, val total: Double, val fps: Int, val tope: Double)
private class Ficha(val q: Cue, val seg: Double, val nombre: String, val carril: Int?, val x: Dp, val ancho: Dp)

/** viva: la canción suena y se ve por dónde va. f: cuánto está encogida. lleno: su alto cuando no lo está. */
@Composable
fun LineaDeTiempo(servidor: Servidor, e: Estado, c: Cancion, viva: Boolean, f: Float, lleno: Dp, alMover: ((Cue, Long) -> Unit)? = null, alTocar: (Cue) -> Unit) = BoxWithConstraints(Modifier.fillMaxSize()) {
    val reloj = servidor.reloj.collectAsState()
    val inicio = Tc.leer(c.inicio)
    val fps by servidor.ver { it.fps }
    fun va() = if (!viva) -1.0 else reloj.value.let { r -> r.hora?.let { Tc.leer(it).segundos(r.fps) - inicio.segundos(r.fps) } ?: 0.0 }
    val cues = remember(c, fps) { c.cues.map { it to Tc.leer(it.desfase).segundos(fps) }.sortedBy { it.second } }
    val fin = (e.fines[c.id] ?: 0) - inicio.segundos(fps)
    // sin hora final, la línea llega un poco después del último cue y crece de a medio minuto si la canción sigue
    val tramoReloj by servidor.ver { r -> r.hora?.let { ((Tc.leer(it).segundos(r.fps) - inicio.segundos(r.fps)) / 30).toInt() } ?: 0 }
    val tramo = if (viva) tramoReloj else 0
    var mueve by remember { mutableStateOf<Arrastre?>(null) }
    // mientras se arrastra, la escala no cambia
    val total = mueve?.total ?: max(1.0, if (!c.duracion.isNullOrBlank()) fin else kotlin.math.min(fin, max((cues.lastOrNull()?.second ?: 0.0) + 30, (tramo + 2) * 30.0)))

    val cueActual by servidor.ver { it.cue }
    val cueSigue by servidor.ver { it.siguiente?.id }
    val actual = if (viva) cueActual else null
    val sigue = if (viva) cueSigue else null
    val medidor = rememberTextMeasurer()
    val den = LocalDensity.current
    val anchoTotal = maxWidth
    val altoFicha = 46.dp
    val pie = lerp(58.dp, 26.dp, f)
    val nombres = (1f - f * 2.2f).coerceIn(0f, 1f)
    val carriles = ((lleno - 58.dp - 46.dp) / (altoFicha + 4.dp)).toInt().coerceIn(1, 3)
    // cada nombre va donde quepa; primero el actual y el siguiente, para que nunca falten
    val quietas = remember(cues, total, anchoTotal, carriles, actual, sigue) {
        val ocupado = List(carriles) { ArrayList<Pair<Dp, Dp>>() }
        cues.sortedBy { (q, _) -> if (q.id == actual) 0 else if (q.id == sigue) 1 else 2 }.map { (q, seg) ->
            val nombre = q.nombre.ifEmpty { "Cue" }
            val w = with(den) { medidor.measure(nombre, TextStyle(fontSize = 17.sp, fontWeight = FontWeight.SemiBold, fontFamily = Letra)).size.width.toDp() } + 30.dp
            val x = min(anchoTotal * (seg / total).toFloat(), anchoTotal - w).coerceAtLeast(0.dp)
            val carril = (0 until carriles).firstOrNull { k -> ocupado[k].none { (a, b) -> x < b + 6.dp && a < x + w + 6.dp } }
            carril?.let { ocupado[it].add(x to x + w) }
            Ficha(q, seg, nombre, carril, x, w)
        }.sortedBy { it.seg }
    }
    // el que se arrastra va encima de los demás
    val fichas = mueve?.let { m -> quietas.find { it.q.id == m.cue }?.let { k ->
        (quietas - k) + Ficha(k.q, m.seg, k.nombre, k.carril, (k.x + anchoTotal * ((m.seg - k.seg) / total).toFloat()).coerceIn(0.dp, (anchoTotal - k.ancho).coerceAtLeast(0.dp)), k.ancho)
    } } ?: quietas
    val arriba = (altoFicha + 4.dp) * ((fichas.mapNotNull { it.carril }.maxOrNull() ?: 0) + 1) * (1f - f)
    val tonoCancion = color(c.color)
    fun tono(q: Cue, seg: Double) = when { !q.activo -> Color(0xFF3A4540); q.pendiente -> Color(0xFF8A6A2C); q.id == actual -> Tono.verde; q.id == sigue -> Tono.texto; q.id in e.fallas -> Color(0xFF9C4048); seg < va() -> Color(0xFF2E6B4B); else -> Color(0xFF55665D) }

    // al grabar, los cues se corren arrastrando su nombre, o su marca si el nombre no cabe. Un toque abre su ajuste
    val sabe by rememberUpdatedState(Linea(quietas, total, fps, if (fin > 0) fin - 1.0 / fps else total))
    val mover by rememberUpdatedState(alMover)
    val tocar by rememberUpdatedState(alTocar)
    val capas = LocalCapas.current
    val sitio = remember { arrayOfNulls<LayoutCoordinates>(1) }
    val arrastra = if (alMover == null) Modifier else Modifier.onGloballyPositioned { sitio[0] = it }.pointerInput(Unit) {
        val paso = (altoFicha + 4.dp).toPx()
        awaitEachGesture {
            val dedo = awaitFirstDown()
            val p = dedo.position
            val k = sabe.fichas.lastOrNull { it.carril != null && Rect(Offset(it.x.toPx(), paso * it.carril), Size(it.ancho.toPx(), altoFicha.toPx())).contains(p) }
                ?: sabe.fichas.filter { abs(it.seg / sabe.total * size.width - p.x) < 22.dp.toPx() && p.y > paso }.minByOrNull { abs(it.seg / sabe.total * size.width - p.x) } ?: return@awaitEachGesture
            dedo.consume()
            var fuera = false
            try {
                while (true) {
                    val ev = awaitPointerEvent()
                    val x = ev.changes.firstOrNull { it.id == dedo.id } ?: break
                    val corrido = x.position.x - p.x
                    if (!fuera && abs(corrido) > viewConfiguration.touchSlop) fuera = true
                    if (fuera) mueve = Arrastre(k.q.id, sabe.total, (k.seg + corrido / size.width * sabe.total).coerceIn(0.0, max(0.0, sabe.tope)))
                    val perdido = x.isConsumed
                    x.consume()
                    if (perdido) break
                    if (x.pressed) continue
                    val hasta = mueve
                    if (hasta != null) mover?.invoke(k.q, Math.round(hasta.seg * sabe.fps))
                    else if ((x.position - p).getDistance() < 24.dp.toPx()) {
                        sitio[0]?.takeIf { it.isAttached }?.boundsInRoot()?.let { b -> capas.origen = Rect(b.left + k.x.toPx(), b.top + paso * (k.carril ?: 0), b.left + (k.x + k.ancho).toPx(), b.top + paso * (k.carril ?: 0) + altoFicha.toPx()) }
                        tocar(k.q)
                    }
                    break
                }
            } finally { mueve = null }
        }
    }

    Box(arrastra.fillMaxSize().drawBehind {
        val y = arriba.toPx() + 8.dp.toPx(); val h = size.height - y - pie.toPx() - 8.dp.toPx(); val r = CornerRadius(8.dp.toPx())
        val x = (va() / total).coerceIn(0.0, 1.0).toFloat() * size.width
        drawRoundRect(Tono.hueco, Offset(0f, y), Size(size.width, h), r)
        drawRoundRect(tonoCancion.copy(alpha = .62f), Offset(0f, y), Size(x, h), r)
        fichas.forEach { f ->
            val fx = ((f.seg / total).toFloat() * size.width).coerceAtMost(size.width - 4.dp.toPx())
            val desde = if (nombres > .3f && f.carril != null) ((altoFicha + 4.dp) * f.carril + altoFicha).toPx().coerceAtMost(y - 6.dp.toPx()) else y - 6.dp.toPx()
            drawRect(tono(f.q, f.seg), Offset(fx, desde), Size(4.dp.toPx(), y + h + 8.dp.toPx() - desde))
        }
        if (!viva) return@drawBehind
        drawRoundRect(Color.White, Offset(x - 2.dp.toPx(), y - 12.dp.toPx()), Size(4.dp.toPx(), h + 24.dp.toPx()), CornerRadius(2.dp.toPx()))
        drawCircle(Color.White, 9.dp.toPx(), Offset(x, y - 10.dp.toPx()))
    })
    if (nombres > 0f) fichas.forEach { f ->
        if (f.carril == null) return@forEach
        val t = tono(f.q, f.seg)
        val oscura = f.q.id == actual || f.q.id == sigue
        Box(Modifier.offset(f.x, (altoFicha + 4.dp) * f.carril).size(f.ancho, altoFicha).alpha(nombres * if (f.q.activo) 1f else .6f)
            .then(if (alMover == null) Modifier.toque("Cue ${f.nombre}") { alTocar(f.q) } else Modifier.semantics { contentDescription = "Cue ${f.nombre}" }).vidrioFino(t), Alignment.Center) { Texto(f.nombre, 17, FontWeight.SemiBold, if (oscura && f.q.activo) Tono.tinta else Tono.texto) }
    }
    mueve?.let { m ->
        val oculto = quietas.find { it.q.id == m.cue }?.takeIf { it.carril == null }?.nombre?.plus("  ") ?: ""
        Box(Modifier.offset((anchoTotal * (m.seg / total).toFloat() - 90.dp).coerceIn(0.dp, (anchoTotal - 180.dp).coerceAtLeast(0.dp)), arriba + 14.dp).drawBehind { drawRoundRect(Color.White, cornerRadius = CornerRadius(8.dp.toPx())) }.padding(12.dp, 5.dp)) {
            Texto(oculto + "+" + Tc.deCuadros(Math.round(m.seg * fps), fps), 19, FontWeight.Bold, Tono.tinta, mono = true)
        }
    }
    // horas bajo la línea, solo las que caben
    var libre = 0.dp
    if (nombres > 0f) fichas.forEach { f ->
        val x = min(anchoTotal * (f.seg / total).toFloat(), anchoTotal - 66.dp).coerceAtLeast(0.dp)
        if (x < libre) return@forEach
        libre = x + 76.dp
        Texto("+%02d:%02d".format(f.seg.toInt() / 60, f.seg.toInt() % 60), 15, FontWeight.SemiBold, Tono.suave, Modifier.offset(x, this@BoxWithConstraints.maxHeight - pie + 8.dp).alpha(nombres), mono = true)
    }
    Row(Modifier.align(Alignment.BottomStart).fillMaxWidth(), Arrangement.SpaceBetween) {
        fun t(s: Int) = "${s / 60}:${"%02d".format(s % 60)}"
        val seg = va().toInt().coerceAtLeast(0)
        Texto(if (viva) "Van ${t(seg)}" else cuenta(c.cues.size, "cue", "cues"), 16, color = Tono.suave)
        if (!c.duracion.isNullOrBlank()) Texto(if (viva) "Faltan ${t((fin.toInt() - seg).coerceAtLeast(0))}" else "Dura ${t(fin.toInt())}", 16, color = Tono.suave)
    }
}

@Composable
private fun FichaCue(sesion: Sesion, e: Estado, q: Cue, conectado: Boolean) {
    val capas = LocalCapas.current
    Titulo(q.nombre.ifEmpty { "Cue" })
    Espacio(8.dp)
    val fallas = e.fallas[q.id]
    if (q.pendiente) Texto("Sin acciones, por completar", 16, color = Tono.ambar)
    q.targets.forEachIndexed { i, d -> val f = fallas?.getOrNull(i); Texto(d.frase() + (f?.let { ". ${it.replaceFirstChar(Char::uppercase)}" } ?: ""), 16, color = if (f != null) Tono.falla else Tono.suave, lineas = 3) }
    Espacio(20.dp)
    BotonSostenido("Mantén presionado para lanzar", Modifier.fillMaxWidth(), conectado && !q.pendiente) { capas.cerrar(); sesion.pedir(Orden.Lanzar(q.id)) }
    Espacio(10.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Boton(if (q.activo) "Desactivar" else "Activar", Modifier.weight(1f), activo = conectado) { capas.cerrar(); sesion.pedir(Orden.AlternarCue(q.id)) }
        Boton("Cerrar", Modifier.weight(1f)) { capas.cerrar() }
    }
}

/** Sin nada sonando se ve el orden del show. Al tocar una canción se revisan sus cues. */
@Composable
private fun ListaDeCanciones(e: Estado, lista: List<Cancion>, margen: Dp, alElegir: (Cancion) -> Unit) = Column(Modifier.fillMaxSize()) {
    Texto(if (lista.isEmpty()) "Esta escena no tiene canciones activas." else "${e.show.escena.nombre}. Toca una canción para ver sus cues", 16, color = Tono.suave)
    val estado = rememberLazyGridState()
    LazyVerticalGrid(GridCells.Adaptive(270.dp), Modifier.hastaElBorde(margen).fillMaxSize().desvanecido(12.dp, margen).rebote(), estado, PaddingValues(top = 12.dp, bottom = margen), horizontalArrangement = Arrangement.spacedBy(12.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        items(lista, { it.id }) { c ->
            Row(Modifier.fillMaxWidth().toque("Ver cues de ${c.nombre}") { alElegir(c) }.vidrioFino().luz(color(c.color), Radio.boton, 110.dp).padding(22.dp, 16.dp, 18.dp, 16.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Texto(c.nombre, 20, FontWeight.Bold)
                    Texto(c.inicio, 15, FontWeight.SemiBold, Tono.suave, mono = true)
                    val malos = c.cues.count { it.id in e.fallas }
                    val faltan = c.cues.count { it.pendiente }
                    Texto(cuenta(c.cues.size, "cue", "cues") + (if (malos > 0) ", $malos por revisar" else "") + if (faltan > 0) ", $faltan por completar" else "", 15,
                        color = if (malos > 0) Tono.falla else if (faltan > 0) Tono.ambar else Tono.suave, lineas = 2)
                }
                Icono(Trazo.derecha, 22.dp, Tono.verde)
            }
        }
    }
}
