using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

/// <summary>El emulador de SMPTE. Se usa en la app y en la vista acoplada.</summary>
public partial class PanelSimulador : UserControl
{
    private Control _c = null!;
    private ServicioAudio _audio = null!;
    private Conexion? _vista;
    private bool _pintando;

    public PanelSimulador() => InitializeComponent();

    public void Iniciar(Control c, ServicioAudio audio)
    {
        (_c, _audio) = (c, audio);
        Elegir();
        Action al = () => Dispatcher.BeginInvoke(() => PanelEntrada.Llenar(Salidas, Lista(), _c.Show.Salida, false));
        _audio.ListaCambio += al;
        if (Window.GetWindow(this) is { } w) w.Closed += (_, _) => _audio.ListaCambio -= al;
        Pintar();
    }

    private IEnumerable<Dispositivo> Lista() => [new Dispositivo(ServicioAudio.Interno, "Solo dentro de la app"), .. _audio.Salidas];

    private void Elegir()
    {
        _vista = _c.Show.Salida;
        PanelEntrada.Llenar(Salidas, Lista(), _vista, true);
        if (_vista is { } o) CanalSalida.Text = $"{o.Canal}";
    }

    public void Pintar()
    {
        if (!Equals(_vista, _c.Show.Salida)) Elegir();
        bool sim = _c.Simulador.Encendido;
        EstadoSalida.Text = (sim ? "Reproduciendo. " : "") + _audio.EstadoSalida;
        EstadoSalida.Foreground = (Brush)FindResource(sim ? "Aviso" : "Texto");
        _pintando = true;
        if (!Volumen.IsMouseCaptureWithin && Math.Abs(Volumen.Value - _c.Simulador.Db) > 0.3) Volumen.Value = Math.Round(_c.Simulador.Db);
        Silencio.IsChecked = _c.Simulador.Silencio;
        _pintando = false;
        TextoVolumen.Text = $"Volumen de salida: {Volumen.Value:0} dB";
    }

    private void AlUsarSalida(object s, RoutedEventArgs e) => MainWindow.Intentar(FallaSimulador, () =>
    {
        if (Salidas.SelectedItem is not Dispositivo d) return;
        var x = d.Api == ServicioAudio.Interno ? null : new Conexion(d.Api, d.Nombre, MainWindow.Entero(CanalSalida, "Canal", 1, 512));
        Simulacion.Olvidar();
        _c.Cambiar(h => h with { Salida = x });
        _audio.Elegir(_c.Show.Entrada, _c.Show.Salida);
    });

    private void AlSilenciar(object s, RoutedEventArgs e) => _c.Simulador.Silencio = Silencio.IsChecked == true;
    private void AlVolumen(object s, RoutedPropertyChangedEventArgs<double> e) { if (_c is not null && !_pintando) _c.Simulador.Db = Volumen.Value; }

    private void AlReproducir(object s, RoutedEventArgs e) => MainWindow.Intentar(FallaSimulador, () =>
    {
        double fps = double.Parse(((string)((ComboBoxItem)Cuadros.SelectedItem).Content).Replace(',', '.'), CultureInfo.InvariantCulture);
        var tc = Tc.Parse(Desde.Text);
        if (tc.F >= fps) throw new FormatException("Ese cuadro no existe a esos cuadros por segundo.");
        Simulacion.Reproducir(Window.GetWindow(this), _c, _audio, tc, fps);
    });

    private void AlCortar(object s, RoutedEventArgs e) => Simulacion.Cortar(_c, _audio);
}
