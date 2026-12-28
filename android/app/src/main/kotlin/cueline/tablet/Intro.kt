package cueline.tablet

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
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.PathFillType
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.PathParser
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.sin

/**
 * La animación de entrada: la línea cruza la pantalla, deja el logo y de su golpe salen las letras. Un toque la cierra.
 * Es la misma de Intro.cs del computador, con las mismas medidas y tiempos: si cambia una, cambia la otra.
 * Aquí los resplandores usan la mitad de las capas, cada una el doble de fuerte, para no exigirle a la tablet.
 */
@Composable
fun Intro(alAparecer: () -> Unit, alTerminar: () -> Unit) {
    var saltar by remember { mutableStateOf(false) }
    var instante by remember { mutableDoubleStateOf(0.0) }
    val entrada = remember { Entrada() }
    val alfa = remember { Animatable(1f) }
    LaunchedEffect(Unit) {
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
    Box(Modifier.fillMaxSize().clickable(remember { MutableInteractionSource() }, null, onClickLabel = "Saltar la animación") { saltar = true }
        .graphicsLayer { alpha = alfa.value }.clipToBounds().drawBehind { with(entrada) { mostrar(instante) } })
}

/** Las medidas son de un lienzo de 1280 x 720 que se ajusta a la pantalla; la línea llega hasta los bordes. */
internal class Entrada {
    companion object {
        /** Segundos: lo que tarda la línea en cruzar, cuándo salen las letras, cuánto tardan en abrirse, cuándo pasa el reflejo y cuándo termina. */
        private const val CRUCE = .90; private const val LETRAS = .36; private const val ABRE = .40; private const val REFLEJO = .92
        const val FIN = 1.80
        private val VERDE = Tono.verde
        private val CLARO = Color(0xFFE9FFF2)
        private val LUZ_REFLEJO = listOf(2.2f to .95, 6.5f to .17, 12.5f to .13, 18.5f to .09)

        // las letras de docs/cueline.svg, ya como contorno
        private const val CONTORNO = "M746.16 442.48L734.98 442.48L734.98 430.82L746.16 430.82L746.16 442.48ZM647.26 520.73L647.26 436.65L636.08 436.65L636.08 531.91L726.96 531.91L726.96 520.73L647.26 520.73ZM445.57 454.39L372.18 454.39Q371.93 454.39 371.72 454.40Q371.70 454.72 371.70 455.12L371.70 513.44Q371.70 513.84 371.72 514.16Q371.93 514.17 372.18 514.17L445.57 514.17L445.57 531.66L372.18 531.66Q368.42 531.66 365.31 530.60Q361.60 529.33 358.99 526.65Q354.20 521.74 354.20 513.44L354.20 455.12Q354.20 446.82 358.99 441.91Q361.60 439.23 365.31 437.96Q368.42 436.89 372.18 436.89L445.57 436.89L445.57 454.39ZM475.70 513.44L475.70 455.12L458.20 455.12L458.20 513.44Q458.20 521.74 462.99 526.65Q465.61 529.33 469.31 530.60Q472.42 531.66 476.19 531.66L516.04 531.66Q519.80 531.66 522.91 530.60Q526.62 529.33 529.23 526.65Q534.02 521.74 534.02 513.44L534.02 455.12L516.52 455.12L516.52 513.44Q516.52 513.84 516.50 514.16Q516.29 514.17 516.04 514.17L476.19 514.17Q475.93 514.17 475.73 514.16Q475.70 513.84 475.70 513.44ZM746.16 531.91L746.16 455.12L734.98 455.12L734.98 531.91L746.16 531.91ZM621.50 531.66L564.15 531.66Q560.36 531.66 557.24 530.62Q553.50 529.38 550.86 526.73Q548.21 524.09 546.97 520.35Q545.93 517.23 545.93 513.44L545.93 473.59Q545.93 469.80 546.97 466.68Q548.21 462.94 550.86 460.29Q553.50 457.65 557.24 456.40Q560.36 455.36 564.15 455.36L603.03 455.36Q611.45 455.36 616.43 460.22Q619.14 462.86 620.42 466.61Q621.50 469.76 621.50 473.59L621.50 502.99L563.42 502.99L563.42 513.44Q563.42 513.84 563.45 514.14Q563.75 514.17 564.15 514.17L621.50 514.17L621.50 531.66ZM760.74 531.91L760.74 455.36L820.76 455.36Q828.26 455.36 832.50 459.51Q836.80 463.70 836.80 471.16L836.80 531.91L825.62 531.91L825.62 471.16Q825.62 468.41 824.69 467.50Q824.32 467.14 823.60 466.90Q822.49 466.54 820.76 466.54L771.92 466.54L771.92 531.91L760.74 531.91ZM865.47 531.91L926.22 531.91L926.22 520.73L865.47 520.73Q863.89 520.73 862.88 520.39Q862.26 520.19 861.95 519.88Q861.64 519.56 861.43 518.95Q861.10 517.94 861.10 516.36L861.10 499.59L926.22 499.59L926.22 471.16Q926.22 463.78 922.14 459.60Q918.01 455.36 910.67 455.36L865.47 455.36Q858.14 455.36 854.00 459.60Q849.92 463.78 849.92 471.16L849.92 516.36Q849.92 523.65 854.05 527.78Q858.18 531.91 865.47 531.91ZM861.10 488.41L861.10 471.16Q861.10 469.49 861.45 468.42Q861.67 467.75 862.00 467.41Q862.85 466.54 865.47 466.54L910.67 466.54Q913.30 466.54 914.14 467.41Q914.48 467.75 914.70 468.42Q915.04 469.49 915.04 471.16L915.04 488.41L861.10 488.41ZM604.00 485.49L563.42 485.49L563.42 473.59Q563.42 473.19 563.45 472.88Q563.75 472.86 564.15 472.86L603.03 472.86Q603.58 472.86 603.98 472.90Q604.00 473.20 604.00 473.59L604.00 485.49Z"
    }

    private class Chispa(val x: Double, val y: Double, val vida: Double, val inicio: Double, val grosor: Double)
    private val letras: Path = PathParser().parsePathString(CONTORNO).toPath().apply { fillType = PathFillType.EvenOdd }
    private val chispas: List<Chispa>
    private var camino = Camino(0f, 1280f)

    init {
        // el mismo sorteo del computador: las mismas chispas cada vez
        var n = 2463534242u
        fun azar(): Double { n = n xor (n shl 13); n = n xor (n shr 17); n = n xor (n shl 5); return n.toDouble() / 4294967296.0 }
        chispas = List(96) {
            val angulo = azar() * 2 * PI; val v = 260 + azar().pow(1.5) * 980; val vida = .3 + azar() * .55; val inicio = azar() * .12
            Chispa(cos(angulo) * v * 1.35, sin(angulo) * v * .55 - 30, vida, inicio, .9 + azar() * 1.2)
        }
    }

    /** Dibuja un instante de la animación. */
    fun DrawScope.mostrar(t: Double) {
        if (size.width < 8 || size.height < 8) return
        val e = min(size.width / 1280f, size.height / 720f)
        val dx = (size.width - 1280 * e) / 2; val dy = (size.height - 720 * e) / 2
        if (camino.izq != -dx / e) camino = Camino(-dx / e, 1280 + dx / e)
        withTransform({ translate(dx, dy); scale(e, e, Offset.Zero) }) {
            linea(t, camino)
            if (t > LETRAS) palabra(t)
        }
    }

    private fun trazo(ancho: Double, redondo: Boolean = true) = Stroke(ancho.toFloat(), cap = if (redondo) StrokeCap.Round else StrokeCap.Butt, join = StrokeJoin.Round)

    private fun DrawScope.linea(t: Double, r: Camino) {
        val punta = r.largo * t / CRUCE
        r.tramo(r.inicioLogo, min(punta, r.finLogo))?.let { logo ->
            repeat(5) { j -> drawPath(logo, VERDE.copy(alpha = .028f), style = trazo(21.4 + j * 5.6)) }
            drawPath(logo, VERDE, style = trazo(18.2))
        }
        if (punta - 1000 >= r.largo) return
        // la cola: cada capa es más corta que la anterior, y al sumarse se apaga hacia atrás
        fun capas(n: Int, largo: Double, curva: Double, extra: Double, lado: Double, color: Color, estilo: (Int) -> Stroke) {
            for (j in 0 until n) r.tramo(punta - largo * (1 - j.toDouble() / n).pow(curva) - extra, punta, lado)?.let { drawPath(it, color, style = estilo(j)) }
        }
        val tubo = trazo(13.0, false); val borde = trazo(2.2)
        capas(16, 1000.0, 1.6, 0.0, 0.0, VERDE.copy(alpha = .044f)) { tubo }
        capas(8, 620.0, 1.6, 12.0, 0.0, VERDE.copy(alpha = .047f)) { trazo(21.3 + it * 5.2) }
        capas(16, 1000.0, 1.7, 6.0, -7.6, CLARO.copy(alpha = .134f)) { borde }
        capas(16, 1000.0, 1.7, 6.0, 7.6, CLARO.copy(alpha = .134f)) { borde }
        if (punta < r.largo) r.punto(punta).let { drawCircle(halo(it, 46f, .92, .47 to .16f, .20 to .45f), 46f, it) }
    }

    private fun DrawScope.palabra(t: Double) {
        val k = t - LETRAS
        val r = 330 * (1 - (1 - lim(k / ABRE)).pow(2.2)) + 6; val izq = 640 - r; val der = 640 + r; val f = 70.0
        fun abierto(a: Double) = franja(VERDE, izq - f to 0.0, izq to a, der to a, der + f to 0.0)
        fun contorno(b: Brush, ancho: Double) = drawPath(letras, b, style = Stroke(ancho.toFloat(), join = if (ancho < 3) StrokeJoin.Miter else StrokeJoin.Round, miter = 10f))

        // el frente que las abre va encendido y se calma
        val s = lim((k - ABRE * .55) / .42); val fuerza = 1 - s * s * (3 - 2 * s)
        if (fuerza > 0) {
            val luz = franja(VERDE, izq - f to 0.0, izq + 10 to .084 * fuerza, 640.0 to .032 * fuerza, der - 10 to .084 * fuerza, der + f to 0.0)
            repeat(5) { contorno(luz, 4.9 + it * 7.6) }
        }
        val tenue = abierto(.025)
        repeat(5) { contorno(tenue, 3.0 + it * 5.2) }
        drawPath(letras, abierto(1.0))
        if (fuerza > 0) contorno(franja(CLARO, izq - f to 0.0, izq + 20 to fuerza, 640 - r * .25 to .25 * fuerza, 640 + r * .25 to .25 * fuerza, der - 20 to fuerza, der + f to 0.0), 2.2)

        // un reflejo que las recorre
        val b = (t - REFLEJO) / .42
        if (b > 0 && b < 1) {
            val x = 260 + b * 760
            LUZ_REFLEJO.forEach { (ancho, a) -> contorno(franja(if (ancho < 3) CLARO else VERDE, x - 120 to 0.0, x to a, x + 60 to 0.0), ancho.toDouble()) }
        }

        // el destello y sus chispas
        val d = k / .34
        val centro = Offset(640f, 512f)
        if (d < 1) {
            val radio = (190 * (.45 + 1.25 * (1 - (1 - d).pow(3)))).toFloat(); val a = (1 - d).pow(1.6)
            scale(1f, .5f, centro) { drawCircle(halo(centro, radio, a, .55 * a to .12f, .235 * a to .42f), radio, centro) }
        }
        chispas.forEach { q ->
            val u = (k - q.inicio) / q.vida
            if (u <= 0 || u >= 1) return@forEach
            fun donde(v: Double): Offset { val z = (1 - exp(-3.2 * v)) / 3.2; return Offset((640 + q.x * z).toFloat(), (512 + q.y * z + 90 * v * v).toFloat()) }
            val p = donde(u * q.vida); val cola = donde(max(0.0, u * q.vida - .028)); val a = (1 - u).pow(1.2)
            drawLine(VERDE.copy(alpha = (.16 * a).toFloat()), cola, p, (q.grosor * 5).toFloat(), StrokeCap.Round)
            drawLine(CLARO.copy(alpha = a.toFloat()), cola, p, q.grosor.toFloat(), StrokeCap.Round)
        }
    }

    private fun lim(v: Double) = v.coerceIn(0.0, 1.0)

    /** Un color que cambia de fuerza de izquierda a derecha. Cada parada no puede ir antes que la anterior: al empezar, el frente es más angosto que su borde. */
    private fun franja(c: Color, vararg paradas: Pair<Double, Double>): Brush {
        val a = paradas.first().first; val b = paradas.last().first
        var van = 0f
        val puestas = Array(paradas.size) { i -> van = max(van, ((paradas[i].first - a) / (b - a)).toFloat().coerceIn(0f, 1f)); van to c.copy(alpha = lim(paradas[i].second).toFloat()) }
        return Brush.horizontalGradient(*puestas, startX = a.toFloat(), endX = b.toFloat())
    }

    /** Una luz redonda: clara en el centro, verde hacia afuera. */
    private fun halo(centro: Offset, radio: Float, alfa: Double, medio: Pair<Double, Float>, lejos: Pair<Double, Float>) = Brush.radialGradient(
        0f to CLARO.copy(alpha = lim(alfa).toFloat()), medio.second to CLARO.copy(alpha = lim(medio.first).toFloat()), lejos.second to VERDE.copy(alpha = lim(lejos.first).toFloat()), 1f to VERDE.copy(alpha = 0f), center = centro, radius = radio)

    /** El camino de la línea, de borde a borde. Los puntos se nombran por su distancia desde el inicio. */
    private class Camino(val izq: Float, der: Float) {
        private val p = listOf(izq - 20 to 369f, 432f to 369f, 432f to 283f, 555f to 283f, 555f to 197f, 640f to 197f, 640f to 369f, 726f to 369f, 726f to 283f, 848f to 283f, 848f to 369f, der + 20 to 369f).map { Offset(it.first, it.second) }
        private val s = DoubleArray(p.size).also { for (i in 1 until p.size) it[i] = it[i - 1] + hypot((p[i].x - p[i - 1].x).toDouble(), (p[i].y - p[i - 1].y).toDouble()) }
        val largo get() = s.last()
        val inicioLogo get() = s[2]
        val finLogo get() = s[9]
        private val dir = List(p.size - 1) { (p[it + 1] - p[it]) / (s[it + 1] - s[it]).toFloat() }
        private fun normal(d: Offset) = Offset(-d.y, d.x)
        private fun por(a: Offset, b: Offset) = a.x * b.x + a.y * b.y

        fun punto(a: Double): Offset { var i = 0; while (i < p.size - 2 && s[i + 1] <= a) i++; return p[i] + dir[i] * (a - s[i]).toFloat() }

        /** El trazo entre dos distancias, corrido hacia un lado. Por fuera dobla en curva; por dentro, en esquina. */
        fun tramo(desde: Double, hasta: Double, corrido: Double = 0.0): Path? {
            val a = max(desde, 0.0); val b = min(hasta, largo); val lado = corrido.toFloat()
            if (b - a < .5) return null
            val g = Path()
            var vacio = true
            for (i in 0 until p.size - 1) {
                val s0 = s[i]; val s1 = s[i + 1]
                if (s1 <= a || s0 >= b) continue
                val d = dir[i]; val n = normal(d)
                var quita0 = 0.0; var quita1 = 0.0; var fuera = false; var otra = Offset.Zero
                if (lado != 0f && i > 0 && por(normal(dir[i - 1]), d) * lado > 0) quita0 = abs(corrido)
                if (lado != 0f && i < p.size - 2) { otra = normal(dir[i + 1]); if (por(otra, d) * lado < 0) quita1 = abs(corrido) else fuera = true }
                val u = max(a - s0, quita0); val v = min(b - s0, s1 - s0 - quita1)
                if (v < u) continue
                fun a(o: Offset) { if (vacio) g.moveTo(o.x, o.y) else g.lineTo(o.x, o.y); vacio = false }
                a(p[i] + d * u.toFloat() + n * lado); a(p[i] + d * v.toFloat() + n * lado)
                if (!fuera || b <= s1) continue
                a(p[i + 1] + (n * .866f + otra * .5f) * lado); a(p[i + 1] + (n * .5f + otra * .866f) * lado)
            }
            return if (vacio) null else g
        }
    }
}
