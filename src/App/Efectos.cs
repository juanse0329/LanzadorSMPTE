using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace LanzadorSmpte;

/// <summary>Movimientos y brillos de la guía gráfica. No tocan el hilo del SMPTE.</summary>
public static class Efectos
{
    public static readonly DependencyProperty BrilloProperty = DependencyProperty.RegisterAttached("Brillo", typeof(double), typeof(Efectos), new PropertyMetadata(0.0));
    public static double GetBrillo(DependencyObject o) => (double)o.GetValue(BrilloProperty);
    public static void SetBrillo(DependencyObject o, double v) => o.SetValue(BrilloProperty, v);

    public static readonly Color Neon = Color.FromRgb(0, 255, 0x66), Ambar = Color.FromRgb(0xFF, 0xAA, 0);

    /// <summary>Arranque rápido y frenado seco, sin rebotes.</summary>
    public static DoubleAnimationUsingKeyFrames Hacia(double valor, double ms, double? desde = null)
    {
        var a = new DoubleAnimationUsingKeyFrames();
        if (desde is { } d) a.KeyFrames.Add(new DiscreteDoubleKeyFrame(d, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        a.KeyFrames.Add(new SplineDoubleKeyFrame(valor, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), new KeySpline(0.22, 1, 0.36, 1)));
        return a;
    }

    /// <summary>La línea superior recorre la ventana cuando llega la señal y se recoge cuando se pierde.</summary>
    public static void Senal(FrameworkElement linea, bool hay)
    {
        if (linea.RenderTransform is not ScaleTransform { IsFrozen: false } t) linea.RenderTransform = t = new ScaleTransform(0, 1);
        t.BeginAnimation(ScaleTransform.ScaleXProperty, Hacia(hay ? 1 : 0, hay ? 700 : 250));
    }

    public static void Reloj(TextBlock reloj, bool hay)
    {
        if (reloj.Effect is not DropShadowEffect { IsFrozen: false } e) reloj.Effect = e = new DropShadowEffect { Color = Neon, ShadowDepth = 0, BlurRadius = 20, Opacity = 0 };
        e.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(hay ? 0.4 : 0, TimeSpan.FromMilliseconds(200)));
    }

    public static void Armar(Button b, bool automatico, bool pulso)
    {
        b.Content = automatico ? "AUTOMÁTICO" : "BLOQUEADO";
        b.Background = (Brush)b.FindResource(automatico ? "Bien" : "Aviso");
        SetBrillo(b, automatico ? 1 : 0);
        if (!pulso) return;
        var t = new ScaleTransform(1, 1);
        b.RenderTransform = t;
        t.BeginAnimation(ScaleTransform.ScaleXProperty, Hacia(1, 150, 0.96));
        t.BeginAnimation(ScaleTransform.ScaleYProperty, Hacia(1, 150, 0.96));
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int que, ref int valor, int n);

    /// <summary>Barra de título negra. En Windows 10 queda oscura, sin el tono exacto.</summary>
    public static void Barra(Window w) => w.SourceInitialized += (_, _) =>
    {
        IntPtr h = new WindowInteropHelper(w).Handle;
        int si = 1, fondo = 0x060605, borde = 0x222A1E, texto = 0xEBF0E8;
        try
        {
            DwmSetWindowAttribute(h, 20, ref si, 4);
            DwmSetWindowAttribute(h, 35, ref fondo, 4);
            DwmSetWindowAttribute(h, 34, ref borde, 4);
            DwmSetWindowAttribute(h, 36, ref texto, 4);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    };
}

/// <summary>Fondo de un cue: se llena de izquierda a derecha, con un destello en el borde al dispararse.</summary>
public sealed class Relleno : Grid
{
    public static readonly DependencyProperty AvanceProperty = DependencyProperty.Register(nameof(Avance), typeof(Avance), typeof(Relleno), new PropertyMetadata(null, (o, _) => ((Relleno)o).Poner()));
    public Avance? Avance { get => (Avance?)GetValue(AvanceProperty); set => SetValue(AvanceProperty, value); }

    /// <summary>Cuántas veces ha empezado un llenado. Lo usan las pruebas.</summary>
    public static int Inicios { get; private set; }
    public ScaleTransform? Escala { get; private set; }

    private static Brush Tono(Color c, double alfa) { var b = new SolidColorBrush(Color.FromArgb((byte)(alfa * 255), c.R, c.G, c.B)); b.Freeze(); return b; }

    private void Poner()
    {
        Children.Clear();
        IsHitTestVisible = false;
        (Background, Escala) = (null, null);
        if (Avance is not { } a) return;
        Inicios++;
        var c = a.Bloqueado ? Efectos.Ambar : Efectos.Neon;
        Background = Tono(c, 0.07);
        double desde = a.Desde, segundos = a.Segundos;
        var escala = Escala = new ScaleTransform(desde, 1);
        var lleno = new Grid { Background = Tono(c, 0.2), RenderTransform = escala };
        lleno.Children.Add(new Rectangle { Width = 2, HorizontalAlignment = HorizontalAlignment.Right, Fill = Tono(c, 0.8) });
        Children.Add(lleno);
        Children.Add(new Rectangle { Width = 3, HorizontalAlignment = HorizontalAlignment.Left, Fill = Tono(c, 1) });
        if (segundos > 0) escala.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(desde, 1, TimeSpan.FromSeconds(segundos)));
        if (!a.Nuevo) return;
        var luz = new Rectangle { Width = 70, HorizontalAlignment = HorizontalAlignment.Left, Fill = new LinearGradientBrush(Color.FromArgb(190, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 0) };
        Children.Add(luz);
        luz.BeginAnimation(OpacityProperty, Efectos.Hacia(0, 300, 1));
    }
}
