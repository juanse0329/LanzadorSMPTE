using System.Diagnostics;

namespace LanzadorSmpte.Nucleo;

/// <summary>
/// Cola de audio de un solo escritor y un solo lector, sin bloqueos. También mide si la tarjeta entrega a
/// tiempo: entre dos entregas no debería pasar más de lo que duran dos bloques, o la tolerancia si es mayor.
/// </summary>
public sealed class ColaAudio(double muestrasPorSegundo, double toleranciaMs = 0)
{
    private long _antes, _tardes, _mayor, _ultimaTarde, _ultimoRetraso;
    /// <summary>Entregas que llegaron tarde.</summary>
    public long Tardes => Volatile.Read(ref _tardes);
    /// <summary>La más tardía, en milisegundos sobre lo que debía durar un bloque.</summary>
    public double MayorMs => Volatile.Read(ref _mayor) * 1000.0 / Stopwatch.Frequency;
    /// <summary>Cuándo fue la última entrega tarde, en ticks de Stopwatch, y de cuánto.</summary>
    public (long Cuando, double Ms) UltimaTarde => (Volatile.Read(ref _ultimaTarde), Volatile.Read(ref _ultimoRetraso) * 1000.0 / Stopwatch.Frequency);

    /// <summary>Anota la llegada de un bloque. La llama la cola al escribir; aparte solo para las pruebas.</summary>
    public void Llego(long ahora, int muestras)
    {
        long antes = _antes;
        _antes = ahora;
        if (antes == 0) return;
        double bloque = muestras / MuestrasPorSegundo * 1000, paso = (ahora - antes) * 1000.0 / Stopwatch.Frequency;
        if (paso <= Math.Max(2 * bloque + 2, toleranciaMs)) return;
        long retraso = (long)((paso - bloque) / 1000 * Stopwatch.Frequency);
        Volatile.Write(ref _ultimoRetraso, retraso);
        Volatile.Write(ref _ultimaTarde, ahora);
        if (retraso > _mayor) Volatile.Write(ref _mayor, retraso);
        Volatile.Write(ref _tardes, _tardes + 1);
    }

    private readonly float[] _datos = new float[1 << 18];     // unos 5 s a 48 kHz
    private long _escrito, _leido, _perdidas;
    public double MuestrasPorSegundo { get; } = muestrasPorSegundo;
    public long Perdidas => Interlocked.Read(ref _perdidas);

    public void Escribir(ReadOnlySpan<float> x)
    {
        Llego(Stopwatch.GetTimestamp(), x.Length);
        long e = _escrito, l = Volatile.Read(ref _leido);
        if (x.Length > _datos.Length - (e - l)) { Interlocked.Add(ref _perdidas, x.Length); return; }
        int i = (int)(e & (_datos.Length - 1)), n = Math.Min(x.Length, _datos.Length - i);
        x[..n].CopyTo(_datos.AsSpan(i));
        x[n..].CopyTo(_datos);
        Volatile.Write(ref _escrito, e + x.Length);
    }

    public int Leer(Span<float> y)
    {
        long l = _leido, e = Volatile.Read(ref _escrito);
        int total = (int)Math.Min(y.Length, e - l);
        int i = (int)(l & (_datos.Length - 1)), n = Math.Min(total, _datos.Length - i);
        _datos.AsSpan(i, n).CopyTo(y);
        _datos.AsSpan(0, total - n).CopyTo(y[n..]);
        Volatile.Write(ref _leido, l + total);
        return total;
    }
}

public sealed record EstadoSmpte(Tc? Hora, bool SinSenal, int Fps, bool Automatico, string? Actual, string? CueActual,
    Proximo? Siguiente, float Nivel, int Perdidas, int Saltos, TimeSpan Midiendo)
{
    public int Vuelta { get; init; }
    /// <summary>Lo que se muestra. Un cuadro de SMPTE se conoce al terminar: para entonces ya suena el siguiente.</summary>
    public Tc? Reloj => Hora is { } h ? Tc.DeCuadros(h.Cuadros(Fps) + 1, Fps) : null;
    /// <summary>Entregas de audio que la tarjeta hizo tarde, y la mayor en milisegundos.</summary>
    public long Tardes { get; init; }
    public double MayorTardanza { get; init; }
    public bool CueBloqueado { get; init; }
    public double CueHace { get; init; }
    /// <summary>El reloj lleva tanto tiempo quieto que ya no se muestra ninguna canción como actual.</summary>
    public bool EnPausa { get; init; }
}

/// <summary>Hilo propio que lee el SMPTE. La red, el disco y la ventana nunca lo hacen esperar.</summary>
public sealed class Monitor : IDisposable
{
    private readonly object _llave = new();
    private readonly Motor _motor;
    private readonly Thread _hilo;
    private volatile ColaAudio? _cola;
    private volatile bool _fin;
    private float _nivel;
    private long _desde = Stopwatch.GetTimestamp();
    private readonly Action<Nivel, string> _anotar;
    private long _tardesAntes, _perdidasVistas, _tardesVistas, _pausaCuando;
    private double _pausaMs, _mayorDesde, _avisoTarde = double.NegativeInfinity;

    public Monitor(Action<Lanzamiento> lanzar, Action<Nivel, string> anotar)
    {
        _anotar = anotar;
        _motor = new Motor(lanzar, anotar) { Causa = Causa };
        _hilo = new Thread(Ciclo) { IsBackground = true, Name = "SMPTE", Priority = ThreadPriority.Highest };
        _hilo.Start();
    }

    /// <summary>Cada vez que se abre una entrada se usa una cola nueva.</summary>
    public ColaAudio NuevaCola(double muestrasPorSegundo, double toleranciaMs = 0) => _cola = new ColaAudio(muestrasPorSegundo, toleranciaMs);

    public T Con<T>(Func<Motor, T> f) { lock (_llave) return f(_motor); }
    public void Con(Action<Motor> f) { lock (_llave) f(_motor); }

    public EstadoSmpte Estado()
    {
        lock (_llave)
        {
            return new(_motor.Hora, _motor.SinSenal, _motor.Fps, _motor.Automatico, _motor.Actual, _motor.CueActual, _motor.Siguiente(),
                Volatile.Read(ref _nivel), _motor.Perdidas, _motor.Saltos, Stopwatch.GetElapsedTime(_desde))
            { Vuelta = _motor.Vuelta, CueBloqueado = _motor.CueBloqueado, CueHace = _motor.CueHace, EnPausa = _motor.EnPausa(Reloj()), Tardes = _tardesAntes, MayorTardanza = _mayorDesde };
        }
    }

    /// <summary>
    /// Por qué se perdió un pedacito de SMPTE. Si el audio llegó puntual y completo a CueLine, ya venía cortado.
    /// Corre en el hilo del SMPTE, con la llave tomada.
    /// </summary>
    private string Causa(bool pequeno)
    {
        if (_cola is not { } c) return "";
        if (c.Perdidas > _perdidasVistas) { _perdidasVistas = c.Perdidas; return ". Se perdió dentro de CueLine: no alcanzó a leerlo"; }
        var (cuando, ms) = c.UltimaTarde;
        if (cuando == 0 || Stopwatch.GetElapsedTime(cuando).TotalMilliseconds > 400) return pequeno ? ". El audio llegó a tiempo a CueLine, pero ya venía cortado" : "";
        bool propia = _pausaMs >= ms / 2 && Math.Abs(Stopwatch.GetElapsedTime(cuando, _pausaCuando).TotalMilliseconds) < 100;
        return $". El audio llegó {ms:0} ms tarde" + (propia ? $", por una pausa de CueLine de {_pausaMs:0} ms" : "");
    }

    /// <summary>Lleva la cuenta de las entregas tarde y las anota, a lo sumo una vez cada 10 segundos.</summary>
    private void Vigilar(ColaAudio c)
    {
        long n = c.Tardes - _tardesVistas;
        if (n <= 0) return;
        _tardesVistas += n;
        _tardesAntes += n;
        double ms = c.UltimaTarde.Ms;
        _mayorDesde = Math.Max(_mayorDesde, ms);
        if (Reloj() - _avisoTarde < 10) return;
        _avisoTarde = Reloj();
        _anotar(Nivel.Aviso, $"La tarjeta entregó el audio {ms:0} ms tarde ({_tardesAntes} en total)");
    }

    public void ReiniciarConteo()
    {
        lock (_llave) { _motor.ReiniciarConteo(); (_tardesAntes, _mayorDesde) = (0, 0); _desde = Stopwatch.GetTimestamp(); }
    }

    private void Ciclo()
    {
        var bloque = new float[2048];
        ColaAudio? cola = null;
        LectorLtc? lector = null;
        var pausas = GC.GetTotalPauseDuration();
        Action<Tc> alLeer = tc =>
        {
            lock (_llave) _motor.Cuadro(tc, Reloj(), lector!.Fps);
        };
        while (!_fin)
        {
            if (!ReferenceEquals(cola, _cola))
            {
                cola = _cola;
                lector = cola is null ? null : new LectorLtc(cola.MuestrasPorSegundo);
                lock (_llave) (_perdidasVistas, _tardesVistas) = (0, 0);
            }
            // las veces que .NET detuvo el programa para ordenar su memoria
            var p = GC.GetTotalPauseDuration();
            if (p - pausas is { TotalMilliseconds: > 1 } d) lock (_llave) (_pausaMs, _pausaCuando) = (d.TotalMilliseconds, Stopwatch.GetTimestamp());
            pausas = p;
            int n;
            bool hubo = false;
            while (cola is not null && (n = cola.Leer(bloque)) > 0)
            {
                hubo = true;
                float pico = 0;
                for (int i = 0; i < n; i++) pico = Math.Max(pico, Math.Abs(bloque[i]));
                Volatile.Write(ref _nivel, Math.Max(pico, Volatile.Read(ref _nivel) * 0.8f));
                lector!.Leer(bloque.AsSpan(0, n), alLeer);
            }
            if (!hubo) Volatile.Write(ref _nivel, Volatile.Read(ref _nivel) * 0.97f);
            lock (_llave) { if (cola is not null) Vigilar(cola); _motor.Pulso(Reloj()); }
            Thread.Sleep(4);
        }
    }

    private static double Reloj() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public void Dispose() { _fin = true; _hilo.Join(500); }
}

/// <summary>Emulador de SMPTE. La salida de audio lo consume directamente en su propio hilo.</summary>
public sealed class Simulador
{
    private volatile GeneradorLtc? _generador;
    private volatile bool _silencio;
    private float _ganancia = 0.25f, _actual;

    public bool Encendido => _generador is not null;
    public bool Silencio { get => _silencio; set => _silencio = value; }
    public double Db
    {
        get => 20 * Math.Log10(Volatile.Read(ref _ganancia));
        set => Volatile.Write(ref _ganancia, (float)Math.Pow(10, Math.Clamp(value, -60, 0) / 20));
    }

    public void Iniciar(double muestrasPorSegundo, double fps, Tc desde) =>
        _generador = new GeneradorLtc(muestrasPorSegundo, fps, desde);

    public void Cortar() => _generador = null;

    /// <summary>Escribe la señal sin volumen. Devuelve falso, y silencio, si está cortado.</summary>
    public bool Generar(Span<float> pura)
    {
        var g = _generador;
        if (g is null) { pura.Clear(); return false; }
        g.Escribir(pura);
        return true;
    }

    /// <summary>Aplica el volumen con una transición corta, para que no haya golpes.</summary>
    public void Volumen(Span<float> x)
    {
        float meta = _silencio ? 0 : Volatile.Read(ref _ganancia);
        for (int i = 0; i < x.Length; i++)
        {
            _actual += (meta - _actual) * 0.002f;
            x[i] *= _actual;
        }
    }
}

/// <summary>Mueve el emulador cuando no hay una salida de audio que marque el tiempo.</summary>
public sealed class RelojInterno : IDisposable
{
    private volatile bool _fin;
    private readonly Thread _hilo;

    public RelojInterno(Simulador simulador, ColaAudio cola)
    {
        _hilo = new Thread(() =>
        {
            var bloque = new float[2048];
            var inicio = Stopwatch.GetTimestamp();
            long hechas = 0;
            while (!_fin)
            {
                long debidas = (long)(Stopwatch.GetElapsedTime(inicio).TotalSeconds * cola.MuestrasPorSegundo);
                while (hechas < debidas)
                {
                    int n = (int)Math.Min(bloque.Length, debidas - hechas);
                    simulador.Generar(bloque.AsSpan(0, n));
                    cola.Escribir(bloque.AsSpan(0, n));
                    hechas += n;
                }
                Thread.Sleep(5);
            }
        }) { IsBackground = true, Name = "Reloj interno", Priority = ThreadPriority.Highest };
        _hilo.Start();
    }

    public void Dispose() { _fin = true; _hilo.Join(500); }
}
