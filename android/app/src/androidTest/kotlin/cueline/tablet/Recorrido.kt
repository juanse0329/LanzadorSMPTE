package cueline.tablet

import android.content.Intent
import android.graphics.Bitmap
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.view.InputDevice
import android.view.MotionEvent
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Canvas
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.CanvasDrawScope
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.LayoutDirection
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import androidx.test.uiautomator.By
import androidx.test.uiautomator.BySelector
import androidx.test.uiautomator.Configurator
import androidx.test.uiautomator.UiDevice
import androidx.test.uiautomator.UiObject2
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File
import java.util.regex.Pattern

/** Abre la app de verdad en un emulador, la recorre como una persona y guarda fotos. */
@RunWith(AndroidJUnit4::class)
class Recorrido {
    private val inst = InstrumentationRegistry.getInstrumentation()
    private val d = UiDevice.getInstance(inst)
    private val carpeta = File(inst.targetContext.getExternalFilesDir(null), "fotos").apply { mkdirs() }

    private fun foto(n: String) = File(carpeta, "$n.jpg").outputStream().use { inst.uiAutomation.takeScreenshot().compress(Bitmap.CompressFormat.JPEG, 82, it) }
    /** Busca leyendo la pantalla de nuevo cada vez: con el reloj corriendo, la copia de Android se queda vieja. */
    private fun esperar(plazo: Long, listo: () -> Boolean): Boolean {
        val fin = System.currentTimeMillis() + plazo
        while (true) { inst.uiAutomation.clearCache(); if (listo()) return true; if (System.currentTimeMillis() > fin) return false; Thread.sleep(250) }
    }
    private fun hallar(s: BySelector, que: String): UiObject2 {
        var o: UiObject2? = null
        if (!esperar(30000) { o = d.findObject(s); o != null }) { foto("error-" + que.filter(Char::isLetterOrDigit)); throw AssertionError("No apareció: $que") }
        return o!!
    }
    private fun seFue(s: BySelector, que: String) { if (!esperar(12000) { !d.hasObject(s) }) { foto("error"); throw AssertionError("Sigue: $que") } }
    private fun texto(t: String) = hallar(By.text(t), t)
    private fun nombre(t: String) = hallar(By.desc(t), t)
    private fun tocar(o: UiObject2) { val c = o.visibleCenter; d.click(c.x, c.y); Thread.sleep(500) }
    private fun falta(t: String) = seFue(By.text(t), t)

    /** Un toque de un tercio de segundo mientras la pantalla se congela segundo y medio. */
    private fun toqueCongelado(x: Int, y: Int) {
        val t = SystemClock.uptimeMillis()
        fun dedo(que: Int, espera: Boolean) = MotionEvent.obtain(t, SystemClock.uptimeMillis(), que, x.toFloat(), y.toFloat(), 0).let { it.source = InputDevice.SOURCE_TOUCHSCREEN; inst.uiAutomation.injectInputEvent(it, espera); it.recycle() }
        dedo(MotionEvent.ACTION_DOWN, true); Thread.sleep(150)
        Handler(Looper.getMainLooper()).post { Thread.sleep(1500) }
        Thread.sleep(150); dedo(MotionEvent.ACTION_UP, false); Thread.sleep(3000)
    }

    /** Instantes fijos de la entrada, para revisar el dibujo sin depender de la velocidad del emulador. */
    @Test fun entrada() {
        val e = Entrada()
        for (t in listOf(.2, .45, .62, 1.12)) {
            val b = Bitmap.createBitmap(1280, 800, Bitmap.Config.ARGB_8888); b.eraseColor(0xFF0B1611.toInt())
            CanvasDrawScope().draw(Density(1f), LayoutDirection.Ltr, Canvas(b.asImageBitmap()), Size(1280f, 800f)) { with(e) { mostrar(t) } }
            File(carpeta, "00-entrada-${(t * 100).toInt()}.jpg").outputStream().use { b.compress(Bitmap.CompressFormat.JPEG, 90, it) }
            check(b.getPixel(640, 780) == 0xFF0B1611.toInt() && (0 until 1280 step 4).any { x -> (0 until 800 step 4).any { y -> b.getPixel(x, y) != 0xFF0B1611.toInt() } }) { "No dibujó en $t" }
        }
    }

    @Test fun recorrido() {
        Configurator.getInstance().waitForIdleTimeout = 0
        val ctx = inst.targetContext
        ctx.startActivity(ctx.packageManager.getLaunchIntentForPackage(ctx.packageName)!!.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK))
        Thread.sleep(1700); foto("01-entrada"); Thread.sleep(1800); foto("01b-entrada")
        // las flechas mueven el cursor dentro del campo
        nombre("Entrar a Demo"); Thread.sleep(3000); tocar(texto("Escribir la IP"))
        val ip = hallar(By.desc("Dirección IP"), "campo IP").visibleBounds; d.click(ip.right - 20, ip.centerY()); Thread.sleep(800)
        d.executeShellCommand("input text 25"); d.executeShellCommand("input keyevent 21"); d.executeShellCommand("input text 7"); Thread.sleep(800); foto("30-flechas")
        hallar(By.text("192.168.1.275"), "IP escrita con flechas"); tocar(texto("Cancelar")); Thread.sleep(800)
        tocar(nombre("Entrar a Demo")); texto("Bloqueado"); foto("03-panel")
        // el botón lleva el nombre del servidor y permite cambiarlo
        tocar(texto("Demo")); tocar(texto("Cambiar de servidor")); tocar(nombre("Entrar a Demo")); texto("Demo"); texto("Bloqueado")

        // llega SMPTE de la consola con el automático encendido
        tocar(texto("Bloqueado")); texto("Automático")
        tocar(texto("Demo")); foto("04-demo"); tocar(texto("Que llegue SMPTE de la consola"))
        hallar(By.textStartsWith("Sigue en"), "próximo cue"); Thread.sleep(7000); foto("05-sonando")

        // cambiar de tarjeta con señal pide confirmar
        tocar(hallar(By.desc(Pattern.compile("Tarjeta: .*")), "tarjeta")); tocar(texto("CABLE Output (demo)"))
        texto("¿Cambiar de tarjeta?"); foto("06-confirmar"); tocar(texto("Cancelar"))

        // el emulador es lento: se empieza la canción de nuevo para alcanzar a ver la línea de tiempo
        tocar(texto("Demo")); tocar(texto("Cortar el SMPTE de la consola")); tocar(texto("Demo")); tocar(texto("Que llegue SMPTE de la consola"))
        tocar(nombre("En vivo")); texto("Salir"); nombre("Cue Coro"); Thread.sleep(6000); foto("07-en-vivo")
        tocar(nombre("Cue Coro")); foto("08-cue-en-vivo")
        // un toque corto no lanza; mantenerlo sí
        val lanzar = nombre("Mantén presionado para lanzar"); val punto = lanzar.visibleCenter
        d.click(punto.x, punto.y); Thread.sleep(1200); nombre("Mantén presionado para lanzar")
        toqueCongelado(punto.x, punto.y); nombre("Mantén presionado para lanzar")
        d.swipe(punto.x, punto.y, punto.x, punto.y, 400)
        seFue(By.desc("Mantén presionado para lanzar"), "No lanzó al mantenerlo")
        // la canción dura 80 segundos: se empieza de nuevo para que no se acabe antes de revisar la lista
        tocar(texto("Salir")); tocar(texto("Demo")); tocar(texto("Cortar el SMPTE de la consola")); tocar(texto("Demo")); tocar(texto("Que llegue SMPTE de la consola"))
        tocar(nombre("En vivo")); nombre("Cue Coro"); Thread.sleep(3000)
        // deslizar encoge la línea de tiempo y muestra los cues; al revés, vuelve
        d.swipe(640, 640, 640, 250, 40); nombre("Mantener para lanzar Coro"); Thread.sleep(1500); foto("19-en-vivo-lista")
        val uno = nombre("Mantener para lanzar Final").visibleCenter; d.swipe(uno.x, uno.y, uno.x, uno.y, 400); Thread.sleep(800)
        tocar(texto("Ver línea")); nombre("Cue Coro"); Thread.sleep(800); foto("20-en-vivo-linea")
        tocar(texto("Salir"))

        tocar(texto("Demo")); tocar(texto("Perder la conexión 6 segundos"))
        hallar(By.textStartsWith("Sin conexión con"), "aviso de conexión"); foto("09-sin-conexion")
        seFue(By.textStartsWith("Sin conexión con"), "No reconectó")

        // editar un cue
        tocar(texto("Demo")); tocar(texto("Cortar el SMPTE de la consola")); Thread.sleep(2000)
        d.swipe(400, 330, 400, 640, 30); Thread.sleep(1500)      // si el emulador va lento ya sonó «Final» y la lista escondió «Coro»
        tocar(nombre("Más de Coro")); tocar(texto("Editar…"))
        tocar(hallar(By.descStartsWith("Editar Video «Luces rojas»: Transform"), "acción")); Thread.sleep(600); foto("10-editar-cue")
        tocar(texto("Guardar cue")); falta("Guardar cue")

        tocar(texto("+ Canción")); foto("11-cancion"); tocar(texto("Cancelar"))
        tocar(texto("Simulador")); Thread.sleep(400); foto("12-simulador")
        tocar(texto("Arena")); foto("13-arena")
        tocar(texto("Registro")); foto("14-registro"); texto("Canción demo 1, Final (manual)")
        // más abajo en la lista, según cuánto haya pasado
        for (i in 1..6) if (!esperar(1000) { d.hasObject(By.text("Canción demo 1, Coro (manual)")) }) d.swipe(1060, 600, 1060, 420, 30)
        texto("Canción demo 1, Coro (manual)")
        tocar(texto("Exportar registro")); texto("Guardar el de hoy"); foto("21-exportar")
        tocar(texto("Compartir el de hoy")); Thread.sleep(3500); foto("22-compartir"); d.pressBack(); Thread.sleep(1200)
        val hoy = File(inst.targetContext.filesDir, "registro").listFiles()!!.single().readText()
        check("Canción demo 1, Coro (manual)" in hoy && "Modo demo" in hoy) { hoy }

        // el rebote al final de la lista: la foto se toma con el dedo puesto
        val dedo = Thread { d.swipe(400, 700, 400, 120, 160) }
        d.swipe(400, 680, 400, 150, 15); d.swipe(400, 680, 400, 150, 15); Thread.sleep(600)
        dedo.start(); Thread.sleep(900); foto("23-rebote"); dedo.join(); Thread.sleep(900); foto("24-despues-del-rebote")

        // animaciones a cámara lenta, para verlas a medio camino
        d.executeShellCommand("settings put global animator_duration_scale 8"); Thread.sleep(600)
        val arena = texto("Arena").visibleCenter; d.click(arena.x, arena.y); Thread.sleep(500); foto("25-pestana-en-camino"); Thread.sleep(3000)
        val demo = texto("Demo").visibleCenter; d.click(demo.x, demo.y); Thread.sleep(700); foto("26-ventana-saliendo")
        d.executeShellCommand("settings put global animator_duration_scale 1"); Thread.sleep(4000); d.pressBack(); Thread.sleep(1500)
        tocar(nombre("Escena Show demo")); foto("15-escenas"); tocar(texto("Cerrar"))

        // entre canciones, y en una tablet pequeña
        tocar(nombre("En vivo")); texto("Esperando SMPTE"); foto("16-en-vivo-sin-cancion")
        tocar(nombre("Ver cues de Canción demo 2")); nombre("Mantener para lanzar Destello"); Thread.sleep(1200); foto("27-cues-en-ventana")
        tocar(texto("Cerrar")); nombre("Ver cues de Canción demo 1"); tocar(texto("Salir"))

        // modo grabación, con el simulador
        tocar(nombre("Más de Canción demo 2")); tocar(texto("Grabar cues…")); texto("Esperando SMPTE"); foto("31-grabar")
        tocar(texto("Reproducir con simulador")); texto("Cortar simulador"); Thread.sleep(3500)
        tocar(nombre("Marcar cue")); nombre("Ajustar Cue 1"); Thread.sleep(2500); d.pressKeyCode(android.view.KeyEvent.KEYCODE_SPACE); nombre("Ajustar Cue 2")
        Thread.sleep(2500); tocar(nombre("Marcar cue")); nombre("Ajustar Cue 3"); foto("32-grabando")
        tocar(texto("Deshacer la última marca")); Thread.sleep(800); foto("32b-deshecho"); seFue(By.desc("Ajustar Cue 3"), "No deshizo")
        tocar(texto("Cortar simulador")); tocar(nombre("Ajustar Cue 1")); tocar(texto("+1 cuadro")); Thread.sleep(600); foto("33-ajustar"); tocar(texto("Ponerle acciones…"))
        texto("Editar cue"); Thread.sleep(900); foto("34-acciones"); tocar(texto("Cancelar")); Thread.sleep(600); tocar(texto("Listo"))
        hallar(By.textContains("por completar"), "cues por completar"); Thread.sleep(500); foto("35-por-completar")
        // sin nada sonando, En vivo dice cuántos faltan; y en la línea, uno sin acciones no se puede lanzar
        tocar(nombre("En vivo")); hallar(By.text("5 cues, 2 por completar"), "por completar en En vivo"); foto("38-reposo-por-completar"); tocar(texto("Salir"))
        tocar(nombre("Más de Canción demo 2")); tocar(texto("Grabar cues…")); tocar(texto("Reproducir con simulador")); texto("Cortar simulador"); tocar(texto("Listo"))
        tocar(nombre("En vivo")); tocar(nombre("Cue Cue 1")); texto("Sin acciones, por completar"); Thread.sleep(700); foto("39-cue-por-completar")
        val sin = nombre("Mantén presionado para lanzar").visibleCenter; d.swipe(sin.x, sin.y, sin.x, sin.y, 400); Thread.sleep(800); nombre("Mantén presionado para lanzar")
        tocar(texto("Cerrar")); tocar(texto("Salir")); tocar(texto("Simulador")); tocar(texto("Cortar"))
        d.executeShellCommand("wm size 960x600"); Thread.sleep(2500)
        tocar(texto("Demo")); tocar(texto("Que llegue SMPTE de la consola")); hallar(By.textStartsWith("Sigue en"), "próximo cue"); Thread.sleep(6000); foto("17-pequena")
        tocar(nombre("En vivo")); Thread.sleep(3000); foto("18-pequena-en-vivo"); tocar(texto("Ver cues")); Thread.sleep(1500); foto("29-pequena-lista")
        d.executeShellCommand("wm size 1280x800")
    }

    /** Lo que llegó de la beta del PC: tiempo activo, deshacer, copiar, duplicar, arrastrar y descartar. */
    @Test fun cambios() {
        Configurator.getInstance().waitForIdleTimeout = 0
        val ctx = inst.targetContext
        fun empieza(t: String) = hallar(By.descStartsWith(t), t)
        fun encima(t: String): UiObject2 { texto(t); return d.findObjects(By.text(t)).last() }      // el de la ventana, no el de la pantalla de atrás
        ctx.startActivity(ctx.packageManager.getLaunchIntentForPackage(ctx.packageName)!!.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK))
        nombre("Entrar a Demo"); Thread.sleep(4500); tocar(nombre("Entrar a Demo")); texto("Bloqueado"); nombre("Deshacer"); nombre("Rehacer")

        // cuánto queda activa una acción
        tocar(nombre("Más de Coro")); tocar(texto("Editar…"))
        tocar(empieza("Editar Video «Luces rojas»: Transform")); tocar(nombre("Queda activa: Hasta el final de la canción")); foto("40-queda-activa")
        tocar(encima("Durante unos segundos")); texto("Segundos"); texto("Vuelve en (segundos)"); Thread.sleep(500); foto("41-segundos")
        tocar(texto("Guardar cambio")); hallar(By.textContains("por 6 s"), "acción con su tiempo")
        // duplicar dos y pasarlas a otro video
        tocar(texto("Duplicar…")); check(esperar(12000) { d.findObjects(By.descStartsWith("Marcar Video")).size == 2 }) { "No dejó elegir las dos" }
        d.findObjects(By.descStartsWith("Marcar Video")).map { it.visibleCenter }.forEach { d.click(it.x, it.y); Thread.sleep(400) }
        foto("42-elegir"); tocar(texto("Duplicar 2")); texto("Duplicar 2 acciones"); tocar(encima("Partículas")); Thread.sleep(400); foto("43-duplicar"); tocar(texto("Duplicar aquí"))
        empieza("Editar Video «Partículas»: Transform"); foto("44-duplicadas")
        tocar(nombre("Deshacer en este cue")); seFue(By.descStartsWith("Editar Video «Partículas»"), "No deshizo en el cue")
        tocar(nombre("Rehacer en este cue")); empieza("Editar Video «Partículas»: Transform"); tocar(texto("Guardar cue")); falta("Guardar cue")
        tocar(empieza("Deshacer: editar")); empieza("Rehacer: editar"); Thread.sleep(500); foto("45-deshecho"); tocar(empieza("Rehacer: editar")); empieza("Deshacer: editar")

        // copiar a otra canción
        tocar(nombre("Más de Coro")); tocar(texto("Copiar a otra canción…")); texto("Copiar «Coro»"); tocar(encima("Canción demo 2")); foto("46-copiar"); tocar(texto("Copiar")); falta("Copiar «Coro»")
        empieza("Deshacer: copiar")

        // buscar y ordenar canciones
        tocar(nombre("Buscar y ordenar canciones")); Thread.sleep(500); d.executeShellCommand("input text 0102"); falta("Canción demo 1"); texto("Canción demo 2"); foto("55-buscar")
        tocar(texto("Ver todas")); texto("Canción demo 1"); tocar(nombre("Buscar y ordenar canciones")); tocar(texto("Por hora SMPTE")); foto("56-ordenar"); tocar(encima("Por duración")); texto("Por duración"); Thread.sleep(500); foto("57-ordenadas")
        tocar(texto("Por duración")); tocar(encima("Por hora SMPTE")); tocar(texto("Cerrar"))

        // en la grabación, arrastrar un cue y descartar
        tocar(nombre("Más de Canción demo 2")); tocar(texto("Grabar cues…")); texto("Listo"); Thread.sleep(1500)
        val de = nombre("Cue Destello").visibleCenter
        val dedo = Thread { d.swipe(de.x, de.y, de.x + 220, de.y, 160) }
        dedo.start(); Thread.sleep(1300); foto("47-arrastrando"); dedo.join(); empieza("Deshacer: mover"); Thread.sleep(500); foto("48-corrido")
        check(nombre("Cue Destello").visibleCenter.x > de.x + 60) { "No se corrió" }
        tocar(texto("Descartar")); texto("¿Descartar lo grabado?"); foto("49-descartar"); tocar(encima("Descartar")); falta("Listo"); empieza("Deshacer: descartar")
        // un toque abre su ajuste; Atrás con cambios pregunta, y sin cambios sale
        tocar(nombre("Más de Canción demo 2")); tocar(texto("Grabar cues…")); Thread.sleep(1500)
        val otra = nombre("Cue Destello").visibleCenter; check(kotlin.math.abs(otra.x - de.x) < 6) { "No quedó como estaba" }
        d.click(otra.x, otra.y); texto("+1 cuadro"); tocar(texto("+1 cuadro")); Thread.sleep(500); tocar(texto("Guardar")); falta("+1 cuadro")
        d.pressBack(); texto("¿Guardar lo grabado?"); foto("50-guardar"); tocar(texto("Seguir grabando")); tocar(empieza("Deshacer: ")); Thread.sleep(1000); d.pressBack(); falta("Listo")
        try {
            d.executeShellCommand("wm size 960x600"); Thread.sleep(2500); foto("51-pequena")
            tocar(nombre("Escena Show demo")); texto("Rehacer"); foto("52-pequena-deshacer"); d.pressBack(); falta("Escenas")
            tocar(nombre("Buscar y ordenar canciones")); texto("Por hora SMPTE"); Thread.sleep(800); foto("54-pequena-buscar"); tocar(texto("Cerrar"))
            tocar(nombre("Más de Canción demo 1")); tocar(texto("Grabar cues…")); texto("Listo"); Thread.sleep(1000); foto("53-pequena-grabar"); tocar(texto("Listo"))
        } finally { d.executeShellCommand("wm size 1280x800") }
    }

    /** Le habla al computador de prueba (android/pc-de-prueba), como si alguien estuviera frente a él. */
    private fun pc(orden: String): String = java.net.Socket("10.0.2.2", 47811).use { s -> s.getOutputStream().write((orden + "\n").toByteArray()); s.getInputStream().bufferedReader().readLine() }

    /** Contra el servidor de verdad del programa de Windows, por la red. Arena es de mentira. */
    @Test fun conectar() {
        Configurator.getInstance().waitForIdleTimeout = 0
        val ctx = inst.targetContext
        fun empieza(t: String) = hallar(By.descStartsWith(t), t)
        fun encima(t: String): UiObject2 { texto(t); return d.findObjects(By.text(t)).last() }
        ctx.startActivity(ctx.packageManager.getLaunchIntentForPackage(ctx.packageName)!!.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK))
        nombre("Entrar a Demo"); texto("No se encontró ningún computador"); Thread.sleep(2500); foto("60-nadie")
        tocar(texto("Escribir la IP")); nombre("Dirección IP").text = "10.0.2.2"; Thread.sleep(600); foto("61-ip"); tocar(texto("Conectar"))
        texto("PIN de PC de prueba"); Thread.sleep(500)
        fun pin(p: String) { nombre("PIN").text = p; Thread.sleep(500); tocar(texto("Entrar")) }
        pin(if (pc("pin") == "000000") "000001" else "000000"); texto("Ese no es el PIN."); foto("62-pin"); pin(pc("pin"))
        texto("Canción uno"); texto("PC de prueba"); Thread.sleep(1500); foto("63-panel-real")

        // automático, y el cue que suena queda arriba
        tocar(texto("Bloqueado")); texto("Automático"); check(pc("automatico") == "True") { "El computador sigue bloqueado" }
        pc("reproducir 01:00:00:15"); hallar(By.textStartsWith("Sigue en"), "próximo cue"); Thread.sleep(2500); foto("64-real-sonando")
        check("Olas@100" in pc("ordenes")) { pc("ordenes") }
        pc("reproducir 01:00:43:00"); Thread.sleep(6000); foto("65-real-cue-arriba")
        check(nombre("Más de Paso 7").visibleCenter.y < 430) { "El cue que suena no quedó arriba: ${nombre("Más de Paso 7").visibleCenter.y}" }
        tocar(nombre("En vivo")); texto("Salir"); Thread.sleep(1500); foto("66-real-en-vivo")
        d.swipe(640, 640, 640, 250, 40); Thread.sleep(6500); foto("67-real-en-vivo-lista")
        tocar(nombre("Desactivar Paso 10")); nombre("Activar Paso 10"); check("\"Activo\":false" in pc("cue q10")) { pc("cue q10") }; foto("67b-desactivado")
        tocar(nombre("Activar Paso 10")); nombre("Desactivar Paso 10"); check("\"Activo\":true" in pc("cue q10")) { pc("cue q10") }; tocar(texto("Salir"))
        // con SMPTE llegando, el computador pide confirmar
        tocar(hallar(By.desc(Pattern.compile("Tarjeta: .*")), "tarjeta")); tocar(encima("SoundGrid")); texto("¿Cambiar de tarjeta?"); tocar(texto("Cancelar"))
        pc("cortar"); texto("Sin señal SMPTE"); tocar(texto("Automático")); texto("Bloqueado"); check(pc("automatico") == "False") { "El computador sigue en automático" }
        hallar(By.text("Reloj detenido"), "reloj detenido"); Thread.sleep(1500)

        // editar: los controles vienen de Arena, y no se pisa lo que cambió en el computador
        tocar(nombre("Más de Coro")); tocar(texto("Editar…")); tocar(empieza("Editar Video «Luces»")); hallar(By.text("Scale"), "controles de Arena"); Thread.sleep(700); foto("68-real-editor")
        pc("nombre Del computador"); hallar(By.desc("Nombre (opcional)"), "nombre").text = "De la tablet"; Thread.sleep(500)
        tocar(texto("Guardar cue")); hallar(By.textStartsWith("¿Reemplazar el cue"), "aviso de choque"); foto("69-choque"); tocar(texto("Continuar")); falta("Guardar cue"); texto("De la tablet")
        check("De la tablet" in pc("cue q2") && "\"Capa\":0" in pc("cue q2")) { pc("cue q2") }
        tocar(empieza("Deshacer: ")); texto("Del computador")

        // el computador la deja en solo ver: no manda, pero sigue mirando; y se lo devuelve
        val ordenes = pc("ordenes"); pc("permiso ver"); hallar(By.textStartsWith("Esta tablet solo puede ver"), "aviso de solo ver"); Thread.sleep(800); foto("73-solo-ver")
        texto("Bloqueado").parent.click(); Thread.sleep(1200); check(pc("automatico") == "False" && pc("ordenes") == ordenes) { "Mandó con solo ver" }
        pc("permiso todo"); seFue(By.textStartsWith("Esta tablet solo puede ver"), "No recuperó el control")

        // se apaga el servidor y vuelve; después el computador olvida la tablet
        pc("apagar"); hallar(By.textStartsWith("Sin conexión con"), "aviso de conexión"); foto("70-real-sin-conexion"); pc("encender"); seFue(By.textStartsWith("Sin conexión con"), "No reconectó")
        pc("apagar"); tocar(texto("Cambiar de servidor")); nombre("Entrar a Demo"); pc("encender"); Thread.sleep(2000); tocar(nombre("Entrar a PC de prueba")); texto("Canción uno"); Thread.sleep(1000)
        pc("olvidar"); hallar(By.textStartsWith("Se cerró la conexión con"), "aviso de olvido"); Thread.sleep(500); foto("71-olvidada"); tocar(texto("Entendido"))
        nombre("Entrar a PC de prueba"); Thread.sleep(3500); foto("72-conocido"); tocar(nombre("Entrar a PC de prueba")); texto("PIN de PC de prueba")
    }

    /** Una versión publicada de mentira, en una carpeta de la tablet: la encuentra sola, la descarga y se la entrega a Android. */
    @Test fun actualizar() {
        Configurator.getInstance().waitForIdleTimeout = 0
        val ctx = inst.targetContext
        val c = File(ctx.filesDir, "publicada").apply { mkdirs() }
        val apk = File(ctx.packageCodePath).copyTo(File(c, "CueLine-tablet-demo.apk"), true)
        fun publicar(huella: String) = File(c, "tablet.json").writeText("""{"version":"demo 9.9","codigo":999999,"bytes":${apk.length()},"sha256":"$huella"}""")
        val huella = java.security.MessageDigest.getInstance("SHA-256").digest(apk.readBytes()).joinToString("") { "%02x".format(it) }
        val antes = Actualizador.base
        try {
            Actualizador.base = "file://${c.path}"; publicar("0".repeat(64))
            d.executeShellCommand("appops set ${ctx.packageName} REQUEST_INSTALL_PACKAGES allow")
            ctx.startActivity(ctx.packageManager.getLaunchIntentForPackage(ctx.packageName)!!.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK))
            texto("Hay una versión nueva: demo 9.9"); Thread.sleep(3500); foto("36-version-nueva")
            // una descarga dañada no se instala
            tocar(texto("Actualizar")); hallar(By.textStartsWith("No se pudo descargar"), "aviso de descarga dañada")
            publicar(huella); tocar(texto("Buscar actualizaciones")); texto("Hay una versión nueva: demo 9.9"); tocar(texto("Actualizar"))
            hallar(By.pkg(Pattern.compile(".*packageinstaller.*")), "instalador de Android"); Thread.sleep(1500); foto("37-instalador")
            d.pressBack()
        } finally { Actualizador.base = antes; c.deleteRecursively() }
    }

    /** La búsqueda de verdad, en GitHub. */
    @Test fun buscarEnInternet() {
        Configurator.getInstance().waitForIdleTimeout = 0
        val ctx = inst.targetContext
        ctx.startActivity(ctx.packageManager.getLaunchIntentForPackage(ctx.packageName)!!.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK))
        nombre("Entrar a Demo"); Thread.sleep(4500); tocar(texto("Buscar actualizaciones"))
        hallar(By.text(Pattern.compile("Tienes la última versión|Todavía no hay versiones publicadas")), "respuesta de GitHub")
    }

    @Test fun importar() {
        val o = cueline.nucleo.leerArchivo(inst.context.assets.open("demo.json").use { it.readBytes().decodeToString() })
        check(o.canciones.size == 3 && o.escenas.map { it.nombre } == listOf("Otro show")) { "$o" }
        val x = o.canciones[0].cues[1].targets[1]
        check(x.accion == "poner" && x.numero == 1.5 && x.volver && x.control == "Transform, Scale" && o.canciones[1].duracion == null) { "$x" }
    }
}
