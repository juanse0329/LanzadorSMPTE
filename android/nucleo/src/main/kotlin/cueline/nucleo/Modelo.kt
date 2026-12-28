package cueline.nucleo

import java.util.UUID

fun nuevoId(): String = UUID.randomUUID().toString().replace("-", "").take(8)

/** Una acción de un cue. Los nombres coinciden con los del archivo de show del computador. */
data class Destino(
    /** clip, column, group (columna de un grupo), layer, layergroup, deck, composition o app. */
    val kind: String = "clip",
    /** lanzar, seleccionar, limpiar, cambiar, apagar, poner; y de la app: esperar, bloquear, cue. */
    val accion: String = "lanzar",
    val name: String = "",
    val parent: String = "",
    val id: Long? = null,
    val ruta: String? = null,
    val control: String? = null,
    val numero: Double? = null,
    val texto: String? = null,
    val muestra: String? = null,
    val segundos: Double = 0.0,
    /** Al terminar la canción: volver al valor original o, si lanza un video, cerrarlo. */
    val volver: Boolean = false,
    /** Segundos que queda activa desde que empieza. Cero = hasta que otra la cambie, o hasta el final si volver. */
    val activa: Double = 0.0,
    /** Lo que tarda un control en volver al valor que tenía. Cero = de golpe. */
    val vuelve: Double = 0.0,
    /** Lo que trae el computador y esta app no conoce. Vuelve igual. */
    val extra: Datos = emptyMap(),
) {
    /** Hay que deshacerla en algún momento. */
    val termina: Boolean get() = volver || activa > 0
    private fun regreso() = (if (activa > 0) ", por ${corto(activa)} s, y volver" else if (volver) ", y volver al final" else "") + (if (termina && vuelve > 0) " en ${corto(vuelve)} s" else "")

    fun describir(): String = when (accion) {
        "lanzar" -> if (activa > 0) "lanzar por ${corto(activa)} s" else if (volver) "lanzar, y cerrar al terminar" else "lanzar"
        "cambiar" -> "cambiar a este deck"
        "apagar" -> "apagar todo"
        "poner" -> "$control a $muestra" + (if (segundos > 0) " en ${corto(segundos)} s" else "") + regreso()
        "esperar" -> "esperar ${corto(segundos)} s"
        "bloquear" -> "bloquear el automático"
        "cue" -> "ejecutar «$name»"
        else -> accion
    }

    fun frase(): String {
        val hace = describir()
        return when (kind) {
            "app" -> hace.replaceFirstChar { it.uppercase() }
            "composition" -> "Composición: $hace"
            else -> "${tipo(kind)} «$name»: $hace"
        }
    }

    companion object {
        fun corto(x: Double): String = java.math.BigDecimal(x).setScale(2, java.math.RoundingMode.HALF_UP).stripTrailingZeros().toPlainString().replace('.', ',')
        fun tipo(kind: String) = when (kind) {
            "clip" -> "Video"; "column" -> "Columna"; "group" -> "Columna de grupo"; "layer" -> "Capa"
            "layergroup" -> "Grupo"; "deck" -> "Deck"; else -> "Composición"
        }
    }
}

data class Cue(
    val id: String = nuevoId(),
    val nombre: String = "",
    /** Tiempo desde el inicio de la canción. */
    val desfase: String = "00:00:00:00",
    val activo: Boolean = true,
    val targets: List<Destino> = emptyList(),
    val extra: Datos = emptyMap(),
) {
    /** Se marcó al grabar y todavía no hace nada. No cuenta para el show hasta que tenga una acción. */
    val pendiente: Boolean get() = targets.isEmpty()

    /** Lo que tarda en completarse: su transición más larga, contando las esperas. Un segundo si es inmediato. */
    fun dura(buscar: (String) -> Cue?): Double {
        var espera = 0.0
        var total = 1.0
        for (d in targets) {
            if (d.accion == "esperar") espera += d.segundos
            total = maxOf(total, espera + when {
                d.activa > 0 -> d.activa
                d.accion == "poner" -> d.segundos
                d.accion == "cue" -> buscar(d.texto ?: "")?.dura { null } ?: 0.0
                else -> 0.0
            })
        }
        return total
    }
}

data class Cancion(
    val id: String = nuevoId(),
    val nombre: String = "",
    val color: String = "#5FD38A",
    val inicio: String = "00:00:00:00",
    val duracion: String? = null,
    val activa: Boolean = true,
    val cues: List<Cue> = emptyList(),
    val extra: Datos = emptyMap(),
) {
    /** Dice si a esa distancia del inicio la canción todavía suena. fin: la hora final, en segundos, si se conoce. */
    fun cabe(desfase: String, fin: Int?, fps: Int): Boolean {
        val s = Tc.leer(desfase).segundos(fps)
        val dura = duracion?.takeIf { it.isNotBlank() }?.let { Tc.leer(it).segundos(fps) }
        return (dura == null || s < dura) && (fin == null || s < fin - Tc.leer(inicio).segundos(fps))
    }

    fun revisar() {
        Tc.leer(inicio)
        val dura = duracion?.takeIf { it.isNotBlank() }?.let { Tc.leer(it).segundos(30) }
        if (dura != null && dura <= 0) throw Falla("La hora final debe ser mayor que la inicial.")
        for (q in cues) {
            if (dura != null && Tc.leer(q.desfase).segundos(30) >= dura) throw Falla("El cue «${q.nombre.ifEmpty { nombre }}» queda después del final de la canción.")
        }
    }
}

data class Escena(val id: String = nuevoId(), val nombre: String = "Escena 1", val canciones: List<Cancion> = emptyList(), val deck: String? = null, val extra: Datos = emptyMap())

/** Tarjeta y canal. api: SIM (el simulador), ASIO o Windows. */
data class Conexion(val api: String, val nombre: String, val canal: Int = 1)

data class Show(
    val arenaHost: String = "127.0.0.1",
    val arenaPuerto: Int = 8080,
    val entrada: Conexion? = null,
    val salida: Conexion? = null,
    val estableMs: Int = 300,
    val maximoMinutos: Int = 10,
    /** La copia de trabajo de la escena en uso. Solo pasa a la escena al guardar. */
    val canciones: List<Cancion> = emptyList(),
    val escenas: List<Escena> = emptyList(),
    val escenaActual: String = "",
    /** Cómo se ve la lista de canciones: "hora", "nombre" o "duracion". */
    val orden: String = "hora",
    /** Lo que dice el computador sobre los cambios sin guardar. Nulo = se compara aquí. */
    val cambiado: Boolean? = null,
) {
    val escena: Escena get() = escenas.first { it.id == escenaActual }
    /** La copia de trabajo es distinta de la escena guardada. El orden de la lista no cuenta. */
    val sinGuardar: Boolean get() = cambiado ?: (huella(canciones) != huella(escena.canciones))
    fun cue(id: String): Cue? = canciones.firstNotNullOfOrNull { c -> c.cues.find { it.id == id } }
    private fun huella(cs: List<Cancion>) = cs.sortedBy { it.id }.map { c -> c.copy(cues = c.cues.sortedBy { it.id }) }
}

/** Las canciones en el orden elegido. Las que no tienen final van al último cuando se ordena por duración. */
fun ordenadas(cs: List<Cancion>, orden: String = "hora"): List<Cancion> {
    fun hora(c: Cancion) = Tc.leer(c.inicio).segundos(30)
    return when (orden) {
        "nombre" -> { val abc = java.text.Collator.getInstance(java.util.Locale("es")).apply { strength = java.text.Collator.SECONDARY }; cs.sortedWith(Comparator<Cancion> { a, b -> abc.compare(a.nombre.trim(), b.nombre.trim()) }.thenBy { hora(it) }) }
        "duracion" -> cs.sortedWith(compareBy({ c -> c.duracion?.takeIf { it.isNotBlank() }?.let { Tc.leer(it).segundos(30) } ?: Double.MAX_VALUE }, { hora(it) }))
        else -> cs.sortedWith(compareBy({ hora(it) }, { !it.activa }))
    }
}

/** Busca en el nombre sin fijarse en tildes ni mayúsculas. Si se escriben números, también por la hora de inicio. */
fun coincide(c: Cancion, busca: String): Boolean {
    fun plano(s: String) = java.text.Normalizer.normalize(s, java.text.Normalizer.Form.NFD).replace(Regex("\\p{Mn}+"), "").lowercase()
    val q = plano(busca.trim())
    return q in plano(c.nombre) || q != "" && q[0].isDigit() && (c.inicio.startsWith(q) || c.inicio.replace(":", "").startsWith(q))
}
