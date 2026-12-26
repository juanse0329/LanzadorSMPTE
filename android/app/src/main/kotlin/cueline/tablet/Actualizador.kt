package cueline.tablet

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.SystemClock
import android.provider.Settings
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.core.content.FileProvider
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.FileNotFoundException
import java.io.IOException
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

class VersionNueva(val nombre: String, val codigo: Int, val bytes: Long, val huella: String)

/**
 * Busca versiones nuevas en GitHub, sola al abrir y cada seis horas. Es lo único de la demo que usa internet.
 * Nunca descarga ni instala sin que se lo pidan; al final, Android siempre pregunta.
 */
class Actualizador(ctx: Context, private val ambito: CoroutineScope) {
    private val app = ctx.applicationContext
    var estado by mutableStateOf("")
        private set
    var nueva by mutableStateOf<VersionNueva?>(null)
        private set
    var ocupado by mutableStateOf(false)
        private set
    private var bajada: File? = null

    suspend fun vigilar() { while (true) { buscarAhora(false); delay(6 * 3_600_000L) } }
    fun buscar() { ambito.launch { buscarAhora(true) } }

    private suspend fun buscarAhora(pedida: Boolean) {
        if (ocupado) return
        ocupado = true
        if (pedida) estado = "Buscando…"
        try {
            val o = JSONObject(withContext(Dispatchers.IO) { abrir("tablet.json").use { it.readBytes().decodeToString() } })
            val v = VersionNueva(o.getString("version"), o.getInt("codigo"), o.getLong("bytes"), o.getString("sha256"))
            nueva = v.takeIf { it.codigo > BuildConfig.VERSION_CODE }
            estado = if (nueva != null) "Hay una versión nueva: ${v.nombre}" else "Tienes la última versión"
        } catch (_: FileNotFoundException) { if (pedida) estado = "Todavía no hay versiones publicadas" }
        catch (_: IOException) { if (pedida) estado = "No se pudo buscar. Revisa que la tablet tenga internet." }
        catch (_: JSONException) { if (pedida) estado = "No se pudo leer la versión publicada. Prueba más tarde." }
        finally { ocupado = false }
    }

    /** Descarga, comprueba que llegó completa y se la entrega al instalador de Android. */
    fun actualizar() {
        val v = nueva ?: return
        if (ocupado) return
        // la primera vez Android pide permitir que CueLine instale; al volver se toca Actualizar otra vez
        if (!app.packageManager.canRequestPackageInstalls()) {
            estado = "Permite que CueLine instale aplicaciones, vuelve aquí y toca Actualizar otra vez."
            app.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${app.packageName}")).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            return
        }
        ocupado = true
        ambito.launch {
            try {
                val f = bajada?.takeIf { it.name == "CueLine-${v.codigo}.apk" && it.exists() } ?: withContext(Dispatchers.IO) { bajar(v) }.also { bajada = it }
                estado = "Lista para instalar: ${v.nombre}"
                val uri = FileProvider.getUriForFile(app, "${app.packageName}.archivos", f)
                app.startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(uri, "application/vnd.android.package-archive").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK))
            } catch (_: IOException) { estado = "No se pudo descargar. Revisa el internet y prueba de nuevo." }
            finally { ocupado = false }
        }
    }

    private suspend fun bajar(v: VersionNueva): File {
        val carpeta = File(app.cacheDir, "actualizar").apply { deleteRecursively(); mkdirs() }
        val f = File(carpeta, "CueLine-${v.codigo}.apk")
        val suma = MessageDigest.getInstance("SHA-256")
        abrir(ARCHIVO).use { de -> f.outputStream().use { a ->
            val b = ByteArray(1 shl 16); var van = 0L; var aviso = 0L
            while (true) {
                val n = de.read(b); if (n < 0) break
                a.write(b, 0, n); suma.update(b, 0, n); van += n
                val t = SystemClock.elapsedRealtime()
                if (v.bytes > 0 && t - aviso > 150) { aviso = t; withContext(Dispatchers.Main) { estado = "Descargando: ${(van * 100 / v.bytes).coerceAtMost(100)} %" } }
            }
        } }
        if (suma.digest().joinToString("") { "%02x".format(it) } != v.huella.lowercase()) { f.delete(); throw IOException("incompleta") }
        return f
    }

    private fun abrir(nombre: String): InputStream {
        val c = URL("$base/$nombre").openConnection().apply { connectTimeout = 10_000; readTimeout = 20_000; useCaches = false }
        if (c is HttpURLConnection && c.responseCode != 200) { val r = c.responseCode; c.disconnect(); throw if (r == 404) FileNotFoundException() else IOException("$r") }
        return c.getInputStream()
    }

    companion object {
        private const val ARCHIVO = "CueLine-tablet-demo.apk"
        /** Las pruebas la cambian por una carpeta de la tablet. */
        var base = "https://github.com/juanse0329/LanzadorSMPTE/releases/download/tablet"
    }
}

val LocalActualizador = staticCompositionLocalOf<Actualizador> { error("sin actualizador") }

/** Lo que dice el actualizador y sus botones. Se usa en la lista de servidores y en la ventana del menú. */
@Composable
fun Actualizaciones(a: Actualizador = LocalActualizador.current) {
    if (a.estado != "") { Texto(a.estado, 15, if (a.nueva != null) FontWeight.SemiBold else FontWeight.Medium, if (a.nueva != null) Tono.verdeClaro else Tono.suave, lineas = 3); Espacio(12.dp) }
    Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(10.dp)) {
        Boton("Buscar actualizaciones", Modifier.weight(1f), activo = !a.ocupado) { a.buscar() }
        if (a.nueva != null) Boton("Actualizar", Modifier.weight(1f), Estilo.Lleno, !a.ocupado) { a.actualizar() }
    }
}
