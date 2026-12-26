using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using LanzadorSmpte.Nucleo;
using NAudio.Wave.Asio;

namespace LanzadorSmpte;

/// <summary>
/// Lee la tarjeta ASIO en un programa aparte. Cuando .NET ordena la memoria de CueLine detiene todos sus hilos
/// unos milisegundos; si entre ellos está el que atiende la tarjeta, se pierde audio. El lector no reserva
/// memoria, así que nunca se detiene. Le pide al driver un solo canal de entrada y ninguno de salida.
/// Los dos programas comparten una memoria con el estado y la cola de audio.
/// </summary>
public sealed unsafe class LectorTarjeta : IDisposable
{
    private const int EnEstado = 256, EnFin = 260, EnFrecuencia = 264, EnMuestras = 272, EnEntradas = 276, EnSalidas = 280, EnLargo = 284, EnTexto = 288, MaxTexto = 2000;
    private const int Abriendo = 0, Abierto = 1, Fallo = 2, PideReinicio = 3;

    private readonly string _nombre = $"CueLine-{Environment.ProcessId}-{Guid.NewGuid():N}";
    private readonly MemoryMappedFile _mapa;
    private readonly MemoryMappedViewAccessor _vista;
    private readonly byte* _m;
    private Process? _proceso;
    private long _abierto;
    private static LectorTarjeta? _actual;
    private static volatile bool _cerrados;

    /// <summary>La memoria dura lo que dure CueLine: el hilo del SMPTE puede estar leyéndola en cualquier momento.</summary>
    public LectorTarjeta()
    {
        _mapa = MemoryMappedFile.CreateNew(_nombre, ColaAudio.Bytes);
        _vista = _mapa.CreateViewAccessor();
        _vista.SafeMemoryMappedViewHandle.AcquirePointer(ref _m);
        _actual = this;
    }

    private static ref int Dato(byte* m, int donde) => ref *(int*)(m + donde);
    public bool EnUso => _proceso is not null;
    public bool Murio => _proceso is { HasExited: true };
    public bool QuiereReinicio => _proceso is not null && Volatile.Read(ref Dato(_m, EnEstado)) == PideReinicio;
    public int Muestras => Dato(_m, EnMuestras);
    public int Entradas => Dato(_m, EnEntradas);
    public int Salidas => Dato(_m, EnSalidas);
    /// <summary>Milisegundos desde que llegó audio por última vez.</summary>
    public double Quieto => Stopwatch.GetElapsedTime(Math.Max(_abierto, ColaAudio.UltimaLlegada((nint)_m))).TotalMilliseconds;

    /// <summary>Abre la tarjeta y devuelve la cola por donde llega el audio, con su frecuencia.</summary>
    public ColaAudio Abrir(string tarjeta, int canal)
    {
        Cerrar();
        if (_cerrados) throw new InvalidOperationException("CueLine se está cerrando");
        Dato(_m, EnFin) = 0;
        Volatile.Write(ref Dato(_m, EnEstado), Abriendo);
        var p = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string a in new[] { "--lector", _nombre, $"{Environment.ProcessId}", tarjeta, $"{canal}" }) p.ArgumentList.Add(a);
        _proceso = Process.Start(p) ?? throw new InvalidOperationException("no arrancó el lector de la tarjeta");
        var t = Stopwatch.StartNew();
        int estado;
        while ((estado = Volatile.Read(ref Dato(_m, EnEstado))) == Abriendo)
        {
            if (_proceso.HasExited) { Cerrar(); throw new InvalidOperationException("el lector de la tarjeta se cerró"); }
            if (t.ElapsedMilliseconds > 12000) { Cerrar(); throw new TimeoutException("la tarjeta no respondió en 12 segundos"); }
            Thread.Sleep(10);
        }
        if (estado == Fallo)
        {
            string texto = Encoding.UTF8.GetString(_m + EnTexto, Math.Clamp(Dato(_m, EnLargo), 0, MaxTexto));
            Cerrar();
            throw new InvalidOperationException(texto);
        }
        _abierto = Stopwatch.GetTimestamp();
        return new ColaAudio(*(double*)(_m + EnFrecuencia), 0, (nint)_m);
    }

    public void Cerrar()
    {
        if (_proceso is not { } p) return;
        _proceso = null;
        Volatile.Write(ref Dato(_m, EnFin), 1);
        try { if (!p.WaitForExit(2500)) { p.Kill(); p.WaitForExit(1000); } }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        p.Dispose();
    }

    /// <summary>Antes de actualizar no puede quedar abierto ningún archivo de la app.</summary>
    public static void Soltar(bool si) { _cerrados = si; if (si) _actual?.Cerrar(); }

    public void Dispose() => Cerrar();

    // ---------- el programa aparte ----------
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct Canal { public int EsEntrada, Numero; public IntPtr A, B; }

    /// <summary>Si CueLine se abrió para esto, lee la tarjeta hasta que le digan que pare, o hasta que CueLine desaparezca.</summary>
    public static bool Atender(string[] args)
    {
        if (args is not [_, "--lector", var mapa, var padre, var tarjeta, var canal]) return false;
        try { using var yo = Process.GetCurrentProcess(); yo.PriorityClass = ProcessPriorityClass.High; } catch (Exception) { }
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        using var archivo = MemoryMappedFile.OpenExisting(mapa);
        using var vista = archivo.CreateViewAccessor();
        byte* m = null;
        vista.SafeMemoryMappedViewHandle.AcquirePointer(ref m);
        try
        {
            using var cueline = Process.GetProcessById(int.Parse(padre));
            Leer(m, tarjeta, int.Parse(canal), cueline);
        }
        catch (Exception e)
        {
            byte[] t = Encoding.UTF8.GetBytes(e.Message);
            int n = Math.Min(t.Length, MaxTexto);
            Marshal.Copy(t, 0, (nint)(m + EnTexto), n);
            Dato(m, EnLargo) = n;
            Volatile.Write(ref Dato(m, EnEstado), Fallo);
        }
        return true;
    }

    private static void Leer(byte* m, string tarjeta, int canal, Process cueline)
    {
        var driver = AsioDriver.GetAsioDriverByName(tarjeta);
        bool creados = false, andando = false;
        var canales = (Canal*)NativeMemory.AllocZeroed((nuint)sizeof(Canal));
        AsioCallbacks avisos = default;
        try
        {
            if (!driver.Init(IntPtr.Zero)) throw new InvalidOperationException(driver.GetErrorMessage());
            driver.GetChannels(out int entradas, out int salidas);
            if (canal < 1 || canal > entradas) throw new ArgumentException($"solo tiene {entradas} canales de entrada");
            var tipo = driver.GetChannelInfo(canal - 1, true).type;
            LanzadorSmpte.Muestras.Comprobar(tipo);
            // Se respeta la frecuencia y el bloque que ya tiene la red de audio: nunca se cambian desde aquí.
            double sr = driver.GetSampleRate();
            driver.GetBufferSize(out _, out _, out int muestras, out _);
            var bloque = new float[muestras];
            var cola = new ColaAudio(sr, 0, (nint)m);
            // la primera entrega no debe esperar a que .NET prepare el código
            fixed (float* f = new float[muestras]) LanzadorSmpte.Muestras.Leer((nint)f, bloque, tipo);
            cola.Empezar();
            cola.Escribir([]);
            cola.Empezar();
            avisos.pbufferSwitch = (cual, _) =>
            {
                LanzadorSmpte.Muestras.Leer(cual == 0 ? canales->A : canales->B, bloque, tipo);
                cola.Escribir(bloque);
            };
            avisos.psampleRateDidChange = nueva => { if (nueva != sr) Volatile.Write(ref Dato(m, EnEstado), PideReinicio); };
            avisos.pasioMessage = (que, valor, _, _) =>
            {
                switch (que)
                {
                    case AsioMessageSelector.kAsioSelectorSupported:
                        return (AsioMessageSelector)valor is AsioMessageSelector.kAsioEngineVersion or AsioMessageSelector.kAsioResetRequest ? 1 : 0;
                    case AsioMessageSelector.kAsioEngineVersion: return 2;
                    case AsioMessageSelector.kAsioResetRequest: Volatile.Write(ref Dato(m, EnEstado), PideReinicio); return 1;
                    default: return 0;
                }
            };
            avisos.pbufferSwitchTimeInfo = (_, _, _) => IntPtr.Zero;
            System.Runtime.CompilerServices.RuntimeHelpers.PrepareDelegate(avisos.pbufferSwitch);
            (canales->EsEntrada, canales->Numero) = (1, canal - 1);
            driver.CreateBuffers((nint)canales, 1, muestras, ref avisos);
            creados = true;
            *(double*)(m + EnFrecuencia) = sr;
            (Dato(m, EnMuestras), Dato(m, EnEntradas), Dato(m, EnSalidas)) = (muestras, entradas, salidas);
            GC.Collect();        // lo que sobró de arrancar se ordena ahora, no después
            driver.Start();
            andando = true;
            Interlocked.CompareExchange(ref Dato(m, EnEstado), Abierto, Abriendo);
            // Join deja que el driver atienda sus mensajes de Windows. Aquí tampoco se reserva memoria.
            for (int n = 1; Volatile.Read(ref Dato(m, EnFin)) == 0; n++)
            {
                Thread.CurrentThread.Join(20);
                if (n % 10 == 0 && cueline.HasExited) break;
            }
        }
        finally
        {
            if (andando) driver.Stop();
            if (creados) driver.DisposeBuffers();
            driver.ReleaseComAsioDriver();
            GC.KeepAlive(avisos);
            NativeMemory.Free(canales);
        }
    }
}
