using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

public sealed record CancionReposo(Cancion C, string Nombre, string Inicio, string Cuenta, Brush ColorCuenta, Brush? Luz);

/// <summary>
/// Para el show: hora, canción, cues en la línea de tiempo y el bloqueo. Sin tarjetas ni simulador.
/// Con la rueda hacia abajo, el reloj y la línea se encogen y aparece la lista de cues.
/// </summary>
public partial class EnVivo : UserControl
{
    private const double Hueco = 18, RelojChico = 84, LineaChica = 92, LetraChica = 44;
    private static readonly Resorte Encoge = new(.9, 300);
    private readonly MainWindow _app;
    private readonly Control _c;
    private readonly Escenario _escenario;
    private readonly DispatcherTimer _reloj = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly ObservableCollection<Fila> _filas = [];
    private Cancion? _cancion;
    private bool _pintada;      // la primera vez se acomoda todo, aunque no suene nada
    private object? _huellaCues, _huellaReposo;
    private string? _cueVisto = "";
    private bool? _armado;
    private bool _plegada;
    private double _letra = 100;

    public static readonly DependencyProperty PliegueProperty = DependencyProperty.Register(nameof(Pliegue), typeof(double), typeof(EnVivo), new PropertyMetadata(0.0, (o, _) => ((EnVivo)o).Acomodar()));
    /// <summary>De 0, reloj y línea grandes, a 1, encogidos y con la lista de cues.</summary>
    public double Pliegue { get => (double)GetValue(PliegueProperty); set => SetValue(PliegueProperty, value); }

    public EnVivo(MainWindow app, Control control, Escenario escenario)
    {
        (_app, _c, _escenario) = (app, control, escenario);
        InitializeComponent();
        Hora.RenderTransform = new ScaleTransform();
        Cues.ItemsSource = _filas;
        AddHandler(BotonSostenido.SostenidoEvent, new RoutedEventHandler(_app.AlSostener));
        AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, e) => _app.AlAlternarVivo(e)));
        Linea.Elegido += (q, r) => { if (_cancion is { } c) _app.VerCue(c, q, Linea.TransformToAncestor(_app.Lienzo).TransformBounds(r)); };
        _reloj.Tick += (_, _) => Pintar();
        IsVisibleChanged += (_, _) => { if (IsVisible) { _reloj.Start(); Pintar(); Focus(); } else _reloj.Stop(); };
        PreviewMouseWheel += AlRodar;
    }

    private Brush B(string n) => (Brush)FindResource(n);

    // ---------- mostrar ----------
    public void Pintar()
    {
        var e = _c.Monitor.Estado();
        _escenario.Actualizar(e);
        var c = _c.Show.Canciones.Find(x => x.Id == _escenario.Foco);
        if (!_pintada || !ReferenceEquals(c, _cancion))
        {
            bool cambio = !_pintada || (c is null) != (_cancion is null);
            _pintada = true;
            _cancion = c;
            Reloj.Luz = Marca.Background = c is null ? null : MainWindow.Pincel(c.Color);
            Marca.Visibility = c is null ? Visibility.Collapsed : Visibility.Visible;
            Falta.Foreground = FaltaChico.Foreground = c is null ? B("BienClaro") : MainWindow.Pincel(Tonos.Cuenta(c.Color));
            BotonCues.Visibility = c is null ? Visibility.Collapsed : Visibility.Visible;
            Linea.Visibility = c is null ? Visibility.Collapsed : Visibility.Visible;
            Reposo.Visibility = c is null ? Visibility.Visible : Visibility.Collapsed;
            if (cambio) Acomodar();
        }
        Hora.Text = e.Reloj?.ToString() ?? "--:--:--:--";
        Hora.Opacity = e.SinSenal ? .55 : 1;
        MainWindow.PintarSenal(Senal, e, _c.Simulador.Encendido);
        Fallo.Text = _c.UltimoLanzamiento is { Bien: false } u ? $"Falló: {u.Nombre}" : "";
        Nombre.Text = c?.Nombre ?? (e.SinSenal || e.EnPausa ? "Esperando SMPTE" : "Fuera de las canciones");
        var activas = _c.Show.Canciones.Where(x => x.Activa).OrderBy(x => Tc.Parse(x.Inicio).Segundos(30)).ToArray();
        double desde = c is not null ? Tc.Parse(c.Inicio).Segundos(30) : e.Hora?.Segundos(30) ?? double.MaxValue;
        Despues.Text = activas.FirstOrDefault(x => Tc.Parse(x.Inicio).Segundos(30) > desde) is { } otra ? $"Después, {otra.Nombre}" : "";
        if (_armado != e.Automatico) { Efectos.Armar(Armar, e.Automatico, _armado is not null); _armado = e.Automatico; }
        Armar.Tag = e.Automatico ? "Clic para bloquear" : "Clic para activar";

        var q = _c.BuscarCue(e.CueActual ?? "");
        if (c is null || e.EnPausa) q = null;
        var s = _c.BuscarCue(e.Siguiente?.Id ?? "");
        static string N(Cue? x) => x is null ? "Nada" : x.Nombre == "" ? "Cue" : x.Nombre;
        static string Hace(Cue? x) => x is null ? " " : string.Join(", ", x.Targets.Select(t => MainWindow.Frase(t, t.Name)));
        TituloAhora.Text = q is not null && e.CueBloqueado ? "Ahora, no se lanzó: estaba bloqueado" : "Ahora";
        (Ahora.Text, HaceAhora.Text, AhoraChico.Text) = (N(q), Hace(q), N(q));
        (Sigue.Text, HaceSigue.Text, SigueChico.Text) = (N(s), Hace(s), N(s));
        Ahora.Foreground = B(q is null ? "Suave" : "Texto");
        Sigue.Foreground = B(s is null ? "Suave" : "Texto");
        string falta = e.Siguiente is not { } p ? "" : Math.Ceiling(p.Falta) is var f && f >= 60 ? $"{(int)f / 60}:{(int)f % 60:00}" : $"{f} s";
        (Falta.Text, FaltaChico.Text) = (falta, falta);
        double avance = q is null ? 0 : _escenario.Avance(q.Id)?.Desde ?? 0;
        Barra.Background = B(e.CueBloqueado ? "Aviso" : "Bien");
        Barra.Width = Math.Round(avance * ((FrameworkElement)Barra.Parent).ActualWidth, 1);

        if (c is not null)
        {
            Linea.Fallas = _app.Fallas(c);
            Linea.Poner(c, e, e.Hora is { } h ? Math.Max(0, h.Segundos(e.Fps) - Tc.Parse(c.Inicio).Segundos(e.Fps)) : 0, _c.Monitor.Con(m => m.FinDe(c.Id)));
            PintarCues(c, e);
        }
        else PintarReposo(activas);
    }

    private void PintarCues(Cancion c, EstadoSmpte e)
    {
        var huella = (c, _c.Arena.Actual, _escenario.Huella, e.Fps);
        if (!huella.Equals(_huellaCues))
        {
            _huellaCues = huella;
            var filas = _app.FilasDe(c, e, _c.Arena.Actual, out _);
            AyudaCues.Text = filas.Length == 0 ? "Esta canción no tiene cues." : "Mantén presionado Lanzar para hacerlo a mano";
            Fila.Igualar(_filas, Array.ConvertAll(filas, f => (f.Cue.Id, (object)f, Array.Empty<(string, object)>())));
        }
        // la lista sigue al cue actual, salvo que la acaben de mover a mano
        if (Pliegue < .5 || _cueVisto == _escenario.Cue || Deslizador.De(Rodillo) is not { } d || Environment.TickCount64 - d.AMano < 5000) return;
        _cueVisto = _escenario.Cue;
        int i = _filas.ToList().FindIndex(x => x.Id == _cueVisto);
        if (i < 0 || Cues.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement fila) return;
        // el cue actual queda arriba, para ver los que siguen; al final se deja espacio para que también suban los últimos
        Rodillo.UpdateLayout();
        double y = fila.TranslatePoint(default, Cues).Y;
        Cues.Margin = new Thickness(0, 10, 10, Math.Max(12, Rodillo.ViewportHeight - (Cues.ActualHeight - y) - 10));
        Rodillo.UpdateLayout();
        d.Ir(y);
    }

    private void PintarReposo(Cancion[] activas)
    {
        var huella = (_c.Show.Canciones, _c.Arena.Actual, _c.Escena.Nombre);
        if (huella.Equals(_huellaReposo)) return;
        _huellaReposo = huella;
        TextoReposo.Text = activas.Length == 0 ? "Esta escena no tiene canciones activas." : $"{_c.Escena.Nombre}. Elige una canción para ver sus cues";
        Canciones.ItemsSource = activas.Select(c =>
        {
            int malos = _app.Fallas(c).Count, faltan = c.Cues.Count(q => q.Pendiente);
            string n = c.Cues.Count == 1 ? "1 cue" : $"{c.Cues.Count} cues";
            return new CancionReposo(c, c.Nombre, c.Inicio, n + (malos > 0 ? $", {malos} por revisar" : "") + (faltan > 0 ? $", {faltan} por completar" : ""), B(malos > 0 ? "Falla" : faltan > 0 ? "Aviso" : "Suave"), Placa.Resplandecer(MainWindow.Pincel(c.Color)));
        }).ToArray();
    }

    // ---------- acomodar ----------
    private void AlMedir(object s, SizeChangedEventArgs e) => Acomodar();
    private void AlMedirCanciones(object s, SizeChangedEventArgs e) => ((UniformGrid)s).Columns = Math.Max(1, (int)(e.NewSize.Width / 290));

    private void Acomodar()
    {
        double w = Zona.ActualWidth, h = Zona.ActualHeight;
        if (w < 100 || h < 100) return;
        static double L(double a, double b, double t) => a + (b - a) * t;
        double f = _cancion is null ? 0 : Math.Clamp(Pliegue, 0, 1);
        // la hora ocupa lo que quepa: once cifras de seis décimas de ancho
        double letra = Math.Round(Math.Min(w * .102, ActualHeight * .165)), lleno = Math.Min(h * .62, letra * 1.32 + 54 + 88);
        if (letra != _letra) { _letra = letra; Hora.FontSize = letra; }
        double altoReloj = L(lleno, RelojChico, f), altoLista = Math.Max(0, h - RelojChico - LineaChica - Hueco * 2), yLista = h + Hueco - (altoLista + Hueco) * f, yLinea = altoReloj + Hueco;
        void En(FrameworkElement x, double y, double alto) { Canvas.SetTop(x, y); (x.Width, x.Height) = (w, Math.Max(0, alto)); }
        En(Reloj, 0, altoReloj);
        En(PlacaLinea, yLinea, yLista - Hueco - yLinea);
        En(PlacaCues, yLista, altoLista);
        PlacaCues.Visibility = f > .02 ? Visibility.Visible : Visibility.Collapsed;
        PlacaCues.Opacity = f;
        double k = 1 + (LetraChica / letra - 1) * f;
        var t = (ScaleTransform)Hora.RenderTransform;
        (t.ScaleX, t.ScaleY) = (k, k);
        Hora.Margin = new Thickness(28, L(14, (RelojChico - LetraChica * 1.32) / 2, f), 0, 0);
        double grande = Math.Clamp(1 - f * 2.4, 0, 1);
        (Grande.Opacity, Avisos.Opacity) = (grande, grande);
        Grande.Visibility = Avisos.Visibility = grande > 0 ? Visibility.Visible : Visibility.Hidden;
        Avisos.Margin = new Thickness(0, letra * .45, 28, 0);
        Chico.Opacity = Math.Clamp((f - .55) * 2.3, 0, 1);
        Chico.Margin = new Thickness(28 + LetraChica * 7.3, 0, 28, 0);
        DentroLinea.Margin = new Thickness(28, L(20, 10, f), 28, L(18, 10, f));
        Linea.Lleno = h - lleno - Hueco - 38;
        Linea.Pliegue = f;
    }

    public void Plegar(bool si)
    {
        if (_cancion is null || _plegada == si) return;
        _plegada = si;
        BotonCues.Content = si ? "Ver línea" : "Ver cues";
        _cueVisto = "";
        if (!Deslizador.Activo) { BeginAnimation(PliegueProperty, null); Pliegue = si ? 1 : 0; return; }
        BeginAnimation(PliegueProperty, Encoge.Hacia(si ? 1 : 0));
    }

    private void AlRodar(object s, MouseWheelEventArgs e)
    {
        if (_cancion is null) return;
        if (e.Delta < 0 && !_plegada) { Plegar(true); e.Handled = true; }
        else if (e.Delta > 0 && _plegada && Rodillo.VerticalOffset < 1) { Plegar(false); e.Handled = true; }
    }

    // ---------- acciones ----------
    private void AlCues(object s, RoutedEventArgs e) => Plegar(!_plegada);
    private void AlArmar(object s, RoutedEventArgs e) => _c.PonerAutomatico(!_c.Monitor.Estado().Automatico);
    private void AlSalir(object s, RoutedEventArgs e) => _app.SalirDePagina();
    private void AlPantalla(object s, RoutedEventArgs e) => _app.PantallaCompleta(!_app.EnPantallaCompleta);
    public void PintarPantalla() => BotonPantalla.Content = _app.EnPantallaCompleta ? "Ventana" : "Pantalla completa";
    private void AlCancion(object s, RoutedEventArgs e) => _app.VerCues(((CancionReposo)((FrameworkElement)s).DataContext).C);
}
