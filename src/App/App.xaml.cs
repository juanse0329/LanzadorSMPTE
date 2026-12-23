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
    private Mutex? _unica;
    private Control? _control;
    private ServicioAudio? _audio;

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint estado);

    [STAThread]
    private static void Main()
    {
        VelopackApp.Build().Run();      // atiende al instalador; en uso normal sigue de largo
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? Arg(string n) => Array.IndexOf(e.Args, n) is var i && i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null;
        string carpeta = Arg("--carpeta") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LanzadorSMPTE");

        _unica = new Mutex(true, "LanzadorSMPTE-" + carpeta.ToLowerInvariant().Replace('\\', '/'), out bool primera);
        if (!primera)
        {
            AvisoVentana.Decir(null, "CueLine ya está abierta", "Búscala en la barra de tareas.");
            Shutdown();
            return;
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
        _audio = new ServicioAudio(_control);
        _audio.Buscar();
        _audio.Elegir(_control.Show.Entrada, _control.Show.Salida);
        var act = new Actualizador(_control, Arg("--fuente"));
        var v = new MainWindow(_control, _audio, act);
        MainWindow = v;
        v.Show();
        Accesos.Corregir(t => _control.Anotar(Nivel.Info, t));
        if (e.Args.Contains("--actualizar-ya")) _ = act.BuscarEInstalar();
        if (!e.Args.Contains("--capturas") && !e.Args.Contains("--actualizar-ya")) v.ReproducirIntro();
        if (Arg("--capturas") is { } destino) _ = Capturas.Hacer(v, _control, _audio, destino);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _audio?.Dispose();
        _control?.Dispose();
        base.OnExit(e);
    }
}
