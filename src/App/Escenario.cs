using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

/// <summary>Desde dónde y en cuántos segundos se llena un cue.</summary>
public sealed record Avance(double Desde, double Segundos, bool Bloqueado);

/// <summary>Llena un rectángulo de izquierda a derecha. Lo anima Windows, sin gastar tiempo de la app.</summary>
public static class Llenado
{
    private static readonly Brush Verde = Fijo("#23573A"), Amarillo = Fijo("#5C4715");
    private static Brush Fijo(string c) { var b = MainWindow.Pincel(c); if (b.CanFreeze) b.Freeze(); return b; }

    public static readonly DependencyProperty AvanceProperty = DependencyProperty.RegisterAttached("Avance", typeof(Avance), typeof(Llenado), new PropertyMetadata(null, Cambio));
    public static Avance? GetAvance(DependencyObject o) => (Avance?)o.GetValue(AvanceProperty);
    public static void SetAvance(DependencyObject o, Avance? v) => o.SetValue(AvanceProperty, v);

    private static void Cambio(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        var r = (Rectangle)o;
        if (e.NewValue is not Avance a) { r.Fill = null; return; }
        var escala = new ScaleTransform(a.Desde, 1);
        (r.Fill, r.RenderTransform) = (a.Bloqueado ? Amarillo : Verde, escala);
        if (a.Segundos > 0) escala.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(a.Desde, 1, TimeSpan.FromSeconds(a.Segundos)));
    }
}

/// <summary>Qué canción y qué cue se muestran, y qué está desplegado. Lo comparten la app y la vista acoplada.</summary>
public sealed class Escenario(Control c)
{
    private readonly Dictionary<string, bool> _aMano = [];      // lo que se abre o cierra mientras suena una canción
    private int _vuelta = -1, _cambios;
    private string? _cue;
    private long _inicio;
    private double _dura = 0.5;
    private bool _bloqueado;

    /// <summary>La canción que suena. Nula en la vista general.</summary>
    public string? Foco { get; private set; }
    public object Huella => (Foco, _cue, _vuelta, _cambios);
    public int Vuelta => _vuelta;

    public void Actualizar(EstadoSmpte e)
    {
        string? foco = e.EnPausa ? null : e.Actual, cue = foco is null ? null : e.CueActual;
        if (foco != Foco) { Foco = foco; _aMano.Clear(); }
        if (cue is not null && (cue != _cue || e.Vuelta != _vuelta))
        {
            _dura = c.BuscarCue(cue)?.Dura(c.BuscarCue) ?? 0.5;
            _inicio = Environment.TickCount64 - (long)(Math.Min(e.CueHace, _dura) * 1000);
            _bloqueado = e.CueBloqueado;
        }
        (_cue, _vuelta) = (cue, e.Vuelta);
    }

    public Avance? Avance(string cue)
    {
        if (cue != _cue) return null;
        double desde = Math.Clamp((Environment.TickCount64 - _inicio) / 1000.0 / _dura, 0, 1);
        return new(desde, (1 - desde) * _dura, _bloqueado);
    }

    // Mientras suena una canción solo ella está abierta. En la vista general manda lo que dejó la persona.
    public bool Abierta(string id) => Foco is null ? !c.Show.Plegadas!.Contains(id) : _aMano.GetValueOrDefault(id, id == Foco);

    public void Alternar(string id)
    {
        if (Foco is null) c.Plegar(id, Abierta(id)); else _aMano[id] = !Abierta(id);
        _cambios++;
    }

    public static void Rodar(Escenario yo, ScrollViewer rodillo, ItemsControl lista, int cancion, ref string? visto, ref double previa, ref int vuelta, int cue)
    {
        bool nueva = yo.Foco != visto, otroCue = yo.Vuelta != vuelta;
        if (!nueva && !otroCue) return;
        if (nueva && visto is null) previa = rodillo.VerticalOffset;
        double volver = previa;
        (visto, vuelta) = (yo.Foco, yo.Vuelta);
        bool general = yo.Foco is null;
        rodillo.Dispatcher.BeginInvoke(() =>
        {
            if (general) { lista.Margin = default; rodillo.UpdateLayout(); rodillo.ScrollToVerticalOffset(volver); return; }
            if (cancion < 0 || lista.ItemContainerGenerator.ContainerFromIndex(cancion) is not FrameworkElement fila) return;
            // espacio al final, para que también las últimas canciones puedan quedar arriba
            lista.Margin = new Thickness(0, 0, 0, Math.Max(0, rodillo.ViewportHeight - fila.ActualHeight));
            rodillo.UpdateLayout();
            double arriba = fila.TranslatePoint(new Point(0, 0), lista).Y;
            rodillo.ScrollToVerticalOffset(arriba);
            rodillo.UpdateLayout();
            // si la canción es más larga que la ventana, el cue actual también queda a la vista
            if (cue >= 0 && Hija(fila) is { } cues && cues.ItemContainerGenerator.ContainerFromIndex(cue) is FrameworkElement q
                && q.TranslatePoint(new Point(0, q.ActualHeight), rodillo).Y > rodillo.ViewportHeight) q.BringIntoView();
        }, DispatcherPriority.Background);
    }

    private static ItemsControl? Hija(DependencyObject o)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var h = VisualTreeHelper.GetChild(o, i);
            if (h is ItemsControl ic) return ic;
            if (Hija(h) is { } x) return x;
        }
        return null;
    }
}
