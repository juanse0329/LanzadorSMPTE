package cueline.tablet

import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.graphics.ColorMatrix
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.draw.drawBehind
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.platform.LocalContext
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.launch
import java.io.DataInputStream
import java.io.IOException

/**
 * La animación de entrada del computador, sobre el degradado de la app. Los cuadros tienen fondo negro:
 * al sumarlos como luz, el negro desaparece y quedan las líneas y sus chispas. Un toque la cierra.
 */
@Composable
fun Intro(alAparecer: () -> Unit, alTerminar: () -> Unit) {
    val ctx = LocalContext.current
    var cuadro by remember { mutableStateOf<ImageBitmap?>(null) }
    var saltar by remember { mutableStateOf(false) }
    val alfa = remember { Animatable(1f) }
    LaunchedEffect(Unit) {
        val cola = Channel<Bitmap>(10)
        var fps = 36
        val lector = launch(Dispatchers.IO) {
            try {
                DataInputStream(ctx.assets.open("intro.cuadros").buffered(1 shl 16)).use { d ->
                    fun entero() = Integer.reverseBytes(d.readInt())
                    fps = entero()
                    repeat(entero()) {
                        val b = ByteArray(entero()).also(d::readFully)
                        BitmapFactory.decodeByteArray(b, 0, b.size)?.let { cola.send(it) }
                    }
                }
            } catch (_: IOException) { } finally { cola.close() }      // sin entrada, la app sigue igual
        }
        var inicio = -1L
        var van = 0
        while (!saltar) {
            val t = withFrameNanos { it }
            if (inicio < 0) inicio = t
            val segundos = (t - inicio) / 1e9
            if (segundos > 8) break
            var ultimo: Bitmap? = null
            var fin = false
            while (van < (segundos * fps).toInt() + 1) {
                val r = cola.tryReceive()
                if (!r.isSuccess) { fin = r.isClosed; break }
                ultimo = r.getOrNull(); van++
            }
            ultimo?.let { cuadro = it.asImageBitmap() }
            if (fin) break
        }
        lector.cancel()
        alAparecer()
        alfa.animateTo(0f, tween(500))
        alTerminar()
    }
    Box(Modifier.fillMaxSize().clickable(remember { MutableInteractionSource() }, null, onClickLabel = "Saltar la animación") { saltar = true }.drawBehind {
        val c = cuadro ?: return@drawBehind
        val e = minOf(size.width / c.width, size.height / c.height)
        val w = (c.width * e).toInt(); val h = (c.height * e).toInt()
        drawImage(c, dstOffset = IntOffset((size.width.toInt() - w) / 2, (size.height.toInt() - h) / 2), dstSize = IntSize(w, h), alpha = alfa.value, colorFilter = VERDE_NUEVO, blendMode = BlendMode.Screen)
    })
}

/** Pasa el verde neón de los cuadros al verde de la tablet. El blanco de las chispas queda igual. */
private val VERDE_NUEVO = ColorFilter.colorMatrix(ColorMatrix(floatArrayOf(
    .64f, .36f, 0f, 0f, 0f,
    .08f, .92f, 0f, 0f, 0f,
    -.2f, .2f, 1f, 0f, 0f,
    0f, 0f, 0f, 1f, 0f)))
