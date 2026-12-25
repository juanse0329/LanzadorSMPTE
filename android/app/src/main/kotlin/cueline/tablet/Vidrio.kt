package cueline.tablet

import androidx.compose.ui.layout.layout
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.CompositingStrategy
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.runtime.mutableFloatStateOf
import android.graphics.RuntimeShader
import android.os.Build
import androidx.annotation.RequiresApi
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.ShaderBrush
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.toSize

/** Lo que hay detrás de los vidrios: el tamaño de la pantalla y el color de la canción que suena. */
class Ambiente {
    var tam by mutableStateOf(Size(1f, 1f))
    var cancion by mutableStateOf(Color(0xFF1D5A70))
    /** Cuánto se ve la línea del logo en el fondo. Aparece al terminar la entrada. */
    var onda by mutableFloatStateOf(0f)
}
val LocalAmbiente = compositionLocalOf { Ambiente() }

/**
 * El vidrio dobla la luz en sus bordes y desenfoca lo que tiene detrás. Como el fondo es un dibujo calculado,
 * cada vidrio lo vuelve a calcular en el punto desviado: no captura la pantalla ni la frena.
 */
private const val FONDO = """
uniform float2 raiz; uniform float3 cancion; uniform float den; uniform float onda;
float tramo(float2 p, float2 a, float2 b) { float2 d = b - a; return length(p - a - d * clamp(dot(p - a, d) / dot(d, d), 0.0, 1.0)); }
float3 fondo(float2 p, float detalle) {
    float2 u = p / raiz; float a = raiz.x / raiz.y;
    float3 c = float3(0.055, 0.075, 0.067);
    float2 v = (u - float2(0.08, 0.02)) * float2(a, 1.0);
    c += float3(0.04, 0.27, 0.155) * exp(-dot(v, v) * 2.6);
    v = (u - float2(0.97, 1.0)) * float2(a, 1.0);
    c += cancion * 0.30 * exp(-dot(v, v) * 1.9);
    v = (u - float2(0.46, 1.08)) * float2(a, 1.0);
    c += float3(0.035, 0.20, 0.12) * exp(-dot(v, v) * 4.5);
    float2 e = raiz;
    float d = tramo(p, float2(0.0, 0.585) * e, float2(0.26, 0.585) * e);
    d = min(d, tramo(p, float2(0.26, 0.585) * e, float2(0.26, 0.235) * e));
    d = min(d, tramo(p, float2(0.26, 0.235) * e, float2(0.485, 0.235) * e));
    d = min(d, tramo(p, float2(0.485, 0.235) * e, float2(0.485, 0.9) * e));
    d = min(d, tramo(p, float2(0.485, 0.9) * e, float2(0.705, 0.9) * e));
    d = min(d, tramo(p, float2(0.705, 0.9) * e, float2(0.705, 0.585) * e));
    d = min(d, tramo(p, float2(0.705, 0.585) * e, float2(1.0, 0.585) * e)) / den;
    float nitida = 0.5 * smoothstep(2.6, 1.4, d) + 0.13 * exp(-d * 0.13);
    float borrosa = 0.075 * exp(-d * d / 1100.0);
    return c + onda * float3(0.36, 0.92, 0.60) * mix(borrosa, nitida, detalle);
}
"""
private const val ESCENA = FONDO + "half4 main(float2 p) { return half4(half3(fondo(p, 1.0)), 1.0); }"
private const val VIDRIO = FONDO + """
uniform float2 tam; uniform float2 pos; uniform float radio; uniform float velo; uniform float nitido; uniform float brillo;
half4 main(float2 q) {
    float2 m = tam * 0.5; float2 h = q - m; float2 g = abs(h) - m + radio;
    float d = min(max(g.x, g.y), 0.0) + length(max(g, float2(0.0))) - radio;
    float2 s = float2(h.x < 0.0 ? -1.0 : 1.0, h.y < 0.0 ? -1.0 : 1.0);
    float2 n = (g.x > 0.0 && g.y > 0.0) ? s * g / max(length(g), 0.001) : (g.x > g.y ? float2(s.x, 0.0) : float2(0.0, s.y));
    // el desvío (9) es menor que un tercio de la franja (30): así cada punto del fondo se ve una sola vez
    float t = clamp(1.0 + d / (30.0 * den), 0.0, 1.0);
    float lente = t * t * t;
    float3 c = fondo(pos + q - n * lente * 9.0 * den, lente * nitido) * brillo;
    c = c * 1.12 + velo * float3(0.92, 1.0, 0.96) * (1.0 - 0.45 * clamp(q.y / tam.y, 0.0, 1.0));
    float luz = dot(n, float2(-0.45, -0.893));
    float filo = smoothstep(-1.5 * den, -0.3 * den, d);
    c += filo * (0.09 + 0.34 * max(luz, 0.0) + 0.13 * max(-luz, 0.0));
    c += lente * 0.07 * abs(luz);
    return half4(half3(clamp(c, 0.0, 1.0)), 1.0);
}
"""

@RequiresApi(33)
private fun RuntimeShader.fondo(a: Ambiente, den: Float) {
    setFloatUniform("raiz", a.tam.width, a.tam.height)
    setFloatUniform("cancion", a.cancion.red, a.cancion.green, a.cancion.blue)
    setFloatUniform("den", den)
    setFloatUniform("onda", a.onda)
}

@Composable
fun Escena(contenido: @Composable () -> Unit) {
    val a = LocalAmbiente.current
    val sombra = remember { if (Build.VERSION.SDK_INT >= 33) RuntimeShader(ESCENA) else null }
    Box(Modifier.fillMaxSize().onSizeChanged { if (it.width > 0 && it.height > 0) a.tam = it.toSize() }.drawBehind {
        if (Build.VERSION.SDK_INT >= 33 && sombra != null) { sombra.fondo(a, density); drawRect(ShaderBrush(sombra)) } else fondoSimple(a)
    }) { contenido() }
}

/** Para Android 12 o anterior: el mismo paisaje, sin la lente. */
private fun DrawScope.fondoSimple(a: Ambiente) {
    drawRect(Tono.fondo)
    drawRect(Brush.radialGradient(listOf(Color(0xFF1C6A43), Color.Transparent), Offset(size.width * .08f, 0f), size.width * .5f))
    drawRect(Brush.radialGradient(listOf(a.cancion.copy(alpha = .36f), Color.Transparent), Offset(size.width, size.height), size.width * .55f))
    val y = size.height; val x = size.width
    val onda = Path().apply { moveTo(0f, .585f * y); lineTo(.26f * x, .585f * y); lineTo(.26f * x, .235f * y); lineTo(.485f * x, .235f * y); lineTo(.485f * x, .9f * y); lineTo(.705f * x, .9f * y); lineTo(.705f * x, .585f * y); lineTo(x, .585f * y) }
    drawPath(onda, Tono.verde.copy(alpha = .1f * a.onda), style = Stroke(16.dp.toPx(), join = StrokeJoin.Round))
    drawPath(onda, Tono.verde.copy(alpha = .4f * a.onda), style = Stroke(4.dp.toPx(), join = StrokeJoin.Round))
}

/** Convierte un contenedor en una placa de vidrio. encima: es una ventana, y lo que tiene detrás ya está difuminado y oscuro. */
fun Modifier.vidrio(radio: Dp = Radio.panel, velo: Float = 0.045f, encima: Boolean = false): Modifier = composed {
    val a = LocalAmbiente.current
    var pos by remember { mutableStateOf(Offset.Zero) }
    val sombra = remember { if (Build.VERSION.SDK_INT >= 33) RuntimeShader(VIDRIO) else null }
    onGloballyPositioned { pos = it.positionInRoot() }.drawBehind {
        val r = CornerRadius(radio.toPx())
        if (Build.VERSION.SDK_INT >= 33 && sombra != null) {
            sombra.fondo(a, density)
            sombra.setFloatUniform("tam", size.width, size.height)
            sombra.setFloatUniform("pos", pos.x, pos.y)
            sombra.setFloatUniform("radio", radio.toPx())
            sombra.setFloatUniform("velo", velo)
            sombra.setFloatUniform("nitido", if (encima) 0f else 1f)
            sombra.setFloatUniform("brillo", if (encima) .62f else 1f)
            drawRoundRect(ShaderBrush(sombra), cornerRadius = r)
        } else {
            drawRoundRect(Color(0xE6172420), cornerRadius = r)
            drawRoundRect(Brush.verticalGradient(listOf(Color(0x26FFFFFF), Color(0x0AFFFFFF))), cornerRadius = r)
            drawRoundRect(Brush.verticalGradient(listOf(Color(0x66FFFFFF), Color(0x1AFFFFFF))), cornerRadius = r, style = Stroke(1.dp.toPx()))
        }
    }
}

/** Vidrio delgado para botones: van encima de una placa, así que solo la aclaran y llevan su filo de luz. */
fun Modifier.vidrioFino(color: Color = Tono.boton, radio: Dp = Radio.boton): Modifier = drawBehind {
    val r = CornerRadius(radio.toPx())
    val w = 1.dp.toPx()
    drawRoundRect(color, cornerRadius = r)
    drawRoundRect(Brush.verticalGradient(listOf(Color(0x59FFFFFF), Color(0x14FFFFFF))), Offset(w / 2, w / 2), Size(size.width - w, size.height - w), r, style = Stroke(w))
}

/** El color de la canción: una luz suave que entra por el borde izquierdo de su placa. */
fun Modifier.luz(color: Color, radio: Dp = Radio.panel, ancho: Dp = 130.dp): Modifier = drawBehind {
    val w = ancho.toPx().coerceAtMost(size.width)
    val r = CornerRadius(radio.toPx())
    drawRoundRect(Brush.horizontalGradient(0f to color.copy(alpha = .62f), .12f to color.copy(alpha = .40f), .4f to color.copy(alpha = .14f), 1f to color.copy(alpha = 0f), startX = 0f, endX = w), cornerRadius = r)
}

/**
 * Lo que se desliza se desvanece al salir de su zona, no dentro de ella: arriba y abajo son los espacios libres
 * que rodean la lista, y la lista debe traer ese mismo espacio como margen de su contenido.
 */
fun Modifier.desvanecido(arriba: Dp, abajo: Dp = arriba): Modifier =
    graphicsLayer { compositingStrategy = CompositingStrategy.Offscreen }.drawWithContent {
        drawContent()
        val a = arriba.toPx(); val b = abajo.toPx()
        if (a > 0f) drawRect(Brush.verticalGradient(listOf(Color.Transparent, Color.Black), 0f, a), size = Size(size.width, a), blendMode = BlendMode.DstIn)
        if (b > 0f) drawRect(Brush.verticalGradient(listOf(Color.Black, Color.Transparent), size.height - b, size.height), Offset(0f, size.height - b), Size(size.width, b), blendMode = BlendMode.DstIn)
    }

/** Ocupa también el margen que su contenedor deja debajo. */
fun Modifier.hastaElBorde(abajo: Dp): Modifier = layout { m, c ->
    val p = m.measure(if (c.hasBoundedHeight) c.copy(maxHeight = c.maxHeight + abajo.roundToPx(), minHeight = 0) else c)
    layout(p.width, (p.height - abajo.roundToPx()).coerceAtLeast(0)) { p.place(0, 0) }
}
