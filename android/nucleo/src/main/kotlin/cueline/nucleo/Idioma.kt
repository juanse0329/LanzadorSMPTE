package cueline.nucleo

// Cómo se escriben las canciones, cues y acciones en el archivo del show y en la red: igual en los dos.
// Lo que la tablet no conoce viaja en «extra» y vuelve tal como llegó. Si se perdiera, se dañaría el cue.

private val DE_DESTINO = setOf("kind", "accion", "name", "parent", "id", "ruta", "control", "numero", "texto", "muestra", "segundos", "volver", "activa", "vuelve")
private val DE_CUE = setOf("id", "nombre", "desfase", "activo", "targets")
private val DE_CANCION = setOf("id", "nombre", "color", "inicio", "duracion", "activa", "cues")
private val DE_ESCENA = setOf("id", "nombre", "canciones")

fun leerDestino(d: Datos) = Destino(d.texto("kind") ?: "clip", d.texto("accion") ?: "lanzar", d.texto("name") ?: "", d.texto("parent") ?: "", (d["id"] as? Number)?.toLong(),
    d.texto("ruta"), d.texto("control"), d.numero("numero"), d.texto("texto"), d.texto("muestra"), d.numero("segundos") ?: 0.0, d.si("volver"), d.numero("activa") ?: 0.0, d.numero("vuelve") ?: 0.0, d - DE_DESTINO)
fun leerCue(q: Datos) = Cue(q.texto("id") ?: nuevoId(), q.texto("nombre") ?: "", q.texto("desfase") ?: "00:00:00:00", q.si("activo", true), q.objetos("targets").map(::leerDestino), q - DE_CUE)
fun leerCancion(c: Datos) = Cancion(c.texto("id") ?: nuevoId(), c.texto("nombre") ?: "", c.texto("color") ?: "#5FD38A", c.texto("inicio") ?: "00:00:00:00", c.texto("duracion"), c.si("activa", true), c.objetos("cues").map(::leerCue), c - DE_CANCION)
fun leerEscena(e: Datos) = Escena(e.texto("id") ?: nuevoId(), e.texto("nombre") ?: "Escena", e.objetos("canciones").map(::leerCancion), e.objeto("deck")?.texto("name"), e - DE_ESCENA)
fun leerConexion(c: Datos) = Conexion(c.texto("api") ?: "", c.texto("nombre") ?: "", c.entero("canal") ?: 1)

fun Destino.datos(): Datos = extra + mapOf("kind" to kind, "accion" to accion, "name" to name, "parent" to parent, "id" to id, "ruta" to ruta, "control" to control, "numero" to numero, "texto" to texto,
    "muestra" to muestra, "segundos" to segundos, "volver" to volver, "activa" to activa, "vuelve" to vuelve)
fun Cue.datos(): Datos = extra + mapOf("id" to id, "nombre" to nombre, "desfase" to desfase, "activo" to activo, "targets" to targets.map { it.datos() })
fun Cancion.datos(): Datos = extra + mapOf("id" to id, "nombre" to nombre, "color" to color, "inicio" to inicio, "duracion" to duracion, "activa" to activa, "cues" to cues.map { it.datos() })
fun Escena.datos(): Datos = extra + mapOf("id" to id, "nombre" to nombre, "canciones" to canciones.map { it.datos() })
fun Conexion.datos(): Datos = mapOf("api" to api, "nombre" to nombre, "canal" to canal)

/** Lee un show exportado desde CueLine en el computador. */
fun leerArchivo(texto: String): Orden.Importar {
    @Suppress("UNCHECKED_CAST")
    val o = try { Json.leer(texto.removePrefix("\uFEFF")) as? Datos } catch (_: Falla) { null } ?: throw Falla("No se pudo leer el archivo. Usa un show exportado desde CueLine (.json).")
    if ("canciones" !in o) throw Falla("Ese archivo no es un show de CueLine 0.2 o posterior.")
    val actual = o.texto("escenaActual")
    return Orden.Importar(o.objetos("canciones").map(::leerCancion), o.objetos("escenas").map(::leerEscena).filter { it.id != actual })
}
