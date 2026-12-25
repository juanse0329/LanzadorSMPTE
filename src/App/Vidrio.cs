using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace LanzadorSmpte;

internal sealed class EfectoVidrio : ShaderEffect
{
    private static readonly PixelShader Sombra = new() { UriSource = new Uri("pack://application:,,,/Recursos/vidrio.ps") };
    public static readonly DependencyProperty FormaProperty = RegisterPixelShaderSamplerProperty("Forma", typeof(EfectoVidrio), 0);
    public static readonly DependencyProperty DetrasProperty = RegisterPixelShaderSamplerProperty("Detras", typeof(EfectoVidrio), 1, SamplingMode.Bilinear);
    public static readonly DependencyProperty LugarProperty = DependencyProperty.Register("Lugar", typeof(Point4D), typeof(EfectoVidrio), new UIPropertyMetadata(default(Point4D), PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty MedidasProperty = DependencyProperty.Register("Medidas", typeof(Point4D), typeof(EfectoVidrio), new UIPropertyMetadata(default(Point4D), PixelShaderConstantCallback(1)));
    public static readonly DependencyProperty LucesProperty = DependencyProperty.Register("Luces", typeof(Point4D), typeof(EfectoVidrio), new UIPropertyMetadata(default(Point4D), PixelShaderConstantCallback(2)));

    public EfectoVidrio()
    {
        PixelShader = Sombra;
        UpdateShaderValue(FormaProperty);
        UpdateShaderValue(DetrasProperty);
        UpdateShaderValue(LugarProperty);
        UpdateShaderValue(MedidasProperty);
        UpdateShaderValue(LucesProperty);
    }

    public Brush Detras { set => SetValue(DetrasProperty, value); }
    public Point4D Lugar { get => (Point4D)GetValue(LugarProperty); set => SetValue(LugarProperty, value); }
    public Point4D Medidas { get => (Point4D)GetValue(MedidasProperty); set => SetValue(MedidasProperty, value); }
    public Point4D Luces { get => (Point4D)GetValue(LucesProperty); set => SetValue(LucesProperty, value); }
}

/// <summary>Quita el negro de los cuadros de la entrada, para verlos sobre el degradado de la app.</summary>
internal sealed class SinNegro : ShaderEffect
{
    private static readonly PixelShader Sombra = new() { UriSource = new Uri("pack://application:,,,/Recursos/sinnegro.ps") };
    public static readonly DependencyProperty CuadroProperty = RegisterPixelShaderSamplerProperty("Cuadro", typeof(SinNegro), 0);
    public SinNegro() { PixelShader = Sombra; UpdateShaderValue(CuadroProperty); }
}

/// <summary>
/// La lámina de vidrio que va detrás de un contenido. Refleja la copia pequeña y difuminada del fondo:
/// no captura la pantalla. Solo se vuelve a dibujar si cambia de lugar, de tamaño o de fondo.
/// </summary>
public sealed class Cristal : FrameworkElement
{
    public static readonly DependencyProperty RadioProperty = DependencyProperty.Register(nameof(Radio), typeof(double), typeof(Cristal), new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty VeloProperty = DependencyProperty.Register(nameof(Velo), typeof(double), typeof(Cristal), new FrameworkPropertyMetadata(0.045, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Radio { get => (double)GetValue(RadioProperty); set => SetValue(RadioProperty, value); }
    public double Velo { get => (double)GetValue(VeloProperty); set => SetValue(VeloProperty, value); }
    /// <summary>1.12 sobre el fondo de la app; menos en las ventanas, que van sobre un fondo ya oscurecido.</summary>
    public double Brillo { get; set; } = 1.12;

    /// <summary>Se movió algo sin que cambiara la distribución: un rebote o una ventana que terminó de abrirse.</summary>
    public static event Action? Movido;
    public static void Avisar() => Movido?.Invoke();

    private static readonly Brush Plano = Congelar(new SolidColorBrush(Color.FromArgb(0xE8, 0x17, 0x24, 0x20)));
    private static readonly Brush Reflejo = Congelar(new LinearGradientBrush(Color.FromArgb(0x1C, 255, 255, 255), Color.FromArgb(0x08, 255, 255, 255), 90));
    private static readonly Pen Filo = Lapiz();

    private EfectoVidrio? _efecto;
    private bool _escucha;

    internal static T Congelar<T>(T x) where T : Freezable { x.Freeze(); return x; }
    private static Pen Lapiz() => Congelar(new Pen(new LinearGradientBrush(Color.FromArgb(0x59, 255, 255, 255), Color.FromArgb(0x1A, 255, 255, 255), 90), 1));

    public Cristal()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) => { if (!_escucha) { _escucha = true; LayoutUpdated += Mirar; Movido += Ubicar; } Vestir(); };
        Unloaded += (_, _) => { if (_escucha) { _escucha = false; LayoutUpdated -= Mirar; Movido -= Ubicar; } };
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == Fondo.TexturaProperty && IsLoaded) Vestir();
    }

    private void Vestir()
    {
        if (Fondo.GetTextura(this) is { } t)
        {
            _efecto ??= new EfectoVidrio();
            _efecto.Detras = t;
            Effect = _efecto;
            Ubicar();
        }
        else (Effect, _efecto) = (null, null);
        InvalidateVisual();
    }

    private void Mirar(object? s, EventArgs e) => Ubicar();

    private void Ubicar()
    {
        if (_efecto is null || !IsVisible || ActualWidth < 1 || Fondo.GetRaiz(this) is not { ActualWidth: > 1 } raiz || !raiz.IsAncestorOf(this)) return;
        var p = TransformToAncestor(raiz).Transform(default);
        double w = raiz.ActualWidth, h = raiz.ActualHeight;
        var lugar = new Point4D(p.X / w, p.Y / h, ActualWidth / w, ActualHeight / h);
        var medidas = new Point4D(ActualWidth, ActualHeight, Radio, Brillo);
        var luces = new Point4D(Velo, 1 / w, 1 / h, 0);
        if (_efecto.Lugar != lugar) _efecto.Lugar = lugar;
        if (_efecto.Medidas != medidas) _efecto.Medidas = medidas;
        if (_efecto.Luces != luces) _efecto.Luces = luces;
    }

    protected override void OnRender(DrawingContext d)
    {
        var r = new Rect(0, 0, ActualWidth, ActualHeight);
        if (r.Width < 1 || r.Height < 1) return;
        if (_efecto is not null) { d.DrawRoundedRectangle(Brushes.White, null, r, Radio, Radio); return; }
        d.DrawRoundedRectangle(Plano, null, r, Radio, Radio);
        r.Inflate(-.5, -.5);
        d.DrawRoundedRectangle(Reflejo, Filo, r, Radio, Radio);
    }
}

/// <summary>Un contenido sobre vidrio. Con Luz, el color de la canción entra por el borde izquierdo.</summary>
public class Placa : ContentControl
{
    public static readonly DependencyProperty RadioProperty = DependencyProperty.Register(nameof(Radio), typeof(double), typeof(Placa), new PropertyMetadata(14.0));
    public static readonly DependencyProperty VeloProperty = DependencyProperty.Register(nameof(Velo), typeof(double), typeof(Placa), new PropertyMetadata(0.045));
    public static readonly DependencyProperty LuzProperty = DependencyProperty.Register(nameof(Luz), typeof(Brush), typeof(Placa), new PropertyMetadata(null, (o, e) => o.SetValue(ResplandorProperty, Resplandecer(e.NewValue as Brush))));
    public static readonly DependencyProperty AnchoLuzProperty = DependencyProperty.Register(nameof(AnchoLuz), typeof(double), typeof(Placa), new PropertyMetadata(130.0));
    public static readonly DependencyProperty ResplandorProperty = DependencyProperty.Register(nameof(Resplandor), typeof(Brush), typeof(Placa), new PropertyMetadata(null));
    public double Radio { get => (double)GetValue(RadioProperty); set => SetValue(RadioProperty, value); }
    public double Velo { get => (double)GetValue(VeloProperty); set => SetValue(VeloProperty, value); }
    public Brush? Luz { get => (Brush?)GetValue(LuzProperty); set => SetValue(LuzProperty, value); }
    public double AnchoLuz { get => (double)GetValue(AnchoLuzProperty); set => SetValue(AnchoLuzProperty, value); }
    public Brush? Resplandor => (Brush?)GetValue(ResplandorProperty);

    public static Brush? Resplandecer(Brush? luz)
    {
        if (luz is not SolidColorBrush { Color: var c }) return null;
        GradientStop P(double alfa, double en) => new(Color.FromArgb((byte)(alfa * 255), c.R, c.G, c.B), en);
        return Cristal.Congelar(new LinearGradientBrush([P(.62, 0), P(.40, .12), P(.14, .4), P(0, 1)], new Point(0, 0), new Point(1, 0)));
    }
}
