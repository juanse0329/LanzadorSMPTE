package cueline.tablet

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp

/** Línea gráfica de la tablet. Los colores, letras y radios solo se definen aquí. */
object Tono {
    val fondo = Color(0xFF0E1311)
    val verde = Color(0xFF5CEB9A)
    val verdeClaro = Color(0xFF7CF0AE)
    val tinta = Color(0xFF07301A)
    val ambar = Color(0xFFFFC15C)
    val tintaAmbar = Color(0xFF3A2500)
    val falla = Color(0xFFFF9A9A)
    val texto = Color(0xFFF1F6F3)
    val suave = Color(0xFFBACBC1)
    /** Fondo de listas y campos. Color puesto por el Product Owner en el diseño. */
    val campo = Color(0xFF06222E)
    val bordeCampo = Color(0x387FCDEF)
    val boton = Color(0x1CEBFFF4)
    val hueco = Color(0x73050C09)
}

object Radio {
    val panel = 14.dp
    val boton = 9.dp
}

val Letra = FontFamily(Font(R.font.figtree_500, FontWeight.Medium), Font(R.font.figtree_600, FontWeight.SemiBold), Font(R.font.figtree_700, FontWeight.Bold))
val Numeros = FontFamily(Font(R.font.jetbrains_semibold, FontWeight.SemiBold), Font(R.font.jetbrains_bold, FontWeight.Bold))

fun color(hex: String): Color = try { Color(android.graphics.Color.parseColor(hex)) } catch (_: IllegalArgumentException) { Color.Gray }
