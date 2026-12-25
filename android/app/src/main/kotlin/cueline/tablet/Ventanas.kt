package cueline.tablet

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutLinearInEasing
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.nestedscroll.NestedScrollConnection
import androidx.compose.ui.input.nestedscroll.NestedScrollSource
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.layout
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.Velocity
import androidx.compose.ui.unit.dp
import kotlin.math.roundToInt
import kotlin.math.sign

/** Elige el lugar de una ventana de w x h: debajo del botón, encima, a un lado o, si no cabe, donde menos lo tape. */
fun lugarJunto(o: Rect, w: Float, h: Float, ancho: Float, alto: Float, aire: Float): Offset {
    // el teclado en pantalla puede tapar el botón: la ventana nunca sale de lo visible
    val p = lugarIdeal(o, w, h, ancho, alto, aire)
    return Offset(p.x.coerceIn(0f, maxOf(0f, ancho - w)), p.y.coerceIn(0f, maxOf(0f, alto - h)))
}

private fun lugarIdeal(o: Rect, w: Float, h: Float, ancho: Float, alto: Float, aire: Float): Offset {
    val x = (o.center.x - w / 2).coerceIn(0f, maxOf(0f, ancho - w))
    if (o.bottom + aire + h <= alto) return Offset(x, o.bottom + aire)
    if (o.top - aire - h >= 0) return Offset(x, o.top - aire - h)
    val y = (o.center.y - h / 2).coerceIn(0f, maxOf(0f, alto - h))
    if (o.left - aire - w >= 0) return Offset(o.left - aire - w, y)
    if (o.right + aire + w <= ancho) return Offset(o.right + aire, y)
    return Offset(x, y)
}

@Composable
fun Ventana(c: Capa, capas: Capas) {
    val a = remember { Animatable(0f) }
    LaunchedEffect(c.abierta) {
        if (c.abierta) a.animateTo(1f, spring(.82f, 380f))
        else { a.animateTo(0f, tween(200, easing = FastOutLinearInEasing)); capas.pila.remove(c) }
    }
    var base by remember { mutableStateOf(Offset.Zero) }
    var punto by remember { mutableStateOf(TransformOrigin.Center) }
    Box(Modifier.fillMaxSize().drawBehind { drawRect(Color(0xFF050908), alpha = (.5f * a.value).coerceIn(0f, 1f)) }
        // mientras se cierra ya no recibe toques
        .pointerInput(c.abierta) { if (!c.abierta) awaitPointerEventScope { while (true) awaitPointerEvent(PointerEventPass.Initial).changes.forEach { it.consume() } } }
        .pointerInput(c) { detectTapGestures { if (c.suelta) c.abierta = false } }
        .safeDrawingPadding().imePadding().padding(12.dp).onGloballyPositioned { base = it.positionInRoot() }) {
        Column(Modifier.layout { m, k ->
            val p = m.measure(Constraints(maxWidth = k.maxWidth, maxHeight = k.maxHeight))
            layout(k.maxWidth, k.maxHeight) {
                val w = p.width.toFloat(); val h = p.height.toFloat()
                val o = c.origen?.translate(-base)
                val en = if (o == null || c.grande) Offset((k.maxWidth - w) / 2, (k.maxHeight - h) / 2) else lugarJunto(o, w, h, k.maxWidth.toFloat(), k.maxHeight.toFloat(), 10.dp.toPx())
                punto = if (o == null) TransformOrigin.Center else TransformOrigin((o.center.x - en.x) / w, (o.center.y - en.y) / h)
                p.place(en.x.roundToInt(), en.y.roundToInt())
            }
        }.graphicsLayer {
            val s = .1f + .9f * a.value
            scaleX = s; scaleY = s; alpha = (a.value * 2.4f).coerceIn(0f, 1f); transformOrigin = punto
        }.pointerInput(Unit) { detectTapGestures { } }
            .widthIn(max = c.ancho).fillMaxWidth().then(if (c.grande) Modifier.fillMaxSize() else Modifier).vidrio(velo = .085f, encima = true).then(if (c.grande) Modifier else Modifier.verticalScroll(rememberScrollState())).padding(22.dp)) { c.contenido(this) }
    }
}

/** Al llegar al final, la lista se desplaza un poco y vuelve. No se deforma, y el reflejo de los vidrios la acompaña. */
fun Modifier.rebote(): Modifier = composed {
    var corrido by remember { mutableFloatStateOf(0f) }
    val union = remember {
        object : NestedScrollConnection {
            override fun onPreScroll(available: Offset, source: NestedScrollSource): Offset {
                if (corrido == 0f || sign(available.y) == sign(corrido)) return Offset.Zero
                val antes = corrido
                corrido = if (sign(antes + available.y) != sign(antes)) 0f else antes + available.y
                return Offset(0f, corrido - antes)
            }
            override fun onPostScroll(consumed: Offset, available: Offset, source: NestedScrollSource): Offset {
                if (source != NestedScrollSource.UserInput || available.y == 0f) return Offset.Zero
                corrido += available.y * .32f
                return Offset(0f, available.y)
            }
            override suspend fun onPreFling(available: Velocity): Velocity { if (corrido == 0f) return Velocity.Zero; volver(0f); return available }
            override suspend fun onPostFling(consumed: Velocity, available: Velocity): Velocity { volver(available.y * .12f); return available }
            private suspend fun volver(v: Float) { if (corrido != 0f || v != 0f) Animatable(corrido).animateTo(0f, spring(.85f, 260f), v) { corrido = value } }
        }
    }
    clipToBounds().nestedScroll(union).offset { IntOffset(0, corrido.roundToInt()) }
}
