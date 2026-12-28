using System.Windows;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

/// <summary>
/// Para usar el simulador sin elegirlo antes como entrada: se escucha solo mientras suena y, al cortarlo,
/// vuelve la tarjeta que estaba en uso. La tarjeta guardada nunca cambia.
/// </summary>
public static class Simulacion
{
    private static bool _prestada;
    /// <summary>El simulador ocupa por un rato el lugar de la tarjeta.</summary>
    public static bool Prestada => _prestada;

    /// <summary>La persona eligió otra tarjeta a mano: ya no hay nada que devolver.</summary>
    public static void Olvidar() => _prestada = false;

    public static bool Reproducir(Window? ventana, Control c, ServicioAudio audio, Tc desde, double fps, bool confirmado = false)
    {
        // con una tarjeta ASIO y la salida a otro lado (VB-CABLE, para Arena), CueLine también debe oír el simulador
        bool ajena = c.Show.Entrada?.Api == ServicioAudio.Asio && c.Show.Salida?.Api == ServicioAudio.Windows;
        if (!_prestada && (c.Show.Salida is null || ajena) && c.Show.Entrada?.Api != ServicioAudio.Interno)
        {
            if (!confirmado && !c.Monitor.Estado().SinSenal && AvisoVentana.Preguntar(ventana, "¿Dejar de escuchar la tarjeta?",
                "Está llegando SMPTE por la tarjeta. Mientras suene el simulador no se escucha. Al cortarlo, vuelve sola.", true, "Cancelar", "Usar el simulador") != "Usar el simulador") return false;
            _prestada = true;
            audio.Elegir(new Conexion(ServicioAudio.Interno, ServicioAudio.Emulador.Nombre, 1), c.Show.Salida);
            c.Anotar(Nivel.Info, "El simulador reemplaza a la tarjeta mientras suena");
        }
        audio.Reproducir(desde, fps);
        return true;
    }

    public static void Cortar(Control c, ServicioAudio audio)
    {
        audio.Cortar();
        if (!_prestada) return;
        _prestada = false;
        audio.Elegir(c.Show.Entrada, c.Show.Salida);
        c.Anotar(Nivel.Info, c.Show.Entrada is { } e ? $"Vuelve la tarjeta que estaba en uso: {e.Nombre}" : "Simulador cortado. No hay una tarjeta elegida");
    }
}
