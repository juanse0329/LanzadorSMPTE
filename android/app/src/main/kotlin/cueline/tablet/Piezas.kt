package cueline.tablet

import android.os.Handler
import android.os.Looper
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.waitForUpOrCancellation
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlin.coroutines.resume
import androidx.compose.ui.input.key.type
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.isShiftPressed
import androidx.compose.ui.input.key.isCtrlPressed
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.KeyEvent
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.runtime.SideEffect
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.boundsInRoot
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.ui.geometry.Rect
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import cueline.nucleo.Estado
import cueline.nucleo.Orden
import cueline.nucleo.Respuesta
import cueline.nucleo.Servidor
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch

// ---------- capas: todo lo que se abre encima ----------
/** Una ventana emergente. Sale del botón que se tocó y, al cerrar, vuelve a él. */
class Capa(val ancho: Dp, val grande: Boolean, val suelta: Boolean, val origen: Rect?, val contenido: @Composable ColumnScope.() -> Unit) { var abierta by mutableStateOf(true) }
class Capas {
    val pila = mutableStateListOf<Capa>()
    /** Dónde está lo último que se tocó. */
    var origen: Rect? = null
    val hay: Boolean get() = pila.any { it.abierta }
    /** grande: ocupa el centro de la pantalla. suelta: se cierra tocando fuera. */
    fun abrir(ancho: Dp = 440.dp, grande: Boolean = false, suelta: Boolean = false, contenido: @Composable ColumnScope.() -> Unit) { pila.add(Capa(ancho, grande, suelta, origen, contenido)) }
    /** Empieza a cerrar la de encima. Se quita sola cuando termina su animación. */
    fun cerrar() { pila.lastOrNull { it.abierta }?.abierta = false }
}
val LocalCapas = staticCompositionLocalOf<Capas> { error("sin capas") }

fun Capas.preguntar(pregunta: String, detalle: String, si: String, peligro: Boolean = false, hacer: () -> Unit) = abrir {
    Titulo(pregunta); Espacio(8.dp); Texto(detalle, color = Tono.suave, lineas = 8); Espacio(20.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Boton("Cancelar", Modifier.weight(1f)) { cerrar() }
        Boton(si, Modifier.weight(1f), if (peligro) Estilo.Peligro else Estilo.Lleno) { cerrar(); hacer() }
    }
}

fun Capas.decir(titulo: String, detalle: String) = abrir {
    Titulo(titulo); Espacio(8.dp); Texto(detalle, color = Tono.suave, lineas = 10); Espacio(20.dp)
    Boton("Entendido", Modifier.fillMaxWidth(), Estilo.Lleno) { cerrar() }
}

class Opcion(val texto: String, val detalle: String = "", val marcada: Boolean = false, val peligro: Boolean = false, val hacer: () -> Unit)

fun Capas.elegir(titulo: String, opciones: List<Opcion>) = abrir(400.dp, suelta = true) {
    Titulo(titulo)
    val rollo = rememberScrollState()
    Column(Modifier.heightIn(max = 460.dp).desvanecido(12.dp).verticalScroll(rollo).padding(vertical = 12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        opciones.forEach { o ->
            Column(Modifier.fillMaxWidth().toque(o.texto) { cerrar(); o.hacer() }.vidrioFino(if (o.marcada) Tono.verde.copy(alpha = .28f) else Tono.boton).padding(16.dp, 13.dp)) {
                Texto(o.texto, 16, FontWeight.SemiBold, if (o.peligro) Tono.falla else Tono.texto)
                if (o.detalle != "") Texto(o.detalle, 14, color = Tono.suave)
            }
        }
    }
    Boton("Cerrar", Modifier.fillMaxWidth()) { cerrar() }
}

// ---------- pedidos ----------
/** Envía los pedidos al servidor y muestra lo que responda: listo, no se puede o hay que confirmar. */
class Sesion(val servidor: Servidor, private val ambito: CoroutineScope, private val capas: Capas) {
    fun pedir(orden: Orden, alFallar: ((String) -> Unit)? = null, alHecho: () -> Unit = {}) {
        ambito.launch {
            when (val r = servidor.ordenar(orden)) {
                Respuesta.Hecho -> alHecho()
                is Respuesta.No -> alFallar?.invoke(r.porque) ?: capas.decir("No se pudo", r.porque)
                is Respuesta.Confirmar -> capas.preguntar(r.pregunta, r.detalle, "Continuar") {
                    pedir(when (orden) { is Orden.UsarEntrada -> orden.copy(confirmado = true); is Orden.Reproducir -> orden.copy(confirmado = true); else -> orden }, alFallar, alHecho)
                }
            }
        }
    }
}

// ---------- piezas ----------
@Composable
fun Texto(t: String, tam: Int = 16, peso: FontWeight = FontWeight.Medium, color: Color = Tono.texto, modifier: Modifier = Modifier, lineas: Int = 1, mono: Boolean = false, centro: Boolean = false) =
    BasicText(t, modifier, TextStyle(color, tam.sp, peso, fontFamily = if (mono) Numeros else Letra, textAlign = if (centro) TextAlign.Center else TextAlign.Start), maxLines = lineas, overflow = TextOverflow.Ellipsis)

@Composable fun Titulo(t: String) = Texto(t, 21, FontWeight.Bold, lineas = 2)
@Composable fun Espacio(d: Dp) = Spacer(Modifier.size(d))

/** Toque con respuesta visible al presionar. */
@Composable
fun Modifier.toque(nombre: String? = null, activo: Boolean = true, alTocar: () -> Unit): Modifier {
    val i = remember { MutableInteractionSource() }
    val capas = LocalCapas.current
    val lugar = remember { arrayOfNulls<LayoutCoordinates>(1) }
    val presionado by i.collectIsPressedAsState()
    return this.alpha(if (!activo) .45f else if (presionado) .65f else 1f)
        .then(if (nombre != null) Modifier.semantics { contentDescription = nombre } else Modifier)
        .onGloballyPositioned { lugar[0] = it }
        .clickable(i, null, activo, role = Role.Button) { lugar[0]?.takeIf { it.isAttached }?.let { capas.origen = it.boundsInRoot() }; alTocar() }
}

enum class Estilo(val fondo: Color, val tinta: Color) {
    Normal(Tono.boton, Tono.texto), Marcado(Color(0x3D5CEB9A), Tono.verdeClaro), Lleno(Tono.verde, Tono.tinta), Aviso(Tono.ambar, Tono.tintaAmbar), Peligro(Color(0x66C4404A), Color(0xFFFFD9D9))
}

@Composable
fun Boton(texto: String, modifier: Modifier = Modifier, estilo: Estilo = Estilo.Normal, activo: Boolean = true, alto: Dp = 48.dp, alTocar: () -> Unit) =
    Box(modifier.height(alto).toque(null, activo, alTocar).vidrioFino(estilo.fondo).padding(horizontal = 16.dp), Alignment.Center) { Texto(texto, 15, FontWeight.SemiBold, estilo.tinta) }

@Composable
fun BotonIcono(icono: String, nombre: String, activo: Boolean = true, tam: Dp = 48.dp, alTocar: () -> Unit) =
    Box(Modifier.size(tam).toque(nombre, activo, alTocar).vidrioFino(), Alignment.Center) { Icono(icono) }

object Trazo {
    const val expandir = "M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5"
    const val menos = "M6 12h12"
    const val mas = "M6 12h12M12 6v12"
    const val abajo = "M6 9l6 6 6-6"
    const val derecha = "M9 6l6 6-6 6"
    const val subir = "M6 14l6-6 6 6"
    const val quitar = "M6 6l12 12M18 6L6 18"
    const val buscar = "M10.5 4a6.5 6.5 0 1 0 0 13a6.5 6.5 0 1 0 0-13M15.5 15.5L20 20"
    const val deshacer = "M9 14l-5-5 5-5M4 9h10a6 6 0 0 1 0 12h-3"
    const val rehacer = "M15 14l5-5-5-5M20 9H10a6 6 0 0 0 0 12h3"
    const val puntos = "M5.5 12h.01M12 12h.01M18.5 12h.01"
}

/** Deshacer y rehacer los cambios de canciones y cues. Nunca lanzan nada. desde: no pasa de ese cambio hacia atrás. */
@Composable
fun BotonesDeshacer(sesion: Sesion, e: Estado, activo: Boolean, desde: Long = 0, tam: Dp = 48.dp) {
    BotonIcono(Trazo.deshacer, "Deshacer" + (e.deshace?.takeIf { it.numero > desde }?.let { ": ${it.que}" } ?: ""), activo && (e.deshace?.numero ?: 0) > desde, tam) { sesion.pedir(Orden.Deshacer(desde)) }
    BotonIcono(Trazo.rehacer, "Rehacer" + (e.rehace?.takeIf { it.numero > desde }?.let { ": ${it.que}" } ?: ""), activo && (e.rehace?.numero ?: 0) > desde, tam) { sesion.pedir(Orden.Rehacer(desde)) }
}

@Composable
fun Icono(trazo: String, tam: Dp = 22.dp, color: Color = Tono.texto) {
    val p = remember(trazo) { PathParser().parsePathString(trazo).toPath() }
    val ancho = if (trazo == Trazo.puntos) 3.4f else 2.2f
    Box(Modifier.size(tam).drawBehind { scale(size.width / 24f, size.height / 24f, Offset.Zero) { drawPath(p, color, style = Stroke(ancho, cap = StrokeCap.Round)) } })
}

private const val ONDA = "M860,566 H1111 V390 H1288 V743 H1465 V566 H1716"
private const val GRUESO = "M888,900.5 H737 Q718,900.5 718,920 V1040 Q718,1059.5 737,1059.5 H888 M932,920 V1040 Q932,1059.5 951,1059.5 H1033 Q1052,1059.5 1052,1040 V920 M1250,1059.5 H1132 Q1112.5,1059.5 1112.5,1040 V958 Q1112.5,938.5 1132,938.5 H1212 Q1232,938.5 1232,958 V1000.5 H1112.5"
private const val FINO = "M1291.5,882 V1066.5 H1467 M1495,870 V894 M1495,920 V1078 M1548,1078 V932 H1660 Q1681.5,932 1681.5,953 V1078 M1877,1066.5 H1752 Q1731.5,1066.5 1731.5,1046 V953 Q1731.5,932 1752,932 H1845 Q1865.5,932 1865.5,953 V1000 H1731.5"

@Composable
fun Logo(ancho: Dp) {
    val partes = remember { listOf(ONDA to 37.5f, GRUESO to 36f, FINO to 23f).map { PathParser().parsePathString(it.first).toPath() to it.second } }
    Box(Modifier.size(ancho, ancho * 726f / 1196f).semantics { contentDescription = "CueLine" }.drawBehind {
        scale(size.width / 1196f, size.width / 1196f, Offset.Zero) { translate(-690f, -362f) { partes.forEach { (p, w) -> drawPath(p, Tono.verde, style = Stroke(w, cap = if (w == 37.5f) StrokeCap.Round else StrokeCap.Butt)) } } }
    })
}

@Composable
fun Campo(etiqueta: String, valor: String, modifier: Modifier = Modifier, mono: Boolean = false, tipo: KeyboardType = KeyboardType.Text, guia: String = "", alCambiar: (String) -> Unit) = Column(modifier) {
    if (etiqueta != "") { Texto(etiqueta, 14, color = Tono.suave); Espacio(6.dp) }
    var campo by remember { mutableStateOf(TextFieldValue(valor, TextRange(valor.length))) }
    val v = campo.copy(text = valor)
    SideEffect { if (v.selection != campo.selection || v.composition != campo.composition) campo = v }
    BasicTextField(v, { n -> campo = n; if (n.text != valor) alCambiar(n.text) }, Modifier.fillMaxWidth().semantics { contentDescription = etiqueta.ifEmpty { guia } }.onPreviewKeyEvent { t ->
        // con un teclado físico Android usaba las flechas para saltar entre recuadros: aquí mueven el cursor
        val meta = moverCursor(v, t) ?: return@onPreviewKeyEvent false
        if (t.type == KeyEventType.KeyDown) campo = v.copy(selection = if (t.isShiftPressed) TextRange(v.selection.start, meta) else TextRange(meta))
        true
    }, singleLine = true,
        textStyle = TextStyle(Tono.texto, 16.sp, FontWeight.SemiBold, fontFamily = if (mono) Numeros else Letra), cursorBrush = SolidColor(Tono.verde), keyboardOptions = KeyboardOptions(keyboardType = tipo)) { dentro ->
        Box(Modifier.height(48.dp).fillMaxWidth().campo().padding(horizontal = 14.dp), Alignment.CenterStart) { if (valor.isEmpty() && guia != "") Texto(guia, 16, color = Tono.suave); dentro() }
    }
}

/** A dónde lleva el cursor una flecha. Con Ctrl salta de un número al siguiente; arriba y abajo van a los extremos. */
private fun moverCursor(v: TextFieldValue, t: KeyEvent): Int? {
    val c = v.selection
    val libre = !c.collapsed && !t.isShiftPressed
    val corte = charArrayOf(':', '.', ' ')
    return when (t.key) {
        Key.DirectionLeft -> if (libre) c.min else if (t.isCtrlPressed) v.text.take((c.end - 1).coerceAtLeast(0)).indexOfLast { it in corte } + 1 else (c.end - 1).coerceAtLeast(0)
        Key.DirectionRight -> if (libre) c.max else if (t.isCtrlPressed) v.text.indexOfAny(corte, c.end).let { if (it < 0) v.text.length else it + 1 } else (c.end + 1).coerceAtMost(v.text.length)
        Key.DirectionUp -> 0
        Key.DirectionDown -> v.text.length
        else -> null
    }
}

fun Modifier.campo() = drawBehind {
    val r = CornerRadius(Radio.boton.toPx()); val w = 1.dp.toPx()
    drawRoundRect(Tono.campo, cornerRadius = r)
    drawRoundRect(Tono.bordeCampo, Offset(w / 2, w / 2), Size(size.width - w, size.height - w), r, style = Stroke(w))
}

@Composable
fun Selector(etiqueta: String, valor: String, modifier: Modifier = Modifier, activo: Boolean = true, alTocar: () -> Unit) = Column(modifier) {
    if (etiqueta != "") { Texto(etiqueta, 14, color = Tono.suave); Espacio(6.dp) }
    Row(Modifier.fillMaxWidth().height(50.dp).toque("$etiqueta: $valor", activo, alTocar).campo().padding(horizontal = 14.dp), verticalAlignment = Alignment.CenterVertically) {
        Texto(valor, 16, modifier = Modifier.weight(1f)); Icono(Trazo.abajo, 18.dp, Tono.suave)
    }
}

/** Número con botones de menos y más. */
@Composable
fun Paso(etiqueta: String, valor: Int, rango: IntRange, alCambiar: (Int) -> Unit) = Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
    Texto(etiqueta, 16, modifier = Modifier.weight(1f), lineas = 2)
    BotonIcono(Trazo.menos, "$etiqueta, menos", valor > rango.first) { alCambiar(valor - 1) }
    Texto("$valor", 20, FontWeight.Bold, modifier = Modifier.width(52.dp), centro = true)
    BotonIcono(Trazo.mas, "$etiqueta, más", valor < rango.last) { alCambiar(valor + 1) }
}

@Composable
fun Interruptor(texto: String, si: Boolean, modifier: Modifier = Modifier, alCambiar: (Boolean) -> Unit) = Row(
    modifier.height(48.dp).semantics { stateDescription = if (si) "Sí" else "No" }.toque(null, true) { alCambiar(!si) }, verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
    Box(Modifier.size(46.dp, 28.dp).drawBehind {
        drawRoundRect(if (si) Tono.verde else Color(0x40EBFFF4), cornerRadius = CornerRadius(8.dp.toPx()))
        val l = 20.dp.toPx(); val m = 4.dp.toPx()
        drawRoundRect(if (si) Tono.tinta else Tono.texto, Offset(if (si) size.width - l - m else m, m), Size(l, l), CornerRadius(5.dp.toPx()))
    })
    Texto(texto, 15, lineas = 2)
}

@Composable
fun Deslizador(nombre: String, valor: Int, rango: IntRange, alCambiar: (Int) -> Unit) {
    val cambiar by rememberUpdatedState(alCambiar)
    fun de(x: Float, ancho: Int) = (rango.first + (x / ancho).coerceIn(0f, 1f) * (rango.last - rango.first)).toInt()
    Box(Modifier.fillMaxWidth().height(48.dp).semantics { contentDescription = nombre; stateDescription = "$valor" }
        .pointerInput(Unit) {
            awaitPointerEventScope {
                while (true) {
                    val e = awaitPointerEvent()
                    e.changes.firstOrNull { it.pressed }?.let { cambiar(de(it.position.x, size.width)); it.consume() }
                }
            }
        }
        .drawBehind {
            val f = (valor - rango.first).toFloat() / (rango.last - rango.first); val h = 14.dp.toPx(); val y = (size.height - h) / 2; val r = CornerRadius(5.dp.toPx())
            drawRoundRect(Tono.hueco, Offset(0f, y), Size(size.width, h), r)
            drawRoundRect(Tono.verde, Offset(0f, y), Size(size.width * f, h), r)
            val w = 12.dp.toPx()
            drawRoundRect(Tono.texto, Offset((size.width - w) * f, y - 9.dp.toPx()), Size(w, h + 18.dp.toPx()), CornerRadius(4.dp.toPx()))
        })
}

@Composable
fun Barra(fraccion: () -> Float, color: Color = Tono.verde, alto: Dp = 14.dp) = Box(Modifier.fillMaxWidth().height(alto).drawBehind {
    val r = CornerRadius(5.dp.toPx())
    drawRoundRect(Tono.hueco, cornerRadius = r); drawRoundRect(color, size = Size(size.width * fraccion().coerceIn(0f, 1f), size.height), cornerRadius = r)
})

/** Si la pantalla se congeló, primero se atiende lo que hizo el dedo mientras tanto: soltar a tiempo siempre gana. */
private suspend fun alDia() = repeat(2) { suspendCancellableCoroutine<Unit> { c -> Handler(Looper.getMainLooper()).post { if (c.isActive) c.resume(Unit) } } }

/** Hay que mantenerlo presionado: un toque accidental no lanza nada. */
@Composable
fun BotonSostenido(texto: String, modifier: Modifier = Modifier, activo: Boolean = true, alto: Dp = 60.dp, nombre: String = texto, alCumplir: () -> Unit) {
    val lleno = remember { Animatable(0f) }
    val ambito = rememberCoroutineScope()
    val cumplir by rememberUpdatedState(alCumplir)
    Box(modifier.height(alto).alpha(if (activo) 1f else .45f).semantics { role = Role.Button; contentDescription = nombre; onClick { if (activo) cumplir(); activo } }
        .pointerInput(activo) {
            if (activo) awaitEachGesture {
                awaitFirstDown().consume()
                var sostiene = true
                val va = ambito.launch { lleno.animateTo(1f, tween(650, easing = LinearEasing)); alDia(); if (sostiene) { cumplir(); lleno.snapTo(0f) } }
                try { waitForUpOrCancellation()?.consume() }
                finally { sostiene = false; if (va.isActive) { va.cancel(); ambito.launch { lleno.animateTo(0f, tween(150)) } } }
            }
        }.clip(RoundedCornerShape(Radio.boton)).background(Color(0x4D5CEB9A)).drawBehind { drawRect(Tono.verde.copy(alpha = .75f), size = Size(size.width * lleno.value, size.height)) }, Alignment.Center) { Texto(texto, if (alto < 60.dp) 15 else 17, FontWeight.Bold) }
}
