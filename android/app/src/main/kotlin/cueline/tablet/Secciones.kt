package cueline.tablet

import cueline.nucleo.ServidorDemo
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import cueline.nucleo.Conexion
import cueline.nucleo.Estado
import cueline.nucleo.Orden
import cueline.nucleo.Servidor

val SECCIONES = listOf("Entrada", "Simulador", "Arena", "Registro")

@Composable
fun Seccion(cual: String, servidor: Servidor, sesion: Sesion, e: Estado) {
    if (cual == "Registro") return Registro(servidor, e)
    val rollo = rememberScrollState()
    Column(Modifier.fillMaxSize().vidrio().desvanecido(22.dp).rebote().verticalScroll(rollo).padding(22.dp), verticalArrangement = Arrangement.spacedBy(16.dp)) {
        when (cual) { "Entrada" -> Entrada(servidor, sesion, e); "Simulador" -> Simulador(sesion, e, servidor is ServidorDemo); else -> Arena(sesion, e) }
    }
}

@Composable
private fun Registro(servidor: Servidor, e: Estado) = Column(Modifier.fillMaxSize().vidrio().padding(20.dp, 0.dp, 20.dp, 16.dp)) {
    val lista = rememberLazyListState()
    LazyColumn(Modifier.weight(1f).fillMaxWidth().desvanecido(16.dp, 12.dp).rebote(), lista, PaddingValues(top = 16.dp, bottom = 12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        items(e.notas, { it.numero }) { n -> Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) { Texto(n.hora, 13, FontWeight.SemiBold, Tono.suave, mono = true); Texto(n.texto, 15, color = tonoDe(n.nivel), lineas = 4) } }
    }
    BotonExportar(servidor.equipo)
}

private fun tarjetas(capas: Capas, titulo: String, lista: List<Conexion>, actual: Conexion?, alElegir: (Conexion) -> Unit) =
    capas.elegir(titulo, lista.map { x -> Opcion(x.nombre, if (x.api == "SIM") "" else x.api, x.api == actual?.api && x.nombre == actual.nombre) { alElegir(x) } })

@Composable
private fun Entrada(servidor: Servidor, sesion: Sesion, e: Estado) {
    val capas = LocalCapas.current
    val actual = e.show.entrada
    val nivel = servidor.ver { it.nivel }
    Texto("Nivel de entrada", 18, FontWeight.Bold)
    Barra({ nivel.value })
    Texto(e.estadoEntrada, 15, color = Tono.suave, lineas = 2)
    Selector("Tarjeta", actual?.nombre ?: "Elegir") { tarjetas(capas, "Tarjeta de entrada", e.entradas, actual) { sesion.pedir(Orden.UsarEntrada(it)) } }
    if (actual != null && actual.api != "SIM") Paso("Canal del SMPTE", actual.canal, 1..512) { sesion.pedir(Orden.UsarEntrada(actual.copy(canal = it))) }
    Boton("Buscar tarjetas", Modifier.fillMaxWidth(), activo = !e.soloVer) { sesion.pedir(Orden.BuscarTarjetas) }
    Espacio(4.dp)
    val cortes by servidor.ver { it.perdidas }
    val saltos by servidor.ver { it.saltos }
    val midiendo by servidor.ver { it.midiendo }
    Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        listOf(Triple("$cortes", "cortes", cortes > 0), Triple("$saltos", "saltos", saltos > 0), Triple("%d:%02d:%02d".format(midiendo / 3600, midiendo / 60 % 60, midiendo % 60), "midiendo", false)).forEachIndexed { i, (v, que, mal) ->
            Column(Modifier.weight(if (i == 2) 1.7f else 1f)) { Texto(v, 27, FontWeight.Bold, if (mal) Tono.ambar else Tono.texto); Texto(que, 15, color = Tono.suave) }
        }
    }
    val tardes by servidor.ver { it.tardes to it.mayorTardanza }
    if (tardes.first > 0) Texto("El audio llegó tarde ${cuenta(tardes.first, "vez", "veces")}. La peor, ${tardes.second} ms.", 15, color = Tono.ambar, lineas = 2)
    Boton("Contar de nuevo", Modifier.fillMaxWidth(), activo = !e.soloVer) { sesion.pedir(Orden.ReiniciarConteo) }
}

@Composable
private fun Simulador(sesion: Sesion, e: Estado, demo: Boolean) {
    val capas = LocalCapas.current
    val m = e.simulador
    var desde by remember { mutableStateOf("01:00:00:00") }
    var fps by remember { mutableIntStateOf(30) }
    var falla by remember { mutableStateOf("") }
    Texto(if (m.encendido) "Reproduciendo" else "Simulador de SMPTE", 18, FontWeight.Bold, if (m.encendido) Tono.ambar else Tono.texto)
    Selector("Enviar el sonido a", e.show.salida?.nombre ?: "Elegir") { tarjetas(capas, "Enviar el sonido a", e.salidas, e.show.salida) { sesion.pedir(Orden.UsarSalida(it)) } }
    e.show.salida?.takeIf { it.api != "SIM" }?.let { s -> Paso("Canal de salida", s.canal, 1..512) { sesion.pedir(Orden.UsarSalida(s.copy(canal = it))) } }
    Column { Texto("Volumen de salida: ${m.db} dB", 15, color = Tono.suave); Deslizador("Volumen de salida", m.db, -60..0) { sesion.pedir(Orden.Volumen(it)) } }
    Interruptor("Silencio", m.silencio) { sesion.pedir(Orden.Silencio(it)) }
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Campo("Empezar en", desde, Modifier.weight(1.6f), mono = true, tipo = KeyboardType.Uri) { desde = it; falla = "" }
        Selector("Cuadros/s", "$fps", Modifier.weight(1f)) { capas.elegir("Cuadros por segundo", listOf(24, 25, 30).map { n -> Opcion("$n", marcada = n == fps) { fps = n } }) }
    }
    if (falla != "") Texto(falla, 15, color = Tono.falla, lineas = 3)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Boton("Reproducir", Modifier.weight(1f), Estilo.Marcado, !e.soloVer) { falla = ""; sesion.pedir(Orden.Reproducir(desde, fps), { falla = it }) }
        Boton("Cortar", Modifier.weight(1f), activo = m.encendido && !e.soloVer) { sesion.pedir(Orden.Cortar) }
    }
    Texto("El SMPTE es un chillido fuerte. Verifica que ese canal no salga por los parlantes." + if (demo) " En la demo no suena nada." else " Suena en el computador, no en la tablet.", 14, color = Tono.ambar, lineas = 5)
}

@Composable
private fun Arena(sesion: Sesion, e: Estado) {
    val s = e.show
    var ip by remember { mutableStateOf(s.arenaHost) }
    var puerto by remember { mutableStateOf("${s.arenaPuerto}") }
    var estable by remember { mutableStateOf("${s.estableMs}") }
    var maximo by remember { mutableStateOf("${s.maximoMinutos}") }
    var aviso by remember { mutableStateOf("") }
    var mal by remember { mutableStateOf(false) }
    Column {
        Texto(e.estadoArena, 16, FontWeight.SemiBold, if (e.arenaConectado) Tono.verdeClaro else Tono.falla, lineas = 3)
        Texto("Deck ${e.deck}: ${e.elementos.count { it.kind == "clip" }} videos, ${e.elementos.count { it.kind == "column" }} columnas", 15, color = Tono.suave, lineas = 2)
    }
    Boton("Leer composición de nuevo", Modifier.fillMaxWidth(), activo = !e.soloVer) { sesion.pedir(Orden.LeerArena) }
    Boton("Devolver controles a su original", Modifier.fillMaxWidth(), activo = !e.soloVer) { sesion.pedir(Orden.DevolverControles) }
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Campo("IP de Arena", ip, Modifier.weight(1.6f), mono = true, tipo = KeyboardType.Uri) { ip = it.trim() }
        Campo("Puerto", puerto, Modifier.weight(1f), mono = true, tipo = KeyboardType.Number) { puerto = it }
    }
    Campo("Señal estable antes de lanzar (milisegundos)", estable, mono = true, tipo = KeyboardType.Number) { estable = it }
    Campo("Máximo de una canción sin final (minutos)", maximo, mono = true, tipo = KeyboardType.Number) { maximo = it }
    if (aviso != "") Texto(aviso, 15, color = if (mal) Tono.falla else Tono.verdeClaro, lineas = 3)
    Boton("Guardar ajustes", Modifier.fillMaxWidth(), Estilo.Marcado) {
        sesion.pedir(Orden.Ajustes(ip, puerto.toIntOrNull() ?: 0, estable.toIntOrNull() ?: 0, maximo.toIntOrNull() ?: 0), { mal = true; aviso = it }) { mal = false; aviso = "Ajustes guardados" }
    }
}
