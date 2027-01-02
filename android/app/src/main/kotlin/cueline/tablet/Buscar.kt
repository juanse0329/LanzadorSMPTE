package cueline.tablet

import kotlinx.coroutines.launch
import cueline.nucleo.Servidor
import cueline.nucleo.Red
import cueline.nucleo.Llegada
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.ui.draw.alpha
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import cueline.nucleo.Demo
import cueline.nucleo.Equipo
import kotlinx.coroutines.delay

/** Busca computadores con CueLine en la red. Demo es uno más y no usa la red. */
@Composable
fun Buscar(alDemo: () -> Unit, alEntrar: (Servidor) -> Unit) {
    val capas = LocalCapas.current
    val red = LocalRed.current
    val ambito = rememberCoroutineScope()
    var vuelta by remember { mutableIntStateOf(0) }
    var buscando by remember { mutableStateOf(true) }
    val vistos = remember { mutableStateListOf<Equipo>() }
    val conocidos = remember { red.conocidos }
    var entrando by remember { mutableStateOf<Equipo?>(null) }
    LaunchedEffect(vuelta) {
        vistos.clear()
        while (true) {
            buscando = true
            val ahora = mutableListOf<Equipo>()
            red.buscar().collect { e ->
                // en dos redes a la vez, queda la mejor: por el cable USB antes que por el wifi
                if (ahora.any { it.id == e.id && it.camino < e.camino }) return@collect
                ahora.removeAll { it.id == e.id }; ahora.add(e)
                val i = vistos.indexOfFirst { it.id == e.id }; if (i < 0) vistos.add(e) else if (vistos[i] != e && e.camino <= vistos[i].camino) vistos[i] = e
            }
            // el que se fue de la red mejor queda con la que todavía contesta
            ahora.forEach { e -> val i = vistos.indexOfFirst { it.id == e.id }; if (i >= 0 && vistos[i] != e) vistos[i] = e }
            vistos.removeAll { v -> ahora.none { it.id == v.id } }
            buscando = false
            // con calma: es un mensaje pequeño, pero por la misma red puede ir el audio
            delay(12_000)
        }
    }

    fun entrar(e: Equipo, pin: String?, alFallar: (String) -> Unit) {
        if (entrando != null) return
        entrando = e
        ambito.launch {
            try {
                when (val x = red.entrar(e.ip, e.puerto, pin)) {
                    is Llegada.Dentro -> { if (pin != null) capas.cerrar(); alEntrar(x.servidor) }
                    // el PIN solo se pide la primera vez que esta tablet entra a cada computador
                    is Llegada.FaltaPin -> if (pin != null) alFallar(x.fallo.ifEmpty { "Ese no es el PIN." }) else capas.abrir { PedirPin(x.equipo, x.fallo) { p, mal -> entrar(x.equipo, p, mal) } }
                    is Llegada.No -> alFallar(x.porque)
                }
            } finally { entrando = null }
        }
    }
    fun tocar(e: Equipo) = entrar(e, null) { capas.decir("No se pudo entrar", it) }

    Box(Modifier.fillMaxSize().safeDrawingPadding().padding(24.dp), Alignment.Center) {
        Column(Modifier.widthIn(max = 660.dp).fillMaxWidth().vidrio().verticalScroll(rememberScrollState()).padding(32.dp, 22.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            Logo(150.dp)
            Espacio(14.dp)
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                if (buscando || entrando != null) Latido()
                Texto(entrando?.let { "Entrando a ${it.nombre}" } ?: if (vistos.isNotEmpty()) "Elige un servidor" else if (buscando) "Buscando CueLine en la red" else "No se encontró ningún computador", 20, FontWeight.SemiBold)
            }
            if (vistos.isEmpty() && !buscando) { Espacio(6.dp); Texto("La tablet y el computador deben estar en la misma red, o unidos por USB con el anclaje USB encendido en la tablet, y el servidor para tablets encendido en CueLine.", 15, color = Tono.suave, lineas = 3, centro = true) }
            Espacio(16.dp)
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                vistos.forEach { e -> Fila(e.nombre, "IP ${e.ip}, puerto ${e.puerto}", "CueLine ${e.version}" + if (e.camino.texto == "") "" else ", por ${e.camino.texto}", entrando == null) { tocar(e) } }
                // los de antes también se ofrecen aunque no contesten: hay redes que no dejan preguntar
                conocidos.filter { c -> vistos.none { it.id == c.id } }.forEach { e -> Fila(e.nombre, "IP ${e.ip}, puerto ${e.puerto}", if (buscando) "" else "No contesta por ahora", entrando == null, .6f) { tocar(e) } }
                Fila(Demo.demo.nombre, "En esta tablet, para practicar sin computador", "", entrando == null, hacer = alDemo)
            }
            Espacio(16.dp)
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Boton("Buscar de nuevo", activo = !buscando) { vuelta++ }
                Boton("Escribir la IP", activo = entrando == null) { capas.abrir { PedirIp { ip, puerto -> capas.cerrar(); tocar(Equipo(ip, ip, puerto, "")) } } }
            }
            Espacio(14.dp)
            Texto("CueLine para tablet, ${BuildConfig.VERSION_NAME}", 14, color = Tono.suave)
            Espacio(8.dp)
            Actualizaciones()
        }
    }
}

@Composable
private fun Fila(nombre: String, uno: String, dos: String, activo: Boolean, brillo: Float = 1f, hacer: () -> Unit) =
    Row(Modifier.fillMaxWidth().alpha(brillo).toque("Entrar a $nombre", activo) { hacer() }.vidrioFino().padding(22.dp, 18.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            Texto(nombre, 21, FontWeight.Bold)
            Espacio(4.dp)
            Texto(uno, 15, color = Tono.suave, lineas = 2)
            if (dos != "") Texto(dos, 15, color = Tono.suave)
        }
        Icono(Trazo.derecha, 26.dp, Tono.verde)
    }

@Composable
private fun Latido() {
    val f by rememberInfiniteTransition(label = "latido").animateFloat(0f, 1f, infiniteRepeatable(tween(1100), RepeatMode.Restart), label = "latido")
    Box(Modifier.size(20.dp).drawBehind { drawCircle(Tono.verde.copy(alpha = 1f - f), size.minDimension / 2 * (.35f + .65f * f)); drawCircle(Tono.verde, size.minDimension * .18f) })
}

/** Los números del PIN los muestra el computador al pulsar «Agregar tablet», y sirven una sola vez. */
@Composable
private fun PedirPin(e: Equipo, fallo: String, alEntrar: (String, (String) -> Unit) -> Unit) {
    val capas = LocalCapas.current
    var pin by remember { mutableStateOf("") }
    var falla by remember { mutableStateOf(fallo) }
    var espera by remember { mutableStateOf(false) }
    Titulo("PIN de ${e.nombre}")
    Espacio(8.dp)
    Texto("En el computador, abre la pestaña App de CueLine y pulsa «Agregar tablet». Escribe aquí los seis números. Se pide solo la primera vez.", 15, color = Tono.suave, lineas = 3)
    Espacio(16.dp)
    Campo("PIN", pin, mono = true, tipo = KeyboardType.Number) { v -> pin = v.filter(Char::isDigit).take(6); falla = "" }
    if (falla != "") { Espacio(8.dp); Texto(falla, 15, color = Tono.falla, lineas = 3) }
    Espacio(20.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Boton("Cancelar", Modifier.weight(1f)) { capas.cerrar() }
        Boton(if (espera) "Entrando…" else "Entrar", Modifier.weight(1f), Estilo.Lleno, pin.length == 6 && !espera) { espera = true; alEntrar(pin) { falla = it; pin = ""; espera = false } }
    }
}

@Composable
private fun PedirIp(alUsar: (String, Int) -> Unit) {
    val capas = LocalCapas.current
    var ip by remember { mutableStateOf("192.168.1.") }
    var puerto by remember { mutableStateOf("${Red.PUERTO}") }
    val p = puerto.toIntOrNull()?.takeIf { it in 1..65535 }
    val sirve = p != null && ip.split(".").let { x -> x.size == 4 && x.all { n -> n.toIntOrNull() in 0..255 } }
    Titulo("IP del computador")
    Espacio(16.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Campo("Dirección IP", ip, Modifier.weight(1.8f), mono = true, tipo = KeyboardType.Decimal) { v -> ip = v.filter { it.isDigit() || it == '.' }.take(15) }
        Campo("Puerto", puerto, Modifier.weight(1f), mono = true, tipo = KeyboardType.Number) { v -> puerto = v.filter(Char::isDigit).take(5) }
    }
    Espacio(20.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Boton("Cancelar", Modifier.weight(1f)) { capas.cerrar() }
        Boton("Conectar", Modifier.weight(1f), Estilo.Lleno, sirve) { alUsar(ip, p!!) }
    }
}
