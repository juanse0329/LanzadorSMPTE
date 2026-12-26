package cueline.nucleo

import kotlinx.coroutines.runBlocking
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertIs
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class Pruebas {
    private var t = 1000.0
    private val s = ServidorDemo(ahora = { t })
    private fun pasar(segundos: Double) { repeat((segundos * 30).toInt()) { t += 1 / 30.0; s.avanzar() } }
    private fun o(x: Orden) = runBlocking { s.ordenar(x) }
    private fun bien(x: Orden) = assertEquals(Respuesta.Hecho, o(x))
    private val r get() = s.reloj.value
    private val e get() = s.estado.value
    private fun dijo(x: String) = e.notas.any { x in it.texto }

    @Test fun horas() {
        assertEquals("01:02:03:04", Tc.leer("1:2:3:4").toString())
        assertEquals("00:00:00:00", Tc.leer("23:59:59:29").mas(Tc(0, 0, 0, 1), 30).toString())
        assertEquals("23:59:59:29", Tc(0, 0, 0, 0).menos(Tc(0, 0, 0, 1), 30).toString())
        assertFailsWith<Falla> { Tc.leer("25:00:00:00") }
        assertFailsWith<Falla> { Tc.leer("hola") }
    }

    @Test fun coloresDeLaCuenta() {
        assertEquals("#F79CCC", colorDeCuenta("#F472B6"))
        for (x in listOf("#E5484D", "#FF0000", "#F2B84B", "#FACC15", "nada")) assertEquals(BLANCO, colorDeCuenta(x), x)
        for (x in listOf("#0000FF", "#4DB6E5", "#5CEB9A", "#000000")) assertTrue(colorDeCuenta(x) != BLANCO, x)
        assertEquals("#B3B3FF", colorDeCuenta("#0000FF"))
    }

    @Test fun elArranqueNoCuentaComoSalto() {
        val m = Motor({ _, _ -> }, { _, _ -> }); var n = 0L
        fun cuadros(cuantos: Int) = repeat(cuantos) { m.cuadro(Tc.deCuadros(n, 30), n / 30.0, 30); n++ }
        cuadros(3); n++; cuadros(20); assertFalse(m.sinSenal); assertEquals(0, m.saltos)
        n++; cuadros(5); assertEquals(1, m.saltos)
    }

    @Test fun abreBloqueadoYNoLanza() {
        assertFalse(r.automatico)
        s.consola(true); pasar(8.0)
        assertFalse(r.sinSenal); assertEquals("a", r.cancion); assertEquals("a1", r.cue); assertTrue(r.cueBloqueado)
        assertNull(e.ultimo); assertTrue(dijo("BLOQUEADO: no se lanzó"))
    }

    @Test fun automaticoLanzaEnOrden() {
        bien(Orden.Automatico(true)); s.consola(true); pasar(6.0)
        assertEquals("Canción demo 1, Entrada", e.ultimo?.nombre)
        assertEquals("a2", r.siguiente?.id)
        pasar(10.0)
        assertEquals("Canción demo 1, Verso", e.ultimo?.nombre); assertEquals(true, e.ultimo?.bien)
        assertEquals(0, r.perdidas); assertEquals(0, r.saltos)
    }

    @Test fun alActivarNoRelanzaLoPasado() {
        s.consola(true); pasar(8.0); bien(Orden.Automatico(true)); pasar(2.0)
        assertNull(e.ultimo)
        pasar(6.0); assertEquals("Canción demo 1, Verso", e.ultimo?.nombre)
    }

    @Test fun perderLaSenal() {
        bien(Orden.Automatico(true)); s.consola(true); pasar(7.0); s.consola(false)
        pasar(1.0); assertTrue(r.sinSenal); assertEquals("a", r.cancion); assertFalse(dijo("valor original")); assertEquals(1, r.perdidas)
        pasar(5.0); assertTrue(dijo("valor original")); assertFalse(r.enPausa)
        pasar(5.0); assertTrue(r.enPausa); assertNull(r.cancion)
    }

    @Test fun cambiarTarjetaPideConfirmar() {
        val otra = Demo.entradas[1]
        s.consola(true); pasar(2.0)
        assertIs<Respuesta.Confirmar>(o(Orden.UsarEntrada(otra)))
        assertEquals(Demo.soundgrid, e.show.entrada)
        bien(Orden.UsarEntrada(otra, true)); pasar(1.0)
        assertTrue(r.sinSenal)
        bien(Orden.UsarEntrada(Demo.soundgrid)); pasar(2.0); assertFalse(r.sinSenal)
        assertIs<Respuesta.No>(o(Orden.UsarEntrada(Demo.soundgrid.copy(canal = 900))))
    }

    @Test fun simulador() {
        s.consola(true); pasar(2.0)
        assertIs<Respuesta.Confirmar>(o(Orden.Reproducir("01:02:00:00", 25)))
        assertFalse(e.simulador.encendido); assertTrue(s.consolaEnviando)
        bien(Orden.Reproducir("01:02:00:00", 25, true)); pasar(2.0)
        assertTrue(e.simulador.encendido); assertFalse(s.consolaEnviando); assertEquals("b", r.cancion); assertEquals(25, r.fps)
        bien(Orden.Reproducir("01:00:00:00", 30)); pasar(1.0); assertEquals("a", r.cancion)    // ya era el simulador: no pregunta
        assertEquals(Demo.simulador, e.show.entrada)
        bien(Orden.Cortar); pasar(1.0); assertTrue(r.sinSenal); assertEquals(Demo.soundgrid, e.show.entrada)
        assertIs<Respuesta.No>(o(Orden.Reproducir("01:00:00:28", 25)))
    }

    @Test fun sinConexionNoSeOrdenaPeroElShowSigue() {
        bien(Orden.Automatico(true)); s.consola(true); pasar(3.0)
        s.perderConexion(6.0); val vista = r.hora
        assertIs<Respuesta.No>(o(Orden.Automatico(false)))
        pasar(4.0); assertEquals(vista, r.hora); assertEquals(Enlace.Perdido, e.enlace)
        pasar(3.0); assertEquals(Enlace.Conectado, e.enlace); assertTrue(r.automatico); assertEquals("Canción demo 1, Entrada", e.ultimo?.nombre)
    }

    @Test fun escenas() {
        assertFalse(e.show.sinGuardar)
        bien(Orden.AlternarCue("a1")); assertTrue(e.show.sinGuardar)
        bien(Orden.AlternarCue("a1")); assertFalse(e.show.sinGuardar)
        bien(Orden.BorrarCancion("b")); bien(Orden.DescartarCambios); assertEquals(3, e.show.canciones.size)
        bien(Orden.CrearEscena("Copia", true)); assertEquals(3, e.show.canciones.size); assertFalse(e.show.canciones.any { it.id == "a" })
        assertIs<Respuesta.No>(o(Orden.CrearEscena("copia", false)))
        assertIs<Respuesta.No>(o(Orden.BorrarEscena(e.show.escenaActual)))
        bien(Orden.LlamarEscena("e1")); assertTrue(e.show.canciones.any { it.id == "a" })
    }

    @Test fun editar() {
        val a = e.show.canciones.first { it.id == "a" }
        assertIs<Respuesta.No>(o(Orden.GuardarCancion(Cancion(nombre = "Otra", inicio = a.inicio))))
        assertIs<Respuesta.No>(o(Orden.GuardarCue("a", Cue(desfase = "00:05:00:00", targets = a.cues[0].targets))))
        bien(Orden.GuardarCue("b", a.cues[0])); assertNull(e.show.canciones.first { it.id == "a" }.cues.find { it.id == "a1" })
        assertNotNull(e.show.canciones.first { it.id == "b" }.cues.find { it.id == "a1" })
    }

    @Test fun avisaLoQueNoExiste() {
        assertEquals(setOf("c2"), e.fallas.keys)
        bien(Orden.Lanzar("c2")); assertEquals(false, e.ultimo?.bien)
        bien(Orden.Lanzar("a1")); assertEquals(true, e.ultimo?.bien)     // a mano funciona aunque esté bloqueado
    }

    @Test fun editarEnVivoNoDispara() {
        bien(Orden.Automatico(true)); s.consola(true); pasar(8.0)
        val antes = e.ultimo
        val a = e.show.canciones.first { it.id == "a" }
        bien(Orden.GuardarCue("a", Cue("nuevo", "Nuevo", "00:00:01:00", targets = a.cues[0].targets))); pasar(1.0)
        assertEquals(antes, e.ultimo)
    }

    @Test fun volverDespuesDeUnaPausaLarga() {
        bien(Orden.Automatico(true)); s.consola(true); pasar(7.0)
        t += 20; s.avanzar(); pasar(1.0)
        assertFalse(r.sinSenal); assertEquals("a", r.cancion)
    }

    @Test fun importar() {
        val q = Cue("x", "Uno", targets = listOf(Destino(name = "Video ajeno", id = 77)))
        bien(Orden.Importar(listOf(Cancion("n", "Nueva", inicio = "05:00:00:00", cues = listOf(q)), Cancion("m", "Repetida", inicio = "01:00:00:00", cues = listOf(q))), listOf(Escena("z", "Gira"))))
        assertEquals(4, e.show.canciones.size); assertTrue(e.show.escenas.any { it.nombre == "Gira" })
        assertEquals(setOf("c2"), e.fallas.keys); assertTrue(e.show.sinGuardar)
    }

    @Test fun grabarSinAcciones() {
        bien(Orden.Automatico(true)); s.consola(true); pasar(8.0)
        bien(Orden.GuardarCue("a", Cue("g", "Cue 1", "00:00:05:00")))
        assertTrue(e.show.cue("g")!!.pendiente); assertEquals("a1", r.cue); assertEquals("a2", r.siguiente?.id)
        val antes = e.ultimo; pasar(1.0); assertEquals(antes, e.ultimo)
        assertIs<Respuesta.No>(o(Orden.Lanzar("g"))); assertFalse("g" in e.fallas)
        bien(Orden.BorrarCue("g")); assertFalse(e.show.sinGuardar)
    }
}
