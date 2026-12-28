namespace LanzadorSmpte.Nucleo;

/// <summary>Lee SMPTE (LTC) de un audio mono. No reserva memoria mientras trabaja.</summary>
public sealed class LectorLtc(double muestrasPorSegundo)
{
    private const ushort Sincronia = 0xBFFC;
    private readonly double _sr = muestrasPorSegundo;
    private long _pos, _ultimoCruce, _ultimaSincronia = -1;
    private int _nivel, _bits;
    private bool _medio, _enFase;   // en fase: ya se vio dónde empieza un cuadro y no ha habido cortes
    private float _pico, _dc;
    private ulong _bajo;      // bits 0-63 del cuadro
    private ushort _alto;     // bits 64-79

    /// <summary>24, 25 o 30 (29,97 numera los cuadros como 30). Cero si aún no se sabe.</summary>
    public int Fps { get; private set; }

    public void Leer(ReadOnlySpan<float> x, Action<Tc> alLeer)
    {
        if (x.Length == 0) return;
        float suma = 0;
        foreach (var v in x) suma += v;
        _dc += (suma / x.Length - _dc) * (float)Math.Min(1, x.Length / (_sr * 0.2));
        float pico = 0;
        foreach (var v in x) pico = Math.Max(pico, Math.Abs(v - _dc));
        _pico = Math.Max(pico, _pico * (float)Math.Pow(0.5, x.Length / (_sr * 0.1)));
        if (_pico > 0.002f)
        {
            float umbral = _pico * 0.2f;
            for (int i = 0; i < x.Length; i++)
            {
                float v = x[i] - _dc;
                int n = v > umbral ? 1 : v < -umbral ? -1 : 0;
                if (n != 0 && n != _nivel)
                {
                    _nivel = n;
                    Cruce(_pos + i, alLeer);
                }
            }
        }
        _pos += x.Length;
    }

    private void Cruce(long en, Action<Tc> alLeer)
    {
        long d = en - _ultimoCruce;
        _ultimoCruce = en;
        if (d > _sr / 1400 || d < _sr / 8000) { _medio = _enFase = false; _bits = 0; return; }
        bool uno;
        if (d > _sr / 3000) { _medio = false; uno = false; }
        else if (_medio) { _medio = false; uno = true; }
        else { _medio = true; return; }

        _bajo = (_bajo >> 1) | ((ulong)(_alto & 1) << 63);
        _alto = (ushort)((_alto >> 1) | (uno ? 0x8000 : 0));
        _bits++;
        if (_alto != Sincronia) return;
        // Un cuadro tiene 80 bits justos. Con otra cantidad es la unión de dos pedazos, y su hora sería falsa.
        bool entero = _enFase ? _bits == 80 : _bits >= 80;
        (_bits, _enFase) = (0, true);
        if (!entero) { _ultimaSincronia = en; return; }
        if (_ultimaSincronia >= 0)
        {
            double real = _sr / (en - _ultimaSincronia);
            foreach (int f in (ReadOnlySpan<int>)[24, 25, 30])
                if (Math.Abs(real - f) < 0.45) Fps = f;
        }
        _ultimaSincronia = en;
        int G(int b, int mascara) => (int)(_bajo >> b) & mascara;
        var tc = new Tc(G(48, 15) + 10 * G(56, 3), G(32, 15) + 10 * G(40, 7),
                        G(16, 15) + 10 * G(24, 7), G(0, 15) + 10 * G(8, 3));
        if (tc is { H: <= 23, M: <= 59, S: <= 59, F: <= 29 }) alLeer(tc);
    }
}

/// <summary>Genera SMPTE (LTC) continuo, muestra por muestra y sin reservar memoria.</summary>
public sealed class GeneradorLtc
{
    private readonly int _fps;
    private readonly double _mediaCelda;
    private long _cuadro, _muestra;
    private double _limite;
    private UInt128 _bits;
    private int _media;          // 0-159: media celda actual
    private float _nivel = 1;

    public GeneradorLtc(double muestrasPorSegundo, double fps, Tc inicio)
    {
        _fps = (int)Math.Round(fps);
        double real = Math.Abs(fps - 29.97) < 0.001 ? 30 / 1.001 : fps;
        _mediaCelda = muestrasPorSegundo / (real * 160);
        _cuadro = (long)Math.Round(inicio.Segundos(_fps) * _fps);
        _limite = _mediaCelda;
        _bits = Codificar(Ahora());
    }

    private Tc Ahora()
    {
        long c = _cuadro % (86400L * _fps);
        int s = (int)(c / _fps);
        return new Tc(s / 3600, s / 60 % 60, s % 60, (int)(c % _fps));
    }

    private static UInt128 Codificar(Tc t)
    {
        static ulong Bcd(int n, int enBit) => (uint)(n % 10) * (1UL << enBit) + (uint)(n / 10) * (1UL << (enBit + 8));
        ulong v = Bcd(t.F, 0) + Bcd(t.S, 16) + Bcd(t.M, 32) + Bcd(t.H, 48);
        if ((System.Numerics.BitOperations.PopCount(v) + 13) % 2 == 1) v |= 1UL << 27;
        return new UInt128(0xBFFC, v);
    }

    public void Escribir(Span<float> salida)
    {
        for (int i = 0; i < salida.Length; i++)
        {
            while (_muestra >= _limite)
            {
                _media++;
                _limite += _mediaCelda;
                if (_media == 160)
                {
                    _media = 0;
                    _cuadro++;
                    _bits = Codificar(Ahora());
                }
                bool uno = ((_bits >> (_media / 2)) & UInt128.One) != UInt128.Zero;
                if (_media % 2 == 0 || uno) _nivel = -_nivel;
            }
            salida[i] = _nivel;
            _muestra++;
        }
    }
}
