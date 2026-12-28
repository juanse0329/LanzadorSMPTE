package cueline.tablet

import cueline.nucleo.Servidor
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.draw.alpha
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.snapshotFlow
import androidx.compose.foundation.LocalOverscrollConfiguration
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.animation.core.tween
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.animateDpAsState
import android.os.Build
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.blur
import androidx.compose.ui.unit.dp
import cueline.nucleo.Demo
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

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun App() {
    val capas = remember { Capas() }
    val ambiente = remember { Ambiente() }
    val ambito = rememberCoroutineScope()
    val ctx = LocalContext.current
    val diario = remember { Diario(ctx) }
    val actualizador = remember { Actualizador(ctx, ambito) }
    LaunchedEffect(Unit) { actualizador.vigilar() }
    var servidor by remember { mutableStateOf<Servidor?>(null) }
    var intro by remember { mutableStateOf(true) }          // la animación sigue en pantalla
    var lista by remember { mutableStateOf(false) }         // ya terminó: aparece la app
    val red = remember { redDeAndroid(ctx, diario) }
    fun usar(s: Servidor?) { servidor?.cerrar(); servidor = s }
    fun demo() = usar(ServidorDemo(Demo.demo, ambito, show = Demo.show(), alAnotar = { diario.anotar(Demo.demo, it) }))
    val aparece by animateFloatAsState(if (lista) 1f else 0f, tween(600), label = "aparece")
    LaunchedEffect(Unit) { snapshotFlow { aparece }.collect { ambiente.onda = it } }

    // el estirón de Android deformaba el reflejo de los vidrios: aquí las listas rebotan sin deformarse
    CompositionLocalProvider(LocalCapas provides capas, LocalAmbiente provides ambiente, LocalActualizador provides actualizador, LocalRed provides red, LocalOverscrollConfiguration provides null) {
        Box(Modifier.fillMaxSize().background(Tono.fondo)) {
            val borroso by animateDpAsState(if (capas.hay) 14.dp else 0.dp, tween(220), label = "difuminado")
            Box(Modifier.fillMaxSize().then(if (borroso > 0.5.dp && Build.VERSION.SDK_INT >= 31) Modifier.blur(borroso) else Modifier)) {
                Escena {
                    if (lista) Box(Modifier.fillMaxSize().alpha(aparece)) {
                        when (val s = servidor) {
                            null -> Buscar(::demo, ::usar)
                            else -> key(s) { Panel(s, remember(s) { Sesion(s, ambito, capas) }, alSalir = { usar(null) }, alReiniciar = ::demo) }
                        }
                    }
                    if (intro) Intro({ lista = true }) { intro = false }
                }
            }
            capas.pila.forEach { c -> key(c) { Ventana(c, capas) } }
            if (capas.hay) BackHandler { capas.cerrar() }
        }
    }
}
