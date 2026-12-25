package cueline.tablet

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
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
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.launch
import java.io.DataInputStream
import java.io.IOException

/** La misma animación de entrada del computador, cuadro por cuadro. Un toque la cierra. */
@Composable
fun Intro(alTerminar: () -> Unit) {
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
        alfa.animateTo(0f, tween(350))
        alTerminar()
    }
    Box(Modifier.fillMaxSize().alpha(alfa.value).background(Color.Black).toque("Saltar la animación") { saltar = true }) {
        cuadro?.let { Image(it, null, Modifier.fillMaxSize(), contentScale = ContentScale.Fit) }
    }
}
