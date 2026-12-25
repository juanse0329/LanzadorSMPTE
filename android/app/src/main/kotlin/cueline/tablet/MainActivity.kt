package cueline.tablet

import android.os.Build
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.blur
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.unit.dp
import cueline.nucleo.Demo
import cueline.nucleo.Equipo
import cueline.nucleo.ServidorDemo

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val oscuro = SystemBarStyle.dark(android.graphics.Color.TRANSPARENT)
        enableEdgeToEdge(oscuro, oscuro)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        setContent { App() }
    }
}

@Composable
private fun App() {
    val capas = remember { Capas() }
    val ambito = rememberCoroutineScope()
    var servidor by remember { mutableStateOf<ServidorDemo?>(null) }
    var intro by remember { mutableStateOf(true) }
    fun entrar(e: Equipo?) { servidor?.cerrar(); servidor = e?.let { ServidorDemo(it, ambito, show = Demo.show()) } }

    CompositionLocalProvider(LocalCapas provides capas, LocalAmbiente provides remember { Ambiente() }) {
        Box(Modifier.fillMaxSize().background(Color.Black)) {
            val tapado = capas.pila.isNotEmpty()
            Box(Modifier.fillMaxSize().then(if (tapado && Build.VERSION.SDK_INT >= 31) Modifier.blur(14.dp) else Modifier)) {
                Escena {
                    when (val s = servidor) {
                        null -> Buscar(::entrar)
                        else -> key(s) { Panel(s, remember(s) { Sesion(s, ambito, capas) }, alSalir = { entrar(null) }, alReiniciar = { entrar(s.equipo) }) }
                    }
                }
            }
            capas.pila.forEach { c ->
                key(c) {
                    Box(Modifier.fillMaxSize().background(Color(0x8C050908)).pointerInput(Unit) { detectTapGestures { } }.safeDrawingPadding().imePadding().padding(16.dp), Alignment.Center) {
                        Column(Modifier.widthIn(max = c.ancho).fillMaxWidth().then(if (c.llena) Modifier.fillMaxSize() else Modifier).vidrio(velo = .07f).padding(24.dp)) { c.contenido(this) }
                    }
                }
            }
            if (tapado) BackHandler { capas.cerrar() }
            if (intro) Intro { intro = false }
        }
    }
}
