package cueline.tablet

import cueline.nucleo.Equipo
import android.content.ClipData
import android.content.Context
import android.content.Intent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.core.content.FileProvider
import cueline.nucleo.Nota
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException
import java.time.LocalDate
import java.util.concurrent.Executors

/** Guarda el registro completo, un archivo por día y por computador. */
class Diario(ctx: Context) {
    private val raiz = ctx.filesDir
    private val hilo = Executors.newSingleThreadExecutor()

    fun anotar(e: Equipo, n: Nota) {
        val carpeta = carpeta(raiz, e)
        val dia = LocalDate.now()
        hilo.execute { try { carpeta.mkdirs(); File(carpeta, "registro-$dia.txt").appendText("${n.hora} ${n.nivel.name.padEnd(6)} ${n.texto}\n") } catch (_: IOException) { } }
    }

    companion object {
        private fun carpeta(raiz: File, e: Equipo) = File(raiz, if (e.id == "") "registro" else "registro-red/${e.id.filter(Char::isLetterOrDigit)}")
        fun dias(ctx: Context, e: Equipo): List<File> = carpeta(ctx.filesDir, e).listFiles { f -> f.name.endsWith(".txt") }?.sortedBy { it.name } ?: emptyList()
        fun texto(archivos: List<File>, equipo: String) = "CueLine para tablet, ${BuildConfig.VERSION_NAME}. Equipo: $equipo\n" + archivos.joinToString("") { "\n${it.name.removePrefix("registro-").removeSuffix(".txt")}\n${it.readText()}" }
    }
}

@Composable
fun BotonExportar(de: Equipo) {
    val equipo = de.nombre
    val capas = LocalCapas.current
    val ctx = LocalContext.current
    val ambito = rememberCoroutineScope()
    var elegidos by remember { mutableStateOf(emptyList<File>()) }
    fun intentar(f: suspend () -> Unit) { ambito.launch { try { f() } catch (_: IOException) { capas.decir("No se pudo exportar", "No se pudo escribir el archivo. Prueba en otra carpeta.") } } }
    val guardar = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("text/plain")) { uri ->
        if (uri != null) intentar {
            withContext(Dispatchers.IO) { (ctx.contentResolver.openOutputStream(uri, "wt") ?: throw IOException()).use { it.write(Diario.texto(elegidos, equipo).toByteArray()) } }
            capas.decir("Registro guardado", "Quedó en la carpeta que elegiste.")
        }
    }
    fun nombre(todo: Boolean) = if (todo) "CueLine registro completo.txt" else "CueLine registro ${LocalDate.now()}.txt"
    fun compartir(todo: Boolean) = intentar {
        val f = File(ctx.cacheDir, "exportar/${nombre(todo)}")
        withContext(Dispatchers.IO) { f.parentFile!!.mkdirs(); f.writeText(Diario.texto(elegidos, equipo)) }
        val uri = FileProvider.getUriForFile(ctx, "${ctx.packageName}.archivos", f)
        val envio = Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_STREAM, uri).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        envio.clipData = ClipData.newRawUri(f.name, uri)
        ctx.startActivity(Intent.createChooser(envio, "Compartir registro"))
    }
    Boton("Exportar registro", Modifier.fillMaxWidth()) {
        val dias = Diario.dias(ctx, de)
        val hoy = dias.takeLast(1)
        capas.elegir("Exportar registro", listOf(
            Opcion("Guardar el de hoy", "Eliges la carpeta") { elegidos = hoy; guardar.launch(nombre(false)) },
            Opcion("Compartir el de hoy", "WhatsApp, correo, Drive…") { elegidos = hoy; compartir(false) },
        ) + if (dias.size < 2) emptyList() else listOf(
            Opcion("Guardar todos los días", "${dias.size} días en un solo archivo") { elegidos = dias; guardar.launch(nombre(true)) },
            Opcion("Compartir todos los días") { elegidos = dias; compartir(true) },
        ))
    }
}
