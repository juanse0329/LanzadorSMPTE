package cueline.nucleo

import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

data class Proximo(val nombre: String, val id: String, val falta: Double)

/**
 * Decide qué cue toca según la hora. Sigue las reglas de Motor.cs, pero solo sirve para el modo demo:
 * cuando la tablet se conecte a un computador, quien decide es el computador.
 */
class Motor(private val lanzar: (Cancion, List<Cue>) -> Unit, private val anotar: (Nivel, String) -> Unit) {
    private class Marca(val cue: Cue, val desfase: Tc)
    private class Tramo(val c: Cancion, val inicio: Tc, val duracion: Tc?, val cues: List<Marca>)

    private var tramos = emptyList<Tramo>()
    private val hechos = HashSet<String>()
    private var previo: Double? = null
    private var previoReloj = Double.NEGATIVE_INFINITY
    private var seguidos = 0
    private var cueHora = 0.0
    private var devuelto = true

    /** El reloj lleva 5 segundos detenido: los controles y los videos marcados vuelven a su estado inicial. */
    var alDetenerse: () -> Unit = {}
    /** Se salió de una canción. */
    var alTerminar: (String) -> Unit = {}
    var fps = 30
    var automatico = false
    var estable = 0.3
    var duracionMaxima = 600.0
    var sinSenal = true; private set
    var hora: Tc? = null; private set
    var ultimo: Double? = null; private set
    var actual: String? = null; private set
    var cueActual: String? = null; private set
    var vuelta = 0; private set
    var cueBloqueado = false; private set
    var perdidas = 0; private set
    var saltos = 0; private set
    val cueHace: Double get() = max(0.0, (ultimo ?: 0.0) - cueHora)
    fun enPausa(reloj: Double) = sinSenal && reloj - previoReloj > PAUSA

    fun poner(canciones: List<Cancion>) {
        tramos = canciones.filter { it.activa }.map { c ->
            Tramo(c, Tc.leer(c.inicio), c.duracion?.takeIf { it.isNotBlank() }?.let(Tc::leer),
                c.cues.filter { it.activo && !it.pendiente }.map { Marca(it, Tc.leer(it.desfase)) }.sortedBy { it.desfase.segundos(30) })
        }.sortedBy { it.inicio.segundos(30) }
        // editar en vivo nunca dispara nada por sí solo
        val u = ultimo ?: return
        val t = buscar(u)
        actual = t?.c?.id
        hechos.clear()
        val pasados = t?.cues?.filter { horaDe(t, it) <= u + 1e-6 } ?: emptyList()
        pasados.forEach { hechos.add(it.cue.id) }
        cueActual = pasados.lastOrNull()?.cue?.id
    }

    private fun horaDe(t: Tramo, q: Marca) = t.inicio.segundos(fps) + q.desfase.segundos(fps)

    private fun ventana(i: Int): Pair<Double, Double> {
        val t = tramos[i]
        val a = t.inicio.segundos(fps)
        var b = a + (t.duracion?.segundos(fps) ?: max(duracionMaxima, t.cues.lastOrNull()?.let { it.desfase.segundos(fps) + 60 } ?: 0.0))
        if (i + 1 < tramos.size) b = min(b, tramos[i + 1].inicio.segundos(fps))
        return a to b
    }

    /** Segundo en que termina una canción activa. */
    fun finDe(id: String): Double? = tramos.indexOfFirst { it.c.id == id }.takeIf { it >= 0 }?.let { ventana(it).second }

    private fun buscar(t: Double): Tramo? {
        for (i in tramos.indices.reversed()) {
            val (a, b) = ventana(i)
            if (t >= a - 1e-6) return if (t < b - 1e-6) tramos[i] else null
        }
        return null
    }

    fun siguiente(): Proximo? {
        val u = ultimo ?: return null
        if (sinSenal) return null
        for (i in tramos.indices) {
            val fin = ventana(i).second
            if (fin <= u) continue
            for (q in tramos[i].cues) {
                val a = horaDe(tramos[i], q)
                if (a > u && a < fin) return Proximo(nombre(tramos[i].c, q.cue), q.cue.id, a - u)
            }
        }
        return null
    }

    fun pulso(reloj: Double) {
        val quieto = reloj - previoReloj
        if (!devuelto && quieto > GRACIA) { devuelto = true; alDetenerse() }
        if (sinSenal || quieto <= PERDIDA) return
        sinSenal = true
        seguidos = 0
        perdidas++
        anotar(Nivel.Aviso, "Se perdió la señal SMPTE. Los videos siguen como están.")
    }

    private fun salto(tc: Tc) {
        saltos++
        anotar(Nivel.Aviso, "El SMPTE saltó de $hora a $tc")
    }

    fun cuadro(tc: Tc, reloj: Double, cuadrosPorSegundo: Int) {
        pulso(reloj)
        if (cuadrosPorSegundo > 0) fps = cuadrosPorSegundo
        val t = tc.segundos(fps)
        val paso = t - (previo ?: Double.NEGATIVE_INFINITY)
        if (seguidos > 0 && paso > 0 && paso <= 4.5 / fps) {
            seguidos++
            // antes de tener señal estable es el arranque de la canción, no un salto
            if (paso > 1.5 / fps && !(tc.f == 2 && tc.s == 0) && !sinSenal) salto(tc)
        } else {
            if (seguidos > 0 && !sinSenal) salto(tc)
            seguidos = 1
        }
        previo = t; previoReloj = reloj; hora = tc
        if (seguidos < max(3, (estable * fps).roundToInt())) return
        if (sinSenal) {
            sinSenal = false
            anotar(Nivel.Info, "Señal SMPTE estable en $tc ($fps fps)")
        }
        val atras = ultimo?.let { t < it - RETROCESO } ?: false
        devuelto = false
        ultimo = t
        val tramo = buscar(t)
        val otra = tramo?.c?.id != actual
        if (otra) actual?.let(alTerminar)
        if (otra || atras) hechos.clear()
        actual = tramo?.c?.id
        if (tramo == null) { cueActual = null; return }
        val toca = ArrayList<Cue>()
        for (q in tramo.cues) {
            val h = horaDe(tramo, q)
            if (h > t + 1e-6) break
            cueActual = q.cue.id
            cueHora = h
            if (hechos.add(q.cue.id)) toca.add(q.cue)
        }
        if (hechos.isEmpty()) cueActual = null
        if (toca.isEmpty() && !(atras && !otra)) return
        vuelta++
        cueBloqueado = !automatico
        if (toca.isEmpty()) return
        if (automatico) lanzar(tramo.c, toca) else anotar(Nivel.Aviso, "BLOQUEADO: no se lanzó «${nombre(tramo.c, toca.last())}»")
    }

    fun reiniciarConteo() { perdidas = 0; saltos = 0 }

    companion object {
        const val PERDIDA = 0.5
        const val GRACIA = 5.0
        const val PAUSA = 10.0
        const val RETROCESO = 0.2
        fun nombre(c: Cancion, q: Cue) = if (q.nombre.isEmpty() || q.nombre == c.nombre) c.nombre else "${c.nombre}, ${q.nombre}"
    }
}
