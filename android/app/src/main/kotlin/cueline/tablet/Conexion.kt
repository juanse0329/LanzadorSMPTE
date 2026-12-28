package cueline.tablet

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.wifi.WifiManager
import android.os.Build
import android.provider.Settings
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.platform.LocalContext
import cueline.nucleo.Memoria
import cueline.nucleo.Red

val LocalRed = staticCompositionLocalOf<Red> { error("sin red") }

/** Une la conexión con lo que es propio de Android: qué red usar, cómo se llama la tablet y dónde se guardan las claves. */
fun redDeAndroid(ctx: Context, diario: Diario): Red {
    val app = ctx.applicationContext
    val guardado = app.getSharedPreferences("red", Context.MODE_PRIVATE)
    val memoria = object : Memoria {
        override fun leer(que: String): String? = guardado.getString(que, null)
        override fun guardar(que: String, valor: String?) { guardado.edit().putString(que, valor).commit() }
    }
    val cm = app.getSystemService(ConnectivityManager::class.java)
    // si el wifi no tiene internet, Android puede mandar todo por los datos móviles y no se encontraría el computador
    @Suppress("DEPRECATION")
    fun local(): Network? = cm.allNetworks.firstOrNull { n -> cm.getNetworkCapabilities(n)?.let { it.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) || it.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) } == true }
    val nombre = (if (Build.VERSION.SDK_INT >= 25) Settings.Global.getString(app.contentResolver, Settings.Global.DEVICE_NAME) else null)?.takeIf { it.isNotBlank() } ?: Build.MODEL
    return Red(memoria, nombre, diario::anotar, { s -> local()?.bindSocket(s) }, { s -> local()?.bindSocket(s) })
}

/** Mientras hay un computador conectado, el wifi no se duerme para ahorrar batería: atrasaría la hora y las órdenes. */
@Composable
fun WifiDespierto() {
    val ctx = LocalContext.current
    DisposableEffect(Unit) {
        val w = ctx.applicationContext.getSystemService(WifiManager::class.java)
        @Suppress("DEPRECATION")
        val l = w?.createWifiLock(if (Build.VERSION.SDK_INT >= 29) WifiManager.WIFI_MODE_FULL_LOW_LATENCY else WifiManager.WIFI_MODE_FULL_HIGH_PERF, "CueLine")
        l?.setReferenceCounted(false); l?.acquire()
        onDispose { l?.release() }
    }
}
