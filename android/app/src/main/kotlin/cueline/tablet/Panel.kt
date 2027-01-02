package cueline.tablet

import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.layout.onPlaced
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.runtime.MutableState
import androidx.compose.foundation.interaction.collectIsDraggedAsState
import kotlin.math.roundToInt
import kotlinx.coroutines.delay
import cueline.nucleo.leerArchivo
import cueline.nucleo.ServidorRed
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.FocusRequester
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.ui.unit.IntOffset
import androidx.compose.foundation.layout.offset
import androidx.compose.animation.togetherWith
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.fadeOut
import androidx.compose.animation.fadeIn
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.AnimatedContent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.AnimationVector1D
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.clipPath
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.geometry.RoundRect
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import cueline.nucleo.Cancion
import cueline.nucleo.Cue
import cueline.nucleo.Enlace
import cueline.nucleo.Estado
import cueline.nucleo.Falla
import cueline.nucleo.Nivel
import cueline.nucleo.Orden
import cueline.nucleo.Reloj
import cueline.nucleo.Servidor
import cueline.nucleo.ServidorDemo
import cueline.nucleo.Tc
import cueline.nucleo.coincide
import cueline.nucleo.colorDeCuenta
import cueline.nucleo.ordenadas
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlin.math.ceil

/** Mira una parte del reloj: solo vuelve a dibujar cuando esa parte cambia. */
@Composable
fun <T> Servidor.ver(f: (Reloj) -> T): State<T> {
    val flujo = remember(this) { reloj.map(f).distinctUntilChanged() }
    return flujo.collectAsState(f(reloj.value))
}

fun orden(cs: List<Cancion>) = ordenadas(cs)      // por hora, como en En vivo
val ORDENES = listOf("hora" to "Por hora SMPTE", "nombre" to "Por orden alfabético", "duracion" to "Por duración")
fun cuenta(n: Int, uno: String, varios: String) = if (n == 1) "1 $uno" else "$n $varios"
fun falta(s: Double): String = if (s >= 60) "${s.toInt() / 60} min ${s.toInt() % 60} s" else "${ceil(s).toInt()} s"

/** Cuánto va del cue actual, de 0 a 1. */
@Composable
fun avanceDelCue(s: Servidor): Animatable<Float, AnimationVector1D> {
    val a = remember { Animatable(0f) }
    val clave by s.ver { it.cue to it.vuelta }
    LaunchedEffect(clave) {
        val id = clave.first ?: return@LaunchedEffect
        val show = s.estado.value.show
        val dura = show.cue(id)?.dura(show::cue) ?: 1.0
        val va = (s.reloj.value.cueHace / dura).coerceIn(0.0, 1.0)
        a.snapTo(va.toFloat())
        a.animateTo(1f, tween(((1 - va) * dura * 1000).toInt(), easing = LinearEasing))
    }
    return a
}

@Composable
fun Panel(servidor: Servidor, sesion: Sesion, alSalir: () -> Unit, alReiniciar: () -> Unit) {
    val e by servidor.estado.collectAsState()
    val sonando by servidor.ver { it.cancion }
    val ambiente = LocalAmbiente.current
    val tono = e.show.canciones.find { it.id == sonando }?.let { color(it.color) } ?: Color(0xFF4DB6E5)
    SideEffect { ambiente.cancion = tono }
    var enVivo by remember { mutableStateOf(false) }
    val capas = LocalCapas.current
    if (servidor is ServidorRed) {
        WifiDespierto()
        // hace falta la persona: por ejemplo, el computador olvidó esta tablet
        LaunchedEffect(e.enlace) { if (e.enlace == Enlace.Fuera) { while (capas.hay) { capas.cerrar(); withFrameNanos { } }; alSalir(); capas.decir("Se cerró la conexión con ${servidor.equipo.nombre}", e.porque) } }
    }
    val avance = avanceDelCue(servidor)

    var grabando by remember { mutableStateOf<String?>(null) }
    e.show.canciones.find { it.id == grabando }?.let { c -> Grabar(servidor, sesion, e, c) { grabando = null }; return }
    if (enVivo) { EnVivo(servidor, sesion, e, avance) { enVivo = false }; return }
    BoxWithConstraints(Modifier.fillMaxSize().safeDrawingPadding()) {
        val angosto = maxWidth < 900.dp
        val bajo = maxHeight < 560.dp
        val margen = if (bajo) 12.dp else 24.dp
        Column(Modifier.fillMaxSize().padding(margen), verticalArrangement = Arrangement.spacedBy(if (bajo) 10.dp else 18.dp)) {
            Cabecera(servidor, sesion, e, if (bajo) 60.dp else 84.dp, angosto) { enVivo = true }
            if (e.enlace != Enlace.Conectado) AvisoEnlace(e, servidor.equipo.nombre, alSalir)
            else if (e.soloVer) Texto("Esta tablet solo puede ver. Se cambia en el computador, en la pestaña App.", 15, FontWeight.SemiBold, Tono.ambar, lineas = 2)
            val quieto = e.enlace != Enlace.Conectado
            Box(Modifier.weight(1f)) {
                var pestana by remember { mutableIntStateOf(0) }
                val nombres = if (angosto) listOf("Canciones") + SECCIONES else SECCIONES
                Row(horizontalArrangement = Arrangement.spacedBy(20.dp)) {
                    if (!angosto) Column(Modifier.weight(1f)) { Canciones(servidor, sesion, e, avance, margen, { grabando = it }, alSalir, alReiniciar) }
                    Column(if (angosto) Modifier.weight(1f) else Modifier.width(372.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                        Pestanas(nombres, pestana.coerceIn(nombres.indices)) { pestana = it }
                        val cual = nombres[pestana.coerceIn(nombres.indices)]
                        AnimatedContent(cual, Modifier.weight(1f), {
                            val lado = if (nombres.indexOf(targetState) > nombres.indexOf(initialState)) 1 else -1
                            (fadeIn(tween(200, 60)) + slideInHorizontally(tween(260)) { lado * it / 10 }) togetherWith fadeOut(tween(110)) using null
                        }, label = "sección") { que -> if (que == "Canciones") Column { Canciones(servidor, sesion, e, avance, margen, { grabando = it }, alSalir, alReiniciar) } else Seccion(que, servidor, sesion, e) }
                    }
                }
                // sin conexión se puede mirar, pero no tocar
                if (quieto) Box(Modifier.matchParentSize().background(Color(0x99070B09), RoundedCornerShape(Radio.panel)).pointerInput(Unit) { detectTapGestures { } })
            }
        }
    }
}

@Composable
fun AvisoEnlace(e: Estado, nombre: String, alSalir: (() -> Unit)? = null) = Row(Modifier.fillMaxWidth().vidrioFino(Color(0xFF6B2B30)).padding(18.dp, if (alSalir == null) 13.dp else 6.dp, 6.dp, if (alSalir == null) 13.dp else 6.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
    Texto("Sin conexión con $nombre. El show sigue en el computador. " + e.porque.ifEmpty { "Reconectando…" }, 16, FontWeight.SemiBold, lineas = 2, modifier = Modifier.weight(1f))
    // si el computador no vuelve, se puede ir a otro
    if (alSalir != null) Boton("Cambiar de servidor", alTocar = alSalir)
}

/** El recuadro se desliza hasta la pestaña elegida. */
@Composable
fun Pestanas(nombres: List<String>, elegida: Int, alElegir: (Int) -> Unit) = BoxWithConstraints(Modifier.fillMaxWidth().vidrio(Radio.boton + 4.dp).padding(4.dp)) {
    val pesos = nombres.map { if (it.length > 8) 1.25f else 1f }
    val cual = elegida.coerceIn(nombres.indices)
    val libre = maxWidth
    val x by animateDpAsState(libre * (pesos.take(cual).sum() / pesos.sum()), spring(.78f, 420f), label = "pestaña")
    val ancho by animateDpAsState(libre * (pesos[cual] / pesos.sum()), spring(.78f, 420f), label = "ancho")
    Box(Modifier.offset { IntOffset(x.roundToPx(), 0) }.width(ancho).height(46.dp).vidrioFino(Color(0x33EBFFF4)))
    Row {
        nombres.forEachIndexed { i, n ->
            val tono by animateColorAsState(if (i == elegida) Tono.texto else Tono.suave, label = "letra")
            Box(Modifier.weight(pesos[i]).height(46.dp).toque(null) { alElegir(i) }, Alignment.Center) { Texto(n, 15, FontWeight.SemiBold, tono) }
        }
    }
}

@Composable
fun BotonArmar(servidor: Servidor, sesion: Sesion, ancho: Dp, alto: Dp, activo: Boolean) {
    val auto by servidor.ver { it.automatico }
    val s = if (auto) Estilo.Lleno else Estilo.Aviso
    Column(Modifier.size(ancho, alto).toque(null, activo) { sesion.pedir(Orden.Automatico(!auto)) }.vidrioFino(s.fondo, 12.dp), Arrangement.Center, Alignment.CenterHorizontally) {
        Texto(if (auto) "Automático" else "Bloqueado", 23, FontWeight.Bold, s.tinta)
        if (alto > 64.dp && activo) Texto(if (auto) "Toca para bloquear" else "Toca para activar", 14, color = s.tinta)
    }
}

@Composable
fun HoraSmpte(servidor: Servidor, tam: Int, modifier: Modifier = Modifier) {
    val hora by servidor.ver { it.hora }
    val sin by servidor.ver { it.sinSenal }
    Texto(hora ?: "--:--:--:--", tam, FontWeight.Bold, if (sin) Tono.suave else Tono.texto, modifier.clearAndSetSemantics { contentDescription = "Hora SMPTE" }, mono = true)
}

@Composable
fun Senal(servidor: Servidor, e: Estado, tam: Int = 15) {
    val sin by servidor.ver { it.sinSenal }
    val fps by servidor.ver { it.fps }
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        val c = if (sin) Tono.suave else if (e.simulador.encendido) Tono.ambar else Tono.verde
        Box(Modifier.size(9.dp).drawBehind { drawCircle(c) })
        Texto(if (sin) "Sin señal SMPTE" else if (e.simulador.encendido) "Simulador, $fps fps" else "Señal estable, $fps fps", tam, FontWeight.SemiBold, c)
    }
}

@Composable
private fun Cabecera(servidor: Servidor, sesion: Sesion, e: Estado, alto: Dp, angosto: Boolean, alEnVivo: () -> Unit) = Row(Modifier.fillMaxWidth().height(alto), verticalAlignment = Alignment.CenterVertically) {
    val chica = angosto || alto < 70.dp
    if (!chica) { Logo(alto * 1.3f); Espacio(26.dp) }
    Column {
        HoraSmpte(servidor, if (chica) 30 else 48)
        Senal(servidor, e)
    }
    Column(Modifier.weight(1f).padding(horizontal = 26.dp)) {
        val siguiente by servidor.ver { r -> r.siguiente?.let { it.nombre to falta(it.falta) } }
        val estado by servidor.ver { if (it.cancion != null) "Sonando" else if (it.enPausa) "Reloj detenido" else "Fuera de las canciones" }
        val u = e.ultimo
        if (u?.bien == false) Texto("Falló: ${u.nombre}, ${u.hora}", 15, FontWeight.SemiBold, Tono.falla)
        else siguiente.let { s ->
            val id by servidor.ver { it.cancion }
            val suena = e.show.canciones.find { it.id == id }
            if (s == null) Texto(estado, 15, color = Tono.suave)
            else Row { Texto("Sigue en ", 15, color = Tono.suave); Texto(s.second, 15, FontWeight.Bold, suena?.let { color(colorDeCuenta(it.color)) } ?: Tono.suave) }
        }
        Texto(siguiente?.first ?: "", 22, FontWeight.SemiBold)
    }
    Row(Modifier.height(alto).toque("En vivo", true, alEnVivo).vidrioFino(radio = 12.dp).padding(horizontal = 20.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) { Icono(Trazo.expandir, color = Tono.verde); if (!angosto) Texto("En vivo", 18, FontWeight.SemiBold) }
    Espacio(12.dp)
    BotonArmar(servidor, sesion, if (angosto) 160.dp else 226.dp, alto, e.manda)
}

// ---------- canciones y cues ----------
@Composable
private fun Canciones(servidor: Servidor, sesion: Sesion, e: Estado, avance: Animatable<Float, *>, margen: Dp, alGrabar: (String) -> Unit, alSalir: () -> Unit, alReiniciar: () -> Unit) {
    val foco by servidor.ver { it.cancion }
    val aMano = remember { mutableStateMapOf<String, Boolean>() }        // lo que se abre o cierra mientras suena una canción
    val plegadas = remember { mutableStateMapOf<String, Boolean>() }     // lo que se dejó plegado en la vista general
    val lista = rememberLazyListState()
    val moviendo by lista.interactionSource.collectIsDraggedAsState()
    var manos by remember { mutableStateOf(false) }          // la persona movió la lista hace poco
    val cue by servidor.ver { it.cue }
    val altura = remember { mutableStateOf<Pair<String, Int>?>(null) }      // el cue que suena y qué tan abajo está en su canción
    var alto by remember { mutableIntStateOf(0) }
    var buscando by remember { mutableStateOf(false) }
    var busca by remember { mutableStateOf("") }
    val canciones = remember(e.show.canciones, e.show.orden, busca) { ordenadas(e.show.canciones, e.show.orden).filter { coincide(it, busca) } }
    // si empieza a sonar otra canción, la búsqueda se quita sola: en el show nada debe quedar escondido
    LaunchedEffect(foco) { if (foco != null && busca != "") { busca = ""; buscando = false; withFrameNanos { } }; aMano.clear(); val i = ordenadas(e.show.canciones, e.show.orden).indexOfFirst { it.id == foco }; lista.animateScrollToItem(maxOf(0, i)) }

    // al buscar u ordenar, la lista vuelve arriba, o a la canción que suena
    var vista by remember { mutableStateOf(busca to e.show.orden) }
    LaunchedEffect(busca, e.show.orden) { val v = busca to e.show.orden; if (v != vista) { vista = v; lista.scrollToItem(maxOf(0, canciones.indexOfFirst { it.id == foco })) } }

    // el cue que suena queda arriba, para ver los que siguen. Con el primero también se ve el nombre de la canción
    LaunchedEffect(cue, altura.value, moviendo) {
        if (moviendo) { manos = true; return@LaunchedEffect }
        if (manos) { delay(5000); manos = false }
        val (cual, y) = altura.value ?: return@LaunchedEffect
        val i = canciones.indexOfFirst { it.id == foco }
        if (cual != cue || i < 0) return@LaunchedEffect
        val primero = canciones[i].cues.minByOrNull { Tc.leer(it.desfase).segundos(30) }?.id == cual
        lista.animateScrollToItem(i, if (primero) 0 else y)
    }

    BarraEscena(servidor, sesion, e, buscando, { buscando = !buscando; busca = "" }, alSalir, alReiniciar)
    if (buscando) Buscador(sesion, e, busca, { busca = it }) { buscando = false; busca = "" }
    if (busca != "" && canciones.isEmpty()) Texto("Ninguna canción con ese nombre o esa hora.", 17, color = Tono.suave, lineas = 2, modifier = Modifier.padding(top = 14.dp))
    else if (canciones.isEmpty()) Texto("Todavía no hay canciones. Agrega una con su hora SMPTE y después ponle cues, o importa un show guardado.", 17, color = Tono.suave, lineas = 5, modifier = Modifier.padding(top = 14.dp))
    LazyColumn(Modifier.hastaElBorde(margen).fillMaxSize().onSizeChanged { alto = it.height }.desvanecido(14.dp, margen).rebote(), lista,
        PaddingValues(top = 14.dp, bottom = if (foco == null) margen else maxOf(margen, with(LocalDensity.current) { alto.toDp() } - 100.dp)), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        items(canciones, { it.id }) { c ->
            val abierta = if (foco == null) plegadas[c.id] != true else aMano[c.id] ?: (c.id == foco)
            TarjetaCancion(servidor, sesion, e, c, c.id == foco, abierta, avance, altura, alGrabar) { if (foco == null) plegadas[c.id] = abierta else aMano[c.id] = !abierta }
        }
    }
}

@Composable
private fun Buscador(sesion: Sesion, e: Estado, busca: String, alBuscar: (String) -> Unit, alCerrar: () -> Unit) {
    val capas = LocalCapas.current
    val foco = remember { FocusRequester() }
    LaunchedEffect(Unit) { foco.requestFocus() }
    BackHandler(!capas.hay, alCerrar)
    Row(Modifier.padding(top = 10.dp), Arrangement.spacedBy(10.dp), Alignment.CenterVertically) {
        Campo("", busca, Modifier.weight(1f).focusRequester(foco), guia = "Buscar canción", alCambiar = alBuscar)
        Selector("", ORDENES.first { it.first == e.show.orden }.second, Modifier.width(212.dp)) {
            capas.elegir("Ordenar las canciones", ORDENES.map { (como, t) -> Opcion(t, if (como == "duracion") "Las que no tienen final, de últimas" else "", como == e.show.orden) { sesion.pedir(Orden.Ordenar(como)) } })
        }
        Boton(if (busca == "") "Cerrar" else "Ver todas", alTocar = alCerrar)
    }
}

@Composable
private fun BarraEscena(servidor: Servidor, sesion: Sesion, e: Estado, buscando: Boolean, alBuscar: () -> Unit, alSalir: () -> Unit, alReiniciar: () -> Unit) {
    val capas = LocalCapas.current
    val ctx = LocalContext.current
    val act = LocalActualizador.current
    val elegir = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) try {
            val texto = ctx.contentResolver.openInputStream(uri)?.use { it.readBytes().decodeToString() } ?: throw Falla("No se pudo abrir el archivo.")
            sesion.pedir(leerArchivo(texto)) { capas.decir("Show importado", if (servidor is ServidorDemo) "Quedó en la escena actual, solo en esta tablet. Al cerrar la demo se borra." else "Quedó en la escena actual de ${servidor.equipo.nombre}. Se omiten las canciones que caen a una hora ya ocupada.") }
        } catch (x: Falla) { capas.decir("No se pudo importar", x.message!!) } catch (_: java.io.IOException) { capas.decir("No se pudo importar", "No se pudo abrir el archivo.") }
    }
    BoxWithConstraints { val cabe = maxWidth >= 720.dp; Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Row(Modifier.height(48.dp).toque("Escena ${e.show.escena.nombre}") { menuEscenas(capas, servidor, sesion, e, !cabe) { elegir.launch(arrayOf("*/*")) } }.vidrioFino().padding(horizontal = 16.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
            Texto(e.show.escena.nombre, 16, FontWeight.SemiBold); Icono(Trazo.abajo, 18.dp)
        }
        if (e.show.sinGuardar) Boton("Guardar", estilo = Estilo.Aviso, activo = !e.soloVer) { sesion.pedir(Orden.GuardarEscena) } else Texto("Guardado", 15, color = Tono.suave)
        Box(Modifier.weight(1f))
        Boton(servidor.equipo.nombre + if (e.camino.texto == "") "" else " · ${e.camino.texto}") { if (servidor is ServidorDemo) menuDemo(capas, servidor, act, alSalir, alReiniciar) else menuEquipo(capas, servidor, act, alSalir) }
        BotonIcono(Trazo.buscar, if (buscando) "Cerrar la búsqueda" else "Buscar y ordenar canciones", alTocar = alBuscar)
        if (cabe) BotonesDeshacer(sesion, e, !e.soloVer)
        Boton("+ Canción", activo = !e.soloVer) { capas.abrir(560.dp) { EditorCancion(servidor, sesion, null) } }
    } }
}

private fun menuDemo(capas: Capas, s: ServidorDemo, act: Actualizador, alSalir: () -> Unit, alReiniciar: () -> Unit) = capas.elegir("Modo demo", listOf(
    if (s.consolaEnviando) Opcion("Cortar el SMPTE de la consola", "Como si dejara de llegar por SoundGrid") { s.consola(false) }
    else Opcion("Que llegue SMPTE de la consola", "Finge la señal por SoundGrid, 5 segundos antes de la canción 1") { s.consola(true) },
    Opcion("Perder la conexión 6 segundos", "Para ver qué hace la tablet si se cae el wifi") { s.perderConexion() },
    Opcion("Cambiar de servidor", "Vuelve a la lista de equipos", hacer = alSalir),
    opcionActualizar(capas, act, "Al actualizar se cierra la demo y se pierden sus cambios."),
    Opcion("Empezar la demo de nuevo", "Borra los cambios", peligro = true, hacer = alReiniciar),
))

private fun menuEquipo(capas: Capas, s: Servidor, act: Actualizador, alSalir: () -> Unit) = capas.elegir(s.equipo.nombre, listOf(
    Opcion("Cambiar de servidor", "El show sigue en ${s.equipo.nombre}", hacer = alSalir),
    opcionActualizar(capas, act, "Al actualizar se cierra la app. El show sigue en el computador."),
    Opcion("Datos de la conexión") { capas.decir(s.equipo.nombre, (if (s.equipo.camino.texto == "") "" else "Por ${s.equipo.camino.texto}\n") + "IP ${s.equipo.ip}, puerto ${s.equipo.puerto}\nCueLine ${s.equipo.version}") },
))

private fun opcionActualizar(capas: Capas, act: Actualizador, aviso: String) = Opcion(act.nueva?.let { "Actualizar a ${it.nombre}…" } ?: "Buscar actualizaciones…", "La app también las busca sola") {
    if (act.nueva == null) act.buscar()
    capas.abrir {
        Titulo("Actualizaciones"); Espacio(8.dp)
        Texto("Tienes la ${BuildConfig.VERSION_NAME}. $aviso", 15, color = Tono.suave, lineas = 3); Espacio(12.dp)
        Actualizaciones(act); Espacio(10.dp)
        Boton("Cerrar", Modifier.fillMaxWidth()) { capas.cerrar() }
    }
}

private fun menuEscenas(capas: Capas, servidor: Servidor, sesion: Sesion, e: Estado, conDeshacer: Boolean, alImportar: () -> Unit) {
    val s = e.show
    // antes de salir de la escena: qué hacer con los cambios sin guardar. Si llega SMPTE, pregunta el servidor
    fun salir(hacer: () -> Unit) {
        if (!s.sinGuardar) return hacer()
        capas.elegir("«${s.escena.nombre}» tiene cambios sin guardar", listOf(
            Opcion("Guardar y seguir") { sesion.pedir(Orden.GuardarEscena) { hacer() } },
            Opcion("Seguir sin guardar", "Vuelve a como estaba la última vez", peligro = true) { sesion.pedir(Orden.DescartarCambios) { hacer() } }))
    }
    fun nombrar(titulo: String, valor: String, o: (String) -> Orden) = capas.abrir { PedirNombre(titulo, valor, sesion, o) }
    // donde no caben sus botones, deshacer va en este menú
    val pasos = if (!conDeshacer) emptyList() else listOfNotNull(e.deshace?.let { x -> Opcion("Deshacer", x.que) { sesion.pedir(Orden.Deshacer()) } }, e.rehace?.let { x -> Opcion("Rehacer", x.que) { sesion.pedir(Orden.Rehacer()) } })
    capas.elegir("Escenas", pasos + s.escenas.sortedBy { it.nombre }.map { x ->
        Opcion(x.nombre, cuenta(x.canciones.size, "canción", "canciones"), x.id == s.escenaActual) { if (x.id != s.escenaActual) salir { sesion.pedir(Orden.LlamarEscena(x.id)) } }
    } + listOf(
        Opcion("Importar un show del computador…", "Un archivo .json exportado desde CueLine", hacer = alImportar),
        Opcion("Nueva escena vacía…") { salir { nombrar("Nueva escena vacía", "") { Orden.CrearEscena(it, false) } } },
        Opcion("Guardar lo que ves como otra…") { nombrar("Guardar como otra escena", s.escena.nombre + " (copia)") { Orden.CrearEscena(it, true) } },
        Opcion("Cambiar el nombre…") { nombrar("Nombre de la escena", s.escena.nombre) { Orden.NombrarEscena(it) } },
        Opcion(s.escena.deck?.let { "Dejar de cambiar al deck «$it» al llamarla" } ?: "Al llamarla, cambiar al deck activo ahora") { sesion.pedir(Orden.AlternarDeck) },
    ) + s.escenas.filter { it.id != s.escenaActual }.map { x ->
        Opcion("Borrar «${x.nombre}»", peligro = true) { capas.preguntar("¿Borrar «${x.nombre}»?", "Tiene ${cuenta(x.canciones.size, "canción", "canciones")}. No se puede deshacer.", "Borrar", true) { sesion.pedir(Orden.BorrarEscena(x.id)) } }
    })
}

/** El color de la canción, sólido, junto a su nombre. */
@Composable
fun MarcaCancion(color: Color, alto: Dp, modifier: Modifier = Modifier) = Box(modifier.size(6.dp, alto).drawBehind { drawRoundRect(color, cornerRadius = CornerRadius(3.dp.toPx())) })

/** El verde lleno queda para lo que está activo: Automático y la canción que suena. */
@Composable
private fun Sonando() = Box(Modifier.drawBehind { drawRoundRect(Tono.verde, cornerRadius = CornerRadius(7.dp.toPx())) }.padding(10.dp, 3.dp)) { Texto("Sonando", 14, FontWeight.Bold, Tono.tinta) }

@Composable
private fun TarjetaCancion(servidor: Servidor, sesion: Sesion, e: Estado, c: Cancion, suena: Boolean, abierta: Boolean, avance: Animatable<Float, *>, altura: MutableState<Pair<String, Int>?>, alGrabar: (String) -> Unit, alPlegar: () -> Unit) {
    val capas = LocalCapas.current
    val cueActual by servidor.ver { it.cue }
    val bloqueado by servidor.ver { it.cueBloqueado }
    val malos = c.cues.count { it.id in e.fallas }
    val tarjeta = remember { arrayOfNulls<LayoutCoordinates>(1) }
    Column(Modifier.fillMaxWidth().onPlaced { tarjeta[0] = it }.vidrio().luz(color(c.color), ancho = 220.dp).alpha(if (c.activa) 1f else .55f).padding(12.dp, 10.dp)) {
        Row(Modifier.fillMaxWidth().heightIn(min = 52.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            Row(Modifier.weight(1f).toque(if (abierta) "Plegar ${c.nombre}" else "Desplegar ${c.nombre}", alTocar = alPlegar), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
                MarcaCancion(color(c.color), 40.dp, Modifier.padding(start = 10.dp))
                Column(Modifier.weight(1f)) {
                    Row(horizontalArrangement = Arrangement.spacedBy(12.dp), verticalAlignment = Alignment.CenterVertically) {
                        Texto(c.nombre, 19, FontWeight.Bold, modifier = Modifier.weight(1f, false))
                        if (suena) Sonando()
                    }
                    val n = cuenta(c.cues.size, "cue", "cues")
                    val faltan = c.cues.count { it.pendiente }
                    if (malos > 0) Texto("$n, $malos por revisar", 15, color = Tono.falla) else if (faltan > 0) Texto("$n, $faltan por completar", 15, color = Tono.ambar) else Texto(n, 15, color = Tono.suave)
                }
                Column(horizontalAlignment = Alignment.End) {
                    Texto(c.inicio, 15, FontWeight.SemiBold, mono = true)
                    Texto(e.fines[c.id]?.let { "hasta %02d:%02d:%02d".format(it / 3600, it / 60 % 60, it % 60) } ?: "desactivada", 13, color = Tono.suave)
                }
            }
            if (abierta) Boton("Agregar cue", activo = !e.soloVer) { capas.abrir(1080.dp, true) { EditorCue(servidor, sesion, c.id, null) } }
            BotonIcono(Trazo.puntos, "Más de ${c.nombre}") { capas.elegir(c.nombre, listOf(
                Opcion("Grabar cues…", "Márcalos con un botón mientras suena la canción") { alGrabar(c.id) },
                Opcion("Editar canción…") { capas.abrir(560.dp) { EditorCancion(servidor, sesion, c) } },
                Opcion("Duplicar", "La copia queda desactivada, porque tiene la misma hora") { sesion.pedir(Orden.DuplicarCancion(c.id)) },
                Opcion(if (c.activa) "Desactivar" else "Activar") { sesion.pedir(Orden.GuardarCancion(c.copy(activa = !c.activa), c)) },
                Opcion("Borrar", peligro = true) { capas.preguntar("¿Borrar «${c.nombre}»?", if (c.cues.size == 1) "También se borra su cue." else "También se borran sus ${c.cues.size} cues.", "Borrar", true) { sesion.pedir(Orden.BorrarCancion(c.id)) } })) }
        }
        if (abierta) c.cues.sortedBy { Tc.leer(it.desfase).segundos(30) }.forEach { q -> 
            Espacio(6.dp)
            val es = q.id == cueActual
            Box(if (!es) Modifier else Modifier.onGloballyPositioned { yo -> tarjeta[0]?.takeIf { it.isAttached }?.let { val y = it.localPositionOf(yo, Offset.Zero).y.roundToInt(); if (altura.value != q.id to y) altura.value = q.id to y } }) { FilaCue(servidor, sesion, e, c, q, es, bloqueado, avance) }
        }
    }
}

@Composable
private fun FilaCue(servidor: Servidor, sesion: Sesion, e: Estado, c: Cancion, q: Cue, actual: Boolean, bloqueado: Boolean, avance: Animatable<Float, *>) {
    val capas = LocalCapas.current
    val nombre = q.nombre.ifEmpty { "Cue" }
    val tono = if (bloqueado) Tono.ambar else Tono.verde
    Row(Modifier.fillMaxWidth().heightIn(min = 62.dp).llenado(actual, tono, avance).padding(12.dp, 6.dp, 6.dp, 6.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
        val a = Modifier.alpha(if (q.activo) 1f else .5f)
        Texto("+" + q.desfase.drop(3), 15, FontWeight.SemiBold, if (actual) Tono.texto else Tono.suave, a.width(98.dp), mono = true)
        Column(a.weight(1f)) {
            Texto(if (q.activo) nombre else "$nombre (desactivado)", 17, FontWeight.SemiBold)
            Acciones(e, q, if (actual) Color(0xFFD9EEE2) else Tono.suave)
        }
        Boton("Lanzar", activo = !q.pendiente && !e.soloVer) { sesion.pedir(Orden.Lanzar(q.id)) }
        BotonIcono(Trazo.puntos, "Más de $nombre") { capas.elegir(nombre, listOf(
            Opcion("Editar…") { capas.abrir(1080.dp, true) { EditorCue(servidor, sesion, c.id, q) } },
            Opcion(if (q.activo) "Desactivar" else "Activar", if (q.activo) "Se queda en la lista, pero no se lanza" else "") { sesion.pedir(Orden.AlternarCue(q.id)) },
            Opcion("Duplicar") { sesion.pedir(Orden.DuplicarCue(q.id)) },
            Opcion("Copiar a otra canción…") { capas.abrir(480.dp) { CopiarCue(sesion, e, c.id, q, servidor.reloj.value.fps) } },
            Opcion("Borrar", peligro = true) { capas.preguntar("¿Borrar el cue «$nombre»?", "Se quita de la canción. Lo puedes deshacer.", "Borrar", true) { sesion.pedir(Orden.BorrarCue(q.id)) } })) }
    }
}

/** El cue actual se llena de izquierda a derecha en lo que dura su cambio. */
fun Modifier.llenado(actual: Boolean, tono: Color, avance: Animatable<Float, *>) = if (!actual) this else drawBehind {
    val r = CornerRadius(Radio.boton.toPx())
    clipPath(Path().apply { addRoundRect(RoundRect(Rect(Offset.Zero, size), r)) }) {
        drawRect(tono.copy(alpha = .13f)); drawRect(tono.copy(alpha = .34f), size = Size(size.width * avance.value, size.height))
    }
}

/** Lo que hace un cue, un renglón por acción. */
@Composable
fun Acciones(e: Estado, q: Cue, tono: Color, tam: Int = 14) {
    if (q.pendiente) return Texto("Sin acciones, por completar", tam, color = Tono.ambar)
    val fallas = e.fallas[q.id]
    q.targets.take(3).forEachIndexed { i, d -> val f = fallas?.getOrNull(i); Texto(d.frase() + (f?.let { ". ${it.replaceFirstChar(Char::uppercase)}" } ?: ""), tam, color = if (f != null) Tono.falla else tono, lineas = 2) }
    if (q.targets.size > 3) Texto("y ${q.targets.size - 3} más", tam, color = Tono.suave)
}

fun tonoDe(n: Nivel) = when (n) { Nivel.Bien -> Tono.verdeClaro; Nivel.Aviso -> Tono.ambar; Nivel.Error -> Tono.falla; Nivel.Info -> Tono.texto }
