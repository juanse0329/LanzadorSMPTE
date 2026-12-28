using System.Windows.Threading;
using LanzadorSmpte.Nucleo;

namespace LanzadorSmpte;

/// <summary>Lo que una tablet pide sobre las tarjetas, hecho igual que desde la ventana y en su mismo hilo.</summary>
public sealed class TarjetasDeLaApp(Control c, ServicioAudio audio, Dispatcher ventana) : ITarjetas
{
    private static Conexion[] Lista(Dispositivo[] x) => Array.ConvertAll(x, d => new Conexion(d.Api, d.Nombre, 1));
    public Conexion[] Entradas => Lista(audio.Entradas);
    public Conexion[] Salidas => Lista(audio.Salidas);
    public string EstadoEntrada => audio.EstadoEntrada;
    public string EstadoSalida => audio.EstadoSalida;
    public long Huecos => audio.Huecos;
    public void Buscar() => audio.Buscar();
    public void ReiniciarHuecos() => audio.ReiniciarHuecos();

    // si la ventana no contesta en 3 segundos la orden se descarta: no queda guardada para después
    private void Hacer(Action f) => ventana.Invoke(f, DispatcherPriority.Normal, CancellationToken.None, TimeSpan.FromSeconds(3));

    public void UsarEntrada(Conexion x) => Hacer(() =>
    {
        if (c.Simulador.Encendido) audio.Cortar();
        Simulacion.Olvidar();
        c.Cambiar(h => h with { Entrada = x });
        audio.Elegir(c.Show.Entrada, c.Show.Salida);
    });

    public void UsarSalida(Conexion? x) => Hacer(() =>
    {
        Simulacion.Olvidar();
        c.Cambiar(h => h with { Salida = x });
        audio.Elegir(c.Show.Entrada, c.Show.Salida);
    });

    public void Reproducir(Tc desde, double fps) => Hacer(() => Simulacion.Reproducir(null, c, audio, desde, fps, confirmado: true));
    public void Cortar() => Hacer(() => Simulacion.Cortar(c, audio));
}
