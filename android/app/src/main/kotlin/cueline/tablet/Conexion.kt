package cueline.tablet

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.wifi.WifiManager
import android.os.Build
import android.provider.Settings
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.platform.LocalContext
import cueline.nucleo.Memoria
import cueline.nucleo.Camino
import cueline.nucleo.Red
import cueline.nucleo.Via
import java.io.IOException
import java.net.Inet4Address
import java.net.InetSocketAddress
import java.net.NetworkInterface

val LocalRed = staticCompositionLocalOf<Red> { error("sin red") }

private val ANCLAJE = Regex("(rndis|ncm|usb)\\d+")

/** Une la conexión con lo que es propio de Android: qué red usar, cómo se llama la tablet y dónde se guardan las claves. */
fun redDeAndroid(ctx: Context, diario: Diario): Red {
    val app = ctx.applicationContext
    val guardado = app.getSharedPreferences("red", Context.MODE_PRIVATE)
    val memoria = object : Memoria {
        override fun leer(que: String): String? = guardado.getString(que, null)
        override fun guardar(que: String, valor: String?) { guardado.edit().putString(que, valor).commit() }
    }
    val cm = app.getSystemService(ConnectivityManager::class.java)
    /**
     * Las redes de Android se usan atándose a ellas: si el wifi no tiene internet, mandaría todo por los datos móviles.
     * El anclaje USB no es una red de Android sino algo que la tablet reparte: se reconoce por el nombre y no se ata, porque
     * atarse a cualquier red, como el wifi, impide llegar al cable. Por eso basta con salir desde su dirección.
     */
    fun vias(): List<Via> {
        @Suppress("DEPRECATION")
        val redes = cm.allNetworks.mapNotNull { n ->
            val c = cm.getNetworkCapabilities(n) ?: return@mapNotNull null
            val p = cm.getLinkProperties(n) ?: return@mapNotNull null
            val camino = if (c.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)) Camino.Cable else if (c.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)) Camino.Wifi else return@mapNotNull null
            if (c.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) return@mapNotNull null
            Via(camino, p.linkAddresses.map { it.address to it.prefixLength }, n::bindSocket, n::bindSocket)
        }
        val usb = try { NetworkInterface.getNetworkInterfaces()?.toList().orEmpty().filter { it.isUp && ANCLAJE.matches(it.name) } } catch (_: IOException) { emptyList() }.mapNotNull { i ->
            val a = i.interfaceAddresses.firstOrNull { it.address is Inet4Address } ?: return@mapNotNull null
            Via(Camino.Usb, listOf(a.address to a.networkPrefixLength.toInt()), { s -> s.bind(InetSocketAddress(a.address, 0)) }, { s -> s.bind(InetSocketAddress(a.address, 0)) })
        }
        return usb + redes
    }
    val nombre = (if (Build.VERSION.SDK_INT >= 25) Settings.Global.getString(app.contentResolver, Settings.Global.DEVICE_NAME) else null)?.takeIf { it.isNotBlank() } ?: Build.MODEL
    return Red(memoria, nombre, diario::anotar, ::vias)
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
