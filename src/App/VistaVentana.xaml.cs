using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

public sealed record FilaVista(string Id, Brush? Luz, string Inicio, string Nombre, double Opacidad);
public sealed record FilaCueVista(string Cancion, string Id, string Relativa, string Nombre, string Alternar, Brush Fondo, Avance? Avance, double Opacidad, Brush Menor);

/// <summary>
/// Ventana pequeña que acompaña a Resolume. Acoplada, sigue a la ventana de Arena y se esconde con ella.
/// No toma el teclado: al usarla, los atajos siguen llegando a Arena.
/// </summary>
public partial class VistaVentana : Window
{
    /// <summary>Programa al que se acopla. Solo cambia en las pruebas.</summary>
    public static string Programa { get; set; } = "Arena";

    private readonly Control _c;
    private readonly MainWindow _app;
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly Escenario _escenario;
    private string? _focoVisto;
    private double _alturaPrevia;
    private int _vueltaVista = -1, _pestana;
    private readonly uint _yo = (uint)Environment.ProcessId;
    private IntPtr _hwnd, _arena;
    private long _buscarEn, _fueraDesde;
    private bool _moviendo, _lista;
    private object? _huella;
    private readonly System.Collections.ObjectModel.ObservableCollection<Fila> _filas = [];
    private bool? _armado;
    private Vista _v;

    public VistaVentana(Control control, MainWindow app, ServicioAudio audio, Escenario escenario)
    {
        (_c, _app, _v, _escenario) = (control, app, control.Show.Vista, escenario);
        InitializeComponent();
        Lista.ItemsSource = _filas;
        Entrada.Iniciar(control, audio);
        Simulador.Iniciar(control, audio);
        Pestana(0);
        (Width, Height) = (_v.Ancho, _v.Alto);
        var zona = SystemParameters.WorkArea;
        (Left, Top) = (zona.Right - Width - 16, zona.Bottom - Height - 16);
        Escalar(_v.Escala);
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(_hwnd, -20, (IntPtr)((long)GetWindowLongPtr(_hwnd, -20) | 0x08000000 | 0x80));     // sin foco y fuera de Alt+Tab
            HwndSource.FromHwnd(_hwnd)!.AddHook(Mensajes);
        };
        Loaded += (_, _) => { _lista = true; Seguir(); };
        _reloj.Tick += (_, _) => { Pintar(); Seguir(); };
        Closed += (_, _) => _reloj.Stop();
        _reloj.Start();
        Pintar();
    }

    private static readonly Dictionary<string, Brush?> Luces = [];
    /// <summary>Uno por color, para no volver a dibujar las filas que no cambiaron.</summary>
    private static Brush? LuzDe(string color)
    {
        if (!Luces.TryGetValue(color, out var b)) Luces[color] = b = Placa.Resplandecer(MainWindow.Pincel(color));
        return b;
    }

    private void AlMedirPestanas(object s, SizeChangedEventArgs e) => Pestaneo.Colocar(Caja, _pestana, 3, e.NewSize.Width - 6, false);

    private Brush B(string n) => (Brush)FindResource(n);

    // ---------- contenido ----------
    private void Pintar()
    {
        var e = _c.Monitor.Estado();
        _escenario.Actualizar(e);
        Hora.Text = e.Reloj?.ToString() ?? "--:--:--:--";
        Hora.Foreground = e.SinSenal ? B("Suave") : B("Bien");
        if (_armado != e.Automatico) { Efectos.Armar(Armar, e.Automatico, _armado is not null); _armado = e.Automatico; }
        var cancion = _c.Show.Canciones.Find(c => c.Id == _escenario.Foco);
        var cue = cancion?.Cues.Find(q => q.Id == e.CueActual);
        Ahora.Text = (e.SinSenal && !e.EnPausa ? "Sin señal. " : "") + (e.EnPausa ? "Reloj detenido" : cancion is null ? "Fuera de las canciones" : cue is null || cue.Nombre == "" ? cancion.Nombre : $"{cancion.Nombre}, {cue.Nombre}");
        Sigue.Text = e.Siguiente is { } n ? $"Sigue {n.Nombre} en {MainWindow.Duracion(n.Falta)}" : "Sigue: nada";
        bool falla = _c.UltimoLanzamiento is { Bien: false }, sin = !_c.Arena.Conectado;
        Aviso.Visibility = falla || sin ? Visibility.Visible : Visibility.Collapsed;
        Aviso.Text = sin ? "Arena sin conexión" : falla ? $"Falló {_c.UltimoLanzamiento!.Value.Nombre}. Mira el registro." : "";
        BotonAcoplar.Content = _v.Acoplada ? "Desacoplar" : "Acoplar";
        BotonAcoplar.ToolTip = _v.Acoplada ? "Soltarla para poder moverla" : "Seguir a la ventana de Resolume";

        BarraVista.Cursor = _v.Acoplada ? Cursors.Arrow : Cursors.SizeAll;
        BarraVista.ToolTip = _v.Acoplada ? "Fija sobre Resolume. Para moverla, pulsa Desacoplar." : "Arrastra para mover";
        if (_pestana == 1) Entrada.Pintar(e);
        if (_pestana == 2) Simulador.Pintar();

        var huella = (_c.Show.Canciones, _c.Show.Plegadas, _c.Escena.Nombre, _c.SinGuardar, _escenario.Huella, e.Siguiente?.Id);
        if (huella.Equals(_huella)) return;
        _huella = huella;
        NombreEscena.Text = _c.Escena.Nombre + (_c.SinGuardar ? " (sin guardar)" : "");
        NombreEscena.Foreground = B(_c.SinGuardar ? "Aviso" : "Texto");
        Fila.Igualar(_filas, _c.Show.Canciones.OrderBy(c => Tc.Parse(c.Inicio).Segundos(30)).Select(c =>
        {
            bool abierta = _escenario.Abierta(c.Id);
            return (c.Id, (object)new FilaVista(c.Id, LuzDe(c.Color), c.Inicio, c.Nombre + (c.Activa ? "" : " (desactivada)"), c.Activa ? 1 : 0.55), !abierta ? [] :
                c.Cues.OrderBy(q => Tc.Parse(q.Desfase).Segundos(30)).Select(q => (q.Id, (object)new FilaCueVista(c.Id, q.Id, "+" + q.Desfase[..8], (q.Nombre == "" ? "Cue" : q.Nombre) + (q.Pendiente ? " (por completar)" : ""),
                    q.Activo ? "Desactivar" : "Activar", _escenario.Foco is not null && q.Id == e.Siguiente?.Id ? B("Boton") : Brushes.Transparent, _escenario.Avance(q.Id), q.Activo ? 1 : 0.5, B(q.Id != _escenario.Cue ? "Suave" : e.CueBloqueado ? "Aviso" : "Bien")))).ToArray());
        }).ToArray());
        Escenario.Rodar(_escenario, Rodillo, Lista, _filas, ref _focoVisto, ref _alturaPrevia, ref _vueltaVista);
    }

    // En Entrada y Simulador hay que escribir, así que ahí la ventana sí recibe el teclado.
    private void AlPestana(object s, RoutedEventArgs e) => Pestana(int.Parse((string)((FrameworkElement)s).Tag));

    public void Pestana(int cual)
    {
        if (IsLoaded && cual != _pestana) Pestaneo.Colocar(Caja, cual, 3, ((FrameworkElement)Caja.Parent).ActualWidth, true);
        _pestana = cual;
        static Visibility V(bool si) => si ? Visibility.Visible : Visibility.Collapsed;
        (Rodillo.Visibility, Entrada.Visibility, Simulador.Visibility) = (V(cual == 0), V(cual == 1), V(cual == 2));
        foreach (var (b, n) in new[] { (PestanaCues, 0), (PestanaEntrada, 1), (PestanaSimulador, 2) }) b.IsChecked = n == cual;
        long estilo = (long)GetWindowLongPtr(_hwnd, -20);
        if (_hwnd != 0) SetWindowLongPtr(_hwnd, -20, (IntPtr)(cual == 0 ? estilo | 0x08000000 : estilo & ~0x08000000L));
    }

    private void AlArmar(object s, RoutedEventArgs e) => _c.PonerAutomatico(!_c.Monitor.Estado().Automatico);
    private void AlAlternar(object s, RoutedEventArgs e) { var f = (FilaCueVista)((Fila)((FrameworkElement)s).DataContext).V; _c.AlternarCue(f.Cancion, f.Id); }
    private void AlPlegar(object s, MouseButtonEventArgs e) { _escenario.Alternar(((Fila)((FrameworkElement)s).DataContext).Id); Pintar(); }
    private void AlAbrir(object s, RoutedEventArgs e) { if (_app.WindowState == WindowState.Minimized) _app.WindowState = WindowState.Normal; _app.Activate(); }
    private void AlCerrar(object s, RoutedEventArgs e) => _app.MostrarVista(false);

    // ---------- tamaño ----------
    private void Escalar(double e) => Contenido.LayoutTransform = new ScaleTransform(e, e);
    private void AlReducir(object s, RoutedEventArgs e) => Letra(-0.1);
    private void AlAgrandar(object s, RoutedEventArgs e) => Letra(0.1);
    private void Letra(double paso)
    {
        Guardar(_v with { Escala = Math.Round(Math.Clamp(_v.Escala + paso, 0.7, 2), 1) });
        Escalar(_v.Escala);
    }

    private void Guardar(Vista v)
    {
        _v = v;
        _c.Cambiar(h => h with { Vista = v with { Abierta = h.Vista.Abierta } });
    }

    // ---------- acople ----------
    private void AlArrastrar(object s, MouseButtonEventArgs e) { if (!_v.Acoplada && e.ButtonState == MouseButtonState.Pressed) DragMove(); }

    private void AlAcoplar(object s, RoutedEventArgs e)
    {
        Guardar(_v with { Acoplada = !_v.Acoplada });
        if (!_v.Acoplada) { Mostrar(true); return; }
        _buscarEn = 0;
        if (Ubicar() is null) { Aviso.Text = "No encuentro la ventana de Resolume"; Aviso.Visibility = Visibility.Visible; }
        else Medir(true);
    }

    private IntPtr Mensajes(IntPtr h, int m, IntPtr w, IntPtr l, ref bool hecho)
    {
        if (m == 0x0231) _moviendo = true;                               // empieza a mover o a cambiar el tamaño
        else if (m == 0x0232) { _moviendo = false; Medir(false); }            // termina
        else if (m == 0x0021 && _pestana == 0) { hecho = true; return 3; }                // clic sin quitarle el foco a Arena
        return 0;
    }

    /// <summary>Recuerda el tamaño y, solo al acoplarla, su distancia a la esquina de Arena.</summary>
    private void Medir(bool lugar)
    {
        if (!_lista) return;
        var v = _v with { Ancho = ActualWidth, Alto = ActualHeight };
        if (lugar && Ubicar() is { } a && GetWindowRect(_hwnd, out var r)) v = v with { Derecha = a.Derecha - r.Derecha, Abajo = a.Abajo - r.Abajo };
        if (v != _v) Guardar(v);
    }

    private Rectangulo? Ubicar()
    {
        if (!IsWindow(_arena) && Environment.TickCount64 >= _buscarEn)
        {
            _buscarEn = Environment.TickCount64 + 2000;
            _arena = Buscar();
        }
        return IsWindow(_arena) && !IsIconic(_arena) && IsWindowVisible(_arena) && GetWindowRect(_arena, out var r) ? r : null;
    }

    /// <summary>La ventana principal de Arena, no sus salidas a pantalla completa.</summary>
    private static IntPtr Buscar()
    {
        var ids = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName(Programa)) { ids.Add((uint)p.Id); p.Dispose(); }
        IntPtr mejor = 0;
        long puntos = -1;
        if (ids.Count > 0)
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (!ids.Contains(pid) || !IsWindowVisible(h) || GetWindow(h, 4) != 0 || !GetWindowRect(h, out var r)) return true;
                var titulo = new char[200];
                string t = new(titulo, 0, GetWindowText(h, titulo, titulo.Length));
                long area = IsIconic(h) ? 1 : (long)(r.Derecha - r.Izquierda) * (r.Abajo - r.Arriba);
                long valor = area + (t.Contains("Resolume Arena", StringComparison.OrdinalIgnoreCase) ? 1L << 40 : 0) + (t.Contains(" - ") ? 1L << 39 : 0);
                if (area > 0 && valor > puntos) (mejor, puntos) = (h, valor);
                return true;
            }, 0);
        return mejor;
    }

    private void Seguir()
    {
        if (!_lista || _moviendo || !_v.Acoplada) return;
        var a = Ubicar();
        if (a is null)
        {
            // minimizada: se esconde. Si Arena no está abierta, se queda a la vista donde esté.
            Mostrar(!IsWindow(_arena));
            return;
        }
        GetWindowThreadProcessId(GetForegroundWindow(), out uint alFrente);
        GetWindowThreadProcessId(_arena, out uint suyo);
        bool nuestra = alFrente == 0 || alFrente == suyo || alFrente == _yo;
        // otra aplicación al frente: se quita para no taparla, con una pausa para que no parpadee
        if (nuestra) _fueraDesde = 0; else if (_fueraDesde == 0) _fueraDesde = Environment.TickCount64;
        Mostrar(nuestra || Environment.TickCount64 - _fueraDesde < 300);
        if (Visibility != Visibility.Visible || !GetWindowRect(_hwnd, out var r)) return;
        int ancho = r.Derecha - r.Izquierda, alto = r.Abajo - r.Arriba, m = 8;
        int x = Math.Max(a.Value.Izquierda + m, Math.Min(a.Value.Derecha - _v.Derecha, a.Value.Derecha - m) - ancho);
        int y = Math.Max(a.Value.Arriba + m, Math.Min(a.Value.Abajo - _v.Abajo, a.Value.Abajo - m) - alto);
        if (x != r.Izquierda || y != r.Arriba) SetWindowPos(_hwnd, 0, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);     // mover sin cambiar tamaño, orden ni foco
    }

    private void Mostrar(bool si) { var v = si ? Visibility.Visible : Visibility.Hidden; if (Visibility != v) Visibility = v; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rectangulo { public int Izquierda, Arriba, Derecha, Abajo; }
    private delegate bool Recorrido(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Recorrido f, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cual);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rectangulo r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, [Out] char[] t, int n);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr tras, int x, int y, int an, int al, uint op);
}
