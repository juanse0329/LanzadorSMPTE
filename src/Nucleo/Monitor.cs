using System.Diagnostics;

namespace LanzadorSmpte.Nucleo;

/// <summary>Cola de audio de un solo escritor y un solo lector, sin bloqueos.</summary>
public sealed class ColaAudio(double muestrasPorSegundo)
{
    private readonly float[] _datos = new float[1 << 18];     // unos 5 s a 48 kHz
    private long _escrito, _leido, _perdidas;
    public double MuestrasPorSegundo { get; } = muestrasPorSegundo;
    public long Perdidas => Interlocked.Read(ref _perdidas);

    public void Escribir(ReadOnlySpan<float> x)
    {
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

    public Monitor(Action<Lanzamiento> lanzar, Action<Nivel, string> anotar)
    {
        _motor = new Motor(lanzar, anotar);
        _hilo = new Thread(Ciclo) { IsBackground = true, Name = "SMPTE", Priority = ThreadPriority.Highest };
        _hilo.Start();
    }

    /// <summary>Cada vez que se abre una entrada se usa una cola nueva.</summary>
    public ColaAudio NuevaCola(double muestrasPorSegundo) => _cola = new ColaAudio(muestrasPorSegundo);

    public T Con<T>(Func<Motor, T> f) { lock (_llave) return f(_motor); }
    public void Con(Action<Motor> f) { lock (_llave) f(_motor); }

    public EstadoSmpte Estado()
    {
        lock (_llave)
        {
            return new(_motor.Hora, _motor.SinSenal, _motor.Fps, _motor.Automatico, _motor.Actual, _motor.CueActual, _motor.Siguiente(),
                Volatile.Read(ref _nivel), _motor.Perdidas, _motor.Saltos, Stopwatch.GetElapsedTime(_desde))
            { Vuelta = _motor.Vuelta, CueBloqueado = _motor.CueBloqueado, CueHace = _motor.CueHace, EnPausa = _motor.EnPausa(Reloj()) };
        }
    }

    public void ReiniciarConteo()
    {
        lock (_llave) { _motor.ReiniciarConteo(); _desde = Stopwatch.GetTimestamp(); }
    }

    private void Ciclo()
    {
        var bloque = new float[2048];
        ColaAudio? cola = null;
        LectorLtc? lector = null;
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
            }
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
            lock (_llave) _motor.Pulso(Reloj());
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
