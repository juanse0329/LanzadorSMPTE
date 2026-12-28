package cueline.tablet

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PorterDuff
import android.graphics.RadialGradient
import android.graphics.RectF
import android.graphics.Shader
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableDoubleStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.graphics.asAndroidPath
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.unit.IntSize
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withContext
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt
import kotlin.math.sin

/**
 * La animación de entrada: la línea cruza la pantalla, deja el logo y de su golpe salen las letras. Un toque la cierra.
 * Es la misma de Intro.cs del computador, con las mismas medidas y tiempos: si cambia una, cambia la otra.
 */
@Composable
fun Intro(alAparecer: () -> Unit, alTerminar: () -> Unit) {
    var saltar by remember { mutableStateOf(false) }
    var instante by remember { mutableDoubleStateOf(0.0) }
    var tam by remember { mutableStateOf(IntSize.Zero) }
    val entrada = remember { Entrada() }
    val alfa = remember { Animatable(1f) }
    LaunchedEffect(Unit) {
        val t0 = snapshotFlow { tam }.first { it.width > 8 && it.height > 8 }
        withContext(Dispatchers.Default) { entrada.preparar(t0.width, t0.height) }
        var antes = -1L
        var inicio = -1L
        while (!saltar && instante < Entrada.FIN) {
            val t = withFrameNanos { it }
            if (inicio < 0) { inicio = t; antes = t }
            // al abrir, la app está ocupada: una pausa larga frena la animación en vez de saltarse un pedazo
            instante = min(instante + min((t - antes) / 1e9, .06), Entrada.FIN)
            antes = t
            if (t - inicio > 5_000_000_000L) break
        }
        alAparecer()
        alfa.animateTo(0f, tween(500))
        alTerminar()
    }
    Box(Modifier.fillMaxSize().onSizeChanged { tam = it }.clickable(remember { MutableInteractionSource() }, null, onClickLabel = "Saltar la animación") { saltar = true }
        .graphicsLayer { alpha = alfa.value }.clipToBounds().drawBehind { val t = instante; drawIntoCanvas { entrada.mostrar(it.nativeCanvas, size.width.toInt(), size.height.toInt(), t) } })
}

/**
 * Las medidas son de un lienzo de 1280 x 720 que se ajusta a la pantalla; la línea llega hasta los bordes.
 * El computador suma cientos de trazos casi transparentes en cada cuadro. Eso es demasiado para una tablet: aquí se
 * dibujan una sola vez, completos y a la medida de la pantalla, y cada cuadro solo decide qué parte se ve.
 * En cada cuadro no hay degradados: prepararlos en plena animación la frenaba, y apagaba el emulador de Android.
 */
internal class Entrada {
    companion object {
        /** Segundos: lo que tarda la línea en cruzar, cuándo salen las letras, cuánto tardan en abrirse, cuándo pasa el reflejo y cuándo termina. */
        private const val CRUCE = .90; private const val LETRAS = .36; private const val ABRE = .40; private const val REFLEJO = .92
        const val FIN = 1.80
        private const val VERDE = 0x5CEB9A
        private const val CLARO = 0xE9FFF2
        /** La mitad del ancho que ocupa la línea con su resplandor. */
        private const val MEDIO = 34f
        private const val CELDAS = 160

        // las letras de docs/cueline.svg, ya como contorno
        private const val CONTORNO = "M746.16 442.48L734.98 442.48L734.98 430.82L746.16 430.82L746.16 442.48ZM647.26 520.73L647.26 436.65L636.08 436.65L636.08 531.91L726.96 531.91L726.96 520.73L647.26 520.73ZM445.57 454.39L372.18 454.39Q371.93 454.39 371.72 454.40Q371.70 454.72 371.70 455.12L371.70 513.44Q371.70 513.84 371.72 514.16Q371.93 514.17 372.18 514.17L445.57 514.17L445.57 531.66L372.18 531.66Q368.42 531.66 365.31 530.60Q361.60 529.33 358.99 526.65Q354.20 521.74 354.20 513.44L354.20 455.12Q354.20 446.82 358.99 441.91Q361.60 439.23 365.31 437.96Q368.42 436.89 372.18 436.89L445.57 436.89L445.57 454.39ZM475.70 513.44L475.70 455.12L458.20 455.12L458.20 513.44Q458.20 521.74 462.99 526.65Q465.61 529.33 469.31 530.60Q472.42 531.66 476.19 531.66L516.04 531.66Q519.80 531.66 522.91 530.60Q526.62 529.33 529.23 526.65Q534.02 521.74 534.02 513.44L534.02 455.12L516.52 455.12L516.52 513.44Q516.52 513.84 516.50 514.16Q516.29 514.17 516.04 514.17L476.19 514.17Q475.93 514.17 475.73 514.16Q475.70 513.84 475.70 513.44ZM746.16 531.91L746.16 455.12L734.98 455.12L734.98 531.91L746.16 531.91ZM621.50 531.66L564.15 531.66Q560.36 531.66 557.24 530.62Q553.50 529.38 550.86 526.73Q548.21 524.09 546.97 520.35Q545.93 517.23 545.93 513.44L545.93 473.59Q545.93 469.80 546.97 466.68Q548.21 462.94 550.86 460.29Q553.50 457.65 557.24 456.40Q560.36 455.36 564.15 455.36L603.03 455.36Q611.45 455.36 616.43 460.22Q619.14 462.86 620.42 466.61Q621.50 469.76 621.50 473.59L621.50 502.99L563.42 502.99L563.42 513.44Q563.42 513.84 563.45 514.14Q563.75 514.17 564.15 514.17L621.50 514.17L621.50 531.66ZM760.74 531.91L760.74 455.36L820.76 455.36Q828.26 455.36 832.50 459.51Q836.80 463.70 836.80 471.16L836.80 531.91L825.62 531.91L825.62 471.16Q825.62 468.41 824.69 467.50Q824.32 467.14 823.60 466.90Q822.49 466.54 820.76 466.54L771.92 466.54L771.92 531.91L760.74 531.91ZM865.47 531.91L926.22 531.91L926.22 520.73L865.47 520.73Q863.89 520.73 862.88 520.39Q862.26 520.19 861.95 519.88Q861.64 519.56 861.43 518.95Q861.10 517.94 861.10 516.36L861.10 499.59L926.22 499.59L926.22 471.16Q926.22 463.78 922.14 459.60Q918.01 455.36 910.67 455.36L865.47 455.36Q858.14 455.36 854.00 459.60Q849.92 463.78 849.92 471.16L849.92 516.36Q849.92 523.65 854.05 527.78Q858.18 531.91 865.47 531.91ZM861.10 488.41L861.10 471.16Q861.10 469.49 861.45 468.42Q861.67 467.75 862.00 467.41Q862.85 466.54 865.47 466.54L910.67 466.54Q913.30 466.54 914.14 467.41Q914.48 467.75 914.70 468.42Q915.04 469.49 915.04 471.16L915.04 488.41L861.10 488.41ZM604.00 485.49L563.42 485.49L563.42 473.59Q563.42 473.19 563.45 472.88Q563.75 472.86 564.15 472.86L603.03 472.86Q603.58 472.86 603.98 472.90Q604.00 473.20 604.00 473.59L604.00 485.49Z"
        private fun color(c: Int, alfa: Double) = ((alfa.coerceIn(0.0, 1.0) * 255 + .5).toInt() shl 24) or c
    }

    private class Chispa(val x: Double, val y: Double, val vida: Double, val inicio: Double, val grosor: Double)
    /** Un pedazo ya dibujado, con su lugar en el lienzo. */
    private class Lamina(val bitmap: Bitmap, val x0: Float, val y0: Float, val x1: Float, val y1: Float)
    private class Listo(val w: Int, val h: Int, val e: Float, val dx: Float, val dy: Float, val izq: Float, val der: Float, val px: FloatArray, val py: FloatArray, val s: DoubleArray,
        val logo: List<Lamina?>, val cola: List<Lamina?>, val luz: List<Lamina?>, val punta: Lamina, val destello: Lamina, val quieta: Lamina, val frente: Lamina, val filo: Lamina, val reflejo: Lamina)

    private val chispas: List<Chispa>
    @Volatile private var listo: Listo? = null
    private val pincel = Paint(Paint.FILTER_BITMAP_FLAG)
    private val lugar = RectF()
    private val linea = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeCap = Paint.Cap.ROUND }

    init {
        // el mismo sorteo del computador: las mismas chispas cada vez
        var n = 2463534242u
        fun azar(): Double { n = n xor (n shl 13); n = n xor (n shr 17); n = n xor (n shl 5); return n.toDouble() / 4294967296.0 }
        chispas = List(96) {
            val angulo = azar() * 2 * PI; val v = 260 + azar().pow(1.5) * 980; val vida = .3 + azar() * .55; val inicio = azar() * .12
            Chispa(cos(angulo) * v * 1.35, sin(angulo) * v * .55 - 30, vida, inicio, .9 + azar() * 1.2)
        }
    }

    // ---------- una sola vez ----------
    fun preparar(w: Int, h: Int) {
        val e = min(w / 1280f, h / 720f); val dx = (w - 1280 * e) / 2; val dy = (h - 720 * e) / 2
        val izq = -dx / e; val der = 1280 + dx / e
        val px = floatArrayOf(izq - 20, 432f, 432f, 555f, 555f, 640f, 640f, 726f, 726f, 848f, 848f, der + 20)
        val py = floatArrayOf(369f, 369f, 283f, 283f, 197f, 197f, 369f, 369f, 283f, 283f, 369f, 369f)
        val s = DoubleArray(px.size).also { for (i in 1 until px.size) it[i] = it[i - 1] + abs(px[i] - px[i - 1]) + abs(py[i] - py[i - 1]) }
        // los bordes caen en un píxel exacto, para que entre un pedazo y otro no se note la unión
        fun pixelX(x: Float) = (x * e + dx).roundToInt()
        fun pixelY(y: Float) = (y * e + dy).roundToInt()
        fun lamina(x0: Float, y0: Float, x1: Float, y1: Float, dibujar: Canvas.() -> Unit): Lamina {
            val ax = pixelX(x0)
            val ay = pixelY(y0)
            val bx = max(pixelX(x1), ax + 1)
            val by = max(pixelY(y1), ay + 1)
            val b = Bitmap.createBitmap(bx - ax, by - ay, Bitmap.Config.ARGB_8888)
            Canvas(b).apply { translate(dx - ax, dy - ay); scale(e, e); dibujar() }
            b.prepareToDraw()
            return Lamina(b, (ax - dx) / e, (ay - dy) / e, (bx - dx) / e, (by - dy) / e)
        }
        // la línea se guarda por tramos rectos: cada uno se descubre en su dirección
        fun tramos(desde: Int, hasta: Int, dibujar: Canvas.() -> Unit) = List(px.size - 1) { i ->
            val acostado = py[i] == py[i + 1]
            val x0 = if (!acostado) px[i] - MEDIO else if (i == 0) izq else px[i] + MEDIO
            val x1 = if (!acostado) px[i] + MEDIO else if (i == px.size - 2) der else px[i + 1] - MEDIO
            if (i < desde || i > hasta) null else lamina(x0, 197 - MEDIO, x1, 369 + MEDIO, dibujar)
        }
        fun luzRedonda(x: Float, y: Float, radio: Float, medio: Pair<Double, Float>, lejos: Pair<Double, Float>, alfa: Double) = lamina(x - radio, y - radio, x + radio, y + radio) {
            drawCircle(x, y, radio, Paint().apply { shader = RadialGradient(x, y, radio, intArrayOf(color(CLARO, alfa), color(CLARO, medio.first), color(VERDE, lejos.first), color(VERDE, 0.0)), floatArrayOf(0f, medio.second, lejos.second, 1f), Shader.TileMode.CLAMP) })
        }
        fun trazo(c: Int, alfa: Double, ancho: Double, redondo: Boolean = true, esquina: Paint.Join = Paint.Join.ROUND) = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            style = Paint.Style.STROKE; color = color(c, alfa); strokeWidth = ancho.toFloat(); strokeJoin = esquina; strokeMiter = 10f; strokeCap = if (redondo) Paint.Cap.ROUND else Paint.Cap.BUTT
        }
        fun camino(a: Int, b: Int) = Path().apply { moveTo(px[a], py[a]); for (i in a + 1..b) lineTo(px[i], py[i]) }
        val todo = camino(0, px.size - 1); val solo = camino(2, 9)
        val logo = tramos(1, 9) { repeat(10) { drawPath(solo, trazo(VERDE, .014, 20 + it * 2.8)) }; drawPath(solo, trazo(VERDE, 1.0, 18.2)) }
        val cola = tramos(0, 10) {
            drawPath(todo, trazo(VERDE, .51, 13.0, false))
            // los dos bordes: un trazo claro más ancho, vacío por dentro. Afuera dobla en curva y adentro en esquina
            val capa = saveLayer(null, null)
            drawPath(todo, trazo(CLARO, .90, 17.4, false))
            drawPath(todo, trazo(0, 1.0, 13.0, false).apply { xfermode = android.graphics.PorterDuffXfermode(PorterDuff.Mode.CLEAR) })
            restoreToCount(capa)
        }
        val luz = tramos(0, 10) { repeat(16) { drawPath(todo, trazo(VERDE, .024, 20 + it * 2.6)) } }

        val letras = PathParser().parsePathString(CONTORNO).toPath().asAndroidPath().apply { fillType = Path.FillType.EVEN_ODD }
        fun palabra(d: Canvas.() -> Unit) = lamina(328f, 405f, 954f, 558f, d)
        fun Canvas.contorno(c: Int, alfa: Double, ancho: Double) = drawPath(letras, trazo(c, alfa, ancho, false, if (ancho < 3) Paint.Join.MITER else Paint.Join.ROUND))
        val quieta = palabra { repeat(9) { contorno(VERDE, .014, 3 + it * 2.6) }; drawPath(letras, Paint(Paint.ANTI_ALIAS_FLAG).apply { color = color(VERDE, 1.0) }) }
        val frente = palabra { repeat(10) { contorno(VERDE, .043, 3 + it * 3.8) } }
        val filo = palabra { contorno(CLARO, 1.0, 2.2) }
        val reflejo = palabra { contorno(CLARO, .95, 2.2); listOf(5.0 to .10, 8.0 to .08, 11.0 to .07, 14.0 to .06, 17.0 to .05, 20.0 to .04).forEach { (a, f) -> contorno(VERDE, f, a) } }
        val punta = luzRedonda(0f, 0f, 46f, .47 to .16f, .20 to .45f, .92)
        val destello = luzRedonda(0f, 0f, 160f, .55 to .12f, .235 to .42f, 1.0)
        listo = Listo(w, h, e, dx, dy, izq, der, px, py, s, logo, cola, luz, punta, destello, quieta, frente, filo, reflejo)
    }

    // ---------- cada cuadro ----------
    /** Dibuja un instante de la animación. */
    fun mostrar(c: Canvas, w: Int, h: Int, t: Double) {
        val m = listo ?: return
        if (m.w != w || m.h != h) return      // giraron la tablet a mitad de la entrada: dura menos de dos segundos
        val antes = c.save()
        c.translate(m.dx, m.dy); c.scale(m.e, m.e)
        recorrido(c, m, t)
        if (t > LETRAS) palabra(c, m, t)
        c.restoreToCount(antes)
    }

    private fun recorrido(c: Canvas, m: Listo, t: Double) {
        val total = m.s.last(); val punta = total * t / CRUCE
        descubrir(c, m, m.logo, punta, 1e9) { 1.0 }
        if (punta - 1000 < total) {
            // cuánto queda de la cola a esa distancia de la punta: lo mismo que suman las capas del computador
            fun queda(d: Double, largo: Double, curva: Double, capas: Int, alfa: Double) = (1 - (1 - alfa).pow(capas * (1 - (d / largo).coerceIn(0.0, 1.0).pow(1 / curva)))) / (1 - (1 - alfa).pow(capas))
            descubrir(c, m, m.luz, punta, 632.0) { queda(it, 632.0, 1.6, 16, .024) }
            descubrir(c, m, m.cola, punta, 1006.0) { queda(it, 1006.0, 1.65, 26, .06) }
        }
        if (punta < total) {
            var i = 0; while (i < m.s.size - 2 && m.s[i + 1] <= punta) i++
            val f = ((punta - m.s[i]) / (m.s[i + 1] - m.s[i])).toFloat()
            luz(c, m.px[i] + (m.px[i + 1] - m.px[i]) * f, m.py[i] + (m.py[i + 1] - m.py[i]) * f, 46f, 46f, 1.0, m.punta)
        }
    }

    /** Muestra la parte de la línea que va de la punta hacia atrás. */
    private fun descubrir(c: Canvas, m: Listo, tramos: List<Lamina?>, punta: Double, alcance: Double, fuerza: (Double) -> Double) = tramos.forEachIndexed { i, l ->
        if (l == null || m.s[i] >= punta || punta - m.s[i + 1] >= alcance) return@forEachIndexed
        val acostado = m.py[i] == m.py[i + 1]
        val largo = m.s[i + 1] - m.s[i]
        val hacia = if (m.py[i + 1] > m.py[i]) 1 else -1
        malla(c, l, acostado) { p ->
            val d = punta - (m.s[i] + (if (acostado) p - m.px[i] else (p - m.py[i]) * hacia).toDouble().coerceIn(0.0, largo))
            if (d < 0 || d > alcance) 0.0 else fuerza(d)
        }
    }

    private val puntos = FloatArray(4 * (CELDAS + 1))
    private val tonos = IntArray(2 * (CELDAS + 1))

    /** Dibuja una lámina con una fuerza distinta en cada punto, a lo largo o a lo alto. */
    private inline fun malla(c: Canvas, l: Lamina, acostada: Boolean, fuerza: (Float) -> Double) {
        val largo = if (acostada) l.x1 - l.x0 else l.y1 - l.y0
        val n = (largo / 5).toInt().coerceIn(1, CELDAS)
        var algo = false
        for (j in 0..n) {
            val p = (if (acostada) l.x0 else l.y0) + largo * j / n
            val f = fuerza(p); if (f > 0) algo = true
            val t = color(0xFFFFFF, f)
            // Android recorre los puntos por renglones: acostada, son dos renglones de n + 1; parada, n + 1 renglones de dos
            val a = if (acostada) j else 2 * j; val b = if (acostada) n + 1 + j else 2 * j + 1
            tonos[a] = t; tonos[b] = t
            puntos[2 * a] = if (acostada) p else l.x0; puntos[2 * a + 1] = if (acostada) l.y0 else p
            puntos[2 * b] = if (acostada) p else l.x1; puntos[2 * b + 1] = if (acostada) l.y1 else p
        }
        if (algo) c.drawBitmapMesh(l.bitmap, if (acostada) n else 1, if (acostada) 1 else n, puntos, 0, tonos, 0, pincel)
    }

    private fun letras(c: Canvas, l: Lamina, vararg paradas: Pair<Double, Double>) = malla(c, l, true) { x ->
        // al empezar, el frente es más angosto que su borde: se toma la primera parada que lo contiene
        val i = paradas.indexOfFirst { it.first >= x }
        if (i <= 0) 0.0 else { val (xa, fa) = paradas[i - 1]; val (xb, fb) = paradas[i]; if (xb - xa < 1e-6) fb else fa + (fb - fa) * ((x - xa) / (xb - xa)).coerceIn(0.0, 1.0) }
    }

    private fun luz(c: Canvas, x: Float, y: Float, ancho: Float, alto: Float, fuerza: Double, l: Lamina) {
        pincel.alpha = (fuerza * 255).toInt().coerceIn(0, 255)
        lugar.set(x - ancho, y - alto, x + ancho, y + alto)
        c.drawBitmap(l.bitmap, null, lugar, pincel)
        pincel.alpha = 255
    }

    private fun palabra(c: Canvas, m: Listo, t: Double) {
        val k = t - LETRAS
        val r = 330 * (1 - (1 - (k / ABRE).coerceIn(0.0, 1.0)).pow(2.2)) + 6; val izq = 640 - r; val der = 640 + r; val f = 70.0
        // el frente que las abre va encendido y se calma
        val s = ((k - ABRE * .55) / .42).coerceIn(0.0, 1.0); val fuerza = 1 - s * s * (3 - 2 * s)
        if (fuerza > 0) letras(c, m.frente, izq - f to 0.0, izq + 10 to fuerza, 640.0 to .37 * fuerza, der - 10 to fuerza, der + f to 0.0)
        letras(c, m.quieta, izq - f to 0.0, izq to 1.0, der to 1.0, der + f to 0.0)
        if (fuerza > 0) letras(c, m.filo, izq - f to 0.0, izq + 20 to fuerza, 640 - r * .25 to .25 * fuerza, 640 + r * .25 to .25 * fuerza, der - 20 to fuerza, der + f to 0.0)

        // un reflejo que las recorre
        val b = (t - REFLEJO) / .42
        if (b > 0 && b < 1) { val x = 260 + b * 760; letras(c, m.reflejo, x - 120 to 0.0, x to 1.0, x + 60 to 0.0) }

        // el destello y sus chispas
        val d = k / .34
        if (d < 1) { val radio = (190 * (.45 + 1.25 * (1 - (1 - d).pow(3)))).toFloat(); luz(c, 640f, 512f, radio, radio / 2, (1 - d).pow(1.6), m.destello) }
        for (q in chispas) {
            val u = (k - q.inicio) / q.vida
            if (u <= 0 || u >= 1) continue
            fun x(v: Double) = (640 + q.x * (1 - exp(-3.2 * v)) / 3.2).toFloat()
            fun y(v: Double) = (512 + q.y * (1 - exp(-3.2 * v)) / 3.2 + 90 * v * v).toFloat()
            val v = u * q.vida; val w = max(0.0, v - .028); val a = (1 - u).pow(1.2)
            linea.color = color(VERDE, .16 * a); linea.strokeWidth = (q.grosor * 5).toFloat(); c.drawLine(x(w), y(w), x(v), y(v), linea)
            linea.color = color(CLARO, a); linea.strokeWidth = q.grosor.toFloat(); c.drawLine(x(w), y(w), x(v), y(v), linea)
        }
    }
}
