using System.Diagnostics;
using System.IO;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows;
using LanzadorSmpte.Nucleo;
using Velopack;

namespace LanzadorSmpte;

public partial class App : Application
{
    // La beta se instala aparte: otro nombre, otra carpeta y otros ajustes. La versión publicada no se toca.
#if BETA
    public const bool Beta = true;
    public const string Nombre = "CueLine Beta", Carpeta = "CueLineBeta", Otra = "LanzadorSMPTE";
#else
    public const bool Beta = false;
    public const string Nombre = "CueLine", Carpeta = "LanzadorSMPTE", Otra = "CueLineBeta";
#endif

    private Mutex? _unica;
    private Control? _control;
    private ServicioAudio? _audio;
    /// <summary>Atiende a las tablets. Apagado hasta que la persona lo encienda.</summary>
    public static Servidor? Servidor { get; private set; }

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint estado);

    [STAThread]
    private static void Main()
    {
        if (LectorTarjeta.Atender(Environment.GetCommandLineArgs())) return;
        VelopackApp.Build().Run();      // atiende al instalador; en uso normal sigue de largo
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? Arg(string n) => Array.IndexOf(e.Args, n) is var i && i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null;
        string datos = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string carpeta = Arg("--carpeta") ?? Path.Combine(datos, Carpeta);

        _unica = new Mutex(true, "LanzadorSMPTE-" + carpeta.ToLowerInvariant().Replace('\\', '/'), out bool primera);
        if (!primera)
        {
            AvisoVentana.Decir(null, $"{Nombre} ya está abierta", "Búscala en la barra de tareas.");
            Shutdown();
            return;
        }
        string? traido = null;
        if (Arg("--carpeta") is null)
        {
            if (Process.GetProcessesByName(Otra).Length > 0)
            {
                AvisoVentana.Decir(null, "Cierra primero la otra CueLine", "Hay dos versiones de CueLine en este computador. Con las dos a la vez, cada cue se lanzaría dos veces en Arena.");
                Shutdown();
                return;
            }
            if (Beta) Heredar(Path.Combine(datos, Otra), carpeta); else traido = TraerDeLaBeta(Path.Combine(datos, Otra), carpeta);
        }
        try { using var p = Process.GetCurrentProcess(); p.PriorityClass = ProcessPriorityClass.AboveNormal; } catch (Exception) { }
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
        SetThreadExecutionState(0x80000003);     // que el computador no se duerma en pleno show

        _control = new Control(carpeta);
        DispatcherUnhandledException += (_, x) =>
        {
            // un error de la ventana no debe tumbar el SMPTE
            _control.Anotar(Nivel.Error, $"Error en la ventana: {x.Exception.Message}");
            x.Handled = true;
        };
        _control.Anotar(Nivel.Info, $"{Nombre} {System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)}. Dibujo de ventanas: {(System.Windows.Media.RenderCapability.Tier >> 16 == 0 ? "sin tarjeta de video" : "con la tarjeta de video")}");
        if (traido is not null) _control.Anotar(traido.StartsWith("No ") ? Nivel.Error : Nivel.Bien, traido);
        _audio = new ServicioAudio(_control);
        _audio.Buscar();
        _audio.Elegir(_control.Show.Entrada, _control.Show.Salida);
        Servidor = new Servidor(_control, new TarjetasDeLaApp(_control, _audio, Dispatcher), carpeta, System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "");
        if (e.Args.Contains("--servidor")) Servidor.Encender(true);
        var act = new Actualizador(_control, Arg("--fuente"));
        var v = new MainWindow(_control, _audio, act);
        MainWindow = v;
        v.Show();
        if (!Beta) Accesos.Corregir(t => _control.Anotar(Nivel.Info, t));
        if (e.Args.Contains("--actualizar-ya")) _ = act.BuscarEInstalar();
        if (!e.Args.Contains("--capturas") && !e.Args.Contains("--actualizar-ya")) v.ReproducirIntro();
        if (Arg("--medir") is { } seg) _ = Medir(int.Parse(seg));
        if (Arg("--capturas") is { } destino) _ = Capturas.Hacer(v, _control, _audio, destino);
    }

    /// <summary>Para las pruebas: cuenta un rato la estabilidad de la entrada, la anota y cierra.</summary>
    private async Task Medir(int segundos)
    {
        await Task.Delay(6000);
        _control!.Monitor.ReiniciarConteo();
        await Task.Delay(segundos * 1000);
        var e = _control.Monitor.Estado();
        _control.Anotar(Nivel.Info, $"MEDIDA {segundos} s: señal {!e.SinSenal}, cortes {e.Perdidas}, saltos {e.Saltos}, audio tarde {e.Tardes}, el mayor de {e.MayorTardanza:0.0} ms, Arena {_control.Arena.Conectado}");
        await Task.Delay(300);
        Shutdown();
    }

    /// <summary>La primera vez, la beta empieza con una copia de tus escenas y ajustes. El original solo se lee.</summary>
    private static void Heredar(string de, string a)
    {
        string origen = Path.Combine(de, "show.json"), destino = Path.Combine(a, "show.json");
        if (File.Exists(destino) || !File.Exists(origen)) return;
        try { Directory.CreateDirectory(a); File.Copy(origen, destino); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// La primera vez que se abre la 1.0 trae las escenas y ajustes de la beta, donde se hicieron los últimos shows.
    /// Lo que había aquí queda en una copia, y la beta solo se lee. Devuelve qué anotar.
    /// </summary>
    private static string? TraerDeLaBeta(string de, string a)
    {
        string origen = Path.Combine(de, "show.json"), destino = Path.Combine(a, "show.json"), copia = Path.Combine(a, "show antes de la 1.0.json"), hecho = Path.Combine(a, "beta-traida.txt");
        if (File.Exists(hecho) || !File.Exists(origen)) return null;
        try
        {
            Directory.CreateDirectory(a);
            bool habia = File.Exists(destino);
            if (habia) File.Copy(destino, copia, true);
            File.Copy(origen, destino, true);
            File.WriteAllText(hecho, DateTime.Now.ToString("s"));
            return "Se trajeron las escenas y ajustes de CueLine Beta" + (habia ? ". Lo que había aquí quedó en «show antes de la 1.0.json»" : "");
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return $"No se pudo traer el show de CueLine Beta: {x.Message}"; }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Servidor?.Dispose();
        _audio?.Dispose();
        _control?.Dispose();
        base.OnExit(e);
    }
}
