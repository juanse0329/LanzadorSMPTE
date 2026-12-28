package cueline.nucleo

/** Datos inventados del modo demo. */
object Demo {
    /** El modo demo se ve como un servidor más. En la versión final será el único inventado. */
    val demo = Equipo("Demo", "", 0, "", true)
    val equipos = listOf(
        Equipo("PC-VIDEO", "192.168.1.20", 5210, "1.0 (demo)", true),
        Equipo("PC-RESPALDO", "192.168.1.21", 5210, "1.0 (demo)", true),
        demo,
    )
    const val PIN = "1234"
    val soundgrid = Conexion("ASIO", "SoundGrid (demo)", 1)
    val simulador = Conexion("SIM", "Simulador SMPTE (sin tarjeta)", 1)
    val interna = Conexion("SIM", "Solo dentro de la app", 1)
    val entradas = listOf(soundgrid, Conexion("Windows", "CABLE Output (demo)", 1), simulador)
    val salidas = listOf(interna, soundgrid, Conexion("Windows", "CABLE Input (demo)", 1))

    val elementos: List<Elemento> = buildList {
        listOf("Olas azules" to "Fondos", "Luces rojas" to "Luces", "Partículas" to "Fondos", "Ciudad de noche" to "Fondos", "Humo lento" to "Texturas", "Destello blanco" to "Luces")
            .forEachIndexed { i, (n, capa) -> add(Elemento("clip", 1001L + i, n, "Capa $capa, columna ${i + 1}")) }
        listOf("Intro", "Coro", "Final").forEachIndexed { i, n -> add(Elemento("column", 11L + i, n, "Columna ${i + 1}")) }
        listOf("Entrada", "Coro").forEachIndexed { i, n -> add(Elemento("group", 50L + i, n, "Grupo Pantallas, columna ${i + 1}", "Pantallas")) }
        listOf("Fondos", "Luces", "Texturas").forEachIndexed { i, n -> add(Elemento("layer", 101L + i, n, "Capa ${i + 1}")) }
        listOf("Pantallas", "Piso").forEachIndexed { i, n -> add(Elemento("layergroup", 201L + i, n, "Grupo ${i + 1}")) }
        listOf("Show", "Ensayo").forEachIndexed { i, n -> add(Elemento("deck", 301L + i, n, "Deck ${i + 1}")) }
        add(Elemento("composition", 1L, "Composición", "Todo Arena"))
    }

    fun parametros(e: Elemento): List<Parametro> = when (e.kind) {
        "clip", "layer", "layergroup" -> listOf(
            Parametro("video/opacity", "Imagen", "Opacidad", "rango", 1.0),
            Parametro("video/effects[Transform#1]/params/Scale", "Transform", "Scale", "rango", 1.0, 0.0, 10.0),
            Parametro("video/effects[Transform#1]/params/Rotation Z", "Transform", "Rotation Z", "rango", 0.0, -180.0, 180.0, 1.0, "°"),
            Parametro("video/effects[Blur#1]/bypassed", "FX: Blur", "Bypass", "si", 1.0),
            Parametro("video/effects[Blur#1]/params/Blurriness", "FX: Blur", "Blurriness", "rango", 0.0),
        )
        "composition" -> listOf(Parametro("master", "General", "Master", "rango", 1.0), Parametro("speed", "General", "Velocidad", "rango", 1.0))
        else -> emptyList()
    }

    private fun video(i: Int, accion: String = "lanzar", volver: Boolean = false) = elementos[i].let { Destino("clip", accion, it.name, id = it.id, volver = volver) }
    private fun poner(i: Int, ruta: String, control: String, n: Double, muestra: String, seg: Double, volver: Boolean) =
        video(i, "poner", volver).copy(ruta = ruta, control = control, numero = n, muestra = muestra, segundos = seg)

    fun show(): Show {
        val canciones = listOf(
            Cancion("a", "Canción demo 1", "#4DB6E5", "01:00:00:00", "00:01:20:00", cues = listOf(
                Cue("a1", "Entrada", "00:00:00:00", targets = listOf(video(0, volver = true), Destino("group", "lanzar", "Entrada", "Pantallas", 50))),
                Cue("a2", "Verso", "00:00:10:00", targets = listOf(poner(0, "video/opacity", "Imagen, Opacidad", 0.6, "60 %", 4.0, true))),
                Cue("a3", "Coro", "00:00:25:00", targets = listOf(video(1), poner(1, "video/effects[Transform#1]/params/Scale", "Transform, Scale", 1.5, "150 %", 2.0, true))),
                Cue("a4", "Final", "00:01:05:15", targets = listOf(Destino("column", "lanzar", "Final", id = 13))),
            )),
            Cancion("b", "Canción demo 2", "#F472B6", "01:02:00:00", cues = listOf(
                Cue("b1", "Entrada", targets = listOf(video(3))),
                Cue("b2", "Puente", "00:00:20:00", activo = false, targets = listOf(video(4))),
                Cue("b3", "Destello", "00:00:35:00", targets = listOf(video(5).copy(activa = 3.0), Destino("app", "esperar", "Esperar", segundos = 2.0), Destino("layer", "limpiar", "Luces", id = 102))),
            )),
            Cancion("c", "Canción demo 3", "#F2B84B", "02:00:00:00", cues = listOf(
                Cue("c1", "Entrada lenta", targets = listOf(video(2), poner(2, "video/opacity", "Imagen, Opacidad", 0.2, "20 %", 4.0, false))),
                Cue("c2", "", "00:01:00:00", targets = listOf(Destino("clip", "lanzar", "Video que ya no existe", id = 9))),
            )),
        )
        return Show(entrada = soundgrid, salida = interna, canciones = canciones, escenaActual = "e1",
            escenas = listOf(Escena("e1", "Show demo", canciones), Escena("e2", "Otro show")))
    }
}
