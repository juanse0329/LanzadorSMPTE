using System.Diagnostics;

namespace LanzadorSmpte.Nucleo;

/// <summary>
/// Cola de audio de un solo escritor y un solo lector, sin bloqueos. También mide si la tarjeta entrega a
/// tiempo: entre dos entregas no debería pasar más de lo que duran dos bloques, o la tolerancia si es mayor.
/// Puede vivir en una memoria compartida: el escritor en un programa y el lector en otro.
/// </summary>
public sealed unsafe class ColaAudio
{
    private const int Cabecera = 4096, Largo = 1 << 18;     // unos 5 s a 48 kHz
    public const int Bytes = Cabecera + Largo * sizeof(float);
    // lo que escribe cada lado va separado, para que no se estorben
    private const int Escrito = 0, Perdido = 1, Tarde = 2, Mayor = 3, CuandoTarde = 4, Retraso = 5, Antes = 6, Leido = 16;

    private readonly byte[]? _propia;
    private readonly long* _h;
    private readonly float* _datos;
    private readonly double _tolerancia;

    /// <summary>Sin memoria dada, usa una propia. Con memoria, continúa donde estaba.</summary>
    public ColaAudio(double muestrasPorSegundo, double toleranciaMs = 0, nint memoria = 0)
    {
        (MuestrasPorSegundo, _tolerancia) = (muestrasPorSegundo, toleranciaMs);
        if (memoria == 0)
        {
            _propia = GC.AllocateArray<byte>(Bytes + 8, pinned: true);
            memoria = (System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(_propia, 0) + 7) & ~7;
        }
        _h = (long*)memoria;
        _datos = (float*)(memoria + Cabecera);
    }

    private ref long H(int i) => ref _h[i];
    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public double MuestrasPorSegundo { get; }
    public long Perdidas => Volatile.Read(ref H(Perdido));
    /// <summary>Entregas que llegaron tarde.</summary>
    public long Tardes => Volatile.Read(ref H(Tarde));
    /// <summary>La más tardía, en milisegundos sobre lo que debía durar un bloque.</summary>
    public double MayorMs => Ms(Volatile.Read(ref H(Mayor)));
    /// <summary>Cuándo fue la última entrega tarde, en ticks de Stopwatch, y de cuánto.</summary>
    public (long Cuando, double Ms) UltimaTarde => (Volatile.Read(ref H(CuandoTarde)), Ms(Volatile.Read(ref H(Retraso))));
    /// <summary>Cuándo llegó audio por última vez, en ticks de Stopwatch.</summary>
    public static long UltimaLlegada(nint memoria) => Volatile.Read(ref ((long*)memoria)[Antes]);

    /// <summary>Un escritor nuevo: el tiempo que pasó sin tarjeta no es una entrega tarde.</summary>
    public void Empezar() => H(Antes) = 0;

    /// <summary>Anota la llegada de un bloque. La llama la cola al escribir; aparte solo para las pruebas.</summary>
    public void Llego(long ahora, int muestras)
    {
        long antes = H(Antes);
        Volatile.Write(ref H(Antes), ahora);
        if (antes == 0) return;
        double bloque = muestras / MuestrasPorSegundo * 1000, paso = Ms(ahora - antes);
        if (paso <= Math.Max(2 * bloque + 2, _tolerancia)) return;
        long retraso = (long)((paso - bloque) / 1000 * Stopwatch.Frequency);
        Volatile.Write(ref H(Retraso), retraso);
        Volatile.Write(ref H(CuandoTarde), ahora);
        if (retraso > H(Mayor)) Volatile.Write(ref H(Mayor), retraso);
        Volatile.Write(ref H(Tarde), H(Tarde) + 1);
    }

    public void Escribir(ReadOnlySpan<float> x)
    {
        Llego(Stopwatch.GetTimestamp(), x.Length);
        long e = H(Escrito), l = Volatile.Read(ref H(Leido));
        if (x.Length > Largo - (e - l)) { Volatile.Write(ref H(Perdido), H(Perdido) + x.Length); return; }
        int i = (int)(e & (Largo - 1)), n = Math.Min(x.Length, Largo - i);
        x[..n].CopyTo(new Span<float>(_datos + i, n));
        x[n..].CopyTo(new Span<float>(_datos, Largo));
        Volatile.Write(ref H(Escrito), e + x.Length);
        GC.KeepAlive(this);
    }

    public int Leer(Span<float> y)
    {
        long l = H(Leido), e = Volatile.Read(ref H(Escrito));
        int total = (int)Math.Min(y.Length, e - l);
        int i = (int)(l & (Largo - 1)), n = Math.Min(total, Largo - i);
        new Span<float>(_datos + i, n).CopyTo(y);
        new Span<float>(_datos, total - n).CopyTo(y[n..]);
        Volatile.Write(ref H(Leido), l + total);
        GC.KeepAlive(this);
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
    /// <summary>Escucha una cola que llena otro programa.</summary>
    public void Usar(ColaAudio cola) => _cola = cola;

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
                lock (_llave) (_perdidasVistas, _tardesVistas) = (cola?.Perdidas ?? 0, cola?.Tardes ?? 0);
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
