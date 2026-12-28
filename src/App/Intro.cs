using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace LanzadorSmpte;

/// <summary>
/// La animación de entrada: la línea cruza la pantalla, deja el logo y de su golpe salen las letras.
/// Se dibuja con trazos en cada cuadro, no es un video: queda nítida a cualquier tamaño de ventana.
/// Las medidas son de un lienzo de 1280 x 720 que se ajusta a la ventana; la línea llega hasta los bordes.
/// </summary>
public sealed class Intro : FrameworkElement
{
    /// <summary>Segundos: lo que tarda la línea en cruzar, cuándo salen las letras, cuánto tardan en abrirse, cuándo pasa el reflejo y cuándo termina.</summary>
    private const double Cruce = .90, Letras = .36, Abre = .40, Reflejo = .92, Fin = 1.80;
    private static readonly Color Verde = Efectos.Neon, Claro = Color.FromRgb(0xE9, 0xFF, 0xF2);

    // las letras de docs/cueline.svg, ya como contorno
    private static readonly Geometry Texto = Congelar(Geometry.Parse("F0M746.16 442.48L734.98 442.48L734.98 430.82L746.16 430.82L746.16 442.48ZM647.26 520.73L647.26 436.65L636.08 436.65L636.08 531.91L726.96 531.91L726.96 520.73L647.26 520.73ZM445.57 454.39L372.18 454.39Q371.93 454.39 371.72 454.40Q371.70 454.72 371.70 455.12L371.70 513.44Q371.70 513.84 371.72 514.16Q371.93 514.17 372.18 514.17L445.57 514.17L445.57 531.66L372.18 531.66Q368.42 531.66 365.31 530.60Q361.60 529.33 358.99 526.65Q354.20 521.74 354.20 513.44L354.20 455.12Q354.20 446.82 358.99 441.91Q361.60 439.23 365.31 437.96Q368.42 436.89 372.18 436.89L445.57 436.89L445.57 454.39ZM475.70 513.44L475.70 455.12L458.20 455.12L458.20 513.44Q458.20 521.74 462.99 526.65Q465.61 529.33 469.31 530.60Q472.42 531.66 476.19 531.66L516.04 531.66Q519.80 531.66 522.91 530.60Q526.62 529.33 529.23 526.65Q534.02 521.74 534.02 513.44L534.02 455.12L516.52 455.12L516.52 513.44Q516.52 513.84 516.50 514.16Q516.29 514.17 516.04 514.17L476.19 514.17Q475.93 514.17 475.73 514.16Q475.70 513.84 475.70 513.44ZM746.16 531.91L746.16 455.12L734.98 455.12L734.98 531.91L746.16 531.91ZM621.50 531.66L564.15 531.66Q560.36 531.66 557.24 530.62Q553.50 529.38 550.86 526.73Q548.21 524.09 546.97 520.35Q545.93 517.23 545.93 513.44L545.93 473.59Q545.93 469.80 546.97 466.68Q548.21 462.94 550.86 460.29Q553.50 457.65 557.24 456.40Q560.36 455.36 564.15 455.36L603.03 455.36Q611.45 455.36 616.43 460.22Q619.14 462.86 620.42 466.61Q621.50 469.76 621.50 473.59L621.50 502.99L563.42 502.99L563.42 513.44Q563.42 513.84 563.45 514.14Q563.75 514.17 564.15 514.17L621.50 514.17L621.50 531.66ZM760.74 531.91L760.74 455.36L820.76 455.36Q828.26 455.36 832.50 459.51Q836.80 463.70 836.80 471.16L836.80 531.91L825.62 531.91L825.62 471.16Q825.62 468.41 824.69 467.50Q824.32 467.14 823.60 466.90Q822.49 466.54 820.76 466.54L771.92 466.54L771.92 531.91L760.74 531.91ZM865.47 531.91L926.22 531.91L926.22 520.73L865.47 520.73Q863.89 520.73 862.88 520.39Q862.26 520.19 861.95 519.88Q861.64 519.56 861.43 518.95Q861.10 517.94 861.10 516.36L861.10 499.59L926.22 499.59L926.22 471.16Q926.22 463.78 922.14 459.60Q918.01 455.36 910.67 455.36L865.47 455.36Q858.14 455.36 854.00 459.60Q849.92 463.78 849.92 471.16L849.92 516.36Q849.92 523.65 854.05 527.78Q858.18 531.91 865.47 531.91ZM861.10 488.41L861.10 471.16Q861.10 469.49 861.45 468.42Q861.67 467.75 862.00 467.41Q862.85 466.54 865.47 466.54L910.67 466.54Q913.30 466.54 914.14 467.41Q914.48 467.75 914.70 468.42Q915.04 469.49 915.04 471.16L915.04 488.41L861.10 488.41ZM604.00 485.49L563.42 485.49L563.42 473.59Q563.42 473.19 563.45 472.88Q563.75 472.86 564.15 472.86L603.03 472.86Q603.58 472.86 603.98 472.90Q604.00 473.20 604.00 473.59L604.00 485.49Z"));

    // cada resplandor es una suma de trazos casi transparentes, cada vez más anchos
    private static readonly Pen Cuerpo = Trazo(Verde, 1, 18.2, true), Tubo = Trazo(Verde, .027, 13, false), Borde = Trazo(Claro, .085, 2.2, true);
    private static readonly Pen[] LuzLogo = [.. Enumerable.Range(0, 10).Select(j => Trazo(Verde, .014, 20 + j * 2.8, true))];
    private static readonly Pen[] LuzCola = [.. Enumerable.Range(0, 16).Select(j => Trazo(Verde, .024, 20 + j * 2.6, true))];
    private static readonly (double Ancho, double Alfa)[] LuzReflejo = [(2.2, .95), (5, .10), (8, .08), (11, .07), (14, .06), (17, .05), (20, .04)];
    private static readonly (double X, double Y, double Vida, double Inicio, double Grosor)[] Chispas = Sortear();

    private readonly DrawingVisual _dibujo = new();
    private readonly Stopwatch _reloj = new();
    private Action<string>? _fin;
    private double _t, _antes;
    private int _cuadros;

    public Intro()
    {
        ClipToBounds = true;
        AddVisualChild(_dibujo);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int i) => _dibujo;

    public void Empezar(Action<string> fin)
    {
        Detener();
        (_fin, _t, _antes, _cuadros) = (fin, 0, 0, 0);
        _reloj.Restart();
        CompositionTarget.Rendering += Cuadro;
    }

    /// <summary>Deja quieto el último cuadro, para que se desvanezca.</summary>
    public void Detener() { CompositionTarget.Rendering -= Cuadro; _reloj.Stop(); }

    public void Limpiar() { using var _ = _dibujo.RenderOpen(); }

    private void Cuadro(object? s, EventArgs e)
    {
        // al abrir, la app está ocupada: una pausa larga frena la animación en vez de saltarse un pedazo
        double ahora = _reloj.Elapsed.TotalSeconds;
        _t += Math.Min(ahora - _antes, .06);
        _antes = ahora;
        if (_t >= Fin)
        {
            Detener();
            _fin?.Invoke($"{_cuadros} cuadros en {ahora:0.0} s");
            return;
        }
        _cuadros++;
        Mostrar(_t);
    }

    /// <summary>Dibuja un instante de la animación.</summary>
    public void Mostrar(double t)
    {
        using var c = _dibujo.RenderOpen();
        double w = ActualWidth, h = ActualHeight;
        if (w < 8 || h < 8) return;
        double e = Math.Min(w / 1280, h / 720), dx = (w - 1280 * e) / 2, dy = (h - 720 * e) / 2;
        c.PushTransform(new MatrixTransform(e, 0, 0, e, dx, dy));
        DibujarLinea(c, t, new Recorrido(-dx / e, 1280 + dx / e));
        if (t > Letras) DibujarLetras(c, t);
        c.Pop();
    }

    private static void DibujarLinea(DrawingContext c, double t, Recorrido r)
    {
        double punta = r.Largo * t / Cruce;
        if (r.Tramo(r.InicioLogo, Math.Min(punta, r.FinLogo)) is { } logo)
        {
            foreach (var p in LuzLogo) c.DrawGeometry(null, p, logo);
            c.DrawGeometry(null, Cuerpo, logo);
        }
        if (punta - 1000 >= r.Largo) return;
        // la cola: cada capa es más corta que la anterior, y al sumarse se apaga hacia atrás
        void Capas(int n, double largo, double curva, double extra, double lado, Func<int, Pen> pluma)
        {
            for (int j = 0; j < n; j++)
                if (r.Tramo(punta - largo * Math.Pow(1 - (double)j / n, curva) - extra, punta, lado) is { } g) c.DrawGeometry(null, pluma(j), g);
        }
        Capas(26, 1000, 1.6, 0, 0, _ => Tubo);
        Capas(LuzCola.Length, 620, 1.6, 12, 0, j => LuzCola[j]);
        Capas(26, 1000, 1.7, 6, -7.6, _ => Borde);
        Capas(26, 1000, 1.7, 6, 7.6, _ => Borde);
        if (punta < r.Largo) c.DrawEllipse(Halo((.92, 0), (.47, .16), (.20, .45)), null, r.Punto(punta), 46, 46);
    }

    private static void DibujarLetras(DrawingContext c, double t)
    {
        double k = t - Letras, r = 330 * (1 - Math.Pow(1 - Lim(k / Abre), 2.2)) + 6, izq = 640 - r, der = 640 + r;
        const double f = 70;
        Brush Abierto(double a) => Franja(Verde, (izq - f, 0), (izq, a), (der, a), (der + f, 0));
        void Contorno(Brush b, double ancho) => c.DrawGeometry(null, Congelar(new Pen(b, ancho) { LineJoin = ancho < 3 ? PenLineJoin.Miter : PenLineJoin.Round }), Texto);

        // el frente que las abre va encendido y se calma
        double s = Lim((k - Abre * .55) / .42), fuerza = 1 - s * s * (3 - 2 * s);
        if (fuerza > 0)
        {
            var luz = Franja(Verde, (izq - f, 0), (izq + 10, .043 * fuerza), (640, .016 * fuerza), (der - 10, .043 * fuerza), (der + f, 0));
            for (int j = 0; j < 10; j++) Contorno(luz, 3 + j * 3.8);
        }
        var tenue = Abierto(.014);
        for (int j = 0; j < 9; j++) Contorno(tenue, 3 + j * 2.6);
        c.DrawGeometry(Abierto(1), null, Texto);
        if (fuerza > 0) Contorno(Franja(Claro, (izq - f, 0), (izq + 20, fuerza), (640 - r * .25, .25 * fuerza), (640 + r * .25, .25 * fuerza), (der - 20, fuerza), (der + f, 0)), 2.2);

        // un reflejo que las recorre
        double b = (t - Reflejo) / .42;
        if (b is > 0 and < 1)
        {
            double x = 260 + b * 760;
            foreach (var (ancho, alfa) in LuzReflejo) Contorno(Franja(ancho < 3 ? Claro : Verde, (x - 120, 0), (x, alfa), (x + 60, 0)), ancho);
        }

        // el destello y sus chispas
        double d = k / .34;
        if (d < 1)
        {
            double radio = 190 * (.45 + 1.25 * (1 - Math.Pow(1 - d, 3))), a = Math.Pow(1 - d, 1.6);
            c.DrawEllipse(Halo((a, 0), (.55 * a, .12), (.235 * a, .42)), null, new Point(640, 512), radio, radio / 2);
        }
        foreach (var q in Chispas)
        {
            double u = (k - q.Inicio) / q.Vida;
            if (u is <= 0 or >= 1) continue;
            Point Donde(double v) { double z = (1 - Math.Exp(-3.2 * v)) / 3.2; return new(640 + q.X * z, 512 + q.Y * z + 90 * v * v); }
            Point p = Donde(u * q.Vida), cola = Donde(Math.Max(0, u * q.Vida - .028));
            double alfa = Math.Pow(1 - u, 1.2);
            c.DrawLine(Trazo(Verde, .16 * alfa, q.Grosor * 5, true), cola, p);
            c.DrawLine(Trazo(Claro, alfa, q.Grosor, true), cola, p);
        }
    }

    private static double Lim(double v) => Math.Clamp(v, 0, 1);
    private static T Congelar<T>(T x) where T : Freezable { x.Freeze(); return x; }
    private static Color Con(Color c, double alfa) => Color.FromArgb((byte)(255 * Lim(alfa)), c.R, c.G, c.B);

    private static Pen Trazo(Color c, double alfa, double ancho, bool redondo)
    {
        var tapa = redondo ? PenLineCap.Round : PenLineCap.Flat;
        return Congelar(new Pen(new SolidColorBrush(Con(c, alfa)), ancho) { LineJoin = PenLineJoin.Round, StartLineCap = tapa, EndLineCap = tapa });
    }

    /// <summary>Un color que cambia de fuerza de izquierda a derecha.</summary>
    private static LinearGradientBrush Franja(Color c, params (double X, double Alfa)[] paradas)
    {
        double a = paradas[0].X, b = paradas[^1].X;
        return Congelar(new LinearGradientBrush(new GradientStopCollection(paradas.Select(p => new GradientStop(Con(c, p.Alfa), (p.X - a) / (b - a)))), new Point(a, 0), new Point(b, 0)) { MappingMode = BrushMappingMode.Absolute });
    }

    /// <summary>Una luz redonda: clara en el centro, verde hacia afuera.</summary>
    private static RadialGradientBrush Halo((double Alfa, double En) centro, (double Alfa, double En) medio, (double Alfa, double En) lejos) => Congelar(new RadialGradientBrush(new GradientStopCollection
    {
        new(Con(Claro, centro.Alfa), centro.En), new(Con(Claro, medio.Alfa), medio.En), new(Con(Verde, lejos.Alfa), lejos.En), new(Con(Verde, 0), 1)
    }));

    /// <summary>Las mismas chispas cada vez.</summary>
    private static (double, double, double, double, double)[] Sortear()
    {
        uint n = 2463534242;
        double Azar() { n ^= n << 13; n ^= n >> 17; n ^= n << 5; return n / 4294967296.0; }
        var r = new (double, double, double, double, double)[96];
        for (int i = 0; i < r.Length; i++)
        {
            double angulo = Azar() * 2 * Math.PI, v = 260 + Math.Pow(Azar(), 1.5) * 980, vida = .3 + Azar() * .55, inicio = Azar() * .12;
            r[i] = (Math.Cos(angulo) * v * 1.35, Math.Sin(angulo) * v * .55 - 30, vida, inicio, .9 + Azar() * 1.2);
        }
        return r;
    }

    /// <summary>El camino de la línea, de borde a borde. Los puntos se nombran por su distancia desde el inicio.</summary>
    private sealed class Recorrido
    {
        private readonly Point[] _p;
        private readonly double[] _s;

        public Recorrido(double izq, double der)
        {
            _p = [new(izq - 20, 369), new(432, 369), new(432, 283), new(555, 283), new(555, 197), new(640, 197), new(640, 369), new(726, 369), new(726, 283), new(848, 283), new(848, 369), new(der + 20, 369)];
            _s = new double[_p.Length];
            for (int i = 1; i < _p.Length; i++) _s[i] = _s[i - 1] + (_p[i] - _p[i - 1]).Length;
        }

        public double Largo => _s[^1];
        public double InicioLogo => _s[2];
        public double FinLogo => _s[9];

        private Vector Direccion(int i) => (_p[i + 1] - _p[i]) / (_s[i + 1] - _s[i]);
        private static Vector Normal(Vector d) => new(-d.Y, d.X);

        public Point Punto(double a)
        {
            int i = 0;
            while (i < _p.Length - 2 && _s[i + 1] <= a) i++;
            return _p[i] + Direccion(i) * (a - _s[i]);
        }

        /// <summary>El trazo entre dos distancias, corrido hacia un lado. Por fuera dobla en curva; por dentro, en esquina.</summary>
        public Geometry? Tramo(double a, double b, double lado = 0)
        {
            (a, b) = (Math.Max(a, 0), Math.Min(b, Largo));
            if (b - a < .5) return null;
            var g = new StreamGeometry();
            bool vacio = true;
            using (var x = g.Open())
                for (int i = 0; i < _p.Length - 1; i++)
                {
                    double s0 = _s[i], s1 = _s[i + 1], quita0 = 0, quita1 = 0;
                    if (s1 <= a || s0 >= b) continue;
                    Vector d = Direccion(i), n = Normal(d), otra = default;
                    bool fuera = false;
                    if (lado != 0 && i > 0 && Normal(Direccion(i - 1)) * d * lado > 0) quita0 = Math.Abs(lado);
                    if (lado != 0 && i < _p.Length - 2)
                    {
                        otra = Normal(Direccion(i + 1));
                        if (otra * d * lado < 0) quita1 = Math.Abs(lado); else fuera = true;
                    }
                    double u = Math.Max(a - s0, quita0), v = Math.Min(b - s0, s1 - s0 - quita1);
                    if (v < u) continue;
                    if (vacio) x.BeginFigure(_p[i] + d * u + n * lado, false, false); else x.LineTo(_p[i] + d * u + n * lado, true, true);
                    vacio = false;
                    x.LineTo(_p[i] + d * v + n * lado, true, true);
                    if (!fuera || b <= s1) continue;
                    x.LineTo(_p[i + 1] + (n * .866 + otra * .5) * lado, true, true);
                    x.LineTo(_p[i + 1] + (n * .5 + otra * .866) * lado, true, true);
                }
            return vacio ? null : Congelar(g);
        }
    }
}
