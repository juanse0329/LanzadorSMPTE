using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using LanzadorSmpte.Nucleo;
using Velopack;
using Velopack.Sources;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

/// <summary>Busca versiones nuevas en GitHub. Nunca instala nada sin que se lo pidan.</summary>
public sealed class Actualizador
{
    public const string Repositorio = "https://github.com/juanse0329/LanzadorSMPTE";
    private readonly Control _control;
    private readonly UpdateManager _gestor;
    private UpdateInfo? _nueva;

    public string Version { get; } = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
    public string Estado { get; private set; } = "";
    public bool HayNueva => _nueva is not null;
    public bool Ocupado { get; private set; }

    public Actualizador(Control control, string? carpeta)
    {
        _control = control;
        _gestor = new UpdateManager(carpeta is null ? new GithubSource(Repositorio, null, false) : new SimpleFileSource(new DirectoryInfo(carpeta)));
        if (App.Beta) Estado = "Versión de prueba. No se actualiza sola ni cambia la CueLine que ya tienes instalada.";
        else if (!_gestor.IsInstalled) Estado = "Esta copia no está instalada. Usa el instalador para poder actualizarla desde aquí.";
    }

    public async Task Buscar()
    {
        if (App.Beta || !_gestor.IsInstalled || Ocupado) return;
        Ocupado = true;
        Estado = "Buscando…";
        try
        {
            _nueva = await _gestor.CheckForUpdatesAsync();
            Estado = _nueva is { } n ? $"Hay una versión nueva: {n.TargetFullRelease.Version}" : "Tienes la última versión";
            if (_nueva is not null) _control.Anotar(Nivel.Info, Estado);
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
            _gestor.ApplyUpdatesAndRestart(n);
        }
        catch (Exception e)
        {
            Estado = $"No se pudo actualizar: {e.Message}";
            _control.Anotar(Nivel.Error, Estado);
        }
        finally { Ocupado = false; }
    }

    public async Task BuscarEInstalar() { await Buscar(); await Instalar(); _control.Anotar(Nivel.Info, "Actualizador: " + Estado); }
}
