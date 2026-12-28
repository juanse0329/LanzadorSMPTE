using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

/// <summary>El llenado de un cue: cuándo empezó y cuánto dura. Es el mismo objeto hasta que se dispare otro.</summary>
public sealed class Avance(long inicio, double dura, bool bloqueado)
{
    private readonly long _visto = Environment.TickCount64;
    public bool Bloqueado => bloqueado;
    public double Desde => Math.Clamp((Environment.TickCount64 - inicio) / 1000.0 / dura, 0, 1);
    public double Segundos => (1 - Desde) * dura;
    public bool Nuevo => Environment.TickCount64 - _visto < 250;
}

/// <summary>Qué canción y qué cue se muestran, y qué está desplegado. Lo comparten la app y la vista acoplada.</summary>
public sealed class Escenario(Control c)
{
    private readonly Dictionary<string, bool> _aMano = [];      // lo que se abre o cierra mientras suena una canción
    private int _vuelta = -1, _cambios;
    private string? _cue;
    private Avance? _avance;
    public string? Cue => _cue;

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
            double dura = c.BuscarCue(cue)?.Dura(c.BuscarCue) ?? 1;
            _avance = new(Environment.TickCount64 - (long)(Math.Min(e.CueHace, dura) * 1000), dura, e.CueBloqueado);
        }
        (_cue, _vuelta) = (cue, e.Vuelta);
    }

    public Avance? Avance(string cue) => cue == _cue ? _avance : null;

    // Mientras suena una canción solo ella está abierta. En la vista general manda lo que dejó la persona.
    public bool Abierta(string id) => Foco is null ? !c.Show.Plegadas!.Contains(id) : _aMano.GetValueOrDefault(id, id == Foco);

    public void Alternar(string id)
    {
        if (Foco is null) c.Plegar(id, Abierta(id)); else _aMano[id] = !Abierta(id);
        _cambios++;
    }

    public static void Rodar(Escenario yo, ScrollViewer rodillo, ItemsControl lista, IList<Fila> filas, ref string? visto, ref double previa, ref int vuelta)
    {
        bool nueva = yo.Foco != visto, otroCue = yo.Vuelta != vuelta;
        if (!nueva && !otroCue) return;
        if (nueva && visto is null) previa = rodillo.VerticalOffset;
        double volver = previa;
        (visto, vuelta) = (yo.Foco, yo.Vuelta);
        bool general = yo.Foco is null;
        int cancion = -1, cue = -1;
        for (int i = 0; i < filas.Count && !general; i++) if (filas[i].Id == yo.Foco) cancion = i;
        for (int i = 0; cancion >= 0 && i < filas[cancion].Hijas.Count; i++) if (filas[cancion].Hijas[i].Id == yo.Cue) cue = i;
        rodillo.Dispatcher.BeginInvoke(() =>
        {
            void Ir(double donde) { if (Deslizador.De(rodillo) is { } d) d.Ir(donde); else rodillo.ScrollToVerticalOffset(donde); }
            double borde = Deslizador.GetBorde(rodillo);
            if (general) { lista.Margin = new Thickness(0, borde, lista.Margin.Right, borde); rodillo.UpdateLayout(); Ir(volver); return; }
            if (cancion < 0 || lista.ItemContainerGenerator.ContainerFromIndex(cancion) is not FrameworkElement fila) return;
            // espacio al final, para que también las últimas canciones puedan quedar arriba
            lista.Margin = new Thickness(0, borde, lista.Margin.Right, Math.Max(borde, rodillo.ViewportHeight - fila.ActualHeight - borde));
            rodillo.UpdateLayout();
            double arriba = fila.TranslatePoint(new Point(0, 0), lista).Y;
            // si la canción es más larga que la ventana, el cue actual también queda a la vista
            if (cue >= 0 && Hija(fila) is { } cues && cues.ItemContainerGenerator.ContainerFromIndex(cue) is FrameworkElement q
                && q.TranslatePoint(new Point(0, q.ActualHeight), lista).Y + borde * 2 - rodillo.ViewportHeight is var abajo && abajo > arriba) arriba = abajo;
            Ir(arriba);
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
