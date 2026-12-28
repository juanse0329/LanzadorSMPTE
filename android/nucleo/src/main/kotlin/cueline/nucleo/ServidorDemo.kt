package cueline.nucleo

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.time.LocalTime
import java.time.format.DateTimeFormatter

/**
 * Un computador de mentira que vive dentro de la tablet. No usa la red ni toca Arena: anota lo que habría hecho.
 * No es seguro entre hilos: todo ocurre en el mismo hilo del ámbito que recibe.
 */
class ServidorDemo(
    override val equipo: Equipo = Demo.demo,
    ambito: CoroutineScope? = null,
    private val ahora: () -> Double = { System.nanoTime() / 1e9 },
    show: Show = Demo.show(),
    /** Recibe cada renglón del registro, para guardarlo completo. */
    private val alAnotar: (Nota) -> Unit = {},
) : Servidor {
    private val _estado = MutableStateFlow(Estado(show = show, entradas = Demo.entradas, salidas = Demo.salidas, elementos = Demo.elementos, deck = "Show"))
    private val _reloj = MutableStateFlow(Reloj())
    override val estado: StateFlow<Estado> = _estado
    override val reloj: StateFlow<Reloj> = _reloj

    /** Quién está generando la hora. La consola es la señal inventada de la tarjeta SoundGrid. */
    private class Fuente(val consola: Boolean, val desde: Tc, val fps: Int, val inicio: Double) { var enviados = 0L }
    private var fuente: Fuente? = null
    /** La tarjeta que estaba en uso antes de encender el simulador, para volver a ella al cortarlo. */
    private var entradaPrevia: Conexion? = null
    private var numero = 0L
    private var midiendo = ahora()
    private var vueltaRed = Double.MAX_VALUE
    private val cambiados = LinkedHashSet<String>()
    private val motor = Motor(::automatico, ::anotar)

    /** Algo que queda activo un tiempo. desde y hasta son horas del SMPTE, o del reloj de la tablet si se lanzó a mano. */
    private class Activo(val cancion: String?, val d: Destino, val desde: Double, val hasta: Double, val aMano: Boolean)
    private val activos = LinkedHashMap<String, Activo>()

    private class Paso(val cambio: Cambio, val canciones: List<Cancion>)
    private val pasados = ArrayList<Paso>()
    private val rehechos = ArrayList<Paso>()
    private val ciclo: Job?

    init {
        // también bloqueado: nada queda activo al detenerse el reloj o al salir de la canción
        motor.alDetenerse = { soltar("se detuvo el SMPTE") { !it.aMano }; devolver(false) }
        motor.alTerminar = { c -> soltar("se salió de la canción") { !it.aMano && it.cancion == c }; devolver(false) }
        aplicar(show)
        anotar(Nivel.Info, "Modo demo: nada sale de esta tablet")
        ciclo = ambito?.launch { while (isActive) { avanzar(); delay(33) } }
    }

    // ---------- el tiempo ----------
    /** Pone al día el reloj. Lo llama el ciclo, unas 30 veces por segundo; las pruebas lo llaman a mano. */
    fun avanzar() {
        val t = ahora()
        if (t >= vueltaRed) {
            vueltaRed = Double.MAX_VALUE
            _estado.value = _estado.value.copy(enlace = Enlace.Conectado)
            anotar(Nivel.Bien, "La tablet volvió a conectarse")
        }
        fuente?.takeIf(::seOye)?.let { f ->
            val van = ((t - f.inicio) * f.fps).toLong()
            // si Android detuvo la app un rato, no se repasan miles de cuadros
            if (van - f.enviados > 10 * f.fps) f.enviados = van - 1
            while (f.enviados <= van) {
                motor.cuadro(Tc.deCuadros(f.desde.cuadros(f.fps) + f.enviados, f.fps), f.inicio + f.enviados.toDouble() / f.fps, f.fps)
                f.enviados++
            }
        }
        motor.pulso(t)
        vencer(t)
        // sin conexión la pantalla se queda con lo último que supo; el show sigue
        if (_estado.value.enlace == Enlace.Conectado) publicar(t)
    }

    /** La consola solo se oye en la tarjeta SoundGrid. El simulador, en su entrada o por el mismo cable. */
    private fun seOye(f: Fuente): Boolean {
        val s = _estado.value.show
        return if (f.consola) s.entrada == Demo.soundgrid else s.entrada?.api == "SIM" || (s.entrada != null && s.entrada.api == s.salida?.api && s.entrada.canal == s.salida.canal)
    }

    private fun publicar(t: Double) {
        val pausa = motor.enPausa(t)
        val oye = fuente?.let(::seOye) == true
        _reloj.value = Reloj(motor.hora?.toString(), motor.sinSenal, motor.fps, motor.automatico, if (pausa) null else motor.actual, if (pausa) null else motor.cueActual,
            motor.vuelta, motor.cueBloqueado, motor.cueHace, motor.siguiente(), pausa, if (oye) 0.72f + 0.05f * kotlin.math.sin(t * 9).toFloat() else 0f,
            motor.perdidas, motor.saltos, (t - midiendo).toLong())
    }

    private fun arrancar(consola: Boolean, desde: Tc, fps: Int) { fuente = Fuente(consola, desde, fps, ahora()) }

    // ---------- solo del modo demo ----------
    val consolaEnviando: Boolean get() = fuente?.consola == true

    /** Finge que la consola envía SMPTE por SoundGrid. */
    fun consola(si: Boolean, desde: String = "00:59:55:00") {
        if (si) { _estado.value = _estado.value.copy(simulador = _estado.value.simulador.copy(encendido = false)); arrancar(true, Tc.leer(desde), 30) }
        else if (consolaEnviando) fuente = null
        refrescar()
    }

    /** Finge que se cae el wifi. Vuelve sola. */
    fun perderConexion(segundos: Double = 6.0) {
        vueltaRed = ahora() + segundos
        _estado.value = _estado.value.copy(enlace = Enlace.Perdido)
    }

    // ---------- pedidos ----------
    override suspend fun ordenar(orden: Orden, confirmado: Boolean): Respuesta {
        if (_estado.value.enlace == Enlace.Perdido) return Respuesta.No("No hay conexión con el computador.")
        return try { hacer(orden, confirmado) } catch (x: Falla) { Respuesta.No(x.message!!) }
    }

    override suspend fun controles(elemento: Elemento) = Demo.parametros(elemento)
    override fun cerrar() { ciclo?.cancel() }

    private fun hacer(o: Orden, confirmado: Boolean): Respuesta {
        val e = _estado.value
        val s = e.show
        when (o) {
            is Orden.Automatico -> { motor.automatico = o.si; anotar(Nivel.Info, if (o.si) "Lanzamiento AUTOMÁTICO" else "Lanzamiento BLOQUEADO") }
            is Orden.Lanzar -> {
                val c = s.canciones.firstOrNull { c -> c.cues.any { it.id == o.cue } } ?: throw Falla("Ese cue ya no existe.")
                val q = c.cues.first { it.id == o.cue }
                if (q.pendiente) throw Falla("Ese cue todavía no tiene acciones.")
                ejecutar(Motor.nombre(c, q), q.targets, "manual", c.id)
            }
            is Orden.Probar -> ejecutar("Prueba", listOf(o.destino), "manual")
            is Orden.GuardarCancion -> guardarCancion(o.cancion)
            is Orden.BorrarCancion -> editar("borrar la canción «${deCancion(o.id)}»") { cs -> cs.filter { it.id != o.id } }
            is Orden.DuplicarCancion -> editar("duplicar la canción «${deCancion(o.id)}»") { cs ->
                val c = cs.first { it.id == o.id }
                cs + c.copy(id = nuevoId(), nombre = c.nombre + " (copia)", activa = false, cues = renombrar(c.cues))
            }
            is Orden.GuardarCue -> {
                val c = s.canciones.firstOrNull { it.id == o.cancion } ?: throw Falla("Esa canción ya no existe.")
                c.copy(cues = listOf(o.cue)).revisar()
                editar("${if (s.cue(o.cue.id) == null) "agregar" else "editar"} el ${deCue(o.cue)} de «${c.nombre}»") { cs -> cs.map { x -> x.copy(cues = x.cues.filter { it.id != o.cue.id } + if (x.id == o.cancion) listOf(o.cue) else emptyList()) } }
            }
            is Orden.BorrarCue -> editar("borrar el ${deCue(s.cue(o.id))}") { cs -> cs.map { c -> c.copy(cues = c.cues.filter { it.id != o.id }) } }
            is Orden.DuplicarCue -> editar("duplicar el ${deCue(s.cue(o.id))}") { cs -> cs.map { c ->
                val q = c.cues.find { it.id == o.id }
                if (q == null) c else c.copy(cues = c.cues + q.copy(id = nuevoId(), nombre = q.nombre.ifEmpty { "Cue" } + " (copia)", activo = false))
            } }
            is Orden.AlternarCue -> {
                val q = s.cue(o.id) ?: throw Falla("Ese cue ya no existe.")
                editar("${if (q.activo) "desactivar" else "activar"} el ${deCue(q)}") { cs -> cs.map { c -> c.copy(cues = c.cues.map { if (it.id == o.id) it.copy(activo = !it.activo) else it }) } }
                anotar(Nivel.Info, "Cue «${q.nombre.ifEmpty { "Cue" }}» ${if (q.activo) "desactivado" else "activado"}")
            }
            is Orden.MoverCue -> {
                val c = s.canciones.firstOrNull { c -> c.cues.any { it.id == o.id } } ?: throw Falla("Ese cue ya no existe.")
                val q = c.cues.first { it.id == o.id }.copy(desfase = Tc.leer(o.desfase).toString())
                c.copy(cues = listOf(q)).revisar()
                editar("mover el ${deCue(q)}") { cs -> cs.map { x -> x.copy(cues = x.cues.map { if (it.id == q.id) q else it }) } }
            }
            is Orden.CopiarCue -> {
                val q = s.cue(o.id) ?: throw Falla("Ese cue ya no existe.")
                val van = o.canciones.map { id -> s.canciones.firstOrNull { it.id == id } ?: throw Falla("Una de esas canciones ya no existe.") }
                van.firstOrNull { !it.cabe(q.desfase, e.fines[it.id], motor.fps) }?.let { throw Falla("«${it.nombre}» termina antes de +${q.desfase}: el cue no cabe.") }
                editar("copiar el ${deCue(q)}") { cs -> cs.map { c -> if (c.id in o.canciones) c.copy(cues = c.cues + q.copy(id = nuevoId(), activo = true)) else c } }
                anotar(Nivel.Info, "${deCue(q).replaceFirstChar(Char::uppercase)} copiado a ${van.joinToString { it.nombre }}")
            }
            is Orden.Deshacer -> pasar(pasados, rehechos, o.desde, "Deshecho")
            is Orden.Rehacer -> pasar(rehechos, pasados, o.desde, "Rehecho")
            is Orden.Restaurar -> {
                val suyos = o.antes.cues.map { it.id }.toSet()
                editar("descartar lo grabado en «${o.antes.nombre}»") { cs -> cs.map { c -> if (c.id == o.antes.id) o.antes else c.copy(cues = c.cues.filter { it.id !in suyos }) } }
            }
            is Orden.Ordenar -> aplicar(s.copy(orden = o.como))
            is Orden.Importar -> {
                (o.canciones + o.escenas.flatMap { it.canciones }).forEach { it.revisar() }
                val horas = s.canciones.map { Tc.leer(it.inicio) }.toMutableSet()
                val nuevas = o.canciones.filter { horas.add(Tc.leer(it.inicio)) }.map { it.copy(id = nuevoId(), cues = renombrar(it.cues)) }
                val escenas = o.escenas.filter { x -> s.escenas.none { it.id == x.id || it.nombre == x.nombre } }
                // en la demo no hay Arena: lo que nombra el show importado se da por existente
                val hay = e.elementos.map { Triple(it.kind, it.name, it.parent) }.toMutableSet()
                val otros = (nuevas + escenas.flatMap { it.canciones }).flatMap { it.cues }.flatMap { it.targets }
                    .filter { it.kind != "app" && it.kind != "composition" && hay.add(Triple(it.kind, it.name, it.parent)) }
                    .map { Elemento(it.kind, it.id, it.name, "Del show importado", it.parent) }
                _estado.value = e.copy(elementos = e.elementos + otros)
                editar("importar canciones") { it + nuevas }
                aplicar(_estado.value.show.copy(escenas = s.escenas + escenas))
                anotar(Nivel.Bien, "Canciones importadas: ${nuevas.size}. Omitidas por tener la misma hora: ${o.canciones.size - nuevas.size}")
            }
            Orden.GuardarEscena -> {
                aplicar(s.copy(escenas = s.escenas.map { if (it.id == s.escenaActual) it.copy(canciones = s.canciones) else it }))
                anotar(Nivel.Bien, "Escena guardada: ${s.escena.nombre}")
            }
            Orden.DescartarCambios -> editar("volver a lo guardado") { s.escena.canciones }
            is Orden.CrearEscena -> {
                if (!motor.sinSenal && !confirmado) return Respuesta.Confirmar("¿Cambiar de escena?", "Está llegando SMPTE. La canción que suena no se lanza sola: se sigue desde el próximo cue.")
                val n = Escena(nombre = nombreLibre(o.nombre), canciones = if (o.copia) s.canciones.map { it.copy(id = nuevoId(), cues = renombrar(it.cues)) } else emptyList(), deck = if (o.copia) s.escena.deck else null)
                aplicar(s.copy(escenas = s.escenas + n))
                usar(n)
            }
            is Orden.LlamarEscena -> {
                if (!motor.sinSenal && !confirmado) return Respuesta.Confirmar("¿Cambiar de escena?", "Está llegando SMPTE. La canción que suena no se lanza sola: se sigue desde el próximo cue.")
                usar(s.escenas.firstOrNull { it.id == o.id } ?: throw Falla("Esa escena ya no existe."))
            }
            is Orden.NombrarEscena -> {
                val n = nombreLibre(o.nombre, s.escenaActual)
                aplicar(s.copy(escenas = s.escenas.map { if (it.id == s.escenaActual) it.copy(nombre = n) else it }))
            }
            is Orden.BorrarEscena -> {
                if (o.id == s.escenaActual) throw Falla("Esa escena está en uso. Llama otra antes de borrarla.")
                aplicar(s.copy(escenas = s.escenas.filter { it.id != o.id }))
            }
            Orden.AlternarDeck -> aplicar(s.copy(escenas = s.escenas.map { if (it.id == s.escenaActual) it.copy(deck = if (it.deck == null) e.deck else null) else it }))
            is Orden.UsarEntrada -> {
                canal(o.entrada)
                if (o.entrada == s.entrada) return Respuesta.Hecho
                if (!motor.sinSenal && !confirmado) return Respuesta.Confirmar("¿Cambiar de tarjeta?", "Está llegando SMPTE por «${s.entrada?.nombre}». Si cambias, los cues dejan de lanzarse hasta que llegue señal por la nueva.")
                entradaPrevia = null
                aplicar(s.copy(entrada = o.entrada))
                anotar(Nivel.Info, "Entrada: ${o.entrada.nombre}, canal ${o.entrada.canal}")
            }
            is Orden.UsarSalida -> { canal(o.salida); aplicar(s.copy(salida = o.salida)) }
            is Orden.Reproducir -> {
                val tc = Tc.leer(o.desde)
                if (o.fps !in listOf(24, 25, 30)) throw Falla("Elige 24, 25 o 30 cuadros por segundo.")
                if (tc.f >= o.fps) throw Falla("Ese cuadro no existe a esos cuadros por segundo.")
                if (!motor.sinSenal && !e.simulador.encendido && !confirmado) return Respuesta.Confirmar("¿Encender el simulador?", "Está llegando SMPTE de la consola. El simulador lo reemplaza y puede lanzar cues que no tocan.")
                _estado.value = e.copy(simulador = e.simulador.copy(encendido = true))
                if (s.entrada?.api != "SIM") { entradaPrevia = s.entrada; aplicar(s.copy(entrada = Demo.simulador)) }
                arrancar(false, tc, o.fps)
                anotar(Nivel.Aviso, "Simulador encendido desde $tc")
            }
            Orden.Cortar -> if (e.simulador.encendido) {
                fuente = null
                _estado.value = e.copy(simulador = e.simulador.copy(encendido = false))
                anotar(Nivel.Info, "Simulador cortado")
                entradaPrevia?.let { aplicar(_estado.value.show.copy(entrada = it)); anotar(Nivel.Info, "Entrada: ${it.nombre}, canal ${it.canal}") }
                entradaPrevia = null
            }
            is Orden.Volumen -> _estado.value = e.copy(simulador = e.simulador.copy(db = o.db.coerceIn(-60, 0)))
            is Orden.Silencio -> _estado.value = e.copy(simulador = e.simulador.copy(silencio = o.si))
            Orden.BuscarTarjetas -> anotar(Nivel.Info, "Tarjetas encontradas: ${e.entradas.size}")
            Orden.ReiniciarConteo -> { motor.reiniciarConteo(); midiendo = ahora() }
            Orden.LeerArena -> anotar(Nivel.Bien, "Composición leída: ${e.elementos.count { it.kind == "clip" }} videos")
            Orden.DevolverControles -> { soltar("se devolvió todo") { true }; devolver(true) }
            is Orden.Ajustes -> {
                if (!Regex("""[A-Za-z0-9.-]+""").matches(o.host)) throw Falla("La IP de Arena no es válida.")
                rango("Puerto", o.puerto, 1, 65535); rango("Señal estable", o.estableMs, 100, 5000); rango("Duración máxima", o.maximoMinutos, 1, 240)
                aplicar(s.copy(arenaHost = o.host, arenaPuerto = o.puerto, estableMs = o.estableMs, maximoMinutos = o.maximoMinutos))
            }
        }
        refrescar()
        return Respuesta.Hecho
    }

    private fun canal(c: Conexion) = rango("Canal", c.canal, 1, 512)
    private fun rango(que: String, v: Int, min: Int, max: Int) { if (v !in min..max) throw Falla("$que: escribe un número entre $min y $max.") }

    private fun guardarCancion(c: Cancion) {
        c.revisar()
        if (c.nombre.isBlank()) throw Falla("Ponle un nombre a la canción.")
        _estado.value.show.canciones.firstOrNull { c.activa && it.id != c.id && it.activa && Tc.leer(it.inicio) == Tc.leer(c.inicio) }
            ?.let { throw Falla("«${it.nombre}» ya empieza a esa hora. Cambia la hora o desactiva una.") }
        editar("${if (_estado.value.show.canciones.any { it.id == c.id }) "editar" else "agregar"} la canción «${c.nombre}»") { cs -> cs.filter { it.id != c.id } + c }
    }

    private fun nombreLibre(nombre: String, id: String? = null): String {
        val n = nombre.trim()
        if (n.isEmpty()) throw Falla("Ponle un nombre a la escena.")
        if (_estado.value.show.escenas.any { it.id != id && it.nombre.equals(n, true) }) throw Falla("Ya hay una escena «$n».")
        return n
    }

    // los cues que llaman a otro de su canción siguen llamando al correcto
    private fun renombrar(cues: List<Cue>): List<Cue> {
        val ids = cues.associate { it.id to nuevoId() }
        return cues.map { q -> q.copy(id = ids.getValue(q.id), targets = q.targets.map { d -> if (d.accion == "cue" && d.texto in ids) d.copy(texto = ids[d.texto]) else d }) }
    }

    private fun deCancion(id: String) = _estado.value.show.canciones.find { it.id == id }?.nombre ?: ""
    private fun deCue(q: Cue?) = if (q == null || q.nombre == "") "cue" else "cue «${q.nombre}»"

    // ---------- deshacer ----------
    /** Un cambio de la persona en canciones o cues. Se puede deshacer. */
    private fun editar(que: String, f: (List<Cancion>) -> List<Cancion>) {
        val s = _estado.value.show
        val nuevas = f(s.canciones)
        if (nuevas == s.canciones) return
        val n = _estado.value.paso + 1
        pasados.add(Paso(Cambio(n, que), s.canciones))
        if (pasados.size > MAXIMO) pasados.removeAt(0)
        rehechos.clear()
        _estado.value = _estado.value.copy(paso = n)
        aplicar(s.copy(canciones = nuevas))
    }

    private fun pasar(de: ArrayList<Paso>, a: ArrayList<Paso>, desde: Long, como: String) {
        val x = de.lastOrNull()?.takeIf { it.cambio.numero > desde } ?: return
        de.removeAt(de.lastIndex)
        val s = _estado.value.show
        a.add(Paso(x.cambio, s.canciones))
        aplicar(s.copy(canciones = x.canciones))
        anotar(Nivel.Info, "$como: ${x.cambio.que}")
    }

    private fun usar(n: Escena) {
        devolver(true)
        pasados.clear(); rehechos.clear()      // lo anterior era de otra escena
        aplicar(_estado.value.show.copy(escenaActual = n.id, canciones = n.canciones))
        anotar(Nivel.Info, "Escena en uso: ${n.nombre}")
    }

    private fun aplicar(s: Show) {
        motor.estable = s.estableMs / 1000.0
        motor.duracionMaxima = s.maximoMinutos * 60.0
        motor.poner(s.canciones)
        _estado.value = _estado.value.copy(show = s)
        refrescar()
    }

    private fun falla(d: Destino): String? = when {
        d.kind == "app" || d.kind == "composition" -> null
        _estado.value.elementos.any { it.kind == d.kind && it.name == d.name && it.parent == d.parent } -> null
        d.kind in listOf("clip", "column", "group") -> "no está en el deck activo"
        else -> "ya no existe en Arena"
    }

    private fun refrescar() {
        val e = _estado.value
        val s = e.show
        _estado.value = e.copy(
            deshace = pasados.lastOrNull()?.cambio, rehace = rehechos.lastOrNull()?.cambio,
            fallas = s.canciones.flatMap { it.cues }.associate { q -> q.id to q.targets.map(::falla) }.filterValues { l -> l.any { it != null } },
            fines = s.canciones.mapNotNull { c -> motor.finDe(c.id)?.let { c.id to Math.round(it).toInt() } }.toMap(),
            estadoEntrada = s.entrada?.let { if (it.api == "SIM") "Escuchando el simulador" else "${it.nombre}, canal ${it.canal}, 48 kHz" } ?: "Sin entrada",
            estadoSalida = s.salida?.takeIf { it.api != "SIM" }?.let { "${it.nombre}, canal ${it.canal}, 48 kHz" } ?: "Solo dentro de la app",
            estadoArena = "Demo: Arena simulado en ${s.arenaHost}:${s.arenaPuerto}")
    }

    /** Anota lo que se habría hecho en Arena. Una espera no se cumple: la demo dice todo de una vez. */
    private fun automatico(c: Cancion, cues: List<Cue>) {
        val van = (motor.ultimo ?: 0.0) - Tc.leer(c.inicio).segundos(motor.fps)
        val nombre = Motor.nombre(c, cues.last())
        cues.dropLast(1).forEach { ejecutar(nombre, it.targets, "automático", c.id, van - Tc.leer(it.desfase).segundos(motor.fps), true) }
        ejecutar(nombre, cues.last().targets, "automático", c.id, van - Tc.leer(cues.last().desfase).segundos(motor.fps))
    }

    /** hace: segundos que pasaron desde la hora del cue. Es más de cero si se entró a mitad de la canción. */
    private fun ejecutar(nombre: String, targets: List<Destino>, motivo: String, cancion: String? = null, hace: Double = 0.0, dentro: Boolean = false) {
        var bien = true
        var espera = 0.0
        val aMano = motivo == "manual"
        for (d in targets) {
            val f = falla(d)
            if (f != null) { bien = false; anotar(Nivel.Error, "${Destino.tipo(d.kind)} «${d.name}»: $f"); continue }
            if (d.accion == "bloquear") motor.automatico = false
            if (d.accion == "esperar") espera += d.segundos
            if (d.accion == "cue" && !dentro) _estado.value.show.cue(d.texto ?: "")?.let { ejecutar(d.name, it.targets, motivo, cancion, hace - espera, true) }
            val lugar = lugar(d) ?: continue
            activos.remove(lugar)      // lo que hubiera ahí ya fue reemplazado
            if (d.activa <= 0) { if (d.volver || d.accion == "poner") cambiados.add(lugar); continue }
            if (hace - espera >= d.activa - .05) { anotar(Nivel.Info, "${d.name}: no se activó, sus ${Destino.corto(d.activa)} s ya habían pasado"); continue }
            val desde = (if (aMano) ahora() else motor.ultimo ?: 0.0) - hace + espera
            activos[lugar] = Activo(cancion, d, desde, desde + d.activa, aMano)
        }
        if (dentro) return
        anotar(if (bien) Nivel.Bien else Nivel.Error, "$nombre ($motivo)")
        _estado.value = _estado.value.copy(ultimo = Lanzado(nombre, bien, hora()))
    }

    /** La capa que ocupa un video, o el control que se cambia. */
    private fun lugar(d: Destino): String? = when {
        d.accion == "poner" -> "${d.kind} ${d.name} ${d.ruta}"
        d.accion == "lanzar" && d.kind == "clip" -> _estado.value.elementos.find { it.kind == "clip" && it.name == d.name }?.donde?.takeIf { it.startsWith("Capa ") }?.substringBefore(",") ?: "Video ${d.name}"
        else -> null
    }

    private fun vencer(t: Double) {
        soltar("el SMPTE se devolvió") { a -> !a.aMano && motor.ultimo?.let { it < a.desde - .3 } == true }
        soltar(null) { a -> (if (a.aMano) t else motor.ultimo ?: return@soltar false) >= a.hasta - 1e-6 }
    }

    /** Quita o devuelve lo que estaba activo por un tiempo. Se hace también en BLOQUEADO. */
    private fun soltar(motivo: String?, cuales: (Activo) -> Boolean) {
        for ((k, a) in activos.filterValues(cuales)) {
            activos.remove(k)
            val porque = motivo ?: "cumplió sus ${Destino.corto(a.d.activa)} s"
            anotar(Nivel.Bien, if (a.d.accion == "poner") "${a.d.name}, ${a.d.control}: vuelve al valor que tenía ($porque)" else "${a.d.name}: quitado ($porque)")
        }
    }

    private fun devolver(pedida: Boolean) {
        if (cambiados.isEmpty() || !(motor.automatico || pedida)) return
        cambiados.clear()
        anotar(Nivel.Info, "Los controles volvieron a su valor original")
    }

    private companion object { const val MAXIMO = 100 }

    private fun hora() = LocalTime.now().format(DateTimeFormatter.ofPattern("HH:mm:ss"))
    private fun anotar(nivel: Nivel, texto: String) {
        val n = Nota(++numero, hora(), nivel, texto)
        alAnotar(n)
        _estado.value = _estado.value.let { it.copy(notas = (listOf(n) + it.notas).take(300)) }
    }
}
