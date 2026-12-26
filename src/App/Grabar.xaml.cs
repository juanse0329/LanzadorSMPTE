using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

public sealed record FilaMarca(Cue Cue, string Relativa, string Nombre, string Detalle, Brush ColorHora, Brush ColorDetalle, Brush Fondo, Brush Borde);

/// <summary>
/// Se escucha la canción y se marca cada cue con un botón o con la barra espaciadora. Cada marca queda en la canción
/// al instante, sin acciones: no lanza nada hasta que se le pongan.
/// </summary>
public partial class Grabar : UserControl
{
    private readonly MainWindow _app;
    private readonly Control _c;
    private readonly ServicioAudio _audio;
    private readonly string _id;
    private readonly DispatcherTimer _reloj = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly ObservableCollection<Fila> _filas = [];
    /// <summary>Lo marcado en esta grabación, en orden.</summary>
    private readonly List<string> _nuevos = [];
    private object? _huella;
    private bool? _armado, _puede;

    public Grabar(MainWindow app, Control control, ServicioAudio audio, string cancion)
    {
        (_app, _c, _audio, _id) = (app, control, audio, cancion);
        InitializeComponent();
        Marcados.ItemsSource = _filas;
        Linea.Elegido += (q, r) => Ajustar(q, Linea.TransformToAncestor(_app.Lienzo).TransformBounds(r));
        Linea.SizeChanged += (_, e) => Linea.Lleno = e.NewSize.Height;
        _reloj.Tick += (_, _) => Pintar();
        IsVisibleChanged += (_, _) => { if (IsVisible) { _reloj.Start(); Pintar(); Focus(); } else _reloj.Stop(); };
    }

    private Brush B(string n) => (Brush)FindResource(n);
    private Cancion? Cancion => _c.Show.Canciones.Find(x => x.Id == _id);
    public int Van => _nuevos.Count;

    public void Pintar()
    {
        if (Cancion is not { } c) { _app.SalirDePagina(); return; }
        var e = _c.Monitor.Estado();
        var dentro = _c.Dentro(_id, e);
        Nombre.Text = c.Nombre;
        Cuenta.Text = _nuevos.Count == 0 ? "Grabar cues" : _nuevos.Count == 1 ? "Grabar cues, 1 marcado" : $"Grabar cues, {_nuevos.Count} marcados";
        Reloj.Luz = MainWindow.Pincel(c.Color);
        Hora.Text = e.Reloj?.ToString() ?? "--:--:--:--";
        Hora.Opacity = e.SinSenal ? .55 : 1;
        bool sim = _c.Simulador.Encendido;
        MainWindow.PintarSenal(Senal, e, sim);
        BotonSimulador.Visibility = sim || e.SinSenal ? Visibility.Visible : Visibility.Collapsed;
        BotonSimulador.Content = sim ? "Cortar simulador" : "Reproducir con simulador";
        if (_armado != e.Automatico) { Efectos.Armar(Armar, e.Automatico, _armado is not null); _armado = e.Automatico; }
        Armar.Tag = e.Automatico ? "Clic para bloquear" : "Clic para activar";
        bool puede = dentro is not null;
        if (_puede != puede) { _puede = puede; Marcador.Background = puede ? B("Grabar") : MainWindow.Pincel("#5A2E33"); }
        Detalle.Text = puede ? "También con la barra espaciadora" : e.SinSenal ? "Esperando SMPTE" : "El reloj está fuera de esta canción";
        BotonDeshacer.IsEnabled = _nuevos.Count > 0;
        Linea.Fallas = _app.Fallas(c);
        Linea.Poner(c, e, dentro?.Segundos(e.Fps) ?? -1, _c.Monitor.Con(m => m.FinDe(_id)));

        var huella = (c, _nuevos.Count);
        if (huella.Equals(_huella)) return;
        _huella = huella;
        Vacio.Visibility = c.Cues.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Fila.Igualar(_filas, c.Cues.OrderBy(q => Tc.Parse(q.Desfase).Segundos(30)).Select(q =>
        {
            bool nuevo = _nuevos.Contains(q.Id);
            return (q.Id, (object)new FilaMarca(q, "+" + q.Desfase, q.Nombre == "" ? "Cue" : q.Nombre, q.Pendiente ? "Sin acciones, por completar" : q.Targets.Count == 1 ? "1 acción" : $"{q.Targets.Count} acciones",
                B(nuevo ? "Texto" : "Suave"), B(q.Pendiente ? "Aviso" : "Suave"), nuevo ? MainWindow.Pincel("#33E5484D") : Brushes.Transparent, nuevo ? B("Filo") : Brushes.Transparent), Array.Empty<(string, object)>());
        }).ToArray());
    }

    // ---------- marcar ----------
    /// <summary>La barra espaciadora marca, esté donde esté el teclado.</summary>
    public bool Tecla(KeyEventArgs e)
    {
        if (e.Key != Key.Space) return false;
        if (!e.IsRepeat) Marcar();
        return true;
    }

    private void AlMarcar(object s, MouseButtonEventArgs e) { e.Handled = true; Marcar(); }

    public void Marcar()
    {
        if (_c.Marcar(_id, _nuevos) is not { } q) return;
        _nuevos.Add(q.Id);
        Destello.BeginAnimation(OpacityProperty, new DoubleAnimation(.55, 0, TimeSpan.FromMilliseconds(380)));
        Pintar();
        // el último marcado queda siempre a la vista
        int i = _filas.ToList().FindIndex(x => x.Id == q.Id);
        Dispatcher.BeginInvoke(() => { if (i >= 0 && Marcados.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, i - 1)) is FrameworkElement f) Deslizador.De(Rodillo)?.Ir(f.TranslatePoint(default, Marcados).Y); }, DispatcherPriority.Background);
    }

    private void AlDeshacer(object s, RoutedEventArgs e)
    {
        if (_nuevos.Count == 0) return;
        _c.BorrarCue(_nuevos[^1]);
        _nuevos.RemoveAt(_nuevos.Count - 1);
        Pintar();
    }

    private void AlAjustar(object s, RoutedEventArgs e) => Ajustar(((FilaMarca)((Fila)((FrameworkElement)s).DataContext).V).Cue, null);

    private void Ajustar(Cue q, Rect? origen) => _app.Ventanas.Abrir(new AjusteVentana(_c, _id, q, x => _app.Editar(_id, x), () => _nuevos.Remove(q.Id)), 420, origen: origen);

    // ---------- lo demás ----------
    private void AlArmar(object s, RoutedEventArgs e) => _c.PonerAutomatico(!_c.Monitor.Estado().Automatico);
    private void AlListo(object s, RoutedEventArgs e) => _app.SalirDePagina();

    private void AlSimulador(object s, RoutedEventArgs e)
    {
        if (_c.Simulador.Encendido) { Simulacion.Cortar(_c, _audio); return; }
        if (Cancion is { } c) Simulacion.Reproducir(_app, _c, _audio, Tc.Parse(c.Inicio), _c.Show.Fps);
    }
}
