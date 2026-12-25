package cueline.tablet

import android.app.Activity
import androidx.activity.compose.BackHandler
import androidx.compose.animation.core.Animatable
import androidx.compose.foundation.horizontalScroll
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
import androidx.compose.foundation.rememberScrollState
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
import kotlin.math.ceil
import kotlin.math.max

/** Pantalla completa para el show: hora, canción, cues en la línea de tiempo y bloqueo. Sin tarjetas ni simulador. */
@Composable
fun EnVivo(servidor: Servidor, sesion: Sesion, e: Estado, avance: Animatable<Float, *>, alSalir: () -> Unit) {
    val actividad = LocalContext.current as Activity
    DisposableEffect(Unit) {
        val barras = WindowCompat.getInsetsController(actividad.window, actividad.window.decorView)
        barras.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        barras.hide(WindowInsetsCompat.Type.systemBars())
        onDispose { barras.show(WindowInsetsCompat.Type.systemBars()) }
    }
    BackHandler(onBack = alSalir)
    val id by servidor.ver { it.cancion }
    val c = e.show.canciones.find { it.id == id }
    val lista = remember(e.show.canciones) { orden(e.show.canciones.filter { it.activa }) }
    val conectado = e.enlace == Enlace.Conectado

    BoxWithConstraints(Modifier.fillMaxSize().displayCutoutPadding()) {
        val bajo = maxHeight < 560.dp
        val hueco = if (bajo) 10.dp else 18.dp
        // la hora ocupa lo que quepa: once cifras de seis décimas de ancho
        val letra = min(maxWidth * .102f, maxHeight * .165f)
        Column(Modifier.fillMaxSize().padding(if (bajo) 12.dp else 28.dp, if (bajo) 10.dp else 24.dp), Arrangement.spacedBy(hueco)) {
            Row(Modifier.fillMaxWidth().height(if (bajo) 56.dp else 72.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
                if (c != null) Box(Modifier.size(46.dp).vidrioFino(color(c.color)))
                Column(Modifier.weight(1f).padding(start = 4.dp)) {
                    val pausa by servidor.ver { it.enPausa }
                    Texto(c?.nombre ?: if (pausa) "Esperando SMPTE" else "Fuera de las canciones", if (bajo) 22 else 29, FontWeight.Bold)
                    val hora by servidor.ver { it.hora }
                    val despues = if (c != null) lista.getOrNull(lista.indexOf(c) + 1) else hora?.let { h -> lista.firstOrNull { Tc.leer(it.inicio).segundos(30) > Tc.leer(h).segundos(30) } }
                    if (despues != null) Texto("Después, ${despues.nombre}", 16, color = Tono.suave)
                }
                BotonArmar(servidor, sesion, 220.dp, if (bajo) 56.dp else 72.dp, conectado)
                Boton("Salir", alto = if (bajo) 56.dp else 72.dp, alTocar = alSalir)
            }
            if (!conectado) AvisoEnlace(servidor.equipo.nombre)
            Column(Modifier.fillMaxWidth().vidrio().padding(if (bajo) 16.dp else 28.dp, if (bajo) 8.dp else 18.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    HoraSmpte(servidor, letra.value.toInt(), Modifier.weight(1f))
                    Column(horizontalAlignment = Alignment.End) {
                        Senal(servidor, e, 18)
                        e.ultimo?.takeIf { !it.bien }?.let { Texto("Falló: ${it.nombre}", 16, FontWeight.SemiBold, Tono.falla) }
                    }
                }
                AhoraYSigue(servidor, e, avance, bajo)
            }
            Box(Modifier.fillMaxWidth().weight(1f).vidrio().padding(if (bajo) 16.dp else 28.dp, if (bajo) 10.dp else 20.dp)) {
                if (c != null) LineaDeTiempo(servidor, sesion, e, c, conectado) else ListaDeCanciones(e, lista)
            }
        }
    }
}

@Composable
private fun AhoraYSigue(servidor: Servidor, e: Estado, avance: Animatable<Float, *>, bajo: Boolean) {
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
            Texto(if (f >= 60) "${f / 60}:${"%02d".format(f % 60)}" else "$f", if (bajo) 44 else 72, FontWeight.Bold, Tono.verdeClaro)
            if (f < 60) Texto(" s", 22, color = Tono.suave, modifier = Modifier.padding(bottom = if (bajo) 6.dp else 12.dp))
        }
    }
}

private class Ficha(val q: Cue, val seg: Double, val nombre: String, val carril: Int?, val x: Dp, val ancho: Dp)

@Composable
private fun LineaDeTiempo(servidor: Servidor, sesion: Sesion, e: Estado, c: Cancion, conectado: Boolean) = BoxWithConstraints(Modifier.fillMaxSize()) {
    val capas = LocalCapas.current
    val reloj = servidor.reloj.collectAsState()
    val inicio = Tc.leer(c.inicio)
    val fps by servidor.ver { it.fps }
    fun va() = reloj.value.let { r -> r.hora?.let { Tc.leer(it).segundos(r.fps) - inicio.segundos(r.fps) } ?: 0.0 }
    val cues = remember(c, fps) { c.cues.map { it to Tc.leer(it.desfase).segundos(fps) }.sortedBy { it.second } }
    val fin = (e.fines[c.id] ?: 0) - inicio.segundos(fps)
    // sin hora final, la línea llega un poco después del último cue y crece de a medio minuto si la canción sigue
    val tramo by servidor.ver { r -> r.hora?.let { ((Tc.leer(it).segundos(r.fps) - inicio.segundos(r.fps)) / 30).toInt() } ?: 0 }
    val total = max(1.0, if (!c.duracion.isNullOrBlank()) fin else kotlin.math.min(fin, max((cues.lastOrNull()?.second ?: 0.0) + 30, (tramo + 2) * 30.0)))

    val actual by servidor.ver { it.cue }
    val sigue by servidor.ver { it.siguiente?.id }
    val medidor = rememberTextMeasurer()
    val den = LocalDensity.current
    val anchoTotal = maxWidth
    val altoFicha = 46.dp
    val pie = 58.dp
    val carriles = ((maxHeight - pie - 46.dp) / (altoFicha + 4.dp)).toInt().coerceIn(1, 3)
    // cada nombre va donde quepa; primero el actual y el siguiente, para que nunca falten
    val fichas = remember(cues, total, anchoTotal, carriles, actual, sigue) {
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
    val arriba = (altoFicha + 4.dp) * ((fichas.mapNotNull { it.carril }.maxOrNull() ?: 0) + 1)
    val tonoCancion = color(c.color)
    fun tono(q: Cue, seg: Double) = when { !q.activo -> Color(0xFF3A4540); q.id == actual -> Tono.verde; q.id == sigue -> Tono.texto; q.id in e.fallas -> Color(0xFF9C4048); seg < va() -> Color(0xFF2E6B4B); else -> Color(0xFF55665D) }

    Box(Modifier.fillMaxSize().drawBehind {
        val y = arriba.toPx() + 8.dp.toPx(); val h = size.height - y - pie.toPx() - 8.dp.toPx(); val r = CornerRadius(8.dp.toPx())
        val x = (va() / total).coerceIn(0.0, 1.0).toFloat() * size.width
        drawRoundRect(Tono.hueco, Offset(0f, y), Size(size.width, h), r)
        drawRoundRect(tonoCancion.copy(alpha = .62f), Offset(0f, y), Size(x, h), r)
        fichas.forEach { f ->
            val fx = ((f.seg / total).toFloat() * size.width).coerceAtMost(size.width - 4.dp.toPx())
            val desde = f.carril?.let { ((altoFicha + 4.dp) * it + altoFicha).toPx() } ?: (y - 6.dp.toPx())
            drawRect(tono(f.q, f.seg), Offset(fx, desde), Size(4.dp.toPx(), y + h + 8.dp.toPx() - desde))
        }
        drawRoundRect(Color.White, Offset(x - 2.dp.toPx(), y - 12.dp.toPx()), Size(4.dp.toPx(), h + 24.dp.toPx()), CornerRadius(2.dp.toPx()))
        drawCircle(Color.White, 9.dp.toPx(), Offset(x, y - 10.dp.toPx()))
    })
    fichas.forEach { f ->
        if (f.carril == null) return@forEach
        val t = tono(f.q, f.seg)
        val oscura = f.q.id == actual || f.q.id == sigue
        Box(Modifier.offset(f.x, (altoFicha + 4.dp) * f.carril).size(f.ancho, altoFicha).alpha(if (f.q.activo) 1f else .6f)
            .toque("Cue ${f.nombre}") { capas.abrir { FichaCue(sesion, e, f.q, conectado) } }.vidrioFino(t), Alignment.Center) { Texto(f.nombre, 17, FontWeight.SemiBold, if (oscura && f.q.activo) Tono.tinta else Tono.texto) }
    }
    // horas bajo la línea, solo las que caben
    var libre = 0.dp
    fichas.forEach { f ->
        val x = min(anchoTotal * (f.seg / total).toFloat(), anchoTotal - 66.dp).coerceAtLeast(0.dp)
        if (x < libre) return@forEach
        libre = x + 76.dp
        Texto("+%02d:%02d".format(f.seg.toInt() / 60, f.seg.toInt() % 60), 15, FontWeight.SemiBold, Tono.suave, Modifier.offset(x, this@BoxWithConstraints.maxHeight - pie + 8.dp), mono = true)
    }
    Row(Modifier.align(Alignment.BottomStart).fillMaxWidth(), Arrangement.SpaceBetween) {
        fun t(s: Int) = "${s / 60}:${"%02d".format(s % 60)}"
        val seg = va().toInt().coerceAtLeast(0)
        Texto("Van ${t(seg)}", 16, color = Tono.suave)
        if (!c.duracion.isNullOrBlank()) Texto("Faltan ${t((fin.toInt() - seg).coerceAtLeast(0))}", 16, color = Tono.suave)
    }
}

@Composable
private fun FichaCue(sesion: Sesion, e: Estado, q: Cue, conectado: Boolean) {
    val capas = LocalCapas.current
    Titulo(q.nombre.ifEmpty { "Cue" })
    Espacio(8.dp)
    val fallas = e.fallas[q.id]
    q.targets.forEachIndexed { i, d -> val f = fallas?.getOrNull(i); Texto(d.frase() + (f?.let { ". ${it.replaceFirstChar(Char::uppercase)}" } ?: ""), 16, color = if (f != null) Tono.falla else Tono.suave, lineas = 3) }
    Espacio(20.dp)
    BotonSostenido("Mantén presionado para lanzar", Modifier.fillMaxWidth(), conectado) { capas.cerrar(); sesion.pedir(Orden.Lanzar(q.id)) }
    Espacio(10.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Boton(if (q.activo) "Desactivar" else "Activar", Modifier.weight(1f), activo = conectado) { capas.cerrar(); sesion.pedir(Orden.AlternarCue(q.id)) }
        Boton("Cerrar", Modifier.weight(1f)) { capas.cerrar() }
    }
}

/** Entre canciones se ve el orden del show. */
@Composable
private fun ListaDeCanciones(e: Estado, lista: List<Cancion>) = Column(Modifier.fillMaxSize(), Arrangement.Center) {
    Texto(e.show.escena.nombre, 16, color = Tono.suave)
    Espacio(12.dp)
    Row(Modifier.horizontalScroll(rememberScrollState()), Arrangement.spacedBy(12.dp)) {
        lista.forEach { c -> Row(Modifier.vidrioFino().padding(16.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) { Box(Modifier.size(36.dp).vidrioFino(color(c.color))); Column { Texto(c.nombre, 19, FontWeight.Bold); Texto(c.inicio, 15, FontWeight.SemiBold, Tono.suave, mono = true) } } }
    }
}
