using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LanzadorSmpte.Nucleo;

namespace LanzadorSmpte;

/// <summary>La canción de principio a fin, con sus cues y por dónde va. Se dibuja entera en cada paso: son pocos trazos.</summary>
public sealed class LineaTiempo : FrameworkElement
{
    private const double AltoFicha = 42, Paso = AltoFicha + 4;
    private sealed record Marca(Cue Q, double Seg, FormattedText Texto, FormattedText TextoOscuro, FormattedText Hora);
    private sealed record Ficha(Marca M, int Carril, double X, double Ancho);

    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-CO");
    private static Brush P(string c) => MainWindow.Pincel(c);
    private static readonly Brush Hueco = P("#73050C09"), Apagado = P("#3A4540"), Pendiente = P("#8A6A2C"), Actual = P("#5CEB9A"), Sigue = P("#F1F6F3"), Mal = P("#9C4048"), Paso1 = P("#2E6B4B"), Falta = P("#55665D"), Suave = P("#BACBC1"), Tinta = P("#07301A");
    private static readonly Pen Filo = Cristal.Congelar(new Pen(P("#40FFFFFF"), 1));

    private Cancion? _c;
    private int _fps;
    private double _largo, _fin, _va = -1, _pliegue;
    private bool _conFin;
    private string? _cue, _sigue;
    private Marca[] _marcas = [];
    private List<Ficha> _fichas = [];
    private object? _huella;
    private readonly List<(Rect R, Cue Q)> _zonas = [];
    /// <summary>La marca de cada cue. Sirve para tomar los que están tan juntos que su nombre no cabe.</summary>
    private readonly List<(Rect R, Cue Q)> _barras = [];
    private Typeface? _letra, _cifras;

    /// <summary>Alto de la línea cuando está completa. Decide cuántas filas de nombres caben.</summary>
    public double Lleno { get; set; } = 200;
    /// <summary>De 0, completa, a 1, encogida.</summary>
    public double Pliegue { get => _pliegue; set { if (_pliegue == value) return; _pliegue = value; InvalidateVisual(); } }
    public HashSet<string> Fallas { get; set; } = [];
    /// <summary>Tocaron el nombre de un cue. Lleva el lugar donde está, dentro de este elemento.</summary>
    public event Action<Cue, Rect>? Elegido;
    /// <summary>Arrastraron un cue hasta otra distancia del inicio, en cuadros. Solo si alguien lo escucha se puede arrastrar.</summary>
    public event Action<Cue, long>? Movido;
    private const double Umbral = 6;       // menos que eso es un toque
    private (Cue Q, Rect R, double X)? _apoyado;
    private double? _mueve;                // segundos donde va el cue que se arrastra
    public bool Arrastrando => _mueve is not null;
    public void Cancelar() { (_apoyado, _mueve) = (null, null); if (IsMouseCaptured) ReleaseMouseCapture(); InvalidateVisual(); }

    private FormattedText T(string t, double tam, Brush color, bool cifras = false) => new(t, Es, FlowDirection.LeftToRight,
        cifras ? _cifras ??= new((FontFamily)FindResource("Numeros"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal)
               : _letra ??= new((FontFamily)FindResource("Interfaz"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), tam, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>va: segundos desde el inicio de la canción; negativo si no está sonando. fin: su hora final, si se conoce.</summary>
    public void Poner(Cancion c, EstadoSmpte e, double va, double? fin)
    {
        bool viva = va >= 0;
        if (!ReferenceEquals(_c, c) || _fps != e.Fps)
        {
            (_c, _fps) = (c, e.Fps);
            _marcas = [.. c.Cues.Select(q => { double s = Tc.Parse(q.Desfase).Segundos(e.Fps); string n = q.Nombre == "" ? "Cue" : q.Nombre; return new Marca(q, s, T(n, 16, Sigue), T(n, 16, Tinta), T($"+{(int)s / 60:00}:{(int)s % 60:00}", 14, Suave, true)); }).OrderBy(m => m.Seg)];
            foreach (var m in _marcas) foreach (var t in new[] { m.Texto, m.TextoOscuro }) (t.MaxTextWidth, t.MaxLineCount, t.Trimming) = (240, 1, TextTrimming.CharacterEllipsis);
        }
        _conFin = !string.IsNullOrWhiteSpace(c.Duracion);
        _fin = (fin ?? 0) - Tc.Parse(c.Inicio).Segundos(e.Fps);
        // sin hora final, la línea llega un poco después del último cue y crece de a medio minuto si la canción sigue
        double ultimo = _marcas.Length > 0 ? _marcas[^1].Seg : 0;
        // mientras se arrastra, la escala no cambia
        if (_apoyado is null) _largo = Math.Max(1, _conFin && _fin > 0 ? _fin : Math.Max(ultimo + 30, ((int)(Math.Max(va, 0) / 30) + 2) * 30));
        (_va, _cue, _sigue) = (va, viva ? e.CueActual : null, viva ? e.Siguiente?.Id : null);
        InvalidateVisual();
    }

    private void Repartir()
    {
        int carriles = (int)Math.Clamp((Lleno - 58 - 46) / Paso, 1, 3);
        var huella = (_marcas, _largo, ActualWidth, carriles, _cue, _sigue);
        if (huella.Equals(_huella)) return;
        _huella = huella;
        var ocupado = Enumerable.Range(0, carriles).Select(_ => new List<(double, double)>()).ToArray();
        _fichas = [];
        // cada nombre va donde quepa; primero el actual y el siguiente, para que nunca falten
        foreach (var m in _marcas.OrderBy(m => m.Q.Id == _cue ? 0 : m.Q.Id == _sigue ? 1 : 2))
        {
            double w = m.Texto.Width + 28, x = Math.Max(0, Math.Min(ActualWidth * m.Seg / _largo, ActualWidth - w));
            int k = Array.FindIndex(ocupado, l => l.TrueForAll(o => x >= o.Item2 + 6 || o.Item1 >= x + w + 6));
            if (k >= 0) ocupado[k].Add((x, x + w));
            _fichas.Add(new(m, k, x, w));
        }
        _fichas.Sort((a, b) => a.M.Seg.CompareTo(b.M.Seg));
    }

    private Brush Tono(Marca m) => !m.Q.Activo ? Apagado : m.Q.Pendiente ? Pendiente : m.Q.Id == _cue ? Actual : m.Q.Id == _sigue ? Sigue : Fallas.Contains(m.Q.Id) ? Mal : m.Seg < _va ? Paso1 : Falta;

    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight, f = _pliegue;
        if (_c is null || w < 60 || h < 24) return;
        d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        Repartir();
        _zonas.Clear();
        _barras.Clear();
        double pie = 54 + (26 - 54) * f, nombres = Math.Clamp(1 - f * 2.2, 0, 1);
        double arriba = Paso * (_fichas.Select(x => x.Carril).DefaultIfEmpty(0).Max() + 1) * (1 - f);
        double y = arriba + 8, alto = Math.Max(6, h - y - pie - 8), x = Math.Clamp(_va / _largo, 0, 1) * w;
        d.DrawRoundedRectangle(Hueco, null, new Rect(0, y, w, alto), 8, 8);
        if (_va > 0)
        {
            d.PushOpacity(.62);
            d.PushClip(new RectangleGeometry(new Rect(0, y, w, alto), 8, 8));
            d.DrawRectangle(MainWindow.Pincel(_c.Color), null, new Rect(0, y, x, alto));
            d.Pop();
            d.Pop();
        }
        var fichas = _fichas;
        if (_mueve is { } va && _apoyado is { } ap)
        {
            // el que se arrastra va encima de los demás
            fichas = [.. _fichas.Where(k => k.M.Q.Id != ap.Q.Id)];
            if (_fichas.Find(k => k.M.Q.Id == ap.Q.Id) is { } mio) fichas.Add(mio with { M = mio.M with { Seg = va }, X = Math.Clamp(mio.X + (va - mio.M.Seg) / _largo * w, 0, Math.Max(0, w - mio.Ancho)) });
        }
        foreach (var k in fichas)
        {
            double fx = Math.Min(k.M.Seg / _largo * w, w - 4), desde = nombres > .3 && k.Carril >= 0 ? Math.Min(Paso * k.Carril + AltoFicha, y - 6) : y - 6;
            d.DrawRectangle(Tono(k.M), null, new Rect(fx, desde, 4, y + alto + 8 - desde));
            if (Movido is not null) _barras.Add((new Rect(fx - 6, y - 8, 16, alto + 16), k.M.Q));
        }
        if (_va >= 0)
        {
            d.DrawRoundedRectangle(Brushes.White, null, new Rect(x - 2, y - 12, 4, alto + 24), 2, 2);
            d.DrawEllipse(Brushes.White, null, new Point(x, y - 10), 8, 8);
        }
        if (nombres > 0)
        {
            d.PushOpacity(nombres);
            double libre = 0;
            foreach (var k in fichas)
            {
                if (k.Carril >= 0)
                {
                    var r = new Rect(k.X, Paso * k.Carril, k.Ancho, AltoFicha);
                    var texto = k.M.Q.Activo && !k.M.Q.Pendiente && (k.M.Q.Id == _cue || k.M.Q.Id == _sigue) ? k.M.TextoOscuro : k.M.Texto;
                    d.PushOpacity(k.M.Q.Activo ? 1 : .6);
                    d.DrawRoundedRectangle(Tono(k.M), Filo, Rect.Inflate(r, -.5, -.5), 9, 9);
                    d.DrawText(texto, new Point(r.X + 14, r.Y + (AltoFicha - texto.Height) / 2));
                    d.Pop();
                    if (nombres > .5) _zonas.Add((r, k.M.Q));
                }
                // horas bajo la línea, solo las que caben
                double hx = Math.Max(0, Math.Min(k.M.Seg / _largo * w, w - k.M.Hora.Width));
                if (hx < libre) continue;
                libre = hx + k.M.Hora.Width + 12;
                d.DrawText(k.M.Hora, new Point(hx, h - pie + 8));
            }
            d.Pop();
        }
        if (_mueve is { } donde)
        {
            var t = T((_apoyado is { } sin && _fichas.Find(k => k.M.Q.Id == sin.Q.Id) is { Carril: < 0 } oculto ? oculto.M.Q.Nombre + "  " : "") + "+" + Tc.DeCuadros(Cuadros(donde), _fps), 20, Tinta, true);
            double tx = Math.Clamp(donde / _largo * w - t.Width / 2 - 10, 0, Math.Max(0, w - t.Width - 20)), ty = y + (alto - t.Height - 10) / 2;
            d.DrawRoundedRectangle(Sigue, null, new Rect(tx, ty, t.Width + 20, t.Height + 10), 8, 8);
            d.DrawText(t, new Point(tx + 10, ty + 5));
        }
        static string M(double s) => $"{(int)s / 60}:{(int)s % 60:00}";
        var izq = T(_va >= 0 ? $"Van {M(_va)}" : _marcas.Length == 1 ? "1 cue" : $"{_marcas.Length} cues", 15, Suave);
        d.DrawText(izq, new Point(0, h - izq.Height));
        if (!_conFin) return;
        var der = T(_va >= 0 ? $"Faltan {M(Math.Max(0, _fin - _va))}" : $"Dura {M(_fin)}", 15, Suave);
        d.DrawText(der, new Point(w - der.Width, h - der.Height));
    }

    /// <summary>Lo que hay bajo el mouse: primero los nombres y después la marca más cercana.</summary>
    private (Rect R, Cue Q)? En(Point p)
    {
        int i = _zonas.FindLastIndex(z => z.R.Contains(p));
        if (i >= 0) return _zonas[i];
        var cerca = _barras.FindAll(z => z.R.Contains(p));
        return cerca.Count == 0 ? null : cerca.MinBy(z => Math.Abs(z.R.X + z.R.Width / 2 - p.X));
    }

    internal Rect? Barra(string cue) => _barras.Find(z => z.Q.Id == cue) is { Q: not null } z ? z.R : null;
    /// <summary>Dónde está el nombre de un cue, si cabe en la línea.</summary>
    internal Rect? Lugar(string cue) => _zonas.Find(z => z.Q.Id == cue) is { Q: not null } z ? z.R : null;

    private long Cuadros(double seg) => (long)Math.Round(seg * _fps);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        if (En(p) is not { } z) return;
        e.Handled = true;
        _apoyado = (z.Q, z.R, p.X);
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_apoyado is not { } a) { Cursor = En(p) is null ? null : Cursors.Hand; return; }
        double corrido = p.X - a.X;
        if (Movido is null || _mueve is null && Math.Abs(corrido) < Umbral || ActualWidth < 60) return;
        // entre el inicio y el último cuadro de la canción
        double tope = _fin > 0 ? _fin - 1.0 / _fps : _largo;
        _mueve = Math.Clamp(Tc.Parse(a.Q.Desfase).Segundos(_fps) + corrido / ActualWidth * _largo, 0, Math.Max(0, tope));
        Cursor = Cursors.SizeWE;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_apoyado is not { } a) return;
        e.Handled = true;
        var hasta = _mueve;
        bool encima = a.R.Contains(e.GetPosition(this));
        Cancelar();
        if (hasta is { } s) Movido?.Invoke(a.Q, Cuadros(s));
        else if (encima) Elegido?.Invoke(a.Q, a.R);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { if (_apoyado is not null) Cancelar(); }
}
