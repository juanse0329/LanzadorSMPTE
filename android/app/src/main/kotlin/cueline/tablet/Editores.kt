package cueline.tablet

import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import cueline.nucleo.Cancion
import cueline.nucleo.Cue
import cueline.nucleo.Destino
import cueline.nucleo.Elemento
import cueline.nucleo.Estado
import cueline.nucleo.Falla
import cueline.nucleo.Orden
import cueline.nucleo.Parametro
import cueline.nucleo.Servidor
import cueline.nucleo.Tc
import cueline.nucleo.coincide
import cueline.nucleo.ordenadas
import kotlinx.coroutines.launch

private val PALETA = listOf("#5FD38A", "#4DB6E5", "#7C8CF8", "#C77DFF", "#F472B6", "#FF7B6E", "#F2B84B", "#C5D24B", "#A0A9B0")

@Composable
private fun Cierre(falla: String, guardar: String, alGuardar: () -> Unit) {
    val capas = LocalCapas.current
    if (falla != "") { Espacio(10.dp); Texto(falla, 15, color = Tono.falla, lineas = 3) }
    Espacio(16.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Boton("Cancelar", Modifier.weight(1f)) { capas.cerrar() }
        Boton(guardar, Modifier.weight(1f), Estilo.Lleno, alTocar = alGuardar)
    }
}

@Composable
fun PedirNombre(titulo: String, valor: String, sesion: Sesion, orden: (String) -> Orden) {
    val capas = LocalCapas.current
    var nombre by remember { mutableStateOf(valor) }
    var falla by remember { mutableStateOf("") }
    Titulo(titulo)
    Espacio(14.dp)
    Campo("Nombre", nombre) { nombre = it; falla = "" }
    Cierre(falla, "Guardar") { sesion.pedir(orden(nombre), { falla = it }) { capas.cerrar() } }
}

@Composable
fun EditorCancion(servidor: Servidor, sesion: Sesion, antes: Cancion?) {
    val capas = LocalCapas.current
    val fps = servidor.reloj.value.fps
    val base = remember { antes ?: Cancion(inicio = "", color = PALETA[servidor.estado.value.show.canciones.size % (PALETA.size - 1)]) }
    var nombre by remember { mutableStateOf(base.nombre) }
    var inicio by remember { mutableStateOf(base.inicio) }
    var fin by remember { mutableStateOf(base.duracion?.takeIf { it.isNotBlank() }?.let { Tc.leer(base.inicio).mas(Tc.leer(it), fps).toString() } ?: "") }
    var tono by remember { mutableStateOf(base.color) }
    var falla by remember { mutableStateOf("") }
    fun ponerInicio(t: String) {
        inicio = t
        // al mover una canción, su final se mueve con ella
        base.duracion?.takeIf { it.isNotBlank() }?.let { d -> try { fin = Tc.leer(t).mas(Tc.leer(d), fps).toString() } catch (_: Falla) { } }
    }
    Titulo(if (antes == null) "Agregar canción" else "Editar canción")
    Column(Modifier.heightIn(max = 460.dp).verticalScroll(rememberScrollState())) {
        Espacio(14.dp)
        Campo("Nombre de la canción", nombre) { nombre = it }
        Espacio(14.dp)
        Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Campo("Empieza en", inicio, Modifier.weight(1f), true, KeyboardType.Uri, "01:00:00:00", ::ponerInicio)
            Campo("Termina en (opcional)", fin, Modifier.weight(1f), true, KeyboardType.Uri) { fin = it }
        }
        Espacio(12.dp)
        Boton("Usar timecode actual como inicio") { servidor.reloj.value.hora?.let(::ponerInicio) }
        Espacio(14.dp)
        Texto("Color", 14, color = Tono.suave)
        Espacio(6.dp)
        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            (if (base.color in PALETA) PALETA else listOf(base.color) + PALETA).forEach { x ->
                Box(Modifier.weight(1f).size(46.dp).toque("Color $x") { tono = x }.drawBehind { if (x == tono) drawRoundRect(Color.White, cornerRadius = CornerRadius(11.dp.toPx()), style = Stroke(2.dp.toPx())) }.padding(5.dp).vidrioFino(color(x), 7.dp))
            }
        }
        if (base.cues.isNotEmpty() && inicio.trim() != base.inicio) { Espacio(12.dp); Texto("Los cues de esta canción (${base.cues.size}) se moverán con ella. En Arena, cambia también la hora SMPTE de sus videos: la app no puede hacerlo.", 15, color = Tono.ambar, lineas = 5) }
    }
    Cierre(falla, "Guardar canción") {
        try {
            val a = Tc.leer(inicio)
            val dura = if (fin.isBlank()) null else Tc.leer(fin).let { b -> if (b.segundos(30) <= a.segundos(30)) throw Falla("La hora final debe ser mayor que la inicial."); b.menos(a, fps).toString() }
            // se parte de lo que hay ahora, por si algo cambió mientras se editaba
            val hoy = servidor.estado.value.show.canciones.find { it.id == base.id }
            val ahora = hoy ?: base
            sesion.pedir(Orden.GuardarCancion(ahora.copy(nombre = nombre.trim(), inicio = a.toString(), duracion = dura, color = tono), hoy ?: antes), { falla = it }) { capas.cerrar() }
        } catch (x: Falla) { falla = x.message!! }
    }
}

/** Copia un cue a una o varias canciones. */
@Composable
fun CopiarCue(sesion: Sesion, e: Estado, cancion: String, q: Cue, fps: Int) {
    val capas = LocalCapas.current
    val elegidas = remember { mutableStateListOf<String>() }
    var falla by remember { mutableStateOf("") }
    val otras = remember { ordenadas(e.show.canciones.filter { it.id != cancion }, e.show.orden) }
    var busca by remember { mutableStateOf("") }
    Titulo(if (q.nombre == "") "Copiar el cue" else "Copiar «${q.nombre}»")
    Espacio(6.dp)
    Texto(if (otras.isEmpty()) "No hay otras canciones en esta escena." else "Queda a +${q.desfase} del inicio de cada canción, con las mismas acciones.", 15, color = Tono.suave, lineas = 3)
    if (otras.isNotEmpty()) { Espacio(10.dp); Campo("", busca, guia = "Buscar canción") { busca = it } }
    // las elegidas siguen elegidas aunque la búsqueda las esconda: por eso el botón dice cuántas son
    val vistas = otras.filter { coincide(it, busca) }
    if (vistas.isEmpty() && otras.isNotEmpty()) { Espacio(10.dp); Texto("Ninguna canción con ese nombre.", 15, color = Tono.suave) }
    Column(Modifier.heightIn(max = 300.dp).verticalScroll(rememberScrollState()).padding(vertical = 8.dp)) {
        vistas.forEach { c ->
            val cabe = c.cabe(q.desfase, e.fines[c.id], fps)
            if (cabe) Interruptor(c.nombre + if (c.activa) "" else ", desactivada", c.id in elegidas, Modifier.fillMaxWidth()) { if (it) elegidas.add(c.id) else elegidas.remove(c.id) }
            else Box(Modifier.heightIn(min = 48.dp), Alignment.CenterStart) { Texto("${c.nombre}, termina antes: no cabe", 15, color = Tono.suave, lineas = 2) }
        }
    }
    if (falla != "") Texto(falla, 15, color = Tono.falla, lineas = 3)
    Espacio(10.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Boton("Cancelar", Modifier.weight(1f)) { capas.cerrar() }
        Boton(if (elegidas.size > 1) "Copiar a ${elegidas.size}" else "Copiar", Modifier.weight(1f), Estilo.Lleno, elegidas.isNotEmpty()) { sesion.pedir(Orden.CopiarCue(q.id, elegidas.toList()), { falla = it }) { capas.cerrar() } }
    }
}

/** Pasa las copias de unas acciones a otro elemento del mismo tipo, elegido una sola vez. */
@Composable
private fun DuplicarEn(servidor: Servidor, acciones: List<Destino>, alListo: (List<Destino>) -> Unit) {
    val capas = LocalCapas.current
    val ambito = rememberCoroutineScope()
    var busca by remember { mutableStateOf("") }
    var elegido by remember { mutableStateOf<Elemento?>(null) }
    var falla by remember { mutableStateOf("") }
    val lista = servidor.estado.value.elementos.filter { it.kind == acciones[0].kind && (it.visible.contains(busca, true) || it.donde.contains(busca, true)) }
    Titulo(if (acciones.size == 1) "Duplicar la acción" else "Duplicar ${acciones.size} acciones")
    Espacio(6.dp)
    Texto((if (acciones[0].kind == "clip") "¿En qué video van las copias?" else "¿Dónde van las copias?") + " Los valores y los tiempos se conservan.", 15, color = Tono.suave, lineas = 3)
    Espacio(10.dp)
    Campo("", busca, guia = "Buscar") { busca = it }
    Column(Modifier.heightIn(max = 320.dp).verticalScroll(rememberScrollState()).padding(vertical = 8.dp), Arrangement.spacedBy(4.dp)) {
        lista.forEach { x -> Renglon(x.visible, x.donde, x == elegido) { elegido = x; falla = "" } }
    }
    if (falla != "") Texto(falla, 15, color = Tono.falla, lineas = 4)
    Espacio(10.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Boton("Cancelar", Modifier.weight(1f)) { capas.cerrar() }
        Boton("Duplicar aquí", Modifier.weight(1f), Estilo.Lleno, elegido != null) {
            val x = elegido ?: return@Boton
            ambito.launch {
                val tiene = try { if (acciones.any { it.accion == "poner" }) servidor.controles(x).map { it.ruta } else emptyList() } catch (f: Falla) { falla = f.message!!; return@launch }
                val faltan = acciones.filter { it.accion == "poner" && it.ruta !in tiene }.map { "«${it.control}»" }.distinct()
                if (faltan.isNotEmpty()) falla = "«${x.name}» no tiene ${faltan.joinToString(" ni ")}. Elige otro, o ponle ese efecto en Arena."
                else { capas.cerrar(); alListo(acciones.map { it.copy(name = x.name, parent = x.parent, id = x.id, extra = emptyMap()) }) }
            }
        }
    }
}

private val QUEDA = listOf("Hasta que otra la cambie", "Durante unos segundos", "Hasta el final de la canción")

// ---------- editor de cues ----------
private val LUGARES = listOf("clip" to "Videos", "column" to "Columnas", "group" to "Columnas de grupo", "layer" to "Capas", "layergroup" to "Grupos", "deck" to "Decks", "composition" to "Composición", "app" to "Esta app")
private val DE_LA_APP = listOf(Elemento("app", null, "Esperar", "Antes de seguir con lo que está debajo"), Elemento("app", null, "Bloquear el automático", "Desde ahí nada sale solo"), Elemento("app", null, "Ejecutar otro cue", "Hace todo lo de ese cue"))

/** Algo que se puede hacer con un elemento: una acción o cambiar un control. */
private class Hacer(val grupo: String, val texto: String, val accion: Destino?, val p: Parametro?)

private fun muestra(p: Parametro, n: Double, t: String = p.texto) = when (p.tipo) { "si" -> if (n > .5) "Sí" else "No"; "rango" -> "${Destino.corto(n * p.factor)} ${p.unidad}".trim(); else -> t }
private val COLOR = Regex("#([0-9A-Fa-f]{3,4}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})")

private fun posibles(x: Elemento, controles: List<Parametro>, canciones: List<Cancion>, este: String): List<Hacer> {
    fun a(t: String, accion: String) = Hacer("Acciones", t, Destino(x.kind, accion, x.name, x.parent, x.id), null)
    val acciones = when (x.kind) {
        "clip", "column" -> listOf(a("Lanzar", "lanzar"), a("Seleccionar", "seleccionar"))
        "group" -> listOf(a("Lanzar", "lanzar"))
        "layer", "layergroup" -> listOf(a("Limpiar (quitar lo que suena)", "limpiar"), a("Seleccionar", "seleccionar"))
        "deck" -> listOf(a("Cambiar a este deck", "cambiar"))
        "composition" -> listOf(a("Apagar todo", "apagar"))
        else -> when (x.name) {
            "Esperar" -> listOf(a("Esperar", "esperar"))
            "Bloquear el automático" -> listOf(a("Bloquear el automático", "bloquear"))
            else -> canciones.flatMap { c -> c.cues.filter { it.id != este }.map { q -> (if (q.nombre == "") c.nombre else "${c.nombre}, ${q.nombre}").let { n -> Hacer("Cues", n, Destino("app", "cue", n, texto = q.id), null) } } }
        }
    }
    return acciones + controles.map { Hacer(it.grupo, it.nombre, null, it) }
}

@Composable
fun ColumnScope.EditorCue(servidor: Servidor, sesion: Sesion, cancion: String, antes: Cue?) {
    val capas = LocalCapas.current
    val show = servidor.estado.value.show
    val fps = servidor.reloj.value.fps
    val base = remember { antes ?: Cue() }
    val canciones = remember { orden(show.canciones) }
    var c by remember { mutableStateOf(canciones.first { it.id == cancion }) }
    var nombre by remember { mutableStateOf(base.nombre) }
    var desfase by remember { mutableStateOf(base.desfase) }
    fun sumar(d: String) = try { Tc.leer(c.inicio).mas(Tc.leer(d), fps).toString() } catch (_: Falla) { "" }
    var completa by remember { mutableStateOf(sumar(base.desfase)) }
    val hace = remember { mutableStateListOf<Destino>().apply { addAll(base.targets) } }
    var editando by remember { mutableStateOf<Int?>(null) }
    var lugar by remember { mutableStateOf("clip") }
    var busca by remember { mutableStateOf("") }
    var elemento by remember { mutableStateOf<Elemento?>(null) }
    var opciones by remember { mutableStateOf(emptyList<Hacer>()) }
    var opcion by remember { mutableStateOf<Hacer?>(null) }
    var valor by remember { mutableStateOf("") }
    var segundos by remember { mutableStateOf("0") }
    var queda by remember { mutableIntStateOf(0) }           // cuál de QUEDA
    var cuantos by remember { mutableStateOf("6") }
    var regreso by remember { mutableStateOf("0") }
    var marcadas by remember { mutableStateOf<Set<Int>?>(null) }       // eligiendo cuáles duplicar
    val pasados = remember { mutableStateListOf<List<Destino>>() }
    val rehechos = remember { mutableStateListOf<List<Destino>>() }
    var quiere by remember { mutableStateOf<Destino?>(null) }      // lo que debe quedar elegido al cargar un elemento
    var falla by remember { mutableStateOf("") }
    var leyendo by remember { mutableStateOf(false) }

    fun elegirOpcion(h: Hacer?, d: Destino? = null) {
        opcion = h
        valor = h?.p?.let { p -> muestra(p, d?.numero ?: p.valor, d?.texto ?: p.texto) } ?: ""
        segundos = Destino.corto(d?.segundos ?: if (h?.accion?.accion == "esperar") 1.0 else 0.0)
        queda = if (d == null) 0 else if (d.activa > 0) 1 else if (d.volver) 2 else 0
        cuantos = Destino.corto(d?.activa?.takeIf { it > 0 } ?: 6.0)
        regreso = Destino.corto(d?.vuelve ?: 0.0)
    }
    LaunchedEffect(elemento) {
        // mientras el computador contesta no quedan a la vista las opciones del elemento anterior
        opciones = emptyList(); elegirOpcion(null)
        val x = elemento ?: return@LaunchedEffect
        var no = ""
        leyendo = true
        val hay = try { servidor.controles(x) } catch (f: Falla) { no = f.message!!; emptyList() } finally { leyendo = false }
        opciones = posibles(x, hay, canciones, base.id)
        val d = quiere; quiere = null
        elegirOpcion(if (d == null) opciones.firstOrNull() else opciones.find { h -> if (d.accion == "poner") h.p?.ruta == d.ruta else h.accion?.accion == d.accion && (d.accion != "cue" || h.accion.texto == d.texto) }, d)
        // al reemplazar un elemento por otro se conserva lo que hacía; si no puede, se dice
        falla = if (d != null && opcion == null) "«${x.name}» no tiene «${d.control ?: d.accion}». Elige otro control." else ""
        if (no != "") falla = no
    }

    fun armar(): Destino {
        val h = opcion ?: throw Falla("Elige primero dónde y qué debe hacer.")
        val x = elemento ?: throw Falla("Elige primero dónde.")
        fun seg(min: Double, de: String = segundos) = de.trim().replace(',', '.').toDoubleOrNull()?.takeIf { it in min..600.0 } ?: throw Falla("Escribe los segundos, entre ${Destino.corto(min)} y 600.")
        h.accion?.let { a -> return when { a.accion == "esperar" -> a.copy(segundos = seg(.1)); a.accion == "lanzar" && a.kind == "clip" -> a.copy(volver = queda == 2, activa = if (queda == 1) seg(.1, cuantos) else 0.0); else -> a } }
        val p = h.p!!
        val t = if (p.tipo in listOf("si", "rango")) null else valor.trim()
        if (p.tipo == "color" && !COLOR.matches(t!!)) throw Falla("Escribe el color así: #FF8800")
        if (p.tipo == "lista" && t !in p.opciones) throw Falla("${p.nombre}: elige una opción.")
        val n = if (t != null) null else if (p.tipo == "si") (if (valor == "Sí") 1.0 else 0.0) else {
            val v = (valor.trim().removeSuffix(p.unidad).trim().replace(',', '.').toDoubleOrNull() ?: throw Falla("${p.nombre}: escribe un número.")) / p.factor
            if (v < p.min - 1e-9 || v > p.max + 1e-9) throw Falla("${p.nombre}: debe estar entre ${muestra(p, p.min)} y ${muestra(p, p.max)}.")
            v
        }
        val tarda = if (p.tipo == "rango") seg(0.0) else 0.0
        val dura = if (queda == 1) seg(.1, cuantos) else 0.0
        if (dura > 0 && dura < tarda) throw Falla("Tarda ${Destino.corto(tarda)} s en llegar al valor: debe quedar activa al menos ese tiempo.")
        return Destino(x.kind, "poner", x.name, x.parent, x.id, p.ruta, if (p.grupo == "General") p.nombre else "${p.grupo}, ${p.nombre}", n, t, muestra(p, n ?: 0.0, t ?: ""), tarda, queda == 2, dura, if (queda > 0 && p.tipo == "rango") seg(0.0, regreso) else 0.0)
    }
    fun intentar(f: () -> Unit) { try { falla = ""; f() } catch (x: Falla) { falla = x.message!! } }
    fun recordar() { pasados.add(hace.toList()); rehechos.clear() }
    fun pasar(de: MutableList<List<Destino>>, a: MutableList<List<Destino>>) {
        val x = de.removeLastOrNull() ?: return
        a.add(hace.toList()); hace.clear(); hace.addAll(x); editando = null; marcadas = null; falla = ""
    }
    /** Las copias quedan juntas, debajo de la última que se eligió. */
    fun duplicar() {
        val son = marcadas?.filter { it < hace.size }?.sorted().orEmpty()
        val acciones = son.map { hace[it] }
        marcadas = null
        if (acciones.isEmpty()) return
        fun copiar(copias: List<Destino>) { recordar(); hace.addAll(minOf(son.last() + 1, hace.size), copias); editando = null }
        if (acciones[0].kind in listOf("app", "composition") || acciones.any { it.kind != acciones[0].kind }) copiar(acciones)
        else capas.abrir(480.dp) { DuplicarEn(servidor, acciones, ::copiar) }
    }
    fun poner() { val d = armar(); recordar(); val i = editando; if (i != null && i < hace.size) hace[i] = d else hace.add(d); editando = null }
    fun editar(i: Int) {
        val d = hace[i]
        editando = i; busca = ""; lugar = d.kind; falla = ""
        val x = if (d.kind == "app") DE_LA_APP[when (d.accion) { "esperar" -> 0; "bloquear" -> 1; else -> 2 }] else servidor.estado.value.elementos.find { it.kind == d.kind && it.name == d.name && it.parent == d.parent }
        if (x == null) falla = "No encuentro «${d.name}» en Arena. Elige otro para reemplazarlo."
        quiere = d
        if (x != null && x == elemento) { quiere = null; elegirOpcion(opciones.find { h -> if (d.accion == "poner") h.p?.ruta == d.ruta else h.accion?.accion == d.accion && (d.accion != "cue" || h.accion.texto == d.texto) }, d) } else elemento = x
    }

    Titulo(if (antes == null) "Agregar cue" else "Editar cue")
    Espacio(12.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        Selector("Canción", c.nombre, Modifier.weight(1.2f)) { capas.elegir("Canción", canciones.map { x -> Opcion(x.nombre, x.inicio, x.id == c.id) { c = x; completa = sumar(desfase) } }) }
        Campo("Nombre (opcional)", nombre, Modifier.weight(1.2f)) { nombre = it }
        Campo("Desde el inicio", desfase, Modifier.weight(1f), true, KeyboardType.Uri) { desfase = it; sumar(it).let { s -> if (s != "") completa = s } }
        Campo("SMPTE completo", completa, Modifier.weight(1f), true, KeyboardType.Uri) { completa = it; try { desfase = Tc.leer(it).menos(Tc.leer(c.inicio), fps).toString() } catch (_: Falla) { } }
    }
    Espacio(14.dp)
    Row(Modifier.weight(1f), Arrangement.spacedBy(14.dp)) {
        // 1. dónde
        Column(Modifier.weight(1f)) {
            Selector("1. Dónde", LUGARES.first { it.first == lugar }.second) { capas.elegir("Dónde", LUGARES.map { (k, n) -> Opcion(n, marcada = k == lugar) { lugar = k; busca = ""; elemento = null } }) }
            Espacio(8.dp)
            Campo("", busca, guia = "Buscar") { busca = it }
            val lista = (if (lugar == "app") DE_LA_APP else servidor.estado.value.elementos.filter { it.kind == lugar }).filter { it.visible.contains(busca, true) || it.donde.contains(busca, true) }
            val rollo = rememberLazyListState()
            LazyColumn(Modifier.fillMaxSize().desvanecido(10.dp), rollo, PaddingValues(vertical = 10.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) { items(lista) { x -> Renglon(x.visible, x.donde, x == elemento) { if (editando != null && quiere == null) quiere = try { armar() } catch (_: Falla) { hace.getOrNull(editando!!) }; elemento = x } } }
        }
        // 2. qué hace
        Column(Modifier.weight(1f)) {
            Texto(if (leyendo) "2. Qué hace. Leyendo de Arena…" else "2. Qué hace", 14, color = Tono.suave)
            val rollo = rememberLazyListState()
            LazyColumn(Modifier.weight(1f).fillMaxWidth().desvanecido(8.dp), rollo, PaddingValues(vertical = 8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) { items(opciones) { h -> Renglon(h.texto, if (h.grupo == "Acciones" || h.grupo == "Cues") "" else h.grupo, h === opcion) { elegirOpcion(h) } } }
            val h = opcion
            if (h != null) {
                val video = h.accion?.let { it.accion == "lanzar" && it.kind == "clip" } == true
                val espera = h.accion?.accion == "esperar"
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    h.p?.let { p ->
                        if (p.tipo == "si") Interruptor("${p.nombre}: $valor", valor == "Sí", Modifier.weight(1f)) { valor = if (it) "Sí" else "No" }
                        else if (p.tipo == "lista") Selector(p.nombre, valor, Modifier.weight(1f)) { capas.elegir(p.nombre, p.opciones.map { x -> Opcion(x, marcada = x == valor) { valor = x } }) }
                        else Campo(if (p.tipo != "rango" || p.min == -Double.MAX_VALUE || p.max == Double.MAX_VALUE) p.nombre else "De ${muestra(p, p.min)} a ${muestra(p, p.max)}", valor, Modifier.weight(1.3f)) { valor = it }
                    }
                    if (espera || h.p?.tipo == "rango") Campo(if (espera) "Esperar (segundos)" else "En (segundos)", segundos, Modifier.weight(1f), tipo = KeyboardType.Decimal) { segundos = it }
                }
                if (video || h.p != null) {
                    Espacio(8.dp)
                    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        Selector("Queda activa", QUEDA[queda], Modifier.weight(3f)) { capas.elegir("Queda activa", QUEDA.mapIndexed { i, t -> Opcion(t, if (i == 1) "Los cuenta el SMPTE. A mano, el computador" else if (i == 0 && video) "En piano, se suelta al salir de la canción" else "", i == queda) { queda = i } }) }
                        if (queda == 1) Campo("Segundos", cuantos, Modifier.weight(1f), tipo = KeyboardType.Decimal) { cuantos = it }
                    }
                    if (queda > 0 && h.p?.tipo == "rango") { Espacio(8.dp); Campo("Vuelve en (segundos)", regreso, Modifier.fillMaxWidth(), tipo = KeyboardType.Decimal) { regreso = it } }
                }
                Espacio(8.dp)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (!espera) Boton("Probar", Modifier.weight(1f)) { intentar { sesion.pedir(Orden.Probar(armar()), { falla = it }) } }
                    Boton(if (editando == null) "Añadir" else "Guardar cambio", Modifier.weight(1.4f), Estilo.Marcado) { intentar(::poner) }
                }
            }
        }
        // 3. lo que ya hace el cue
        Column(Modifier.weight(1.1f)) {
            val van = marcadas
            Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(6.dp), Alignment.CenterVertically) {
                Texto(if (van == null) "Este cue hace, en orden" else "Toca las que quieres duplicar", 14, color = Tono.suave, modifier = Modifier.weight(1f), lineas = 2)
                BotonIcono(Trazo.deshacer, "Deshacer en este cue", pasados.isNotEmpty(), 40.dp) { pasar(pasados, rehechos) }
                BotonIcono(Trazo.rehacer, "Rehacer en este cue", rehechos.isNotEmpty(), 40.dp) { pasar(rehechos, pasados) }
            }
            Espacio(6.dp)
            Column(Modifier.weight(1f).verticalScroll(rememberScrollState()), Arrangement.spacedBy(6.dp)) {
                if (hace.isEmpty()) Texto("Elige dónde y qué debe hacer, y pulsa Añadir.", 15, color = Tono.suave, lineas = 3)
                hace.forEachIndexed { i, d ->
                    if (van != null) {
                        Row(Modifier.fillMaxWidth().toque("Marcar ${d.frase()}") { marcadas = if (i in van) van - i else van + i }.vidrioFino(if (i in van) Color(0x665CEB9A) else Tono.boton).padding(12.dp, 13.dp)) { Texto(d.frase(), 15, lineas = 3) }
                    } else Row(Modifier.fillMaxWidth().vidrioFino(if (i == editando) Color(0x4DFFC15C) else Tono.boton).padding(12.dp, 6.dp, 4.dp, 6.dp), Arrangement.spacedBy(2.dp), Alignment.CenterVertically) {
                        Texto(d.frase(), 15, modifier = Modifier.weight(1f).toque("Editar ${d.frase()}") { editar(i) }, lineas = 3)
                        if (i > 0) Box(Modifier.size(44.dp).toque("Subir") { recordar(); hace.add(i - 1, hace.removeAt(i)); editando = null }, Alignment.Center) { Icono(Trazo.subir, 20.dp) }
                        Box(Modifier.size(44.dp).toque("Quitar ${d.frase()}") { recordar(); hace.removeAt(i); editando = null }, Alignment.Center) { Icono(Trazo.quitar, 18.dp) }
                    }
                }
            }
            if (hace.isNotEmpty()) {
                Espacio(8.dp)
                if (van == null) Boton("Duplicar…", Modifier.fillMaxWidth()) { marcadas = if (hace.size == 1) setOf(0) else emptySet(); if (hace.size == 1) duplicar() }
                else Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Boton("Dejar así", Modifier.weight(1f)) { marcadas = null }
                    Boton(if (van.isEmpty()) "Duplicar" else "Duplicar ${van.size}", Modifier.weight(1f), Estilo.Marcado, van.isNotEmpty()) { duplicar() }
                }
            }
        }
    }
    if (falla != "") { Espacio(8.dp); Texto(falla, 15, color = Tono.falla, lineas = 2) }
    Espacio(14.dp)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        Boton("Usar timecode actual") { servidor.reloj.value.hora?.let { h -> completa = h; desfase = Tc.leer(h).menos(Tc.leer(c.inicio), fps).toString() } }
        Box(Modifier.weight(1f))
        Boton("Cancelar") { capas.cerrar() }
        Boton("Guardar cue", estilo = Estilo.Lleno) {
            intentar {
                if (editando != null) poner()      // no perder un cambio que quedó a medias
                if (Tc.leer(completa).segundos(30) < Tc.leer(c.inicio).segundos(30)) throw Falla("El cue no puede ir antes del inicio de la canción.")
                sesion.pedir(Orden.GuardarCue(c.id, base.copy(nombre = nombre.trim(), desfase = Tc.leer(desfase).toString(), targets = hace.toList()), antes), { falla = it }) { capas.cerrar() }
            }
        }
    }
}

@Composable
private fun Renglon(texto: String, detalle: String, elegido: Boolean, alTocar: () -> Unit) =
    Column(Modifier.fillMaxWidth().toque(null, alTocar = alTocar).then(if (elegido) Modifier.vidrioFino(Color(0x475CEB9A)) else Modifier).padding(12.dp, 9.dp)) {
        Texto(texto, 15, FontWeight.SemiBold)
        if (detalle != "") Texto(detalle, 13, color = Tono.suave)
    }
