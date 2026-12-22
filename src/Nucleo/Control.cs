using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;

namespace LanzadorSmpte.Nucleo;

public sealed record Conexion(string Api, string Nombre, int Canal);

public sealed record Show
{
    public int Version { get; init; } = 1;
    public string ArenaHost { get; init; } = "127.0.0.1";
    public int ArenaPuerto { get; init; } = 8080;
    public Conexion? Entrada { get; init; }
    public Conexion? Salida { get; init; }
    public double SalidaDb { get; init; } = -12;
    public int EstableMs { get; init; } = 300;
    public double MaximoMinutos { get; init; } = 10;
    public List<Cue> Cues { get; init; } = [];
}

public sealed record Nota(DateTime Hora, Nivel Nivel, string Texto);

public static class Archivo
{
    private static readonly JsonSerializerOptions Forma = new(JsonSerializerDefaults.Web)
        { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static Show Leer(string ruta) =>
        JsonSerializer.Deserialize<Show>(File.ReadAllText(ruta), Forma) ?? throw new JsonException("El archivo está vacío");

    /// <summary>Lee los cues de esta app o del prototipo: los dos los guardan igual.</summary>
    public static List<Cue> LeerCues(string ruta)
    {
        var cues = Leer(ruta).Cues;
        foreach (var c in cues) Revisar(c);
        return cues;
    }

    public static void Revisar(Cue c)
    {
        var a = Tc.Parse(c.Start);
        if (!string.IsNullOrWhiteSpace(c.End) && Tc.Parse(c.End).Segundos(30) <= a.Segundos(30))
            throw new FormatException("La hora final debe ser mayor que la inicial.");
        if (c.Targets is not { Count: > 0 }) throw new FormatException("Elige al menos un video, columna o grupo.");
    }

    public static void Guardar(string ruta, Show show)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(ruta))!);
        string nuevo = ruta + ".nuevo";
        File.WriteAllText(nuevo, JsonSerializer.Serialize(show, Forma));
        if (File.Exists(ruta)) File.Replace(nuevo, ruta, ruta + ".anterior");
        else File.Move(nuevo, ruta);
    }
}

/// <summary>Une todo: SMPTE, Arena, cues y registro. La ventana solo muestra y pide.</summary>
public sealed class Control : IDisposable
{
    private readonly string _carpeta;
    private readonly object _llave = new();
    private readonly LinkedList<Nota> _notas = new();
    private readonly Channel<(Cue Cue, string Motivo)> _lanzar = Channel.CreateUnbounded<(Cue, string)>();
    private readonly Channel<string> _escribir = Channel.CreateUnbounded<string>();
    private readonly CancellationTokenSource _fin = new();

    public Monitor Monitor { get; }
    public Arena Arena { get; }
    public Simulador Simulador { get; } = new();
    public Show Show { get; private set; } = new();
    public int VersionNotas { get; private set; }
    public (string Cue, bool Bien, DateTime Hora)? UltimoLanzamiento { get; private set; }
    public string RutaShow => Path.Combine(_carpeta, "show.json");

    public Control(string carpeta)
    {
        _carpeta = carpeta;
        Directory.CreateDirectory(carpeta);
        Monitor = new Monitor(c => _lanzar.Writer.TryWrite((c, "automático")), Anotar);
        Arena = new Arena(Anotar);
        _ = Task.Run(EscribirRegistro);
        _ = Task.Run(AtenderLanzamientos);
        _ = Task.Run(PrepararSiguiente);
        Cargar();
        Aplicar();
        Arena.Conectar(Show.ArenaHost, Show.ArenaPuerto);
    }

    private void Cargar()
    {
        foreach (var ruta in new[] { RutaShow, RutaShow + ".anterior" })
        {
            if (!File.Exists(ruta)) continue;
            try
            {
                var s = Archivo.Leer(ruta);
                foreach (var c in s.Cues) Archivo.Revisar(c);
                Show = s;
                if (ruta != RutaShow) Anotar(Nivel.Aviso, "Se recuperó la copia anterior del show");
                return;
            }
            catch (Exception e) when (e is JsonException or FormatException or IOException)
            {
                Anotar(Nivel.Error, $"No se pudo leer {Path.GetFileName(ruta)}: {e.Message}");
                try { File.Copy(ruta, ruta + $".danado-{DateTime.Now:yyyyMMdd-HHmmss}", true); } catch (IOException) { }
            }
        }
    }

    private void Aplicar()
    {
        Simulador.Db = Show.SalidaDb;
        Monitor.Con(m =>
        {
            m.Estable = Show.EstableMs / 1000.0;
            m.DuracionMaxima = Show.MaximoMinutos * 60;
            m.PonerCues(Show.Cues);
        });
    }

    /// <summary>Cambia el show, lo guarda y avisa si no se pudo guardar.</summary>
    public void Cambiar(Func<Show, Show> f)
    {
        lock (_llave)
        {
            var antes = Show;
            Show = f(Show);
            Aplicar();
            if (Show.ArenaHost != antes.ArenaHost || Show.ArenaPuerto != antes.ArenaPuerto)
                Arena.Conectar(Show.ArenaHost, Show.ArenaPuerto);
            try { Archivo.Guardar(RutaShow, Show); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { Anotar(Nivel.Error, $"No se pudo guardar el show: {e.Message}"); }
        }
    }

    public void GuardarCue(Cue cue)
    {
        cue = cue with { Start = Tc.Parse(cue.Start).ToString(), End = string.IsNullOrWhiteSpace(cue.End) ? null : Tc.Parse(cue.End).ToString() };
        Archivo.Revisar(cue);
        if (string.IsNullOrWhiteSpace(cue.Name)) cue = cue with { Name = cue.Targets[0].Name };
        if (Show.Cues.Any(c => c.Id != cue.Id && Tc.Parse(c.Start) == Tc.Parse(cue.Start)))
            throw new FormatException($"Ya hay un cue en {cue.Start}.");
        Cambiar(s => s with { Cues = [.. s.Cues.Where(c => c.Id != cue.Id), cue] });
    }

    public void BorrarCue(string id) => Cambiar(s => s with { Cues = [.. s.Cues.Where(c => c.Id != id)] });

    /// <summary>Agrega los cues de un archivo. No reemplaza los que ya existen a la misma hora.</summary>
    public (int Nuevos, int Omitidos) Importar(string ruta)
    {
        var cues = Archivo.LeerCues(ruta);
        var horas = Show.Cues.Select(c => Tc.Parse(c.Start)).ToHashSet();
        var ids = Show.Cues.Select(c => c.Id).ToHashSet();
        var nuevos = new List<Cue>();
        foreach (var c in cues)
            if (horas.Add(Tc.Parse(c.Start))) nuevos.Add(ids.Add(c.Id) ? c : c with { Id = new Cue().Id });
        if (nuevos.Count > 0) Cambiar(s => s with { Cues = [.. s.Cues, .. nuevos] });
        Anotar(Nivel.Info, $"Cues importados: {nuevos.Count}. Omitidos por tener la misma hora: {cues.Count - nuevos.Count}");
        return (nuevos.Count, cues.Count - nuevos.Count);
    }

    public void PonerAutomatico(bool si)
    {
        Monitor.Con(m => m.Automatico = si);
        Anotar(Nivel.Info, si ? "Lanzamiento AUTOMÁTICO" : "Lanzamiento BLOQUEADO");
    }

    public void LanzarManual(Cue cue) => _lanzar.Writer.TryWrite((cue, "manual"));

    private async Task AtenderLanzamientos()
    {
        await foreach (var (cue, motivo) in _lanzar.Reader.ReadAllAsync(_fin.Token))
        {
            bool bien = true;
            try
            {
                foreach (var r in await Arena.Lanzar(cue.Targets))
                {
                    bien &= r.Bien;
                    Anotar(r.Bien ? Nivel.Bien : Nivel.Error,
                        $"«{cue.Name}» → {r.Destino.Name}: {(r.Bien ? "" : "NO se lanzó, ")}{r.Texto} ({motivo})");
                }
            }
            catch (Exception e)
            {
                bien = false;
                Anotar(Nivel.Error, $"«{cue.Name}»: error inesperado, {e.Message}");
            }
            UltimoLanzamiento = (cue.Name, bien, DateTime.Now);
        }
    }

    /// <summary>Unos segundos antes de cada cue confirma que sus elementos existan, para avisar a tiempo.</summary>
    private async Task PrepararSiguiente()
    {
        string? visto = null;
        while (!_fin.IsCancellationRequested)
        {
            await Task.Delay(500, _fin.Token);
            var (cue, falta) = Monitor.Con(m => m.Siguiente());
            if (cue is null || falta > 10) { visto = null; continue; }
            if (cue.Id == visto) continue;
            visto = cue.Id;
            foreach (var d in cue.Targets)
            {
                try
                {
                    var (e, falla) = await Arena.Verificar(d);
                    if (e is null) Anotar(Nivel.Error, $"En {falta:0} s toca «{cue.Name}», pero {d.Name}: {falla}");
                }
                catch (Exception) { Anotar(Nivel.Error, $"En {falta:0} s toca «{cue.Name}» y Arena no responde"); break; }
            }
        }
    }

    public void Anotar(Nivel nivel, string texto)
    {
        var n = new Nota(DateTime.Now, nivel, texto);
        lock (_notas)
        {
            _notas.AddFirst(n);
            if (_notas.Count > 300) _notas.RemoveLast();
            VersionNotas++;
        }
        _escribir.Writer.TryWrite($"{n.Hora:HH:mm:ss.fff} {nivel,-6} {texto}");
    }

    public Nota[] Notas() { lock (_notas) return [.. _notas]; }

    private async Task EscribirRegistro()
    {
        await foreach (var linea in _escribir.Reader.ReadAllAsync())
            try { await File.AppendAllTextAsync(Path.Combine(_carpeta, $"registro-{DateTime.Now:yyyy-MM-dd}.txt"), linea + Environment.NewLine); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        _fin.Cancel();
        Monitor.Dispose();
        Arena.Dispose();
    }
}
