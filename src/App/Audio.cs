using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using LanzadorSmpte.Nucleo;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.Asio;

namespace LanzadorSmpte;

public sealed record Dispositivo(string Api, string Nombre)
{
    public override string ToString() => Api == ServicioAudio.Interno ? Nombre : $"{Nombre} ({Api})";
}

/// <summary>Abre y vigila las tarjetas. Todas las órdenes al driver salen de un único hilo, como exige ASIO.</summary>
public sealed class ServicioAudio : IDisposable
{
    public const string Interno = "SIM", Asio = "ASIO", Windows = "Windows";
    public static readonly Dispositivo Emulador = new(Interno, "Simulador SMPTE (sin tarjeta)");

    private readonly Control _control;
    private readonly BlockingCollection<Action> _ordenes = [];
    private readonly Thread _hilo;
    private readonly List<IDisposable> _abiertos = [], _abiertosSalida = [];
    private readonly LectorTarjeta _lector = new();
    private bool _simulando;      // la salida solo se abre mientras suena el simulador
    private Conexion? _entrada, _salida;
    private RelojInterno? _reloj;
    private double _srSalida;
    private long _ultimaEntrada, _ultimaSalida;
    private volatile bool _pideReinicio;
    private long _huecos, _huecosAvisados;

    /// <summary>Veces que la salida del simulador se quedó sin audio a tiempo. Arena las ve como saltos.</summary>
    public long Huecos => Interlocked.Read(ref _huecos);
    public void ReiniciarHuecos() { Interlocked.Exchange(ref _huecos, 0); _huecosAvisados = 0; }

    [DllImport("avrt.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr AvSetMmThreadCharacteristicsW(string tarea, ref int indice);

    /// <summary>Pide a Windows trato de audio profesional para el hilo que llama. Una vez por hilo.</summary>
    [ThreadStatic] private static bool _hiloListo;
    private static void PrioridadDeAudio()
    {
        if (_hiloListo) return;
        _hiloListo = true;
        try { int i = 0; AvSetMmThreadCharacteristicsW("Pro Audio", ref i); } catch (Exception) { }
        try { Thread.CurrentThread.Priority = ThreadPriority.Highest; } catch (Exception) { }
    }

    /// <summary>Detecta cuando la tarjeta pide audio más tarde de lo que dura su reserva.</summary>
    private sealed class Vigia(ServicioAudio s, double reservaMs)
    {
        private long _antes;
        public void Paso()
        {
            long ahora = Stopwatch.GetTimestamp();
            if (_antes != 0 && s._control.Simulador.Encendido && Stopwatch.GetElapsedTime(_antes, ahora).TotalMilliseconds > reservaMs)
                Interlocked.Increment(ref s._huecos);
            _antes = ahora;
        }
    }

    public string EstadoEntrada { get; private set; } = "Sin entrada";
    public string EstadoSalida { get; private set; } = "Solo dentro de la app";
    public Dispositivo[] Entradas { get; private set; } = [Emulador];
    public Dispositivo[] Salidas { get; private set; } = [];
    public event Action? ListaCambio;

    public ServicioAudio(Control control)
    {
        _control = control;
        _hilo = new Thread(Ciclo) { IsBackground = true, Name = "Tarjetas" };
        _hilo.SetApartmentState(ApartmentState.STA);
        _hilo.Start();
    }

    public void Buscar() => _ordenes.Add(Listar);
    public void Elegir(Conexion? entrada, Conexion? salida) => _ordenes.Add(() => { (_entrada, _salida) = (entrada, salida); Abrir(); });

    public void Cortar()
    {
        _control.Simulador.Cortar();
        if (!_ordenes.IsAddingCompleted) _ordenes.Add(CerrarSalida);
    }

    /// <summary>Al cortar el simulador se suelta la salida. La entrada real sigue sin enterarse.</summary>
    private void CerrarSalida()
    {
        if (!_simulando || _control.Simulador.Encendido) return;
        if (_salida is null) { _simulando = false; return; }
        if (EsInterna || JuntasEnAsio) { Abrir(); return; }
        _simulando = false;
        Soltar(_abiertosSalida);
        _srSalida = 0;
        EstadoSalida = SalidaEnEspera;
        _control.Anotar(Nivel.Info, "Salida cerrada: " + _salida.Nombre);
    }

    /// <summary>ASIO no deja abrir dos veces la misma tarjeta: entrada y salida van en una sola apertura.</summary>
    private bool JuntasEnAsio => _entrada?.Api == Asio && _salida?.Api == Asio;
    private string SalidaEnEspera => _salida is null ? "Solo dentro de la app" : $"{_salida.Nombre}, canal {_salida.Canal}. Se abre solo mientras suena el simulador";

    public void Reproducir(Tc desde, double fps) => _ordenes.Add(() =>
    {
        if (_salida is not null && (!_simulando || _srSalida == 0))
        {
            _simulando = true;
            if (_entrada is null || EsInterna || JuntasEnAsio) Abrir(true);
            else { Volatile.Write(ref _ultimaSalida, Environment.TickCount64); Soltar(_abiertosSalida); AbrirSalida(_salida); }
        }
        _simulando = true;
        if (_salida is not null && _srSalida == 0) Error($"El simulador no arrancó: {EstadoSalida}");
        else if (_salida is null && !EsInterna) Error("El simulador no arrancó: elige una salida, o el simulador como entrada");
        else _control.Simulador.Iniciar(_srSalida > 0 ? _srSalida : 48000, fps, desde);
    });

    private bool EsInterna => _entrada?.Api == Interno;
    private void Error(string t) => _control.Anotar(Nivel.Error, t);

    private void Ciclo()
    {
        long proximo = 0;
        while (!_ordenes.IsCompleted)
        {
            try
            {
                if (_ordenes.TryTake(out var orden, 300)) orden();
                if (Huecos is var h && h > _huecosAvisados)
                {
                    _control.Anotar(Nivel.Aviso, $"La salida del simulador se cortó un instante ({h} en total). El video puede saltar.");
                    _huecosAvisados = h;
                }
                long ahora = Environment.TickCount64;
                if (ahora < proximo) continue;
                bool entradaMuerta = _entrada is not null && !EsInterna && (_lector.EnUso ? _lector.Murio || _lector.Quieto > 3000 : ahora - Volatile.Read(ref _ultimaEntrada) > 3000);
                if (_lector.QuiereReinicio) _pideReinicio = true;
                // con una entrada real abierta, un fallo de la salida nunca la toca
                bool salidaMuerta = _simulando && _salida is not null && (EsInterna || _entrada is null) && ahora - Volatile.Read(ref _ultimaSalida) > 3000;
                if (!entradaMuerta && !salidaMuerta && !_pideReinicio) continue;
                proximo = ahora + 4000;
                if (_pideReinicio) _control.Anotar(Nivel.Aviso, "La tarjeta cambió su configuración. Se abre de nuevo.");
                else if (_abiertos.Count > 0 || _lector.EnUso) Error("La tarjeta dejó de responder. Reintentando…");
                Abrir();
            }
            catch (InvalidOperationException) when (_ordenes.IsCompleted) { }
            catch (Exception e) { Error($"Error de audio: {e.Message}"); }
        }
        Cerrar();
    }

    // Los objetos de audio de Windows se crean fuera del hilo STA para poder usarlos desde sus propios hilos.
    private static T FueraDeSta<T>(Func<T> f) => Task.Run(f).GetAwaiter().GetResult();

    private void Listar()
    {
        var asio = new List<Dispositivo>();
        try { asio.AddRange(AsioDriver.GetAsioDriverNames().Select(n => new Dispositivo(Asio, n)).OrderByDescending(d => d.Nombre.Contains("SoundGrid", StringComparison.OrdinalIgnoreCase))); }
        catch (Exception e) { Error($"No se pudieron listar las tarjetas ASIO: {e.Message}"); }
        Dispositivo[] De(DataFlow flujo)
        {
            try
            {
                return FueraDeSta(() =>
                {
                    using var en = new MMDeviceEnumerator();
                    return en.EnumerateAudioEndPoints(flujo, DeviceState.Active).Select(d => new Dispositivo(Windows, d.FriendlyName)).ToArray();
                });
            }
            catch (Exception e) { Error($"No se pudieron listar las tarjetas de Windows: {e.Message}"); return []; }
        }
        Entradas = [.. asio, .. De(DataFlow.Capture), Emulador];
        Salidas = [.. asio, .. De(DataFlow.Render)];
        ListaCambio?.Invoke();
    }

    private void Cerrar()
    {
        _control.Simulador.Cortar();      // cambiar de tarjeta siempre detiene el simulador
        _reloj?.Dispose();
        _reloj = null;
        _srSalida = 0;
        Soltar(_abiertosSalida);
        Soltar(_abiertos);
        _lector.Cerrar();
    }

    private void Soltar(List<IDisposable> lista)
    {
        foreach (var a in lista)
            try { a.Dispose(); } catch (Exception e) { Error($"Al cerrar la tarjeta: {e.Message}"); }
        lista.Clear();
    }

    private void Abrir(bool simulando = false)
    {
        Cerrar();
        _simulando = simulando;
        _pideReinicio = false;
        Volatile.Write(ref _ultimaEntrada, Environment.TickCount64);
        Volatile.Write(ref _ultimaSalida, Environment.TickCount64);
        EstadoEntrada = _entrada is null ? "Sin entrada" : EsInterna ? "Escuchando el simulador" : "Abriendo…";
        EstadoSalida = SalidaEnEspera;
        var entrada = EsInterna ? null : _entrada;
        var salida = simulando ? _salida : null;

        // ASIO: la entrada y la salida van juntas en una sola apertura
        if (entrada?.Api == Asio && salida?.Api == Asio)
        {
            if (entrada.Nombre != salida.Nombre)
            {
                EstadoSalida = "Con ASIO, la entrada y la salida deben ser la misma tarjeta";
                Error(EstadoSalida);
                salida = null;
            }
            else
            {
                if (Intentar(() => AbrirAsio(entrada, salida), t => EstadoSalida = t, "la salida junto con la entrada")) return;
                salida = null;      // la entrada es lo importante: se abre sola
            }
        }
        if (entrada is not null)
            Intentar(() => { if (entrada.Api != Asio) AbrirEntradaWindows(entrada); else if (ParaComparar) AbrirAsio(entrada, null); else AbrirLector(entrada); }, t => EstadoEntrada = t, "la entrada");
        if (salida is not null) AbrirSalida(salida);
        if (EsInterna && _srSalida == 0)
            _reloj = new RelojInterno(_control.Simulador, _control.Monitor.NuevaCola(48000, 100));
    }

    /// <summary>Solo para las pruebas: abre todos los canales, como hasta la 0.7.4, para medir la diferencia.</summary>
    private static readonly bool ParaComparar = Environment.GetEnvironmentVariable("CUELINE_TODOS_LOS_CANALES") == "1";

    private void AbrirSalida(Conexion salida) =>
        Intentar(() => { if (salida.Api == Asio) AbrirAsio(null, salida); else AbrirSalidaWindows(salida); }, t => EstadoSalida = t, "la salida");

    private void AbrirLector(Conexion c)
    {
        var cola = _lector.Abrir(c.Nombre, c.Canal);
        _control.Monitor.Usar(cola);
        Abierta(c, null, cola.MuestrasPorSegundo);
        _control.Anotar(Nivel.Info, $"Abierto solo el canal del SMPTE: 1 de {_lector.Entradas} entradas y 0 de {_lector.Salidas} salidas, en bloques de {_lector.Muestras} muestras ({_lector.Muestras / cola.MuestrasPorSegundo * 1000:0.0} ms)");
    }

    private bool Intentar(Action abrir, Action<string> estado, string que)
    {
        try { abrir(); return true; }
        catch (Exception e)
        {
            string t = $"No se pudo abrir {que}: {e.Message}";
            estado(t);
            Error(t);
            return false;
        }
    }

    private void Abierta(Conexion? entrada, Conexion? salida, double sr)
    {
        if (entrada is not null)
        {
            EstadoEntrada = $"{entrada.Nombre}, canal {entrada.Canal}, {sr / 1000:0.#} kHz";
            _control.Anotar(Nivel.Info, "Entrada abierta: " + EstadoEntrada);
        }
        if (salida is not null)
        {
            _srSalida = sr;
            EstadoSalida = $"{salida.Nombre}, canal {salida.Canal}, {sr / 1000:0.#} kHz";
            _control.Anotar(Nivel.Info, "Salida abierta: " + EstadoSalida);
        }
    }

    // ---------- ASIO ----------
    private void AbrirAsio(Conexion? entrada, Conexion? salida)
    {
        var driver = new AsioDriverExt(AsioDriver.GetAsioDriverByName((entrada ?? salida)!.Nombre));
        try
        {
            var cap = driver.Capabilities;
            if (entrada?.Canal > cap.NbInputChannels) throw new ArgumentException($"solo tiene {cap.NbInputChannels} canales de entrada");
            if (salida?.Canal > cap.NbOutputChannels) throw new ArgumentException($"solo tiene {cap.NbOutputChannels} canales de salida");
            // Se respeta la frecuencia que ya tiene la red de audio: nunca se cambia desde aquí.
            double sr = cap.SampleRate;
            int muestras = driver.CreateBuffers(salida is null ? 0 : 1, entrada is null ? 0 : 1, false);
            driver.SetChannelOffset(salida is null ? 0 : salida.Canal - 1, entrada is null ? 0 : entrada.Canal - 1);
            var tipoE = entrada is null ? default : cap.InputChannelInfos[entrada.Canal - 1].type;
            var tipoS = salida is null ? default : cap.OutputChannelInfos[salida.Canal - 1].type;
            if (entrada is not null) Muestras.Comprobar(tipoE);
            if (salida is not null) Muestras.Comprobar(tipoS);
            var cola = entrada is not null || EsInterna ? _control.Monitor.NuevaCola(sr) : null;
            bool interna = EsInterna;
            var sim = _control.Simulador;
            float[] bloque = new float[muestras], envio = new float[muestras];
            var vigia = new Vigia(this, muestras / sr * 2000 + 2);
            driver.FillBufferCallback = (entradas, salidas) =>
            {
                long ahora = Environment.TickCount64;
                if (entrada is not null)
                {
                    Muestras.Leer(entradas[0], bloque, tipoE);
                    cola!.Escribir(bloque);
                    Volatile.Write(ref _ultimaEntrada, ahora);
                }
                if (salida is not null)
                {
                    vigia.Paso();
                    sim.Generar(envio);
                    if (interna) cola!.Escribir(envio);
                    sim.Volumen(envio);
                    Muestras.Escribir(envio, salidas[0], tipoS);
                    Volatile.Write(ref _ultimaSalida, ahora);
                }
            };
            driver.ResetRequestCallback = () => _pideReinicio = true;
            driver.Start();
            (entrada is null ? _abiertosSalida : _abiertos).Add(new Cierre(() => { try { driver.Stop(); } finally { driver.ReleaseDriver(); } }));
            Abierta(entrada, salida, sr);
            _control.Anotar(Nivel.Info, $"Modo anterior: abiertas las {cap.NbInputChannels} entradas y las {cap.NbOutputChannels} salidas, en bloques de {muestras} muestras ({muestras / sr * 1000:0.0} ms)");
        }
        catch
        {
            driver.ReleaseDriver();
            throw;
        }
    }

    // ---------- tarjetas de Windows (WASAPI) ----------
    private static MMDevice Encontrar(DataFlow flujo, string nombre)
    {
        using var en = new MMDeviceEnumerator();
        return en.EnumerateAudioEndPoints(flujo, DeviceState.Active).FirstOrDefault(d => d.FriendlyName == nombre)
               ?? throw new InvalidOperationException($"no encuentro «{nombre}»");
    }

    private void AbrirEntradaWindows(Conexion c)
    {
        var (captura, sr) = FueraDeSta(() =>
        {
            var cap = new WasapiCapture(Encontrar(DataFlow.Capture, c.Nombre), true, 30);
            var f = cap.WaveFormat;
            if (c.Canal > f.Channels) { cap.Dispose(); throw new ArgumentException($"solo tiene {f.Channels} canales"); }
            if (f.BitsPerSample != 32) { cap.Dispose(); throw new NotSupportedException($"formato de {f.BitsPerSample} bits no admitido"); }
            var cola = _control.Monitor.NuevaCola(f.SampleRate, 80);
            var bloque = new float[f.SampleRate];
            cap.DataAvailable += (_, e) =>
            {
                PrioridadDeAudio();
                var x = MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded));
                int n = Math.Min(x.Length / f.Channels, bloque.Length);
                for (int i = 0; i < n; i++) bloque[i] = x[i * f.Channels + c.Canal - 1];
                cola.Escribir(bloque.AsSpan(0, n));
                Volatile.Write(ref _ultimaEntrada, Environment.TickCount64);
            };
            cap.StartRecording();
            return (cap, (double)f.SampleRate);
        });
        _abiertos.Add(new Cierre(() => FueraDeSta(() => { captura.StopRecording(); captura.Dispose(); return 0; })));
        Abierta(c, null, sr);
    }

    // Reserva amplia: el retraso no importa, porque Arena sigue la hora que oye. Un hueco sí se ve.
    private const int ReservaMs = 150;

    private void AbrirSalidaWindows(Conexion c)
    {
        var (salida, sr) = FueraDeSta(() =>
        {
            var dev = Encontrar(DataFlow.Render, c.Nombre);
            var f = dev.AudioClient.MixFormat;
            if (c.Canal > f.Channels) throw new ArgumentException($"solo tiene {f.Channels} canales");
            if (f.BitsPerSample != 32) throw new NotSupportedException($"formato de {f.BitsPerSample} bits no admitido");
            var o = new WasapiOut(dev, AudioClientShareMode.Shared, true, ReservaMs);
            try
            {
                o.Init(new Fuente(this, f, c.Canal - 1, EsInterna ? _control.Monitor.NuevaCola(f.SampleRate, ReservaMs) : null));
                o.Play();
            }
            catch { o.Dispose(); throw; }
            return (o, (double)f.SampleRate);
        });
        _abiertosSalida.Add(new Cierre(() => FueraDeSta(() => { salida.Stop(); salida.Dispose(); return 0; })));
        Abierta(null, c, sr);
    }

    private sealed class Fuente(ServicioAudio s, WaveFormat formato, int canal, ColaAudio? cola) : IWaveProvider
    {
        private float[] _bloque = new float[formato.SampleRate];
        private readonly Vigia _vigia = new(s, ReservaMs);
        public WaveFormat WaveFormat => formato;

        public int Read(byte[] buffer, int offset, int count)
        {
            PrioridadDeAudio();
            _vigia.Paso();
            var y = MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, count));
            y.Clear();
            int n = y.Length / formato.Channels;
            if (n > _bloque.Length) _bloque = new float[n];
            var x = _bloque.AsSpan(0, n);
            var sim = s._control.Simulador;
            sim.Generar(x);
            cola?.Escribir(x);
            sim.Volumen(x);
            for (int i = 0; i < n; i++) y[i * formato.Channels + canal] = x[i];
            Volatile.Write(ref s._ultimaSalida, Environment.TickCount64);
            return count;
        }
    }

    private sealed class Cierre(Action f) : IDisposable { public void Dispose() => f(); }

    public void Dispose()
    {
        _ordenes.CompleteAdding();
        _hilo.Join(5000);
    }
}

/// <summary>Convierte entre los formatos de ASIO y números de -1 a 1.</summary>
internal static unsafe class Muestras
{
    public static void Comprobar(AsioSampleType t)
    {
        if (t is not (AsioSampleType.Int32LSB or AsioSampleType.Int24LSB or AsioSampleType.Int16LSB or AsioSampleType.Float32LSB))
            throw new NotSupportedException($"formato ASIO {t} no admitido");
    }

    public static void Leer(IntPtr de, Span<float> a, AsioSampleType t)
    {
        byte* p = (byte*)de;
        for (int i = 0; i < a.Length; i++)
            a[i] = t switch
            {
                AsioSampleType.Int32LSB => ((int*)p)[i] / 2147483648f,
                AsioSampleType.Float32LSB => ((float*)p)[i],
                AsioSampleType.Int16LSB => ((short*)p)[i] / 32768f,
                _ => (p[i * 3] << 8 | p[i * 3 + 1] << 16 | p[i * 3 + 2] << 24) / 2147483648f
            };
    }

    public static void Escribir(ReadOnlySpan<float> de, IntPtr a, AsioSampleType t)
    {
        byte* p = (byte*)a;
        for (int i = 0; i < de.Length; i++)
        {
            float v = Math.Clamp(de[i], -1f, 1f);
            switch (t)
            {
                case AsioSampleType.Int32LSB: ((int*)p)[i] = (int)(v * 2147483000.0); break;
                case AsioSampleType.Float32LSB: ((float*)p)[i] = v; break;
                case AsioSampleType.Int16LSB: ((short*)p)[i] = (short)(v * 32767); break;
                default:
                    int x = (int)(v * 8388607);
                    p[i * 3] = (byte)x; p[i * 3 + 1] = (byte)(x >> 8); p[i * 3 + 2] = (byte)(x >> 16);
                    break;
            }
        }
    }
}
