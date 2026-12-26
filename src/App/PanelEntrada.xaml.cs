using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

/// <summary>Elegir la tarjeta que recibe el SMPTE y ver su estabilidad. Se usa en la app y en la vista acoplada.</summary>
public partial class PanelEntrada : UserControl
{
    private Control _c = null!;
    private ServicioAudio _audio = null!;
    private Conexion? _vista;

    public PanelEntrada() => InitializeComponent();

    public void Iniciar(Control c, ServicioAudio audio)
    {
        (_c, _audio) = (c, audio);
        Elegir();
        Action al = () => Dispatcher.BeginInvoke(() => Llenar(Entradas, _audio.Entradas, _c.Show.Entrada, false));
        _audio.ListaCambio += al;
        if (Window.GetWindow(this) is { } w) w.Closed += (_, _) => _audio.ListaCambio -= al;
    }

    private void Elegir()
    {
        _vista = _c.Show.Entrada;
        Llenar(Entradas, _audio.Entradas, _vista, true);
        if (_vista is { } e) CanalEntrada.Text = $"{e.Canal}";
        Anterior.IsChecked = _c.Show.TodosLosCanales;
    }

    internal static void Llenar(ComboBox caja, IEnumerable<Dispositivo> lista, Conexion? guardada, bool forzar)
    {
        var antes = (forzar ? null : caja.SelectedItem as Dispositivo) ?? (guardada is null ? null : new Dispositivo(guardada.Api, guardada.Nombre));
        var todos = lista.ToList();
        if (antes is not null && !todos.Contains(antes)) todos.Add(antes);     // elegida, aunque hoy no esté conectada
        caja.ItemsSource = todos;
        caja.SelectedItem = antes ?? todos.FirstOrDefault();
    }

    public void Pintar(EstadoSmpte e)
    {
        if (!Equals(_vista, _c.Show.Entrada)) Elegir();      // la cambiaron desde la otra ventana
        EstadoEntrada.Text = _audio.EstadoEntrada;
        NivelEntrada.Value = Math.Clamp(60 + 20 * Math.Log10(Math.Max(e.Nivel, 1e-5)), 0, 60);
        Estabilidad.Inlines.Clear();
        void Dato(string que, string valor, bool mal)
        {
            if (Estabilidad.Inlines.Count > 0) Estabilidad.Inlines.Add(new System.Windows.Documents.LineBreak());
            Estabilidad.Inlines.Add(new System.Windows.Documents.Run(que + " ") { Foreground = (Brush)FindResource(mal ? "Aviso" : "Suave") });
            Estabilidad.Inlines.Add(new System.Windows.Documents.Run(valor) { Foreground = (Brush)FindResource(mal ? "Aviso" : "Texto"), FontFamily = (FontFamily)FindResource("Numeros") });
        }
        Dato("Midiendo hace", $"{e.Midiendo:hh\\:mm\\:ss}", false);
        Dato("Cortes de señal:", $"{e.Perdidas}", e.Perdidas > 0);
        Dato("Saltos de timecode:", $"{e.Saltos}", e.Saltos > 0);
        Dato("Audio que llegó tarde:", e.Tardes == 0 ? "0" : $"{e.Tardes}, el mayor de {e.MayorTardanza:0} ms", e.Tardes > 0);
        Dato("Cortes en la salida del simulador:", $"{_audio.Huecos}", _audio.Huecos > 0);
    }

    private void AlUsarEntrada(object s, RoutedEventArgs e) => MainWindow.Intentar(FallaEntrada, () =>
    {
        if (Entradas.SelectedItem is not Dispositivo d) return;
        var x = new Conexion(d.Api, d.Nombre, MainWindow.Entero(CanalEntrada, "Canal", 1, 512));
        Simulacion.Olvidar();
        _c.Cambiar(h => h with { Entrada = x, TodosLosCanales = Anterior.IsChecked == true });
        _audio.Elegir(_c.Show.Entrada, _c.Show.Salida);
    });

    private void AlBuscar(object s, RoutedEventArgs e) => _audio.Buscar();
    private void AlContar(object s, RoutedEventArgs e) { _c.Monitor.ReiniciarConteo(); _audio.ReiniciarHuecos(); }
}
