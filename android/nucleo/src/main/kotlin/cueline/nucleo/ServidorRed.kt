package cueline.nucleo

import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import java.io.IOException
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicLong

/**
 * Un computador de verdad. La tablet solo muestra y pide: el SMPTE, los cues y Arena siguen allá, y el show sigue
 * aunque la tablet se caiga. Una orden que quedó sin respuesta nunca se repite sola.
 */
class ServidorRed internal constructor(private val red: Red, equipo: Equipo, private val alAnotar: (Equipo, Nota) -> Unit) : Servidor {
    override var equipo: Equipo = equipo
        private set
    private val _estado = MutableStateFlow(Estado(show = Show(escenas = listOf(Escena("")), orden = red.memoria.leer("orden") ?: "hora"), camino = equipo.camino))
    private val _reloj = MutableStateFlow(Reloj())
    override val estado: StateFlow<Estado> = _estado
    override val reloj: StateFlow<Reloj> = _reloj

    private val ambito = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    /** Lo que se manda sale de a uno y en orden. */
    @OptIn(kotlinx.coroutines.ExperimentalCoroutinesApi::class)
    private val salida = Dispatchers.IO.limitedParallelism(1)
    private val esperan = ConcurrentHashMap<Long, CompletableDeferred<Datos>>()
    private val cuenta = AtomicLong()
    @Volatile private var linea: Linea? = null
    /** La conexión por un camino mejor, mientras se abre. Nula por dentro si no se pudo. */
    @Volatile private var cambio: CompletableDeferred<Linea?>? = null
    private var proximoIntento = 0.0
    /** Diferencia con el reloj del computador, para decir en su hora cuándo se dio cada orden. */
    @Volatile private var diferencia = Double.NEGATIVE_INFINITY
    @Volatile private var ultimoReloj = 0.0
    private val fluido = Fluido()
    private var hayShow = false
    private val listo = CompletableDeferred<Unit>()
    private var ultimaNota = -1L

    private fun ahora() = System.nanoTime() / 1e6

    // ---------- la conexión ----------
    /** Devuelve falso si no llegó el show. */
    internal suspend fun empezar(l: Linea): Boolean {
        ambito.launch { vivir(l) }
        ambito.launch { while (isActive) { delay(2000); linea?.let { mandar(it, mapOf("tipo" to "latido")) } } }
        // los cuadros entre un aviso y otro
        ambito.launch { while (isActive) { delay(12); if (_estado.value.enlace == Enlace.Conectado && listo.isCompleted) { val h = fluido.ver(diferencia + ahora()); if (h != _reloj.value.hora) _reloj.update { it.copy(hora = h) } } } }
        // sin la hora por 2 segundos no se sabe qué pasa en el show: la pantalla no debe hacer creer que sí
        ambito.launch { while (isActive) { delay(200); if (_estado.value.enlace == Enlace.Conectado && listo.isCompleted && ahora() - ultimoReloj > 2000) perdido("") } }
        // un cable que se suelta no siempre avisa: se mira si sigue ahí
        ambito.launch { while (isActive) { delay(400); val l = linea; if (l != null && !red.llega(equipo)) l.cerrar() } }
        ambito.launch { while (isActive) { delay(1000); mejorar() } }
        return withTimeoutOrNull(12000) { listo.await() } != null
    }

    private fun perdido(porque: String) = _estado.update { if (it.enlace == Enlace.Fuera) it else it.copy(enlace = Enlace.Perdido, porque = porque) }

    private suspend fun vivir(primera: Linea) {
        var l = primera
        while (true) {
            atender(l)
            l.cerrar(); linea = null
            val nueva = cambio?.await(); cambio = null
            if (nueva == null) perdido("")
            esperan.keys.toList().forEach { n -> esperan.remove(n)?.complete(mapOf("no" to "Se cortó la conexión y no se sabe si se hizo. Revisa antes de repetirlo.")) }
            l = nueva ?: volver() ?: return
            _estado.update { it.copy(camino = equipo.camino) }
        }
    }

    private suspend fun atender(l: Linea) {
        diferencia = Double.NEGATIVE_INFINITY
        hayShow = false
        ultimoReloj = ahora()
        linea = l
        try {
            l.plazo(if (listo.isCompleted) 4000 else 10000)
            while (true) recibir(l.leer() ?: return)
        } catch (_: IOException) { }
    }

    private fun quieto(): Boolean { val r = _reloj.value; return _estado.value.enlace == Enlace.Conectado && listo.isCompleted && hayShow && esperan.isEmpty() && (r.sinSenal || r.enPausa) }

    /** Si apareció un camino mejor, como el cable USB, se pasa a él. Solo con el SMPTE quieto y sin órdenes en camino. */
    private suspend fun mejorar() {
        val l = linea ?: return
        if (!quieto() || ahora() < proximoIntento) return
        val mejores = red.vias().filter { it.camino < equipo.camino }.ifEmpty { return }
        proximoIntento = ahora() + 10000
        val e = red.hallar(equipo, mejores) ?: return
        if (!quieto()) return
        val c = CompletableDeferred<Linea?>()
        cambio = c
        try {
            // el computador cierra la conexión vieja al entrar por la nueva: vivir() espera aquí a saber cuál sigue
            if (linea !== l) return
            val x = red.llamar(e.ip, e.puerto, esperado = equipo.id)
            if (x is Red.Llamada.Dentro) { equipo = x.equipo; if (c.complete(x.linea)) l.cerrar() else x.linea.cerrar() }
        } finally { c.complete(null) }
    }

    /** Insiste cada segundo. Nulo si hace falta la persona. */
    private suspend fun volver(): Linea? {
        var intento = 0
        while (true) {
            delay(if (intento == 0) 300 else 1000)
            val llega = red.llega(equipo)
            if (!llega) perdido("") else when (val x = red.llamar(equipo.ip, equipo.puerto, esperado = equipo.id)) {
                is Red.Llamada.Dentro -> { equipo = x.equipo; return x.linea }
                is Red.Llamada.No -> {
                    if (x.motivo in listOf("clave", "version")) {
                        _estado.update { it.copy(enlace = Enlace.Fuera, porque = if (x.motivo == "clave") "El computador ya no reconoce esta tablet. Para volver a entrar hace falta un PIN: pulsa «Agregar tablet» en su pestaña App." else x.porque) }
                        return null
                    }
                    perdido(if (x.motivo in listOf("lleno", "apagado", "otro")) x.porque else "")
                }
            }
            // quizá le cambiaron la dirección, o ahora se llega por otra red. Si se fue la red por donde estaba, se busca enseguida
            if (++intento % 4 == 0 || !red.cerca(equipo)) red.hallar(equipo)?.let { if (it.ip != equipo.ip) intento = 0; equipo = it }
        }
    }

    override fun cerrar() { val l = linea; ambito.cancel(); Thread { l?.cerrar() }.start() }

    private suspend fun mandar(l: Linea, o: Datos): Boolean = withContext(salida) { try { l.mandar(o); true } catch (_: IOException) { l.cerrar(); false } }

    // ---------- lo que cuenta el computador ----------
    private fun recibir(m: Datos) {
        when (m.texto("tipo")) {
            "reloj" -> {
                val t = ahora()
                m.numero("ms")?.let { diferencia = maxOf(diferencia, it - t) }
                ultimoReloj = t
                fluido.poner(m.texto("hora"), m.numero("ms") ?: 0.0, m.entero("fps") ?: 30, m.si("sinSenal", true))
                val nuevo = Reloj(fluido.ver(diferencia + t), m.si("sinSenal", true), m.entero("fps") ?: 30, m.si("automatico"), m.texto("cancion"), m.texto("cue"), m.entero("vuelta") ?: 0, m.si("cueBloqueado"), m.numero("cueHace") ?: 0.0,
                    m.objeto("siguiente")?.let { Proximo(it.texto("nombre") ?: "", it.texto("id") ?: "", it.numero("falta") ?: 0.0) }, m.si("enPausa", true), (m.numero("nivel") ?: 0.0).toFloat(),
                    m.entero("perdidas") ?: 0, m.entero("saltos") ?: 0, (m.numero("midiendo") ?: 0.0).toLong(), m.entero("tardes") ?: 0, m.entero("mayorTardanza") ?: 0)
                _reloj.value = nuevo
                if (hayShow) {
                    if (_estado.value.enlace == Enlace.Perdido) _estado.update { it.copy(enlace = Enlace.Conectado, porque = "") }
                    if (!listo.isCompleted) { listo.complete(Unit); linea?.plazo(4000) }
                }
            }
            "permiso" -> _estado.update { it.copy(soloVer = m.si("soloVer")) }
            "show" -> {
                val escenas = m.objetos("escenas").map(::leerEscena)
                val actual = m.texto("escenaActual") ?: ""
                if (escenas.none { it.id == actual }) return
                // lo anterior era de otra escena
                if (actual != _estado.value.show.escenaActual) synchronized(hechos) { hechos.clear(); rehechos.clear() }
                _estado.update { e ->
                    conPasos(e.copy(show = Show(m.texto("arenaHost") ?: "", m.entero("arenaPuerto") ?: 0, m.objeto("entrada")?.let(::leerConexion), m.objeto("salida")?.let(::leerConexion) ?: DENTRO, m.entero("estableMs") ?: 300,
                        m.entero("maximoMinutos") ?: 10, m.objetos("canciones").map(::leerCancion), escenas, actual, e.show.orden, m.si("sinGuardar"))))
                }
                hayShow = true
            }
            "tarjetas" -> _estado.update { e ->
                e.copy(entradas = m.objetos("entradas").map(::leerConexion), salidas = listOf(DENTRO) + m.objetos("salidas").map(::leerConexion).filter { it.api != "SIM" }, estadoEntrada = m.texto("estadoEntrada") ?: "", estadoSalida = m.texto("estadoSalida") ?: "",
                    simulador = m.objeto("simulador")?.let { Simulador(it.si("encendido"), it.entero("db") ?: -12, it.si("silencio")) } ?: e.simulador)
            }
            "arena" -> _estado.update { e ->
                e.copy(arenaConectado = m.si("conectado"), estadoArena = m.texto("estado") ?: "", deck = m.texto("deck") ?: "",
                    elementos = m.objetos("elementos").map { x -> Elemento(x.texto("kind") ?: "", (x["id"] as? Number)?.toLong(), x.texto("name") ?: "", x.texto("donde") ?: "", x.texto("parent") ?: "", x.texto("visible") ?: x.texto("name") ?: "") })
            }
            "revision" -> _estado.update { e ->
                e.copy(fines = m.objeto("fines").orEmpty().mapNotNull { (k, v) -> (v as? Number)?.let { k to it.toInt() } }.toMap(), fallas = m.objeto("fallas").orEmpty().mapNotNull { (k, v) -> (v as? List<*>)?.let { l -> k to l.map { it as? String } } }.toMap())
            }
            "ultimo" -> _estado.update { it.copy(ultimo = Lanzado(m.texto("nombre") ?: "", m.si("bien"), m.texto("hora") ?: "")) }
            "notas" -> {
                val nuevas = m.objetos("notas").map { n -> Nota((n["numero"] as? Number)?.toLong() ?: 0, n.texto("hora") ?: "", try { Nivel.valueOf(n.texto("nivel") ?: "Info") } catch (_: IllegalArgumentException) { Nivel.Info }, n.texto("texto") ?: "") }
                val mayor = nuevas.maxOfOrNull { it.numero } ?: return
                // al volver a entrar llegan todas otra vez. Si el número es menor, el programa del computador se abrió de nuevo
                if (mayor < ultimaNota) { ultimaNota = -1; _estado.update { it.copy(notas = emptyList()) } }
                val faltan = nuevas.filter { it.numero > ultimaNota }
                ultimaNota = maxOf(ultimaNota, mayor)
                faltan.asReversed().forEach { alAnotar(equipo, it) }
                _estado.update { it.copy(notas = (faltan + it.notas).take(300)) }
            }
            "respuesta" -> (m["n"] as? Number)?.toLong()?.let { esperan.remove(it)?.complete(m) }
        }
    }

    // ---------- lo que pide la tablet ----------
    /** Pide y espera la respuesta. */
    private suspend fun pedir(tipo: String, datos: Datos = emptyMap(), conHora: Boolean = false, plazo: Long = 12000): Datos {
        val l = linea
        if (l == null || _estado.value.enlace != Enlace.Conectado) return mapOf("no" to "No hay conexión con el computador.")
        // la hora del toque, no la de cuando la red la deje salir: si llega tarde, el computador no la hace
        val visto = if (conHora) mapOf("visto" to diferencia + ahora()) else emptyMap()
        val n = cuenta.incrementAndGet()
        val r = CompletableDeferred<Datos>()
        esperan[n] = r
        return try {
            if (!mandar(l, datos + visto + mapOf("tipo" to tipo, "n" to n))) mapOf("no" to "Se cortó la conexión y no se sabe si se hizo. Revisa antes de repetirlo.")
            else withTimeoutOrNull(plazo) { r.await() } ?: mapOf("no" to "El computador no contestó. Revisa si se hizo antes de repetirlo.")
        } finally { esperan.remove(n) }
    }



    override suspend fun ordenar(orden: Orden, confirmado: Boolean): Respuesta {
        if (_estado.value.soloVer && orden !is Orden.Ordenar) return Respuesta.No("Esta tablet solo puede ver. El permiso se cambia en el computador, en la pestaña App.")
        val s = _estado.value.show
        val si = if (confirmado) mapOf("confirmado" to true) else emptyMap()
        val cambia = when (orden) {
            is Orden.GuardarCue -> s.cue(orden.cue.id) != orden.cue || s.canciones.find { it.id == orden.cancion }?.cues?.any { it.id == orden.cue.id } != true
            is Orden.GuardarCancion -> s.canciones.find { it.id == orden.cancion.id } != orden.cancion
            is Orden.Restaurar -> s.canciones.find { it.id == orden.antes.id } != orden.antes
            is Orden.MoverCue -> s.cue(orden.id)?.desfase != orden.desfase
            Orden.DescartarCambios -> s.sinGuardar
            else -> true
        }
        val r = when (orden) {
            is Orden.Ordenar -> { red.memoria.guardar("orden", orden.como); _estado.update { it.copy(show = it.show.copy(orden = orden.como)) }; return Respuesta.Hecho }      // es de esta tablet, no del show
            is Orden.Automatico -> pedir("automatico", mapOf("si" to orden.si), true)
            is Orden.Lanzar -> pedir("lanzar", mapOf("cue" to orden.cue), true)
            is Orden.Probar -> pedir("probar", mapOf("destino" to orden.destino.datos()), true)
            is Orden.GuardarCancion -> pedir("guardarCancion", si + mapOf("cancion" to orden.cancion.datos(), "antes" to orden.antes?.datos()))
            is Orden.Restaurar -> pedir("guardarCancion", si + mapOf("cancion" to orden.antes.datos(), "antes" to s.canciones.find { it.id == orden.antes.id }?.datos()))
            is Orden.GuardarCue -> pedir("guardarCue", si + mapOf("cancion" to orden.cancion, "cue" to orden.cue.datos(), "antes" to orden.antes?.datos()))
            is Orden.BorrarCancion -> pedir("borrarCancion", mapOf("id" to orden.id))
            is Orden.DuplicarCancion -> pedir("duplicarCancion", mapOf("id" to orden.id))
            is Orden.BorrarCue -> pedir("borrarCue", mapOf("id" to orden.id))
            is Orden.DuplicarCue -> pedir("duplicarCue", mapOf("id" to orden.id))
            is Orden.AlternarCue -> pedir("alternarCue", mapOf("id" to orden.id))
            is Orden.MoverCue -> pedir("moverCue", mapOf("id" to orden.id, "desfase" to orden.desfase))
            is Orden.CopiarCue -> pedir("copiarCue", mapOf("id" to orden.id, "canciones" to orden.canciones))
            is Orden.Deshacer -> if (synchronized(hechos) { hechos.lastOrNull()?.let { it.numero > orden.desde } } != true) return Respuesta.Hecho else pedir("deshacer")
            is Orden.Rehacer -> if (synchronized(hechos) { rehechos.isEmpty() }) return Respuesta.Hecho else pedir("rehacer")
            is Orden.Importar -> pedir("importar", mapOf("canciones" to orden.canciones.map { it.datos() }, "escenas" to orden.escenas.map { it.datos() }))
            Orden.GuardarEscena -> pedir("guardarEscena")
            Orden.DescartarCambios -> pedir("descartarCambios")
            is Orden.CrearEscena -> pedir("crearEscena", si + mapOf("nombre" to orden.nombre, "copia" to orden.copia))
            is Orden.LlamarEscena -> pedir("llamarEscena", si + mapOf("id" to orden.id))
            is Orden.NombrarEscena -> pedir("nombrarEscena", mapOf("nombre" to orden.nombre))
            is Orden.BorrarEscena -> pedir("borrarEscena", mapOf("id" to orden.id))
            Orden.AlternarDeck -> pedir("alternarDeck")
            is Orden.UsarEntrada -> pedir("usarEntrada", si + mapOf("entrada" to orden.entrada.datos()))
            is Orden.UsarSalida -> pedir("usarSalida", si + mapOf("salida" to orden.salida.takeIf { it.api != "SIM" }?.datos()))
            is Orden.Reproducir -> pedir("reproducir", si + mapOf("desde" to orden.desde, "fps" to orden.fps), true)
            Orden.Cortar -> pedir("cortar")
            is Orden.Volumen -> pedir("volumen", mapOf("db" to orden.db))
            is Orden.Silencio -> pedir("silencio", mapOf("si" to orden.si))
            Orden.BuscarTarjetas -> pedir("buscarTarjetas")
            Orden.ReiniciarConteo -> pedir("reiniciarConteo")
            Orden.LeerArena -> pedir("leerArena", plazo = 20000)
            Orden.DevolverControles -> pedir("devolverControles", plazo = 20000)
            is Orden.Ajustes -> pedir("ajustes", si + mapOf("host" to orden.host, "puerto" to orden.puerto, "estableMs" to orden.estableMs, "maximoMinutos" to orden.maximoMinutos))
        }
        r.texto("no")?.let { return Respuesta.No(it) }
        r.objeto("confirmar")?.let { return Respuesta.Confirmar(it.texto("pregunta") ?: "¿Seguir?", it.texto("detalle") ?: "") }
        if (cambia) anotarPaso(orden, r)
        return Respuesta.Hecho
    }

    override suspend fun controles(elemento: Elemento): List<Parametro> {
        if (elemento.kind == "app") return emptyList()
        val r = pedir("controles", mapOf("kind" to elemento.kind, "id" to elemento.id, "name" to elemento.name, "parent" to elemento.parent), plazo = 15000)
        r.texto("no")?.let { throw Falla(it) }
        return r.objetos("dato").map { p ->
            Parametro(p.texto("ruta") ?: "", p.texto("grupo") ?: "", p.texto("nombre") ?: "", p.texto("tipo") ?: "", p.numero("numero") ?: 0.0, p.numero("min") ?: -Double.MAX_VALUE, p.numero("max") ?: Double.MAX_VALUE,
                p.numero("factor")?.takeIf { it != 0.0 } ?: 1.0, p.texto("unidad") ?: "", p.texto("texto") ?: "", (p["opciones"] as? List<*>)?.filterIsInstance<String>() ?: emptyList())
        }
    }

    // ---------- deshacer ----------
    // La lista de verdad está en el computador y es una sola para todos. Aquí se cuentan los cambios de esta tablet,
    // para saber cuándo ofrecerlo.
    private val hechos = ArrayDeque<Cambio>()
    private val rehechos = ArrayDeque<Cambio>()
    private var paso = 0L

    private fun anotarPaso(o: Orden, r: Datos) {
        val que = when (o) {
            is Orden.GuardarCancion -> "guardar la canción «${o.cancion.nombre}»"; is Orden.BorrarCancion -> "borrar una canción"; is Orden.DuplicarCancion -> "duplicar una canción"
            is Orden.GuardarCue -> "guardar " + (if (o.cue.nombre == "") "un cue" else "el cue «${o.cue.nombre}»"); is Orden.BorrarCue -> "borrar un cue"; is Orden.DuplicarCue -> "duplicar un cue"
            is Orden.AlternarCue -> "activar o desactivar un cue"; is Orden.MoverCue -> "mover un cue"; is Orden.CopiarCue -> "copiar un cue"; is Orden.Restaurar -> "descartar lo grabado"
            is Orden.Importar -> if ((r.objeto("dato")?.entero("nuevas") ?: 0) > 0) "importar canciones" else return
            Orden.DescartarCambios -> "volver a lo guardado"
            is Orden.Deshacer, is Orden.Rehacer -> ""
            else -> return
        }
        synchronized(hechos) {
            when (o) {
                is Orden.Deshacer -> { val d = r.texto("dato"); if (d == null) { hechos.clear(); rehechos.clear() } else hechos.removeLastOrNull()?.let { rehechos.addLast(it.copy(que = d)) } }
                is Orden.Rehacer -> { val d = r.texto("dato"); if (d == null) rehechos.clear() else rehechos.removeLastOrNull()?.let { hechos.addLast(it.copy(que = d)) } }
                else -> { hechos.addLast(Cambio(++paso, que)); if (hechos.size > 100) hechos.removeFirst(); rehechos.clear() }
            }
        }
        _estado.update(::conPasos)
    }
    private fun conPasos(e: Estado) = synchronized(hechos) { e.copy(paso = paso, deshace = hechos.lastOrNull(), rehace = rehechos.lastOrNull()) }

    companion object { val DENTRO = Conexion("SIM", "Solo dentro de la app", 1) }
}
