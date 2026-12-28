using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LanzadorSmpte;

/// <summary>
/// El fondo de la app: un degradado que se calcula una sola vez por tamaño y por canción, y la línea del logo.
/// Guarda aparte una copia pequeña y difuminada, que es lo que reflejan los vidrios. No trabaja en cada cuadro.
/// </summary>
public sealed class Fondo : Grid
{
    /// <summary>Lo que hay detrás de los vidrios que están dentro de un elemento. Sin ella, se dibujan planos.</summary>
    public static readonly DependencyProperty TexturaProperty = DependencyProperty.RegisterAttached("Textura", typeof(ImageBrush), typeof(Fondo), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
    public static ImageBrush? GetTextura(DependencyObject o) => (ImageBrush?)o.GetValue(TexturaProperty);
    public static void SetTextura(DependencyObject o, ImageBrush? v) => o.SetValue(TexturaProperty, v);

    /// <summary>El elemento que la textura cubre completo.</summary>
    public static readonly DependencyProperty RaizProperty = DependencyProperty.RegisterAttached("Raiz", typeof(FrameworkElement), typeof(Fondo), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
    public static FrameworkElement? GetRaiz(DependencyObject o) => (FrameworkElement?)o.GetValue(RaizProperty);
    public static void SetRaiz(DependencyObject o, FrameworkElement? v) => o.SetValue(RaizProperty, v);

    public static readonly Color Reposo = Color.FromRgb(0x1D, 0x5A, 0x70);
    private static readonly (double X, double Y)[] Onda = [(0, .585), (.26, .585), (.26, .235), (.485, .235), (.485, .9), (.705, .9), (.705, .585), (1, .585)];

    private readonly Image _antes = Capa(), _ahora = Capa(), _halo = Capa();
    private readonly Polyline _linea = new() { Stroke = new SolidColorBrush(Color.FromArgb(150, 0x5C, 0xEB, 0x9A)), StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round };
    private readonly Grid _onda = new() { Opacity = 0 };
    private readonly DispatcherTimer _espera = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private Color _cancion = Reposo;
    private bool _activo = true;
    private int _pedido;

    private static Image Capa() => new() { Stretch = Stretch.Fill, IsHitTestVisible = false };

    public Fondo()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _onda.Children.Add(_halo);
        _onda.Children.Add(_linea);
        Children.Add(_antes);
        Children.Add(_ahora);
        Children.Add(_onda);
        _espera.Tick += (_, _) => { _espera.Stop(); _ = Calcular(true); };
        SizeChanged += (_, e) =>
        {
            _linea.Points = [.. Onda.Select(p => new Point(p.X * e.NewSize.Width, p.Y * e.NewSize.Height))];
            _espera.Stop();
            if (_ahora.Source is null) _ = Calcular(true); else _espera.Start();
        };
    }

    /// <summary>El elemento que recibe la textura para que la hereden sus vidrios.</summary>
    public FrameworkElement? Dueno { get; set; }

    public Color Cancion { get => _cancion; set { if (_cancion == value) return; _cancion = value; _ = Calcular(false); } }

    public bool Activo
    {
        get => _activo;
        set
        {
            if (_activo == value) return;
            _activo = value;
            if (value) { _ = Calcular(true); return; }
            _pedido++;
            (_antes.Source, _ahora.Source, _halo.Source) = (null, null, null);
            _linea.Visibility = Visibility.Collapsed;
            if (Dueno is { } d) SetTextura(d, null);
        }
    }

    /// <summary>Muestra la línea del logo. En la entrada aparece al final, poco a poco.</summary>
    public void MostrarOnda(double ms)
    {
        if (ms <= 0) { _onda.BeginAnimation(OpacityProperty, null); _onda.Opacity = 1; }
        else _onda.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)));
    }

    public void OcultarOnda() { _onda.BeginAnimation(OpacityProperty, null); _onda.Opacity = 0; }

    private async Task Calcular(bool seco)
    {
        int w = (int)ActualWidth, h = (int)ActualHeight, pedido = ++_pedido;
        if (!_activo || w < 8 || h < 8) return;
        var c = _cancion;
        var (nitido, borroso, halo) = await Task.Run(() => (Pintar(w, h, 1, c, false), Pintar(w, h, 4, c, true), Halo(w, h, 3)));
        if (pedido != _pedido || !_activo) return;
        _linea.Visibility = Visibility.Visible;
        _halo.Source = halo;
        _antes.Source = seco ? null : _ahora.Source;
        _ahora.Source = nitido;
        _ahora.BeginAnimation(OpacityProperty, seco ? null : new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(700)));
        if (Dueno is not { } d) return;
        var textura = new ImageBrush(borroso) { Stretch = Stretch.Fill };
        textura.Freeze();
        SetTextura(d, textura);
    }

    private static double[] Campana(int n, double centro, double escala, double k)
    {
        var r = new double[n];
        for (int i = 0; i < n; i++) { double v = ((i + .5) / n - centro) * escala; r[i] = Math.Exp(-v * v * k); }
        return r;
    }

    /// <summary>Las luces se separan en ancho y alto: así cada punto cuesta tres multiplicaciones.</summary>
    private static BitmapSource Pintar(int ancho, int alto, int paso, Color c, bool conLinea)
    {
        int w = Math.Max(2, ancho / paso), h = Math.Max(2, alto / paso);
        double a = (double)ancho / alto;
        double[] x1 = Campana(w, .08, a, 2.6), y1 = Campana(h, .02, 1, 2.6), x2 = Campana(w, .97, a, 1.9), y2 = Campana(h, 1, 1, 1.9), x3 = Campana(w, .46, a, 4.5), y3 = Campana(h, 1.08, 1, 4.5);
        double cr = c.R / 255.0 * .3, cg = c.G / 255.0 * .3, cb = c.B / 255.0 * .3;
        var datos = new byte[w * h * 4];
        uint azar = 2463534242;
        for (int y = 0, i = 0; y < h; y++)
            for (int x = 0; x < w; x++, i += 4)
            {
                double u = x1[x] * y1[y], v = x2[x] * y2[y], z = x3[x] * y3[y];
                double r = .055 + .04 * u + cr * v + .035 * z, g = .075 + .27 * u + cg * v + .20 * z, b = .067 + .155 * u + cb * v + .12 * z;
                if (conLinea)
                {
                    double d = Lejos((x + .5) * paso, (y + .5) * paso, ancho, alto), k = .075 * Math.Exp(-d * d / 1100);
                    r += .36 * k; g += .92 * k; b += .60 * k;
                }
                // un ruido menor que un nivel de color, para que el degradado no se vea en franjas
                azar ^= azar << 13; azar ^= azar >> 17; azar ^= azar << 5;
                double ruido = azar / 4294967296.0;
                datos[i] = (byte)Math.Min(255, b * 255 + ruido);
                datos[i + 1] = (byte)Math.Min(255, g * 255 + ruido);
                datos[i + 2] = (byte)Math.Min(255, r * 255 + ruido);
                datos[i + 3] = 255;
            }
        var mapa = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, datos, w * 4);
        mapa.Freeze();
        return mapa;
    }

    private static BitmapSource Halo(int ancho, int alto, int paso)
    {
        int w = Math.Max(2, ancho / paso), h = Math.Max(2, alto / paso);
        var datos = new byte[w * h * 4];
        for (int y = 0, i = 0; y < h; y++)
            for (int x = 0; x < w; x++, i += 4)
            {
                double k = .13 * Math.Exp(-Lejos((x + .5) * paso, (y + .5) * paso, ancho, alto) * .13) * 255;
                (datos[i], datos[i + 1], datos[i + 2], datos[i + 3]) = ((byte)(.60 * k), (byte)(.92 * k), (byte)(.36 * k), (byte)k);
            }
        var mapa = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, datos, w * 4);
        mapa.Freeze();
        return mapa;
    }

    /// <summary>Distancia a la línea del logo.</summary>
    private static double Lejos(double x, double y, double w, double h)
    {
        double menor = double.MaxValue;
        for (int i = 1; i < Onda.Length; i++)
        {
            double ax = Onda[i - 1].X * w, ay = Onda[i - 1].Y * h, bx = Onda[i].X * w, by = Onda[i].Y * h;      // tramos rectos: cada uno es una caja sin ancho
            double dx = Math.Max(Math.Max(Math.Min(ax, bx) - x, 0), x - Math.Max(ax, bx)), dy = Math.Max(Math.Max(Math.Min(ay, by) - y, 0), y - Math.Max(ay, by));
            menor = Math.Min(menor, dx * dx + dy * dy);
        }
        return Math.Sqrt(menor);
    }
}
