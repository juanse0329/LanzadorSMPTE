package cueline.nucleo

import kotlin.math.floor
import kotlin.math.pow

/** El blanco de la app. */
const val BLANCO = "#F1F6F3"

/**
 * El color de la cuenta regresiva: el de la canción, aclarado hasta que se lea bien sobre fondo oscuro.
 * Si la canción es roja, naranja o amarilla queda blanco, para que no parezca una falla ni un aviso.
 */
fun colorDeCuenta(cancion: String): String {
    val n = cancion.removePrefix("#").takeIf { it.length == 6 || it.length == 8 }?.takeLast(6)?.toIntOrNull(16) ?: return BLANCO
    val c = listOf(n shr 16 and 255, n shr 8 and 255, n and 255).map { it / 255.0 }
    val (r, g, b) = c
    val alto = c.max(); val rango = alto - c.min()
    if (alto > 0 && rango / alto > .25) {
        val giro = 60 * when (alto) { r -> ((g - b) / rango + 6) % 6; g -> (b - r) / rango + 2; else -> (r - g) / rango + 4 }
        if (giro >= 345 || giro < 65) return BLANCO
    }
    for (paso in 3..10) {
        val x = c.map { it + (1 - it) * paso / 10 }
        val (lr, lg, lb) = x.map { if (it <= .04045) it / 12.92 else ((it + .055) / 1.055).pow(2.4) }
        if (.2126 * lr + .7152 * lg + .0722 * lb >= .4) return "#" + x.joinToString("") { "%02X".format(floor(it * 255 + .5).toInt()) }
    }
    return BLANCO
}
