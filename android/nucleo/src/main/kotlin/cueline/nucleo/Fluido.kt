package cueline.nucleo

import kotlin.math.abs
import kotlin.math.floor

/**
 * Completa los cuadros entre un aviso y otro del computador. Llegan unos 16 por segundo, a veces juntos por el wifi, y el
 * SMPTE tiene hasta 30 cuadros. Solo es para mostrar la hora: los cues los lanza el computador con la suya.
 * Los tiempos van en milésimas del reloj del computador.
 */
class Fluido {
    private var hora: String? = null
    private var fps = 30
    private var cuadro = 0L
    private var cambio = 0.0       // cuándo avanzó por última vez
    private var visto = 0.0        // cuándo se midió el último aviso
    private var base = 0.0         // cuadro estimado en «visto», con decimales
    private var corre = false
    private var mostrado = Long.MIN_VALUE

    @Synchronized fun poner(nueva: String?, ms: Double, cuadros: Int, sinSenal: Boolean) {
        val c = try { nueva?.let { Tc.leer(it).cuadros(cuadros) } } catch (_: Falla) { null }
        val lleva = ms - visto
        if (c == null || hora == null || cuadros != fps || lleva < 0) { hora = nueva; fps = cuadros; corre = false; cuadro = c ?: 0; cambio = ms; visto = ms; base = cuadro + .5; mostrado = Long.MIN_VALUE; return }
        val esperado = base + lleva * fps / 1000
        val avanza = c > cuadro && !sinSenal
        val error = c + .5 - esperado
        when {
            // va parejo: se corrige poco a poco, para que no se note
            corre && avanza && abs(error) < 4 -> base = esperado + error * .15
            avanza && c - cuadro < fps -> { base = c + .5; corre = true; mostrado = Long.MIN_VALUE }
            // un aviso repetido puede ser casualidad; si sigue quieto, el SMPTE se detuvo
            corre && c == cuadro && !sinSenal && ms - cambio < 120 -> base = esperado
            else -> { base = c + .5; corre = false; mostrado = Long.MIN_VALUE }
        }
        if (c != cuadro) cambio = ms
        cuadro = c; hora = nueva; visto = ms
    }

    /** La hora que se debe ver ahora. Si dejan de llegar avisos, sigue un cuarto de segundo y espera. */
    @Synchronized fun ver(ms: Double): String? {
        if (!corre) return hora
        val x = floor(base + (ms - visto).coerceIn(0.0, 250.0) * fps / 1000).toLong()
        // una corrección pequeña no la devuelve
        mostrado = if (mostrado - x in 1..3) mostrado else x
        return Tc.deCuadros(mostrado, fps).toString()
    }
}
