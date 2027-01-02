package cueline.nucleo

import kotlinx.coroutines.flow.StateFlow

enum class Nivel { Info, Bien, Aviso, Error }

data class Nota(val numero: Long, val hora: String, val nivel: Nivel, val texto: String)

/** La información de red de un computador con CueLine. */
data class Equipo(val nombre: String, val ip: String, val puerto: Int, val version: String, val demo: Boolean = false, val id: String = "", val camino: Camino = Camino.Otro)

/** Por dónde se llega a un computador. En orden: el primero se prefiere. texto: cómo se le dice a la persona; vacío si no se sabe. */
enum class Camino(val texto: String) { Usb("USB"), Cable("Cable de red"), Wifi("Wifi"), Otro("") }

/** Perdido: se está volviendo a conectar sola. Fuera: no va a volver sin la persona, por ejemplo si falta el PIN. */
enum class Enlace { Conectado, Perdido, Fuera }

/** Lo que cambia muchas veces por segundo. */
data class Reloj(
    val hora: String? = null, val sinSenal: Boolean = true, val fps: Int = 30, val automatico: Boolean = false,
    /** La canción que suena. Nula si el reloj lleva 10 segundos quieto. */
    val cancion: String? = null, val cue: String? = null, val vuelta: Int = 0, val cueBloqueado: Boolean = false, val cueHace: Double = 0.0,
    val siguiente: Proximo? = null, val enPausa: Boolean = true, val nivel: Float = 0f, val perdidas: Int = 0, val saltos: Int = 0, val midiendo: Long = 0,
    /** Veces que la tarjeta entregó el audio tarde, y la peor, en milésimas. */
    val tardes: Int = 0, val mayorTardanza: Int = 0,
)

data class Simulador(val encendido: Boolean = false, val db: Int = -12, val silencio: Boolean = false)
data class Lanzado(val nombre: String, val bien: Boolean, val hora: String)

/** Un control de Arena que un cue puede cambiar. */
data class Parametro(val ruta: String, val grupo: String, val nombre: String, val tipo: String, val valor: Double = 0.0, val min: Double = 0.0, val max: Double = 1.0, val factor: Double = 100.0, val unidad: String = "%",
    /** El valor de los que no son números: una lista, un color o un texto. */
    val texto: String = "", val opciones: List<String> = emptyList())
data class Elemento(val kind: String, val id: Long?, val name: String, val donde: String, val parent: String = "",
    /** Cómo se muestra: Arena numera los que no tienen nombre propio. */
    val visible: String = name)

/** Un cambio en canciones o cues que se puede deshacer o rehacer. */
data class Cambio(val numero: Long, val que: String)

data class Estado(
    val enlace: Enlace = Enlace.Conectado,
    /** Por qué no hay conexión, si se sabe. */
    val porque: String = "",
    /** Por dónde está conectada ahora. Puede cambiar sin que nadie lo pida, por ejemplo si se suelta el cable. */
    val camino: Camino = Camino.Otro,
    /** El computador solo la deja mirar. */
    val soloVer: Boolean = false,
    val show: Show,
    val simulador: Simulador = Simulador(),
    val entradas: List<Conexion> = emptyList(), val salidas: List<Conexion> = emptyList(),
    val estadoEntrada: String = "", val estadoSalida: String = "",
    val arenaConectado: Boolean = true, val estadoArena: String = "", val deck: String = "", val elementos: List<Elemento> = emptyList(),
    /** Acciones que no encuentran su elemento: identificador del cue y qué pasa. */
    val fallas: Map<String, List<String?>> = emptyMap(),
    val fines: Map<String, Int> = emptyMap(),
    val ultimo: Lanzado? = null, val notas: List<Nota> = emptyList(),
    /** Número del último cambio hecho a mano, y lo que se desharía o reharía ahora. */
    val paso: Long = 0, val deshace: Cambio? = null, val rehace: Cambio? = null,
) {
    /** Puede dar órdenes ahora. */
    val manda get() = enlace == Enlace.Conectado && !soloVer
}

/** Todo lo que la tablet le puede pedir al computador. Un pedido por la red será uno de estos. */
sealed interface Orden {
    data class Automatico(val si: Boolean) : Orden
    data class Lanzar(val cue: String) : Orden
    data class Probar(val destino: Destino) : Orden
    /** antes: como estaba al abrirla para editar. Nula si es nueva. Así no se pisa un cambio de otra persona. */
    data class GuardarCancion(val cancion: Cancion, val antes: Cancion? = null) : Orden
    data class BorrarCancion(val id: String) : Orden
    data class DuplicarCancion(val id: String) : Orden
    data class GuardarCue(val cancion: String, val cue: Cue, val antes: Cue? = null) : Orden
    data class BorrarCue(val id: String) : Orden
    data class DuplicarCue(val id: String) : Orden
    data class AlternarCue(val id: String) : Orden
    /** Cambia la hora de un cue dentro de su canción. */
    data class MoverCue(val id: String, val desfase: String) : Orden
    /** Copia un cue a otras canciones, a la misma distancia del inicio. Las copias quedan activas. */
    data class CopiarCue(val id: String, val canciones: List<String>) : Orden
    /** Solo edita: nunca lanza. desde: no pasa de ese cambio hacia atrás. */
    data class Deshacer(val desde: Long = 0) : Orden
    data class Rehacer(val desde: Long = 0) : Orden
    /** Deja una canción como en esa copia. */
    data class Restaurar(val antes: Cancion) : Orden
    /** Cómo se ve la lista de canciones: "hora", "nombre" o "duracion". */
    data class Ordenar(val como: String) : Orden
    /** Agrega las canciones y escenas de un show guardado. Omite las que caen a una hora ya ocupada. */
    data class Importar(val canciones: List<Cancion>, val escenas: List<Escena>) : Orden
    data object GuardarEscena : Orden
    data object DescartarCambios : Orden
    data class CrearEscena(val nombre: String, val copia: Boolean) : Orden
    data class LlamarEscena(val id: String) : Orden
    data class NombrarEscena(val nombre: String) : Orden
    data class BorrarEscena(val id: String) : Orden
    data object AlternarDeck : Orden
    data class UsarEntrada(val entrada: Conexion) : Orden
    data class UsarSalida(val salida: Conexion) : Orden
    data class Reproducir(val desde: String, val fps: Int) : Orden
    data object Cortar : Orden
    data class Volumen(val db: Int) : Orden
    data class Silencio(val si: Boolean) : Orden
    data object BuscarTarjetas : Orden
    data object ReiniciarConteo : Orden
    data object LeerArena : Orden
    data object DevolverControles : Orden
    data class Ajustes(val host: String, val puerto: Int, val estableMs: Int, val maximoMinutos: Int) : Orden
}

sealed interface Respuesta {
    data object Hecho : Respuesta
    data class No(val porque: String) : Respuesta
    /** Hay que preguntarle a la persona y, si acepta, repetir la orden con confirmado = true. */
    data class Confirmar(val pregunta: String, val detalle: String) : Respuesta
}

/**
 * Un computador con CueLine, visto desde la tablet. Las pantallas solo conocen esto. Lo cumplen
 * ServidorRed, que habla con un computador de verdad, y ServidorDemo, que lo inventa dentro de la tablet.
 */
interface Servidor {
    val equipo: Equipo
    val estado: StateFlow<Estado>
    val reloj: StateFlow<Reloj>
    suspend fun ordenar(orden: Orden, confirmado: Boolean = false): Respuesta
    /** Lo que se le puede cambiar a un elemento de Arena. Lanza Falla si no se pudo saber. */
    suspend fun controles(elemento: Elemento): List<Parametro>
    fun cerrar()
}
