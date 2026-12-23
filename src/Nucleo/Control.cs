using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;

namespace LanzadorSmpte.Nucleo;

public sealed record Conexion(string Api, string Nombre, int Canal);

public sealed record Show
{
    public int Version { get; init; } = 2;
    public string ArenaHost { get; init; } = "127.0.0.1";
    public int ArenaPuerto { get; init; } = 8080;
    public Conexion? Entrada { get; init; }
    public Conexion? Salida { get; init; }
    public double SalidaDb { get; init; } = -12;
    public int EstableMs { get; init; } = 300;
    public double MaximoMinutos { get; init; } = 10;
    /// <summary>Cuadros por segundo del último SMPTE recibido. Sirve para sumar horas.</summary>
    public int Fps { get; init; } = 30;
    public List<Cancion> Canciones { get; init; } = [];
}

public sealed record Nota(DateTime Hora, Nivel Nivel, string Texto);

public static class Archivo
{
    private static readonly JsonSerializerOptions Forma = new(JsonSerializerDefaults.Web)
        { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // Formato del prototipo y de la versión 0.1: una lista plana de cues con hora absoluta.
    private sealed record CueViejo(string? Id, string? Name, string Start, string? End, List<Destino>? Targets);
    private sealed record ShowViejo(List<CueViejo>? Cues);

    public static Show Leer(string ruta)
    {
        string texto = File.ReadAllText(ruta);
        var show = JsonSerializer.Deserialize<Show>(texto, Forma) ?? throw new JsonException("El archivo está vacío");
        if (JsonSerializer.Deserialize<ShowViejo>(texto, Forma)?.Cues is { } viejos)
            show = show with { Version = 2, Canciones = [.. show.Canciones, .. viejos.Select(Convertir)] };
        foreach (var c in show.Canciones) Revisar(c);
        return show;
    }

    /// <summary>Cada cue antiguo pasa a ser una canción con un cue en su inicio.</summary>
    private static Cancion Convertir(CueViejo v) => new()
    {
        Id = v.Id ?? Cue.Nuevo(), Nombre = v.Name ?? "", Inicio = Tc.Parse(v.Start).ToString(),
        Duracion = string.IsNullOrWhiteSpace(v.End) ? null : Tc.Parse(v.End).Menos(Tc.Parse(v.Start), 30).ToString(),
        Cues = [new Cue { Targets = v.Targets ?? [] }]
    };

    public static void Revisar(Cancion c)
    {
        Tc.Parse(c.Inicio);
        double? dura = string.IsNullOrWhiteSpace(c.Duracion) ? null : Tc.Parse(c.Duracion).Segundos(30);
        if (dura is <= 0) throw new FormatException("La hora final debe ser mayor que la inicial.");
        foreach (var q in c.Cues)
        {
            if (q.Targets is not { Count: > 0 }) throw new FormatException("Agrega al menos una acción.");
            if (Tc.Parse(q.Desfase).Segundos(30) >= dura) throw new FormatException($"El cue «{(q.Nombre == "" ? c.Nombre : q.Nombre)}» queda después del final de la canción.");
        }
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
    private readonly Channel<object> _lanzar = Channel.CreateUnbounded<object>();
    private readonly Channel<string> _escribir = Channel.CreateUnbounded<string>();
    private readonly CancellationTokenSource _fin = new();

    public Monitor Monitor { get; }
    public Arena Arena { get; }
    public Ejecutor Ejecutor { get; }
    private sealed record Fin(string Cancion, bool Natural);
    private sealed record Devolucion(bool Pedida, TaskCompletionSource? Lista = null);
    public Simulador Simulador { get; } = new();
    public Show Show { get; private set; } = new();
    public int VersionNotas { get; private set; }
    public (string Nombre, bool Bien, DateTime Hora)? UltimoLanzamiento { get; private set; }
    public string RutaShow => Path.Combine(_carpeta, "show.json");

    public Control(string carpeta)
    {
        _carpeta = carpeta;
        Directory.CreateDirectory(carpeta);
        Monitor = new Monitor(l => _lanzar.Writer.TryWrite(l), Anotar);
        Arena = new Arena(Anotar);
        Arena.Cambio += Aprender;
        Monitor.Con(m => {
            m.AlTerminar = (c, natural) => _lanzar.Writer.TryWrite(new Fin(c, natural));
            m.AlDetenerse = () => _lanzar.Writer.TryWrite(new Devolucion(false));
        });
        Ejecutor = new Ejecutor(Arena, Anotar, BuscarCue, () => PonerAutomatico(false), l => _lanzar.Writer.TryWrite(l with { Diferido = true }));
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
                if (File.ReadAllText(ruta).Contains("\"cues\"") && !File.ReadAllText(ruta).Contains("\"canciones\""))
                    File.Copy(ruta, Path.Combine(_carpeta, "show-version-0.1.json"), true);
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
            if (m.SinSenal) m.Fps = Show.Fps;
            m.Poner(Show.Canciones);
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

    /// <summary>Anota dónde está cada elemento mientras se sabe con certeza, para seguirlo cuando lo muevan.</summary>
    private void Aprender(Composicion comp)
    {
        lock (_llave)
        {
            bool cambio = false;
            Destino D(Destino d) { var n = Arena.Aprender(comp, d); cambio |= !ReferenceEquals(n, d); return n; }
            var nuevas = Show.Canciones.Select(c => c with { Cues = [.. c.Cues.Select(q => q with { Targets = [.. q.Targets.Select(D)] })] }).ToList();
            int fps = Monitor.Con(m => m.Fps);
            if (cambio || fps != Show.Fps) Cambiar(s => s with { Canciones = nuevas, Fps = fps });
        }
    }

    private Cancion LaCancion(string id) => Show.Canciones.First(c => c.Id == id);

    public void GuardarCancion(Cancion c)
    {
        Archivo.Revisar(c);
        if (c.Nombre.Trim() == "") throw new FormatException("Ponle un nombre a la canción.");
        lock (_llave)
        {
            if (c.Activa && Show.Canciones.FirstOrDefault(x => x.Id != c.Id && x.Activa && Tc.Parse(x.Inicio) == Tc.Parse(c.Inicio)) is { } otra)
                throw new FormatException($"«{otra.Nombre}» ya empieza a esa hora. Cambia la hora o desactiva una.");
            Cambiar(s => s with { Canciones = [.. s.Canciones.Where(x => x.Id != c.Id), c] });
        }
    }

    public void BorrarCancion(string id) => Cambiar(s => s with { Canciones = [.. s.Canciones.Where(c => c.Id != id)] });

    /// <summary>La copia queda desactivada, porque tiene la misma hora que la original.</summary>
    public void DuplicarCancion(string id)
    {
        var c = LaCancion(id);
        Cambiar(s => s with { Canciones = [.. s.Canciones, c with { Id = Cue.Nuevo(), Nombre = c.Nombre + " (copia)", Activa = false,
            Cues = [.. c.Cues.Select(q => q with { Id = Cue.Nuevo() })] }] });
    }

    public void Plegar(string id, bool si) => Cambiar(s => s with { Canciones = [.. s.Canciones.Select(c => c.Id == id ? c with { Plegada = si } : c)] });

    /// <summary>Guarda un cue en una canción. Si estaba en otra, lo pasa.</summary>
    public void GuardarCue(string cancion, Cue cue)
    {
        lock (_llave)
        {
            if (Arena.Actual is { } comp) cue = cue with { Targets = [.. cue.Targets.Select(d => Arena.Aprender(comp, d))] };
            var c = LaCancion(cancion);
            Archivo.Revisar(c with { Cues = [cue] });
            Cambiar(s => s with { Canciones = [.. s.Canciones.Select(x => x with
                { Cues = [.. x.Cues.Where(q => q.Id != cue.Id), .. x.Id == cancion ? new[] { cue } : []] })] });
        }
    }

    public void BorrarCue(string id) => Cambiar(s => s with { Canciones = [.. s.Canciones.Select(c => c with { Cues = [.. c.Cues.Where(q => q.Id != id)] })] });

    public void DuplicarCue(string cancion, Cue q) => GuardarCue(cancion, q with { Id = Cue.Nuevo(), Nombre = (q.Nombre == "" ? "Cue" : q.Nombre) + " (copia)", Activo = false });

    /// <summary>Agrega las canciones de un archivo. No reemplaza las que ya existen a la misma hora.</summary>
    public (int Nuevas, int Omitidas) Importar(string ruta)
    {
        var leidas = Archivo.Leer(ruta).Canciones;
        var nuevas = new List<Cancion>();
        lock (_llave)
        {
            var horas = Show.Canciones.Select(c => Tc.Parse(c.Inicio)).ToHashSet();
            foreach (var c in leidas)
                if (horas.Add(Tc.Parse(c.Inicio)))
                    nuevas.Add(c with { Id = Cue.Nuevo(), Cues = [.. c.Cues.Select(q => q with { Id = Cue.Nuevo() })] });
            if (nuevas.Count > 0) Cambiar(s => s with { Canciones = [.. s.Canciones, .. nuevas] });
        }
        if (Arena.Actual is { } comp) Aprender(comp);
        Anotar(Nivel.Info, $"Canciones importadas: {nuevas.Count}. Omitidas por tener la misma hora: {leidas.Count - nuevas.Count}");
        return (nuevas.Count, leidas.Count - nuevas.Count);
    }

    public void PonerAutomatico(bool si)
    {
        Monitor.Con(m => m.Automatico = si);
        Anotar(Nivel.Info, si ? "Lanzamiento AUTOMÁTICO" : "Lanzamiento BLOQUEADO");
    }

    public void LanzarManual(Cancion c, Cue q) => _lanzar.Writer.TryWrite(new Lanzamiento(q.Nombre == "" ? c.Nombre : $"{c.Nombre}, {q.Nombre}",
        [.. q.Targets.Select(d => new Paso(d, q.Id, 0))], "manual", false) { Cancion = c.Id });

    /// <summary>Hace una acción suelta ya mismo, para ver cómo queda.</summary>
    public void Probar(Destino d) => _lanzar.Writer.TryWrite(new Lanzamiento("Prueba", [new Paso(d, "", 0)], "manual", false));

    /// <summary>Devuelve a su valor original todo lo que cambió la app, aunque esté bloqueada.</summary>
    public Task DevolverControles()
    {
        var lista = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return _lanzar.Writer.TryWrite(new Devolucion(true, lista)) ? lista.Task : Task.CompletedTask;
    }

    public Cue? BuscarCue(string id) => Show.Canciones.SelectMany(c => c.Cues).FirstOrDefault(q => q.Id == id);

    private async Task AtenderLanzamientos()
    {
        await foreach (var x in _lanzar.Reader.ReadAllAsync(_fin.Token))
        {
            bool auto = Monitor.Con(m => m.Automatico);
            if (x is Devolucion v)
            {
                try { if (auto || v.Pedida) await Ejecutor.DevolverTodo(); else Ejecutor.CancelarEsperas(); }
                catch (Exception e) { Anotar(Nivel.Error, $"Al devolver los controles: {e.Message}"); }
                v.Lista?.TrySetResult();
                continue;
            }
            if (x is Fin f)
            {
                // bloqueado = nada sale solo, tampoco los valores originales
                try { if (auto) await (f.Natural ? Ejecutor.Terminar(f.Cancion) : Ejecutor.DevolverTodo()); else Ejecutor.CancelarEsperas(); }
                catch (Exception e) { Anotar(Nivel.Error, $"Al terminar la canción: {e.Message}"); }
                continue;
            }
            var l = (Lanzamiento)x;
            if (l is { Diferido: true, Motivo: "automático" } && !auto) { Anotar(Nivel.Aviso, $"BLOQUEADO: no siguió «{l.Nombre}»"); continue; }
            bool bien = true;
            try { bien = await Ejecutor.Ejecutar(l); }
            catch (Exception e)
            {
                bien = false;
                Anotar(Nivel.Error, $"«{l.Nombre}»: error inesperado, {e.Message}");
            }
            if (l.Pasos.Count > 0 && !l.SoloControles) UltimoLanzamiento = (l.Nombre, bien, DateTime.Now);
        }
    }

    /// <summary>Unos segundos antes de cada cue confirma que sus elementos existan, para avisar a tiempo.</summary>
    private async Task PrepararSiguiente()
    {
        string? visto = null;
        while (!_fin.IsCancellationRequested)
        {
            await Task.Delay(500, _fin.Token);
            var cue = Monitor.Con(m => m.Siguiente());
            if (cue is null || cue.Falta > 10) { visto = null; continue; }
            if (cue.Id == visto) continue;
            visto = cue.Id;
            foreach (var d in cue.Targets)
            {
                try
                {
                    if (await Ejecutor.Comprobar(d) is { } falla) Anotar(Nivel.Error, $"En {cue.Falta:0} s toca «{cue.Nombre}», pero {d.Name}: {falla}");
                }
                catch (Exception) { Anotar(Nivel.Error, $"En {cue.Falta:0} s toca «{cue.Nombre}» y Arena no responde"); break; }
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
        // al cerrar, el video no se queda con cambios a medias
        Monitor.Con(m => m.Automatico = false);
        DevolverControles().Wait(2500);
        _fin.Cancel();
        Monitor.Dispose();
        Arena.Dispose();
    }
}
