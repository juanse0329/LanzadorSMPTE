package cueline.nucleo

import kotlinx.coroutines.async
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.runBlocking
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.util.concurrent.ConcurrentHashMap
import kotlin.concurrent.thread
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertIs
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class PruebasJson {
    @Test fun idaYVuelta() {
        val t = """{"a":[1,-2.5,1e3,true,false,null],"b":{"c":"ñ \"x\" \\ \n é"},"d":[],"e":{}}"""
        val v = Json.leer(t)
        assertEquals(mapOf("a" to listOf(1L, -2.5, 1000.0, true, false, null), "b" to mapOf("c" to "ñ \"x\" \\ \n é"), "d" to emptyList<Any>(), "e" to emptyMap<String, Any>()), v)
        assertEquals("""{"a":[1,-2.5,1000,true,false,null],"b":{"c":"ñ \"x\" \\ \n é"},"d":[],"e":{}}""", Json.escribir(v))
        assertEquals("\uD83C\uDFB5\u2028", Json.leer(Json.escribir("\uD83C\uDFB5\u2028")))
        for (malo in listOf("", "{", "[1,]", "{\"a\"}", "{a:1}", "\"x", "tru", "1 2", "\"\\u12\"", "-", "[".repeat(200))) assertFailsWith<Falla>(malo) { Json.leer(malo) }
    }

    @Test fun loDesconocidoVuelveIgual() {
        val t = """{"id":"q","nombre":"X","desfase":"00:00:01:00","activo":true,"nuevo":{"z":[1]},"targets":[{"kind":"clip","accion":"lanzar","name":"Olas","parent":"","id":5,"capa":2,"otros":[7,8],"segundos":0,"volver":false,"activa":6.5,"vuelve":1}]}"""
        @Suppress("UNCHECKED_CAST") val d = Json.leer(t) as Datos
        val q = leerCue(d)
        assertEquals(6.5, q.targets[0].activa); assertEquals(mapOf("capa" to 2L, "otros" to listOf(7L, 8L)), q.targets[0].extra)
        @Suppress("UNCHECKED_CAST") val v = Json.leer(Json.escribir(q.copy(nombre = "Y").datos())) as Datos
        assertEquals(q.copy(nombre = "Y"), leerCue(v)); assertEquals(d["nuevo"], v["nuevo"])
    }
}

class PruebasFluido {
    private fun hora(c: Long) = Tc.deCuadros(c, 30).toString()

    /** Avisos cada 62 ms que llegan con hasta 90 ms de demora, y la pantalla mirando cada 16. */
    @Test fun noSeSaltaCuadros() {
        val f = Fluido(); val azar = java.util.Random(7); val inicio = 108000L
        val avisos = (0 until 320).map { i -> val ms = i * 62.0; Triple(ms + azar.nextInt(90), ms, hora(inicio + (ms * 30 / 1000).toLong())) }.sortedBy { it.second }
        var n = 0; var llegada = 0.0; val vistos = mutableListOf<Long>(); var peor = 0.0
        var t = 0.0
        while (t < 19000) {
            while (n < avisos.size) { llegada = maxOf(llegada, avisos[n].first); if (llegada > t) break; f.poner(avisos[n].third, avisos[n].second, 30, false); n++ }
            f.ver(t)?.let { val c = Tc.leer(it).cuadros(30); if (t > 1000) { vistos += c; peor = maxOf(peor, kotlin.math.abs(c - (inicio + t * 30 / 1000))) } }
            t += 16
        }
        val pasos = vistos.zipWithNext { a, b -> b - a }
        assertTrue(pasos.all { it in 0..1 }, "saltos: ${pasos.filter { it !in 0..1 }}")
        assertTrue(vistos.distinct().size >= 535, "${vistos.distinct().size} cuadros en 18 s"); assertTrue(peor < 3, "se apartó $peor cuadros")
    }

    @Test fun seDetieneYSalta() {
        val f = Fluido()
        for (i in 0..20) f.poner(hora(1000L + i * 2), i * 66.7, 30, false)
        // quieto: muestra la hora exacta del computador
        for (i in 21..25) f.poner(hora(1040), i * 66.7, 30, false)
        assertEquals(hora(1040), f.ver(25 * 66.7 + 40))
        // otra canción: salta de una vez
        for (i in 26..28) f.poner(hora(90000L + i * 2), i * 66.7, 30, false)
        assertEquals(hora(90056), f.ver(28 * 66.7))
        // sin avisos no sigue inventando
        assertEquals(f.ver(28 * 66.7 + 260), f.ver(28 * 66.7 + 5000))
        f.poner(hora(90060), 30 * 66.7, 30, true); assertEquals(hora(90060), f.ver(30 * 66.7 + 100))
        f.poner(null, 31 * 66.7, 30, true); assertNull(f.ver(31 * 66.7))
    }
}

class PruebasVia {
    private fun ip(t: String) = java.net.InetAddress.getByName(t)
    @Test fun sabeHastaDondeLlega() {
        val v = Via(Camino.Usb, listOf(ip("192.168.42.129") to 24, ip("10.1.2.3") to 20, ip("fe80::1") to 64))
        for (si in listOf("192.168.42.1", "192.168.42.255", "10.1.0.1", "10.1.15.254")) assertTrue(v.alcanza(ip(si)), si)
        for (no in listOf("192.168.43.1", "10.1.16.1", "192.168.1.5", "fe80::2")) assertTrue(!v.alcanza(ip(no)), no)
        assertEquals(listOf("192.168.42.255", "10.1.15.255"), v.todos.map { it.hostAddress })
        assertEquals(listOf(Camino.Usb, Camino.Cable, Camino.Wifi, Camino.Otro), Camino.entries.sorted())
    }
}

/** Contra el servidor de verdad del programa de Windows. Solo corren si CUELINE_PC dice en qué puerto está (ver android/pc-de-prueba). */
class PruebasRed {
    private val puerto = System.getenv("CUELINE_PC")?.toIntOrNull()
    private class Recuerdo : Memoria { val m = ConcurrentHashMap<String, String>(); override fun leer(que: String) = m[que]; override fun guardar(que: String, valor: String?) { if (valor == null) m.remove(que) else m[que] = valor } }

    /** Lo que haría alguien frente al computador. */
    private fun pc(orden: String) = Socket("127.0.0.1", puerto!! + 1).use { s -> s.getOutputStream().write((orden + "\n").toByteArray()); s.getInputStream().bufferedReader().readLine()!! }
    private suspend fun hasta(que: String, ms: Long = 6000, f: () -> Boolean) { val fin = System.nanoTime() + ms * 1_000_000; while (!f()) { assertTrue(System.nanoTime() < fin, "No pasó: $que"); delay(20) } }
    private suspend fun ServidorRed.bien(o: Orden, confirmado: Boolean = false) = assertEquals(Respuesta.Hecho, ordenar(o, confirmado), "$o")
    private val ServidorRed.e get() = estado.value
    private val ServidorRed.r get() = reloj.value

    private suspend fun entrar(r: Red, p: Int = puerto!!): ServidorRed = when (val x = r.entrar("127.0.0.1", p, pc("pin"))) { is Llegada.Dentro -> x.servidor; is Llegada.No -> error(x.porque); is Llegada.FaltaPin -> error("pin ${x.fallo}") }
    private fun conPc(f: suspend () -> Unit) { if (puerto != null) runBlocking { f() } }

    @Test fun loEncuentraYEntraConPin() = conPc {
        val m = Recuerdo(); val red = Red(m, "Tablet A")
        val v = red.buscar(puerto!!).toList()
        assertTrue(v.any { it.nombre == "PC de prueba" && it.puerto == puerto && it.id != "" && it.version == "1.1.0 de prueba" }, "$v")
        assertEquals("", assertIs<Llegada.FaltaPin>(red.entrar("127.0.0.1", puerto)).fallo)
        val malo = if (pc("pin") == "000000") "000001" else "000000"
        assertEquals("Ese no es el PIN.", assertIs<Llegada.FaltaPin>(red.entrar("127.0.0.1", puerto, malo)).fallo)
        val s = entrar(red)
        assertEquals(listOf("Canción uno", "Canción dos"), s.e.show.canciones.map { it.nombre }); assertEquals(10, s.e.show.canciones[0].cues.size)
        hasta("arena, tarjetas y registro") { s.e.elementos.any { it.name == "Olas" } && s.e.entradas.size == 2 && s.e.notas.isNotEmpty() && s.e.fines["c1"] == 3780 }
        assertEquals(ServidorRed.DENTRO, s.e.show.salida); assertEquals("PC de prueba", s.equipo.nombre); assertEquals(false, s.e.show.sinGuardar)
        s.cerrar(); hasta("el computador nota que se fue") { pc("conectadas") == "" }
        // la segunda vez ya no pide PIN
        assertEquals(listOf("PC de prueba"), red.conocidos.map { it.nombre })
        val otra = assertIs<Llegada.Dentro>(red.entrar("127.0.0.1", puerto)).servidor; otra.cerrar()
        assertTrue("servidor para tablets" in assertIs<Llegada.No>(red.entrar("127.0.0.1", 1)).porque)
    }

    @Test fun lanzaBloqueaYSuena() = conPc {
        val s = entrar(Red(Recuerdo(), "Tablet B"))
        hasta("Arena") { s.e.arenaConectado }
        s.bien(Orden.Lanzar("q1")); hasta("llegó a Arena") { "Olas@100" in pc("ordenes") }; hasta("último") { s.e.ultimo?.nombre == "Canción uno, Entrada" }
        s.bien(Orden.Automatico(true)); hasta("automático") { s.r.automatico }; assertEquals("True", pc("automatico"))
        s.bien(Orden.Automatico(false)); hasta("bloqueado") { !s.r.automatico }
        s.bien(Orden.Reproducir("01:00:01:00", 30)); hasta("suena") { !s.r.sinSenal && s.r.cancion == "c1" && s.e.simulador.encendido }
        assertTrue(assertIs<Respuesta.Confirmar>(s.ordenar(Orden.UsarEntrada(Conexion("SIM", "Simulador", 1)))).pregunta.isNotEmpty())
        assertIs<Respuesta.Confirmar>(s.ordenar(Orden.CrearEscena("Otra", true)))
        s.bien(Orden.Volumen(-30)); hasta("volumen") { s.e.simulador.db == -30 }
        s.bien(Orden.Cortar); hasta("silencio") { s.r.sinSenal && !s.e.simulador.encendido }
        assertEquals(Respuesta.No("Ese cue ya no existe."), s.ordenar(Orden.Lanzar("nada")))
        s.cerrar()
    }

    @Test fun soloVerNoToca() = conPc {
        val s = entrar(Red(Recuerdo(), "Tablet V"))
        assertEquals(false, s.e.soloVer); assertTrue(s.e.manda)
        pc("permiso ver"); hasta("solo ver") { s.e.soloVer && !s.e.manda }
        val antes = pc("ordenes")
        for (o in listOf(Orden.Lanzar("q1"), Orden.Automatico(true), Orden.BorrarCue("q1"), Orden.Cortar)) assertTrue("solo puede ver" in assertIs<Respuesta.No>(s.ordenar(o)).porque, "$o")
        s.bien(Orden.Ordenar("nombre")); s.bien(Orden.Ordenar("hora"))      // es de la tablet, no del show
        assertEquals(antes, pc("ordenes")); assertEquals("False", pc("automatico"))
        pc("permiso todo"); hasta("control completo") { s.e.manda }
        s.bien(Orden.AlternarCue("q9")); s.bien(Orden.AlternarCue("q9"))
        s.cerrar()
    }

    @Test fun sinAgregarNoEntra() = conPc {
        val r = Red(Recuerdo(), "Tablet W"); val s = entrar(r); s.cerrar()      // gasta el PIN: ya no hay ninguno vigente
        assertTrue("Agregar tablet" in assertIs<Llegada.No>(Red(Recuerdo(), "Tablet X").entrar("127.0.0.1", puerto!!, "123456")).porque)
    }

    @Test fun editaSinPisarANadie() = conPc {
        val s = entrar(Red(Recuerdo(), "Tablet C"))
        hasta("aprendido") { s.e.show.cue("q2")!!.targets[0].id != null }
        val antes = s.e.show.cue("q2")!!
        s.bien(Orden.GuardarCue("c1", antes.copy(nombre = "De la tablet"), antes)); hasta("volvió") { s.e.show.cue("q2")!!.nombre == "De la tablet" && s.e.show.sinGuardar }
        assertTrue("\"Capa\":0" in pc("cue q2"), pc("cue q2"))      // lo que la tablet no conoce no se perdió
        assertEquals("guardar el cue «De la tablet»", s.e.deshace!!.que)
        pc("nombre Del computador")
        val viejo = antes.copy(nombre = "De la tablet")
        assertIs<Respuesta.Confirmar>(s.ordenar(Orden.GuardarCue("c1", antes.copy(nombre = "Otra vez"), viejo)))
        s.bien(Orden.GuardarCue("c1", antes.copy(nombre = "Otra vez"), viejo), true); hasta("reemplazado") { s.e.show.cue("q2")!!.nombre == "Otra vez" }
        s.bien(Orden.Deshacer()); hasta("deshecho") { s.e.show.cue("q2")!!.nombre == "Del computador" }; assertNotNull(s.e.rehace)
        s.bien(Orden.Rehacer()); hasta("rehecho") { s.e.show.cue("q2")!!.nombre == "Otra vez" }
        // grabar y descartar
        val c = s.e.show.canciones.first { it.id == "c2" }; val paso = s.e.paso
        s.bien(Orden.GuardarCue("c2", Cue(nombre = "Cue 1", desfase = "00:00:05:00"))); hasta("marcado") { s.e.show.canciones.first { it.id == "c2" }.cues.size == 2 }
        s.bien(Orden.MoverCue("r1", "00:00:03:00")); hasta("movido") { s.e.show.cue("r1")!!.desfase == "00:00:03:00" }
        s.bien(Orden.Deshacer(paso)); hasta("en su sitio") { s.e.show.cue("r1")!!.desfase == "00:00:00:00" }
        s.bien(Orden.Restaurar(c)); hasta("descartado") { s.e.show.canciones.first { it.id == "c2" }.cues.size == 1 }
        s.bien(Orden.CopiarCue("r1", listOf("c1"))); hasta("copiado") { s.e.show.canciones.first { it.id == "c1" }.cues.size == 11 }
        val otro = c.copy(color = "#112233"); s.bien(Orden.GuardarCancion(otro, c)); hasta("color") { s.e.show.canciones.first { it.id == "c2" }.color == "#112233" }
        // controles de Arena
        val p = s.controles(s.e.elementos.first { it.name == "Olas" })
        assertTrue(p.any { it.tipo == "rango" && it.nombre == "Opacidad" } && p.any { it.tipo == "lista" && "Add" in it.opciones }, "$p")
        assertFailsWith<Falla> { s.controles(Elemento("clip", 9, "No existe", "")) }
        s.bien(Orden.Ordenar("nombre")); assertEquals("nombre", s.e.show.orden)
        s.bien(Orden.DescartarCambios); hasta("como al guardar") { !s.e.show.sinGuardar && s.e.show.cue("q2")!!.nombre == "Coro" }
        s.bien(Orden.CrearEscena("Nueva", false)); hasta("escena") { s.e.show.canciones.isEmpty() && s.e.show.escena.nombre == "Nueva" }; assertNull(s.e.deshace)
        s.bien(Orden.LlamarEscena(s.e.show.escenas.first { it.nombre != "Nueva" }.id)); hasta("de vuelta") { s.e.show.canciones.size == 2 }
        val nueva = s.e.show.escenas.first { it.nombre == "Nueva" }.id; s.bien(Orden.BorrarEscena(nueva)); hasta("borrada") { s.e.show.escenas.size == 1 }
        s.cerrar()
    }

    /** Entre la tablet y el computador, una red que se puede cortar o congelar. */
    private class Cable(private val destino: Int) {
        private val s = ServerSocket(0); val puerto = s.localPort
        @Volatile var congelado = false; @Volatile var roto = false
        private val tubos = java.util.concurrent.CopyOnWriteArrayList<Socket>()
        init {
            thread(isDaemon = true) { while (true) { val a = try { s.accept() } catch (_: Exception) { return@thread }; if (roto) { a.close(); continue }; val b = Socket(); b.connect(InetSocketAddress("127.0.0.1", destino)); tubos += a; tubos += b; pasar(a, b); pasar(b, a) } }
        }
        private fun pasar(a: Socket, b: Socket) = thread(isDaemon = true) { val x = ByteArray(65536); try { while (true) { val n = a.getInputStream().read(x); if (n < 0) break; while (congelado) Thread.sleep(5); b.getOutputStream().write(x, 0, n) } } catch (_: Exception) { }; a.close(); b.close() }
        fun cortar() { roto = true; tubos.forEach { it.close() }; tubos.clear() }
        fun cerrar() { s.close(); cortar() }
    }

    @Test fun aguantaLaRed() = conPc {
        val cable = Cable(puerto!!)
        val s = entrar(Red(Recuerdo(), "Tablet D"), cable.puerto)
        // se congela un rato: avisa, no deja pedir, y lo que estaba en camino no se hace tarde
        val antes = pc("ordenes").split(" ").count { it.startsWith("Humo") }
        cable.congelado = true
        val pedida = kotlinx.coroutines.coroutineScope { val p = async { s.ordenar(Orden.Lanzar("r1")) }; hasta("avisa", 3500) { s.e.enlace == Enlace.Perdido }; assertEquals(Respuesta.No("No hay conexión con el computador."), s.ordenar(Orden.Lanzar("r1"))); cable.congelado = false; p.await() }
        assertIs<Respuesta.No>(pedida); hasta("vuelve") { s.e.enlace == Enlace.Conectado }
        delay(300); assertEquals(antes, pc("ordenes").split(" ").count { it.startsWith("Humo") }, "un cue retenido por la red no se lanza")
        // se corta del todo: insiste sola y entra sin PIN
        val notas = s.e.notas.size
        cable.cortar(); hasta("avisa del corte") { s.e.enlace == Enlace.Perdido }; delay(1500); cable.roto = false
        hasta("vuelve sola", 9000) { s.e.enlace == Enlace.Conectado }; s.bien(Orden.Lanzar("r1")); delay(300)
        assertEquals(s.e.notas.map { it.numero }.distinct().size, s.e.notas.size); assertTrue(s.e.notas.size >= notas)
        // el computador apaga y enciende el servidor
        pc("apagar"); hasta("apagado") { s.e.enlace == Enlace.Perdido }; pc("encender"); hasta("encendido", 9000) { s.e.enlace == Enlace.Conectado }
        // el computador la olvida: ya no insiste
        pc("olvidar"); hasta("fuera", 6000) { s.e.enlace == Enlace.Fuera }; assertTrue("PIN" in s.e.porque)
        s.cerrar(); cable.cerrar()
    }

    /** El mismo computador por dos redes inventadas: el «cable USB» es 127.0.0.1 y el «wifi», la dirección propia de esta máquina. */
    @Test fun prefiereElCableYCambiaSola() = conPc { kotlinx.coroutines.coroutineScope {
        fun via(c: Camino, d: String) = java.net.InetAddress.getByName(d).let { ip -> Via(c, listOf(ip to 32), { it.bind(InetSocketAddress(ip, 0)) }, { it.bind(InetSocketAddress(ip, 0)) }) }
        val propia = java.net.NetworkInterface.getNetworkInterfaces().toList().filter { it.isUp && !it.isLoopback }.flatMap { it.interfaceAddresses }.first { it.address is java.net.Inet4Address }.address.hostAddress!!
        val wifi = via(Camino.Wifi, propia); val usb = via(Camino.Usb, "127.0.0.1")
        var hay = listOf(wifi, usb)
        val red = Red(Recuerdo(), "Tablet E") { hay }
        val v = red.buscar(puerto!!).toList().filter { it.nombre == "PC de prueba" && it.camino != Camino.Otro }.distinct()
        assertEquals(setOf(propia to Camino.Wifi, "127.0.0.1" to Camino.Usb), v.map { it.ip to it.camino }.toSet())
        val s = when (val x = red.entrar("127.0.0.1", puerto, pc("pin"))) { is Llegada.Dentro -> x.servidor; else -> error("$x") }
        assertEquals(Camino.Usb, s.e.camino)
        // se suelta el cable en plena canción: pasa al wifi, y la orden siguiente llega
        s.bien(Orden.Reproducir("01:00:01:00", 30)); hasta("suena") { !s.r.sinSenal && s.r.cancion == "c1" && !s.r.enPausa }
        hay = listOf(wifi); val t = System.nanoTime(); hasta("avisa") { s.e.enlace == Enlace.Perdido }
        hasta("sigue por wifi", 5000) { s.e.enlace == Enlace.Conectado && s.e.camino == Camino.Wifi }; println("Del cable al wifi en ${(System.nanoTime() - t) / 1_000_000} ms")
        assertEquals(propia, s.equipo.ip)
        // vuelve el cable: mientras suena no se toca la conexión
        hay = listOf(wifi, usb); val fin = System.nanoTime() + 4_000_000_000L
        while (System.nanoTime() < fin) { assertEquals(Camino.Wifi, s.e.camino); assertEquals(Enlace.Conectado, s.e.enlace); delay(50) }
        // con el SMPTE quieto pasa al cable sin mostrar que se cayó
        s.bien(Orden.Cortar); var cayo = false; val mira = async { s.estado.collect { if (it.enlace != Enlace.Conectado) cayo = true } }
        hasta("vuelve al cable", 16000) { s.e.camino == Camino.Usb }; delay(500); mira.cancel()
        assertTrue(!cayo, "se vio como una caída"); assertEquals("127.0.0.1", s.equipo.ip); hasta("el show sigue a la vista") { s.e.show.canciones.size == 2 }
        s.bien(Orden.Automatico(true)); hasta("manda por el cable") { s.r.automatico }; s.bien(Orden.Automatico(false))
        // si el cable está pero por ahí no contesta nadie, se queda en el wifi
        hay = listOf(wifi); hasta("otra vez wifi", 8000) { s.e.camino == Camino.Wifi && s.e.enlace == Enlace.Conectado }
        hay = listOf(wifi, Via(Camino.Usb, listOf(java.net.InetAddress.getByName("10.255.255.1") to 32), { throw java.io.IOException("sin salida") }, { throw java.io.IOException("sin salida") }))
        delay(3000); assertEquals(Camino.Wifi, s.e.camino); assertEquals(Enlace.Conectado, s.e.enlace)
        // se va el wifi y queda el cable: también cambia
        hay = listOf(usb); pc("apagar"); hasta("se cortó") { s.e.enlace == Enlace.Perdido }; pc("encender"); hasta("entra por el cable", 25000) { s.e.camino == Camino.Usb && s.e.enlace == Enlace.Conectado }
        s.cerrar()
    } }
}
