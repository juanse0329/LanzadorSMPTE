package cueline.nucleo

/** Un dato que la persona escribió mal. El mensaje se muestra tal cual. */
class Falla(mensaje: String) : Exception(mensaje)

/** Una hora de timecode: horas, minutos, segundos y cuadros. Mismas reglas que Tc.cs del computador. */
data class Tc(val h: Int, val m: Int, val s: Int, val f: Int) {
    fun segundos(fps: Int): Double = h * 3600 + m * 60 + s + f.toDouble() / fps
    fun cuadros(fps: Int): Long = (h * 3600L + m * 60 + s) * fps + f
    fun mas(otro: Tc, fps: Int) = deCuadros(cuadros(fps) + otro.cuadros(fps), fps)
    fun menos(otro: Tc, fps: Int) = deCuadros(cuadros(fps) - otro.cuadros(fps), fps)
    override fun toString() = listOf(h, m, s, f).joinToString(":") { it.toString().padStart(2, '0') }

    companion object {
        private val forma = Regex("""^(\d{1,2}):(\d{1,2}):(\d{1,2})(?:[:;.](\d{1,2}))?$""")

        fun leer(texto: String?): Tc {
            val m = forma.matchEntire((texto ?: "").trim()) ?: throw Falla("«${texto ?: ""}» no es una hora válida. Usa HH:MM:SS:FF.")
            fun g(i: Int) = m.groupValues[i].ifEmpty { "0" }.toInt()
            val t = Tc(g(1), g(2), g(3), g(4))
            if (t.h > 23 || t.m > 59 || t.s > 59 || t.f > 29) throw Falla("«$texto» está fuera de rango.")
            return t
        }

        fun deCuadros(c: Long, fps: Int): Tc {
            val x = Math.floorMod(c, 86400L * fps)
            val s = (x / fps).toInt()
            return Tc(s / 3600, s / 60 % 60, s % 60, (x % fps).toInt())
        }
    }
}
