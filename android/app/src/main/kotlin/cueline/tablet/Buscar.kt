package cueline.tablet

import android.content.Context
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
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import cueline.nucleo.Demo
import cueline.nucleo.Equipo
import kotlinx.coroutines.delay

/** Busca computadores con CueLine. En la demo los inventa: no usa la red. */
@Composable
fun Buscar(alEntrar: (Equipo) -> Unit) {
    val capas = LocalCapas.current
    val ctx = LocalContext.current
    val guardado = remember { ctx.getSharedPreferences("equipos", Context.MODE_PRIVATE) }
    var vuelta by remember { mutableIntStateOf(0) }
    var vistos by remember { mutableIntStateOf(0) }
    LaunchedEffect(vuelta) { vistos = 0; Demo.equipos.forEach { _ -> delay(700); vistos++ } }

    // el PIN solo se pide la primera vez que esta tablet entra a cada computador
    fun tocar(e: Equipo) {
        if (e == Demo.demo || guardado.getBoolean(e.ip, false)) alEntrar(e)
        else capas.abrir { PedirPin(e) { guardado.edit().putBoolean(e.ip, true).apply(); capas.cerrar(); alEntrar(e) } }
    }

    Box(Modifier.fillMaxSize().safeDrawingPadding().padding(24.dp), Alignment.Center) {
        Column(Modifier.widthIn(max = 660.dp).fillMaxWidth().vidrio().verticalScroll(rememberScrollState()).padding(32.dp, 22.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            Logo(150.dp)
            Espacio(14.dp)
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                val buscando = vistos < Demo.equipos.size
                if (buscando) Latido()
                Texto(if (buscando) "Buscando CueLine en la red" else "Elige un servidor", 20, FontWeight.SemiBold)
            }
            Espacio(6.dp)
            Texto("Versión de prueba: los equipos son inventados", 15, color = Tono.ambar, lineas = 2, centro = true)
            Espacio(16.dp)
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Demo.equipos.take(vistos).forEach { e ->
                    Row(Modifier.fillMaxWidth().toque("Entrar a ${e.nombre}") { tocar(e) }.vidrioFino().padding(22.dp, 18.dp), verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Texto(e.nombre, 21, FontWeight.Bold)
                            Espacio(4.dp)
                            if (e == Demo.demo) Texto("En esta tablet, para practicar sin computador", 15, color = Tono.suave, lineas = 2)
                            else {
                                Texto("IP ${e.ip}, puerto ${e.puerto}", 15, color = Tono.suave)
                                Texto("CueLine ${e.version}", 15, color = Tono.suave)
                            }
                        }
                        Icono(Trazo.derecha, 26.dp, Tono.verde)
                    }
                }
            }
            Espacio(16.dp)
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Boton("Buscar de nuevo") { vuelta++ }
                Boton("Escribir la IP") { capas.abrir { PedirIp { ip -> capas.cerrar(); tocar(Equipo("PC en $ip", ip, 5210, "1.0 (demo)", true)) } } }
            }
            Espacio(14.dp)
            Texto("CueLine para tablet, ${BuildConfig.VERSION_NAME}", 14, color = Tono.suave)
            Espacio(8.dp)
            Actualizaciones()
        }
    }
}

@Composable
private fun Latido() {
    val f by rememberInfiniteTransition(label = "latido").animateFloat(0f, 1f, infiniteRepeatable(tween(1100), RepeatMode.Restart), label = "latido")
    Box(Modifier.size(20.dp).drawBehind { drawCircle(Tono.verde.copy(alpha = 1f - f), size.minDimension / 2 * (.35f + .65f * f)); drawCircle(Tono.verde, size.minDimension * .18f) })
}

@Composable
private fun PedirPin(e: Equipo, alAcertar: () -> Unit) {
    val capas = LocalCapas.current
    var pin by remember { mutableStateOf("") }
    var falla by remember { mutableStateOf("") }
    Titulo("PIN de ${e.nombre}")
    Espacio(8.dp)
    Texto("Se pide solo la primera vez. En la demo es ${Demo.PIN}.", 15, color = Tono.suave, lineas = 3)
    Espacio(16.dp)
    Campo("PIN", pin, mono = true, tipo = KeyboardType.Number) { v -> pin = v.filter(Char::isDigit).take(4); falla = "" }
    if (falla != "") { Espacio(8.dp); Texto(falla, 15, color = Tono.falla) }
    Espacio(20.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Boton("Cancelar", Modifier.weight(1f)) { capas.cerrar() }
        Boton("Entrar", Modifier.weight(1f), Estilo.Lleno, pin.length == 4) { if (pin == Demo.PIN) alAcertar() else { falla = "Ese PIN no es correcto."; pin = "" } }
    }
}

@Composable
private fun PedirIp(alUsar: (String) -> Unit) {
    val capas = LocalCapas.current
    var ip by remember { mutableStateOf("192.168.1.") }
    val sirve = ip.split(".").let { p -> p.size == 4 && p.all { x -> x.toIntOrNull() in 0..255 } }
    Titulo("IP del computador")
    Espacio(16.dp)
    Campo("Dirección IP", ip, mono = true, tipo = KeyboardType.Decimal) { v -> ip = v.filter { it.isDigit() || it == '.' }.take(15) }
    Espacio(20.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Boton("Cancelar", Modifier.weight(1f)) { capas.cerrar() }
        Boton("Conectar", Modifier.weight(1f), Estilo.Lleno, sirve) { alUsar(ip) }
    }
}
