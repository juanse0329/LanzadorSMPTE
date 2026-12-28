package cueline.tablet

import cueline.nucleo.Cancion
import cueline.nucleo.Cue
import cueline.nucleo.Destino
import cueline.nucleo.Escena
import cueline.nucleo.Falla
import cueline.nucleo.Orden
import cueline.nucleo.nuevoId
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/** Lee un show exportado desde CueLine en el computador. */
object Archivo {
    private fun <T> JSONArray?.cada(f: (JSONObject) -> T): List<T> = if (this == null) emptyList() else (0 until length()).map { f(getJSONObject(it)) }
    private fun JSONObject.texto(k: String): String? = if (isNull(k)) null else optString(k)
    private fun JSONObject.numero(k: String): Double? = if (isNull(k)) null else optDouble(k).takeIf { !it.isNaN() }

    fun leer(texto: String): Orden.Importar {
        try {
            val o = JSONObject(texto)
            if (!o.has("canciones")) throw Falla("Ese archivo no es un show de CueLine 0.2 o posterior.")
            val actual = o.texto("escenaActual")
            return Orden.Importar(o.optJSONArray("canciones").cada(::cancion), o.optJSONArray("escenas").cada { e ->
                Escena(e.texto("id") ?: nuevoId(), e.texto("nombre") ?: "Escena", e.optJSONArray("canciones").cada(::cancion), e.optJSONObject("deck")?.texto("name"))
            }.filter { it.id != actual })
        } catch (_: JSONException) { throw Falla("No se pudo leer el archivo. Usa un show exportado desde CueLine (.json).") }
    }

    private fun cancion(c: JSONObject) = Cancion(c.texto("id") ?: nuevoId(), c.texto("nombre") ?: "", c.texto("color") ?: "#5FD38A", c.texto("inicio") ?: "00:00:00:00", c.texto("duracion"), c.optBoolean("activa", true), c.optJSONArray("cues").cada(::cue))
    private fun cue(q: JSONObject) = Cue(q.texto("id") ?: nuevoId(), q.texto("nombre") ?: "", q.texto("desfase") ?: "00:00:00:00", q.optBoolean("activo", true), q.optJSONArray("targets").cada(::destino))
    private fun destino(d: JSONObject) = Destino(d.texto("kind") ?: "clip", d.texto("accion") ?: "lanzar", d.texto("name") ?: "", d.texto("parent") ?: "", if (d.isNull("id")) null else d.optLong("id"),
        d.texto("ruta"), d.texto("control"), d.numero("numero"), d.texto("texto"), d.texto("muestra"), d.numero("segundos") ?: 0.0, d.optBoolean("volver"), d.numero("activa") ?: 0.0, d.numero("vuelve") ?: 0.0)
}
