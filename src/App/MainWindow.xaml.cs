using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LanzadorSmpte.Nucleo;
using Microsoft.Win32;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

public sealed record Linea(string Texto, Brush Color);
public sealed record FilaCue(Cue Cue, string Inicio, string Hasta, string Nombre, Linea[] Detalles, Brush Fondo);

public partial class MainWindow : Window
{
    private readonly Control _c;
    private readonly ServicioAudio _audio;
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private int _notas = -1;
    private object? _huella;
    private bool _listo;

    private Brush B(string n) => (Brush)FindResource(n);

    public MainWindow(Control control, ServicioAudio audio)
    {
        (_c, _audio) = (control, audio);
        InitializeComponent();
        var s = _c.Show;
        (Ip.Text, Puerto.Text, Estable.Text, Maximo.Text) = (s.ArenaHost, $"{s.ArenaPuerto}", $"{s.EstableMs}", $"{s.MaximoMinutos}");
        Volumen.Value = s.SalidaDb;
        MostrarVolumen();
        if (s.Entrada is { } e) CanalEntrada.Text = $"{e.Canal}";
        if (s.Salida is { } o) CanalSalida.Text = $"{o.Canal}";
        LlenarTarjetas();
        _audio.ListaCambio += () => Dispatcher.BeginInvoke(LlenarTarjetas);
        _listo = true;
        _reloj.Tick += (_, _) => Pintar();
        _reloj.Start();
        Pintar();
    }

    // ---------- mostrar ----------
    private static string Duracion(double s) => s >= 60 ? $"{(int)s / 60} min {(int)s % 60:00} s" : $"{Math.Ceiling(s)} s";

    private void Pintar()
    {
        var e = _c.Monitor.Estado();
        bool sim = _c.Simulador.Encendido;
        Hora.Text = e.Hora?.ToString() ?? "--:--:--:--";
        Hora.Foreground = e.SinSenal ? B("Suave") : B("Texto");
        Senal.Text = (e.SinSenal ? "Sin señal SMPTE" : $"Señal estable, {e.Fps} fps") + (sim ? ". SIMULADOR ENCENDIDO" : "");
        Senal.Foreground = e.SinSenal || sim ? B("Aviso") : B("Bien");
        Ahora.Text = _c.Show.Cues.FirstOrDefault(c => c.Id == e.Actual)?.Name ?? "Fuera de los cues";
        Sigue.Text = e.Siguiente is { } n ? $"Sigue {n.Name} en {Duracion(e.Falta)}" : "";
        if (_c.UltimoLanzamiento is { } u)
        {
            Ultimo.Text = $"{(u.Bien ? "Último lanzamiento" : "Falló")}: {u.Cue}, {u.Hora:HH:mm:ss}";
            Ultimo.Foreground = u.Bien ? B("Suave") : B("Falla");
        }
        Armar.Content = e.Automatico ? "AUTOMÁTICO" : "BLOQUEADO";
        Armar.Tag = e.Automatico ? "Clic para bloquear" : "Clic para activar";
        Armar.Background = e.Automatico ? B("Bien") : B("Aviso");

        EstadoEntrada.Text = _audio.EstadoEntrada;
        NivelEntrada.Value = Math.Clamp(60 + 20 * Math.Log10(Math.Max(e.Nivel, 1e-5)), 0, 60);
        Estabilidad.Text = $"Midiendo hace {e.Midiendo:hh\\:mm\\:ss}\nCortes de señal: {e.Perdidas}\nSaltos de timecode: {e.Saltos}";
        Estabilidad.Foreground = e.Perdidas + e.Saltos > 0 ? B("Aviso") : B("Texto");
        EstadoSalida.Text = (sim ? "Reproduciendo. " : "") + _audio.EstadoSalida;
        EstadoSalida.Foreground = sim ? B("Aviso") : B("Texto");
        var comp = _c.Arena.Actual;
        EstadoArena.Text = _c.Arena.Estado + (_c.Arena.Conectado && comp is not null
            ? $"\nDeck {comp.Deck}: {comp.Elementos.Count(x => x.Kind == "clip")} videos, {comp.Elementos.Count(x => x.Kind == "column")} columnas" : "");
        EstadoArena.Foreground = _c.Arena.Conectado ? B("Bien") : B("Falla");

        if (_notas != _c.VersionNotas)
        {
            _notas = _c.VersionNotas;
            Registro.ItemsSource = _c.Notas().Select(x => new Linea($"{x.Hora:HH:mm:ss}  {x.Texto}", B(x.Nivel switch
                { Nivel.Bien => "Bien", Nivel.Aviso => "Aviso", Nivel.Error => "Falla", _ => "Suave" }))).ToArray();
        }
        var huella = (_c.Show, comp, _c.Arena.Conectado, e.Actual, e.Fps);
        if (!huella.Equals(_huella)) { _huella = huella; PintarCues(e.Actual, comp); }
    }

    public static string Tipo(string kind) => kind switch { "clip" => "Video", "column" => "Columna", _ => "Columna de grupo" };

    private void PintarCues(string? actual, Composicion? comp)
    {
        var cues = _c.Show.Cues.OrderBy(c => Tc.Parse(c.Start).Segundos(30)).ToArray();
        Vacio.Visibility = cues.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Lista.ItemsSource = cues.Select(c =>
        {
            int fin = (int)Math.Round(_c.Monitor.Con(m => m.FinDe(c.Id)));
            return new FilaCue(c, c.Start, $"hasta {fin / 3600:00}:{fin / 60 % 60:00}:{fin % 60:00}", c.Name,
                [.. c.Targets.Select(t =>
                {
                    var (el, falla) = Arena.Buscar(comp, t);
                    return new Linea($"{Tipo(t.Kind)} «{t.Name}»: {falla ?? el!.Donde}", falla is null ? B("Suave") : B("Falla"));
                })],
                c.Id == actual ? B("Actual") : Brushes.Transparent);
        }).ToArray();
    }

    private void LlenarTarjetas()
    {
        void Llenar(ComboBox caja, IEnumerable<Dispositivo> lista, Conexion? guardada)
        {
            var antes = caja.SelectedItem as Dispositivo ?? (guardada is null ? null : new Dispositivo(guardada.Api, guardada.Nombre));
            var todos = lista.ToList();
            if (antes is not null && !todos.Contains(antes)) todos.Add(antes);     // elegida, aunque hoy no esté conectada
            caja.ItemsSource = todos;
            caja.SelectedItem = antes ?? todos.FirstOrDefault();
        }
        Llenar(Entradas, _audio.Entradas, _c.Show.Entrada);
        Llenar(Salidas, [new Dispositivo(ServicioAudio.Interno, "Solo dentro de la app"), .. _audio.Salidas], _c.Show.Salida);
    }

    private void MostrarVolumen() => TextoVolumen.Text = $"Volumen de salida: {Volumen.Value:0} dB";

    // ---------- acciones ----------
    private void AlArmar(object s, RoutedEventArgs e) => _c.PonerAutomatico(!_c.Monitor.Estado().Automatico);
    private static Cue CueDe(object s) => ((FilaCue)((FrameworkElement)s).DataContext).Cue;
    private void AlLanzar(object s, RoutedEventArgs e) => _c.LanzarManual(CueDe(s));
    private void AlAgregar(object s, RoutedEventArgs e) => new CueVentana(_c, null) { Owner = this }.ShowDialog();
    private void AlEditar(object s, RoutedEventArgs e) => new CueVentana(_c, CueDe(s)) { Owner = this }.ShowDialog();

    private void AlBorrar(object s, RoutedEventArgs e)
    {
        var c = CueDe(s);
        if (MessageBox.Show(this, $"¿Borrar el cue «{c.Name}»?", "Borrar cue", MessageBoxButton.YesNo) == MessageBoxResult.Yes) _c.BorrarCue(c.Id);
    }

    private void AlImportar(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Title = "Importar cues", Filter = "Cues (*.json)|*.json" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            var (n, o) = _c.Importar(d.FileName);
            MessageBox.Show(this, $"Cues importados: {n}." + (o > 0 ? $"\nOmitidos porque ya había uno a la misma hora: {o}." : ""), "Importar cues");
        }
        catch (Exception x) when (x is IOException or JsonException or FormatException or UnauthorizedAccessException)
        { MessageBox.Show(this, $"No se pudo importar. {x.Message}", "Importar cues"); }
    }

    private void AlExportar(object s, RoutedEventArgs e)
    {
        var d = new SaveFileDialog { Title = "Guardar copia del show", Filter = "Show (*.json)|*.json", FileName = $"show {DateTime.Now:yyyy-MM-dd}.json" };
        if (d.ShowDialog(this) != true) return;
        try { Archivo.Guardar(d.FileName, _c.Show); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        { MessageBox.Show(this, $"No se pudo guardar. {x.Message}", "Guardar copia"); }
    }

    private static int Entero(TextBox t, string que, int min, int max) =>
        int.TryParse(t.Text, out int v) && v >= min && v <= max ? v : throw new FormatException($"{que}: escribe un número entre {min} y {max}.");

    private static void Intentar(TextBlock falla, Action f)
    {
        try { falla.Text = ""; f(); } catch (FormatException x) { falla.Text = x.Message; }
    }

    private void AlUsarEntrada(object s, RoutedEventArgs e) => Intentar(FallaEntrada, () =>
    {
        if (Entradas.SelectedItem is not Dispositivo d) return;
        var x = new Conexion(d.Api, d.Nombre, Entero(CanalEntrada, "Canal", 1, 512));
        _c.Cambiar(h => h with { Entrada = x });
        _audio.Elegir(_c.Show.Entrada, _c.Show.Salida);
    });

    private void AlUsarSalida(object s, RoutedEventArgs e) => Intentar(FallaSimulador, () =>
    {
        if (Salidas.SelectedItem is not Dispositivo d) return;
        var x = d.Api == ServicioAudio.Interno ? null : new Conexion(d.Api, d.Nombre, Entero(CanalSalida, "Canal", 1, 512));
        _c.Cambiar(h => h with { Salida = x });
        _audio.Elegir(_c.Show.Entrada, _c.Show.Salida);
    });

    private void AlBuscar(object s, RoutedEventArgs e) => _audio.Buscar();
    private void AlContar(object s, RoutedEventArgs e) => _c.Monitor.ReiniciarConteo();
    private void AlSilenciar(object s, RoutedEventArgs e) => _c.Simulador.Silencio = Silencio.IsChecked == true;

    private void AlVolumen(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_listo) return;
        _c.Simulador.Db = Volumen.Value;
        MostrarVolumen();
    }

    private void AlReproducir(object s, RoutedEventArgs e) => Intentar(FallaSimulador, () =>
    {
        double fps = double.Parse(((string)((ComboBoxItem)Cuadros.SelectedItem).Content).Replace(',', '.'), CultureInfo.InvariantCulture);
        var tc = Tc.Parse(Desde.Text);
        if (tc.F >= fps) throw new FormatException("Ese cuadro no existe a esos cuadros por segundo.");
        _audio.Reproducir(tc, fps);
    });

    private void AlCortar(object s, RoutedEventArgs e) => _audio.Cortar();
    private async void AlLeerArena(object s, RoutedEventArgs e)
    {
        if (!await _c.Arena.Actualizar()) _c.Anotar(Nivel.Error, "Arena no respondió al leer la composición");
    }

    private void AlAjustes(object s, RoutedEventArgs e) => Intentar(FallaAjustes, () =>
    {
        string ip = Ip.Text.Trim();
        if (Uri.CheckHostName(ip) == UriHostNameType.Unknown) throw new FormatException("La IP de Arena no es válida.");
        int puerto = Entero(Puerto, "Puerto", 1, 65535), est = Entero(Estable, "Señal estable", 100, 5000), max = Entero(Maximo, "Duración máxima", 1, 240);
        _c.Cambiar(h => h with { ArenaHost = ip, ArenaPuerto = puerto, EstableMs = est, MaximoMinutos = max });
    });

    protected override void OnClosing(CancelEventArgs e)
    {
        var x = _c.Monitor.Estado();
        if (x.Automatico && !x.SinSenal && !Capturas.Activas &&
            MessageBox.Show(this, "Está llegando SMPTE y el lanzamiento está en AUTOMÁTICO. ¿Cerrar de todas formas?", "Lanzador SMPTE", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            e.Cancel = true;
        else if (Volumen.Value != _c.Show.SalidaDb) _c.Cambiar(h => h with { SalidaDb = Volumen.Value });
        base.OnClosing(e);
    }
}
