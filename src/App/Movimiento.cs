using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LanzadorSmpte;

/// <summary>Un resorte: llega con algo de rebote y se queda quieto. Es el mismo movimiento de la tablet.</summary>
public sealed class Resorte : EasingFunctionBase
{
    private readonly double _freno, _w, _dura;

    public Resorte(double freno, double rigidez)
    {
        (_freno, _w) = (freno, Math.Sqrt(rigidez));
        _dura = 6 / (_freno * _w);
        EasingMode = EasingMode.EaseIn;
    }

    private Resorte(double freno, double w, double dura) { (_freno, _w, _dura) = (freno, w, dura); EasingMode = EasingMode.EaseIn; }
    protected override Freezable CreateInstanceCore() => new Resorte(_freno, _w, _dura);

    protected override double EaseInCore(double t)
    {
        double s = t * _dura, wd = _w * Math.Sqrt(1 - _freno * _freno), k = _freno * _w;
        return t >= 1 ? 1 : 1 - Math.Exp(-k * s) * (Math.Cos(wd * s) + k / wd * Math.Sin(wd * s));
    }

    public DoubleAnimation Hacia(double valor, double? desde = null) => new() { From = desde, To = valor, Duration = TimeSpan.FromSeconds(_dura), EasingFunction = this };
}

/// <summary>Listas que se deslizan con suavidad, rebotan un poco al llegar al final y se desvanecen solo en el espacio libre que las rodea.</summary>
public sealed class Deslizador
{
    /// <summary>Falso si la persona apagó los efectos.</summary>
    public static bool Activo { get; set; } = true;

    public static readonly DependencyProperty SuaveProperty = DependencyProperty.RegisterAttached("Suave", typeof(bool), typeof(Deslizador), new PropertyMetadata(false, (o, e) => { if (o is ScrollViewer s && (bool)e.NewValue) s.SetValue(YoProperty, new Deslizador(s)); }));
    public static bool GetSuave(DependencyObject o) => (bool)o.GetValue(SuaveProperty);
    public static void SetSuave(DependencyObject o, bool v) => o.SetValue(SuaveProperty, v);

    /// <summary>Alto del espacio libre de arriba y de abajo. La lista debe traer ese mismo espacio como margen.</summary>
    public static readonly DependencyProperty BordeProperty = DependencyProperty.RegisterAttached("Borde", typeof(double), typeof(Deslizador), new PropertyMetadata(0.0));
    public static double GetBorde(DependencyObject o) => (double)o.GetValue(BordeProperty);
    public static void SetBorde(DependencyObject o, double v) => o.SetValue(BordeProperty, v);

    private static readonly DependencyProperty YoProperty = DependencyProperty.RegisterAttached("Yo", typeof(Deslizador), typeof(Deslizador));
    public static Deslizador? De(ScrollViewer s) => (Deslizador?)s.GetValue(YoProperty);

    private readonly ScrollViewer _s;
    private readonly TranslateTransform _corrido = new();
    private double _meta, _empuje;
    private bool _anda;
    private TimeSpan _antes;

    /// <summary>Cuándo se movió por última vez con la rueda.</summary>
    public long AMano { get; private set; } = -100000;

    private Deslizador(ScrollViewer s)
    {
        _s = s;
        s.PreviewMouseWheel += Rueda;
        s.Loaded += (_, _) => Desvanecer();
        s.SizeChanged += (_, _) => Desvanecer();
        s.Unloaded += (_, _) => Parar();
    }

    private ScrollContentPresenter? Lienzo => _s.Template?.FindName("PART_ScrollContentPresenter", _s) as ScrollContentPresenter;

    public void Desvanecer()
    {
        if (Lienzo is not { ActualHeight: > 0 } l) return;
        double b = GetBorde(_s), alto = l.ActualHeight;
        if (!Activo || b <= 0 || alto < b * 3) { l.OpacityMask = null; return; }
        l.OpacityMask = Cristal.Congelar(new LinearGradientBrush([new(Colors.Transparent, 0), new(Colors.Black, b / alto), new(Colors.Black, 1 - b / alto), new(Colors.Transparent, 1)], new Point(0, 0), new Point(0, alto)) { MappingMode = BrushMappingMode.Absolute });      // en puntos: si no, se mide sobre lo dibujado y no sobre la lista
    }

    private void Rueda(object o, MouseWheelEventArgs e)
    {
        // si adentro hay otra lista que se puede mover, manda ella
        for (var d = e.OriginalSource as DependencyObject; d is not null && d != _s; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ScrollViewer { ScrollableHeight: > 0 }) return;
        if (_s.ScrollableHeight <= 0) return;
        e.Handled = true;
        AMano = Environment.TickCount64;
        if (!Activo) { _s.ScrollToVerticalOffset(_s.VerticalOffset - e.Delta * .8); return; }
        double quiere = (_anda ? _meta : _s.VerticalOffset) - e.Delta * .8;
        _meta = Math.Clamp(quiere, 0, _s.ScrollableHeight);
        _empuje = Math.Clamp(_empuje + (_meta - quiere) * .22, -46, 46);
        Andar();
    }

    /// <summary>Lleva la lista hasta un punto.</summary>
    public void Ir(double donde)
    {
        _meta = Math.Clamp(donde, 0, _s.ScrollableHeight);
        if (!Activo) { _s.ScrollToVerticalOffset(_meta); return; }
        Andar();
    }

    private void Andar()
    {
        if (_anda) return;
        _anda = true;
        _antes = TimeSpan.Zero;
        if (_s.Content is UIElement c && c.RenderTransform != _corrido) c.RenderTransform = _corrido;
        CompositionTarget.Rendering += Cuadro;
    }

    private void Parar()
    {
        if (!_anda) return;
        _anda = false;
        CompositionTarget.Rendering -= Cuadro;
        (_corrido.Y, _empuje) = (0, 0);
    }

    private void Cuadro(object? o, EventArgs e)
    {
        var t = ((RenderingEventArgs)e).RenderingTime;
        if (t == _antes) return;
        double dt = _antes == TimeSpan.Zero ? 1 / 60.0 : Math.Min(.05, (t - _antes).TotalSeconds);
        _antes = t;
        double va = _s.VerticalOffset, falta = _meta - va;
        bool llego = Math.Abs(falta) < .6 || (falta > 0 && va >= _s.ScrollableHeight - .1);
        _s.ScrollToVerticalOffset(llego ? _meta : va + falta * (1 - Math.Exp(-dt * 15)));
        _empuje *= Math.Exp(-dt * 11);
        _corrido.Y += (_empuje - _corrido.Y) * (1 - Math.Exp(-dt * 26));
        if (llego && Math.Abs(_empuje) < .3 && Math.Abs(_corrido.Y) < .3) Parar();
        if (_empuje != 0 || _corrido.Y != 0) Cristal.Avisar();
    }
}

/// <summary>Las pestañas: una caja que se desliza hasta la elegida, y el contenido que entra con suavidad desde ese lado.</summary>
public static class Pestaneo
{
    private static readonly Resorte Mueve = new(.78, 420), Entra = new(.95, 320);

    public static readonly DependencyProperty ActivoProperty = DependencyProperty.RegisterAttached("Activo", typeof(bool), typeof(Pestaneo), new PropertyMetadata(false, (o, e) => { if (o is TabControl t && (bool)e.NewValue) Poner(t); }));
    public static bool GetActivo(DependencyObject o) => (bool)o.GetValue(ActivoProperty);
    public static void SetActivo(DependencyObject o, bool v) => o.SetValue(ActivoProperty, v);

    private static void Poner(TabControl t)
    {
        int antes = 0;
        t.Loaded += (_, _) => Colocar(t, false);
        t.SizeChanged += (_, _) => Colocar(t, false);
        t.SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, t) || !t.IsLoaded || t.SelectedIndex < 0) return;
            Colocar(t, true);
            if (t.Template.FindName("PART_SelectedContentHost", t) is ContentPresenter c && antes != t.SelectedIndex) Cambiar(c, t.SelectedIndex > antes);
            antes = t.SelectedIndex;
        };
    }

    private static void Colocar(TabControl t, bool moviendo)
    {
        if (t.Template?.FindName("Caja", t) is Border { Parent: FrameworkElement zona } caja) Colocar(caja, t.SelectedIndex, t.Items.Count, zona.ActualWidth, moviendo);
    }

    /// <summary>Todas las pestañas miden lo mismo: la caja va a la que toca.</summary>
    public static void Colocar(Border caja, int cual, int cuantas, double ancho, bool moviendo)
    {
        if (ancho <= 0 || cuantas == 0 || cual < 0) return;
        double w = ancho / cuantas;
        caja.Width = w;
        if (caja.RenderTransform is not TranslateTransform { IsFrozen: false } m) caja.RenderTransform = m = new TranslateTransform();
        if (moviendo && Deslizador.Activo) m.BeginAnimation(TranslateTransform.XProperty, Mueve.Hacia(w * cual));
        else { m.BeginAnimation(TranslateTransform.XProperty, null); m.X = w * cual; }
    }

    public static void Cambiar(FrameworkElement c, bool haciaAdelante)
    {
        if (!Deslizador.Activo) return;
        var m = new TranslateTransform();
        c.RenderTransform = m;
        var a = Entra.Hacia(0, haciaAdelante ? 28 : -28);
        a.Completed += (_, _) => Cristal.Avisar();
        m.BeginAnimation(TranslateTransform.XProperty, a);
        c.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
    }
}

/// <summary>Un botón que solo responde si se mantiene presionado. Evita lanzar algo sin querer en pleno show.</summary>
public sealed class BotonSostenido : ButtonBase
{
    private const int Ms = 650;
    public static readonly RoutedEvent SostenidoEvent = EventManager.RegisterRoutedEvent("Sostenido", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(BotonSostenido));
    public event RoutedEventHandler Sostenido { add => AddHandler(SostenidoEvent, value); remove => RemoveHandler(SostenidoEvent, value); }
    public static readonly DependencyProperty ProgresoProperty = DependencyProperty.Register(nameof(Progreso), typeof(double), typeof(BotonSostenido), new PropertyMetadata(0.0, (o, _) => ((BotonSostenido)o).Llenar()));
    public double Progreso { get => (double)GetValue(ProgresoProperty); set => SetValue(ProgresoProperty, value); }
    private int _vez;
    private readonly RectangleGeometry _corte = new(Rect.Empty);

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("Lleno") is Border b) b.Clip = _corte;
    }

    private void Llenar() => _corte.Rect = Progreso <= 0 ? Rect.Empty : new Rect(0, 0, ActualWidth * Progreso, ActualHeight);

    public BotonSostenido()
    {
        Stylus.SetIsPressAndHoldEnabled(this, false);
        ClickMode = ClickMode.Release;
    }

    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsPressedChanged(e);
        int vez = ++_vez;
        if (!IsPressed) { BeginAnimation(ProgresoProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(160))); return; }
        var a = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Ms));
        // si la pantalla se demoró, primero se atiende lo que hizo la mano: soltar a tiempo siempre gana
        a.Completed += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            if (vez != _vez || !IsPressed || !IsEnabled) return;
            _vez++;
            BeginAnimation(ProgresoProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)));
            RaiseEvent(new RoutedEventArgs(SostenidoEvent, this));
        });
        BeginAnimation(ProgresoProperty, a);
    }
}
