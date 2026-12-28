using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using LanzadorSmpte.Nucleo;
using Velopack;
using Velopack.Sources;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

/// <summary>Busca versiones nuevas en GitHub, sola al abrir y cada 20 minutos. Nunca descarga ni instala nada sin que se lo pidan.</summary>
public sealed class Actualizador
{
    public const string Repositorio = "https://github.com/juanse0329/LanzadorSMPTE";
    /// <summary>La beta tiene su propio lugar, aparte de las versiones publicadas.</summary>
    private const string DeBeta = Repositorio + "/releases/download/beta";
    private static readonly TimeSpan Cada = TimeSpan.FromMinutes(20);
    private readonly Control _control;
    private readonly UpdateManager _gestor;
    private UpdateInfo? _nueva;
    private DateTime _ultima;

    public string Version { get; } = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
    public string Estado { get; private set; } = "";
    public bool HayNueva => _nueva is not null;
    public bool Ocupado { get; private set; }

    public Actualizador(Control control, string? carpeta)
    {
        _control = control;
        _gestor = new UpdateManager(carpeta is not null ? new SimpleFileSource(new DirectoryInfo(carpeta)) : App.Beta ? new SimpleWebSource(DeBeta) : new GithubSource(Repositorio, null, false));
        if (!_gestor.IsInstalled) Estado = "Esta copia no está instalada. Usa el instalador para poder actualizarla desde aquí.";
    }

    /// <summary>La búsqueda automática. Espera si está llegando SMPTE.</summary>
    public void Vigilar()
    {
        if (DateTime.UtcNow - _ultima >= Cada && _control.Monitor.Estado().SinSenal) _ = Buscar();
    }

    public async Task Buscar()
    {
        _ultima = DateTime.UtcNow;
        if (!_gestor.IsInstalled || Ocupado) return;
        Ocupado = true;
        Estado = "Buscando…";
        try
        {
            string? antes = _nueva?.TargetFullRelease.Version.ToString();
            _nueva = await _gestor.CheckForUpdatesAsync();
            Estado = _nueva is { } n ? $"Hay una versión nueva: {n.TargetFullRelease.Version}" : "Tienes la última versión";
            if (_nueva is { } x && x.TargetFullRelease.Version.ToString() != antes) _control.Anotar(Nivel.Info, Estado);
        }
        catch (Exception e)
        {
            Estado = e is HttpRequestException { StatusCode: HttpStatusCode.NotFound }
                ? "No hay versiones publicadas a las que la app pueda llegar" : $"No se pudo buscar: {e.Message}";
        }
        finally { Ocupado = false; }
    }

    public async Task Instalar()
    {
        if (_nueva is not { } n || Ocupado) return;
        Ocupado = true;
        try
        {
            await _gestor.DownloadUpdatesAsync(n, p => Estado = $"Descargando: {p} %");
            Estado = "Instalando…";
            await Task.WhenAny(_control.DevolverControles(), Task.Delay(2500));
            LectorTarjeta.Soltar(true);
            _gestor.ApplyUpdatesAndRestart(n);
        }
        catch (Exception e)
        {
            LectorTarjeta.Soltar(false);
            Estado = $"No se pudo actualizar: {e.Message}";
            _control.Anotar(Nivel.Error, Estado);
        }
        finally { Ocupado = false; }
    }

    public async Task BuscarEInstalar() { while (Ocupado) await Task.Delay(100); if (!HayNueva) await Buscar(); await Instalar(); _control.Anotar(Nivel.Info, "Actualizador: " + Estado); }
}
