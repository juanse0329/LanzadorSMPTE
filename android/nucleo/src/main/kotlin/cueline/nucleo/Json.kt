package cueline.nucleo

/** JSON con lo que trae Kotlin: Map, List, String, Long, Double, Boolean y null. */
object Json {
    fun leer(t: String): Any? {
        val l = Lector(t)
        val v = l.valor(0)
        l.espacios()
        if (l.i < t.length) l.mal()
        return v
    }

    fun escribir(v: Any?): String = StringBuilder().also { poner(it, v) }.toString()

    private fun poner(s: StringBuilder, v: Any?) {
        when (v) {
            null -> s.append("null")
            is String -> texto(s, v)
            is Boolean, is Int, is Long -> s.append(v)
            is Number -> { val d = v.toDouble(); require(d.isFinite()) { "número" }; if (d % 1.0 == 0.0 && d in -1e15..1e15) s.append(d.toLong()) else s.append(d) }
            is Map<*, *> -> { s.append('{'); var n = 0; for ((k, x) in v) { if (n++ > 0) s.append(','); texto(s, k as String); s.append(':'); poner(s, x) }; s.append('}') }
            is Iterable<*> -> { s.append('['); var n = 0; for (x in v) { if (n++ > 0) s.append(','); poner(s, x) }; s.append(']') }
            else -> error("no se escribe ${v::class}")
        }
    }

    private fun texto(s: StringBuilder, v: String) {
        s.append('"')
        for (c in v) when {
            c == '"' -> s.append("\\\"")
            c == '\\' -> s.append("\\\\")
            c == '\n' -> s.append("\\n")
            c < ' ' || c == '\u2028' || c == '\u2029' || c.isSurrogate() -> s.append("\\u%04x".format(java.util.Locale.ROOT, c.code))
            else -> s.append(c)
        }
        s.append('"')
    }

    private class Lector(val t: String) {
        var i = 0
        fun mal(): Nothing = throw Falla("No se entiende el JSON en la posición $i.")
        fun espacios() { while (i < t.length && t[i] in " \t\r\n") i++ }
        private fun espera(c: Char) { espacios(); if (i >= t.length || t[i] != c) mal(); i++ }
        private fun palabra(p: String) { if (!t.startsWith(p, i)) mal(); i += p.length }

        fun valor(hondo: Int): Any? {
            if (hondo > 60) mal()
            espacios()
            if (i >= t.length) mal()
            return when (t[i]) {
                '{' -> {
                    i++; val m = LinkedHashMap<String, Any?>(); espacios()
                    if (i < t.length && t[i] == '}') { i++; return m }
                    while (true) {
                        espacios(); if (i >= t.length || t[i] != '"') mal()
                        val k = texto(); espera(':'); m[k] = valor(hondo + 1); espacios()
                        if (i < t.length && t[i] == ',') i++ else { espera('}'); return m }
                    }
                    @Suppress("UNREACHABLE_CODE") m
                }
                '[' -> {
                    i++; val l = ArrayList<Any?>(); espacios()
                    if (i < t.length && t[i] == ']') { i++; return l }
                    while (true) { l.add(valor(hondo + 1)); espacios(); if (i < t.length && t[i] == ',') i++ else { espera(']'); return l } }
                    @Suppress("UNREACHABLE_CODE") l
                }
                '"' -> texto()
                't' -> { palabra("true"); true }
                'f' -> { palabra("false"); false }
                'n' -> { palabra("null"); null }
                else -> numero()
            }
        }

        private fun numero(): Any {
            val a = i
            while (i < t.length && (t[i].isDigit() || t[i] in "+-.eE")) i++
            val x = t.substring(a, i)
            return x.toLongOrNull() ?: x.toDoubleOrNull() ?: mal()
        }

        private fun texto(): String {
            i++
            val s = StringBuilder()
            while (true) {
                if (i >= t.length) mal()
                when (val c = t[i++]) {
                    '"' -> return s.toString()
                    '\\' -> {
                        if (i >= t.length) mal()
                        when (val e = t[i++]) {
                            'n' -> s.append('\n'); 't' -> s.append('\t'); 'r' -> s.append('\r'); 'b' -> s.append('\b'); 'f' -> s.append('\u000C')
                            'u' -> { if (i + 4 > t.length) mal(); s.append((t.substring(i, i + 4).toIntOrNull(16) ?: mal()).toChar()); i += 4 }
                            else -> s.append(e)
                        }
                    }
                    else -> s.append(c)
                }
            }
        }
    }
}

typealias Datos = Map<String, Any?>
@Suppress("UNCHECKED_CAST") fun Datos.objeto(k: String): Datos? = this[k] as? Map<String, Any?>
@Suppress("UNCHECKED_CAST") fun Datos.objetos(k: String): List<Datos> = (this[k] as? List<Any?>)?.filterIsInstance<Map<*, *>>()?.map { it as Datos } ?: emptyList()
fun Datos.texto(k: String): String? = this[k] as? String
fun Datos.numero(k: String): Double? = (this[k] as? Number)?.toDouble()
fun Datos.entero(k: String): Int? = (this[k] as? Number)?.toInt()
fun Datos.si(k: String, sino: Boolean = false): Boolean = this[k] as? Boolean ?: sino
