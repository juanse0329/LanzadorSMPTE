package cueline.nucleo

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.flow.firstOrNull
import kotlinx.coroutines.isActive
import kotlinx.coroutines.joinAll
import kotlinx.coroutines.launch
import kotlinx.coroutines.runInterruptible
import kotlinx.coroutines.withContext
import java.io.BufferedReader
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.Socket
import java.net.SocketTimeoutException
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

/** Donde la tablet recuerda cosas pequeñas: su identificador, las claves de cada computador y dónde estaban. */
interface Memoria {
    fun leer(que: String): String?
    fun guardar(que: String, valor: String?)
}

/** Lo que pasó al intentar entrar a un computador. */
sealed interface Llegada {
    class Dentro(val servidor: ServidorRed) : Llegada
    /** Es la primera vez, o el computador la olvidó. fallo: por qué no sirvió el PIN que se escribió. */
    class FaltaPin(val equipo: Equipo, val fallo: String = "") : Llegada
    class No(val porque: String) : Llegada
}

/** Una conexión: un JSON por renglón. */
internal class Linea(private val s: Socket) {
    private val lee: BufferedReader = s.getInputStream().bufferedReader(Charsets.UTF_8)
    private val escribe = s.getOutputStream()
    @Volatile var cerrada = false
        private set
    fun plazo(ms: Int) { s.soTimeout = ms }
    fun mandar(o: Datos) { val b = (Json.escribir(o) + "\n").toByteArray(); synchronized(escribe) { escribe.write(b); escribe.flush() } }
    /** Nulo si el computador cerró. */
    @Suppress("UNCHECKED_CAST") fun leer(): Datos? = lee.readLine()?.let { try { Json.leer(it) as? Datos } catch (_: Falla) { null } ?: throw IOException("respuesta dañada") }
    fun cerrar() { cerrada = true; try { s.close() } catch (_: IOException) { } }
}

/**
 * Una de las redes de la tablet. ips: sus direcciones, con el tamaño de cada red. atar y atarUdp: obligan a una conexión a
 * salir por ella; sin eso, Android elige, y puede buscar por el wifi un computador que está al otro lado del cable.
 */
class Via(val camino: Camino, ips: List<Pair<InetAddress, Int>>, val atar: (Socket) -> Unit = {}, val atarUdp: (DatagramSocket) -> Unit = {}) {
    private val redes = ips.filter { (ip, n) -> ip is Inet4Address && n in 1..32 }
    private fun numero(ip: InetAddress) = ip.address.fold(0) { a, b -> (a shl 8) or (b.toInt() and 255) }
    private fun mascara(n: Int) = -1 shl (32 - n)
    fun alcanza(ip: InetAddress) = ip is Inet4Address && redes.any { (suya, n) -> (numero(ip) xor numero(suya)) and mascara(n) == 0 }
    /** Las direcciones que oyen todos en esa red. */
    val todos: List<InetAddress> get() = redes.map { (ip, n) -> val x = numero(ip) or mascara(n).inv(); InetAddress.getByAddress(ByteArray(4) { (x ushr (24 - it * 8)).toByte() }) }.distinct()

    companion object {
        /** Las redes que nadie más reclamó, sin atar nada: el sistema elige. */
        fun libre(otras: List<Via> = emptyList()): Via {
            val l = try { NetworkInterface.getNetworkInterfaces()?.toList().orEmpty().filter { it.isUp && !it.isLoopback }.flatMap { it.interfaceAddresses } } catch (_: IOException) { emptyList() }
            return Via(Camino.Otro, l.filter { it.networkPrefixLength < 31 && otras.none { v -> v.alcanza(it.address) } }.map { it.address to it.networkPrefixLength.toInt() })
        }
    }
}

/**
 * Encuentra computadores con CueLine y entra a ellos. Lo que se dicen está en docs/PROTOCOLO.md.
 * susVias: las redes que tiene la tablet en este momento. Se vuelve a preguntar cada vez, porque cambian al conectar un cable.
 */
class Red(
    val memoria: Memoria,
    val nombre: String,
    private val alAnotar: (Equipo, Nota) -> Unit = { _, _ -> },
    private val susVias: () -> List<Via> = { emptyList() },
) {
    private val tablet: String = memoria.leer("tablet") ?: (nuevoId() + nuevoId()).also { memoria.guardar("tablet", it) }

    // ---------- los que ya se usaron ----------
    /** Los computadores donde esta tablet ya entró, para ofrecerlos aunque no contesten. */
    val conocidos: List<Equipo> get() {
        val l = try { (memoria.leer("equipos")?.let(Json::leer) as? List<*>).orEmpty() } catch (_: Falla) { emptyList() }
        @Suppress("UNCHECKED_CAST")
        return l.mapNotNull { x -> (x as? Datos)?.let { equipo(it, it.texto("ip") ?: return@let null) } }
    }
    private fun equipo(d: Datos, ip: String) = Equipo(d.texto("equipo") ?: ip, ip, d.entero("puerto")?.takeIf { it in 1..65535 } ?: PUERTO, d.texto("version") ?: "", false, d.texto("id") ?: "")
    private fun recordar(e: Equipo) = memoria.guardar("equipos", Json.escribir((listOf(e) + conocidos.filter { it.id != e.id }).take(8).map { mapOf("id" to it.id, "equipo" to it.nombre, "ip" to it.ip, "puerto" to it.puerto, "version" to it.version) }))

    // ---------- por dónde ----------
    /** De la que más se prefiere a la que menos. La última siempre es la libre. */
    fun vias(): List<Via> = susVias().sortedBy { it.camino }.let { it + Via.libre(it) }

    /** Falso si se llegaba por el cable USB y ya no está: insistir ahí es perder tiempo. */
    internal fun llega(e: Equipo) = e.camino != Camino.Usb || InetAddress.getByName(e.ip).let { ip -> vias().any { it.camino == Camino.Usb && it.alcanza(ip) } }

    /** Verdadero si su dirección es de alguna red que la tablet tiene ahora. */
    internal fun cerca(e: Equipo) = InetAddress.getByName(e.ip).let { ip -> vias().any { it.alcanza(ip) } }

    private fun paraLlegar(ip: InetAddress): List<Via> {
        val v = vias()
        // si no es de ninguna red de la tablet, puede estar detrás de un enrutador. Por el cable USB no hay nada más allá del computador
        return v.filter { it.alcanza(ip) }.ifEmpty { listOf(v.firstOrNull { it.camino == Camino.Cable || it.camino == Camino.Wifi } ?: v.last()) }
    }

    // ---------- encontrarlos ----------
    /**
     * Pregunta tres veces por cada red y va diciendo quién contesta. Termina a los 3 segundos.
     * Un computador que está en dos redes sale dos veces, con distinto camino.
     */
    fun buscar(puerto: Int = PUERTO, por: List<Via> = vias()): Flow<Equipo> = callbackFlow {
        val bocas = por.mapNotNull { v -> val u = DatagramSocket(null); try { u.broadcast = true; v.atarUdp(u); if (!u.isBound) u.bind(InetSocketAddress(0)); v to u } catch (_: IOException) { u.close(); null } }
        val conocidos = conocidos.mapNotNull { e -> try { InetAddress.getByName(e.ip) to e.puerto } catch (_: IOException) { null } }
        val oyen = bocas.map { (via, u) ->
            // también directo a los conocidos: algunas redes no dejan preguntar a todos
            val a = (via.todos.map { it to puerto } + (if (via.camino == Camino.Usb) emptyList() else listOf(InetAddress.getByName("255.255.255.255") to puerto)) +
                conocidos.filter { (ip, _) -> via.alcanza(ip) || via.camino != Camino.Usb && por.none { it.alcanza(ip) } }).distinct()
            launch(Dispatchers.IO) {
                val m = PREGUNTA.toByteArray()
                for (espera in listOf(0L, 500L, 700L)) {
                    kotlinx.coroutines.delay(espera)
                    for ((ip, p) in a) try { u.send(DatagramPacket(m, m.size, ip, p)) } catch (_: IOException) { }
                }
            }
            launch(Dispatchers.IO) {
                val b = ByteArray(2048)
                val fin = System.nanoTime() + 3_000_000_000
                try {
                    while (isActive) {
                        val falta = ((fin - System.nanoTime()) / 1_000_000).toInt()
                        if (falta <= 0) break
                        u.soTimeout = falta
                        val p = DatagramPacket(b, b.size); u.receive(p)
                        @Suppress("UNCHECKED_CAST")
                        val d = try { Json.leer(String(b, 0, p.length)) as? Datos } catch (_: Falla) { null } ?: continue
                        if (d.texto("app") == "CueLine" && !d.texto("id").isNullOrEmpty()) send(equipo(d, p.address.hostAddress!!).copy(camino = (por.firstOrNull { it.alcanza(p.address) } ?: via).camino))
                    }
                } catch (_: IOException) { }
            }
        }
        launch { oyen.joinAll(); close() }
        awaitClose { bocas.forEach { it.second.close() } }
    }.flowOn(Dispatchers.IO)

    /** El primero que conteste con ese identificador, por cualquiera de esas redes. */
    internal suspend fun hallar(e: Equipo, por: List<Via> = vias()): Equipo? = buscar(e.puerto, por).firstOrNull { it.id == e.id }

    // ---------- entrar ----------
    /** pin: el que muestra el computador. Solo hace falta la primera vez. */
    suspend fun entrar(ip: String, puerto: Int = PUERTO, pin: String? = null): Llegada = when (val x = llamar(ip, puerto, pin)) {
        is Llamada.Dentro -> {
            val s = ServidorRed(this, x.equipo, alAnotar)
            if (s.empezar(x.linea)) { recordar(x.equipo); Llegada.Dentro(s) } else { s.cerrar(); Llegada.No("«${x.equipo.nombre}» contestó, pero no envió el show. Inténtalo otra vez.") }
        }
        is Llamada.No -> if (x.motivo in listOf("clave", "pin")) Llegada.FaltaPin(x.equipo!!, if (x.motivo == "pin") x.porque else "") else if (x.motivo == "espera") Llegada.FaltaPin(x.equipo!!, x.porque) else Llegada.No(x.porque)
    }

    internal sealed interface Llamada {
        class Dentro(val linea: Linea, val equipo: Equipo) : Llamada
        class No(val motivo: String, val porque: String, val equipo: Equipo? = null) : Llamada
    }

    /** esperado: el identificador del computador al que se quiere volver. */
    internal suspend fun llamar(ip: String, puerto: Int, pin: String? = null, esperado: String? = null): Llamada = withContext(Dispatchers.IO) {
        val por = try { paraLlegar(InetAddress.getByName(ip)) } catch (_: IOException) { return@withContext Llamada.No("red", "La dirección $ip no sirve.") }
        // dos redes pueden tener los mismos números: si por una no contesta nadie, puede estar en la otra
        var x = llamarPor(por[0], ip, puerto, pin, esperado)
        for (v in por.drop(1)) { if ((x as? Llamada.No)?.motivo != "red") break; x = llamarPor(v, ip, puerto, pin, esperado) }
        x
    }

    private suspend fun llamarPor(via: Via, ip: String, puerto: Int, pin: String?, esperado: String?): Llamada = withContext(Dispatchers.IO) {
        val s = Socket()
        try {
            runInterruptible {
                via.atar(s)
                s.tcpNoDelay = true
                s.connect(InetSocketAddress(ip, puerto), 4000)
                val l = Linea(s)
                l.plazo(5000)
                val hola = l.leer() ?: throw IOException("cerró")
                if (hola.texto("tipo") != "hola" || hola.texto("app") != "CueLine") return@runInterruptible no(s, "otro", "En $ip hay otro programa, no CueLine.")
                val e = equipo(hola + ("puerto" to puerto), ip).copy(camino = via.camino)
                if (esperado != null && e.id != esperado) return@runInterruptible no(s, "otro", "En esa dirección ahora hay otro computador, «${e.nombre}».")
                if (hola.entero("protocolo") != PROTOCOLO) return@runInterruptible no(s, "version", "La tablet y el computador tienen versiones distintas de CueLine. Actualiza las dos.", e)
                val clave = memoria.leer("clave:${e.id}")
                val yo = mapOf("protocolo" to PROTOCOLO, "tablet" to tablet, "nombre" to nombre)
                l.mandar(when {
                    pin != null -> yo + mapOf("tipo" to "vincular", "pin" to pin)
                    clave != null -> yo + mapOf("tipo" to "entrar", "prueba" to prueba(clave, hola.texto("reto") ?: ""))
                    else -> return@runInterruptible no(s, "clave", "Escribe el PIN que muestra el computador.", e)
                })
                val r = l.leer() ?: throw IOException("cerró")
                if (r.texto("tipo") == "adentro") { r.texto("clave")?.let { memoria.guardar("clave:${e.id}", it) }; Llamada.Dentro(l, e) }
                else no(s, r.texto("motivo") ?: "", r.texto("texto") ?: "El computador no dejó entrar.", e).also { if (it.motivo == "clave") memoria.guardar("clave:${e.id}", null) }
            }
        } catch (x: CancellationException) { s.close(); throw x }
        catch (_: SocketTimeoutException) { no(s, "red", "No contesta nadie en $ip. Revisa que el computador esté encendido, en la misma red y con el servidor para tablets encendido.") }
        catch (_: IOException) { no(s, "red", "No se pudo conectar con $ip. Revisa que el computador esté en la misma red y con el servidor para tablets encendido.") }
        catch (_: RuntimeException) { no(s, "red", "La dirección $ip no sirve.") }
    }

    private fun no(s: Socket, motivo: String, porque: String, e: Equipo? = null): Llamada.No { try { s.close() } catch (_: IOException) { }; return Llamada.No(motivo, porque, e) }

    companion object {
        const val PUERTO = 47810
        const val PROTOCOLO = 1
        const val PREGUNTA = "CUELINE?"

        internal fun prueba(clave: String, reto: String): String {
            val m = Mac.getInstance("HmacSHA256")
            m.init(SecretKeySpec(clave.chunked(2).map { it.toInt(16).toByte() }.toByteArray(), "HmacSHA256"))
            return m.doFinal(reto.toByteArray(Charsets.US_ASCII)).joinToString("") { "%02X".format(it) }
        }
    }
}
