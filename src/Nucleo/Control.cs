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
    /// <summary>Abre la tarjeta ASIO como hasta la 0.7.4: con todos sus canales y dentro del programa. Solo para comparar.</summary>
    public double SalidaDb { get; init; } = -12;
    public int EstableMs { get; init; } = 300;
    public double MaximoMinutos { get; init; } = 10;
    /// <summary>Cuadros por segundo del último SMPTE recibido. Sirve para sumar horas.</summary>
    public int Fps { get; init; } = 30;
    public List<Cancion> Canciones { get; init; } = [];
    /// <summary>
    /// Las escenas como se guardaron por última vez. Canciones es la copia de trabajo de la que está en uso:
    /// también queda en el archivo, para no perderla si el computador se apaga, pero solo pasa a la escena al guardar.
    /// </summary>
    public List<Escena> Escenas { get; init; } = [];
    public string EscenaActual { get; init; } = "";
    /// <summary>Canciones plegadas en la vista general. Es comodidad de la pantalla: no forma parte de la escena.</summary>
    public List<string>? Plegadas { get; init; }
    /// <summary>Cómo se ordena la lista de canciones: "hora", "nombre" o "duracion".</summary>
    public string Orden { get; init; } = "hora";
    public Vista Vista { get; init; } = new();
    /// <summary>Vidrio, difuminados y movimiento. Sin ellos la app se ve plana y casi no usa la tarjeta de video.</summary>
    public bool Efectos { get; init; } = true;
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
        foreach (var c in show.Canciones.Concat(show.Escenas.SelectMany(e => e.Canciones))) Revisar(c);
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
            if (q.Targets is null) throw new FormatException("Un cue del archivo está incompleto.");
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
    private sealed record Olvido;
    private sealed record Vencidos;
    private volatile bool _venciendo;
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
        Monitor = new Monitor(l => _lanzar.Writer.TryWrite(l), Anotar) { Volumen = () => Show?.Entrada?.Api != "SIM" ? 1 : Simulador.Silencio ? 0 : (float)Math.Pow(10, Simulador.Db / 20) };
        Monitor.AlRecortar = x => _ = Task.Run(() => GuardarRecorte(x));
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
        _ = Task.Run(VigilarActivos);
        Cargar();
        Show = Ordenada(Show);
        Comparar();
        if (SinGuardar) Anotar(Nivel.Aviso, $"La escena «{Escena.Nombre}» tiene cambios sin guardar de la última vez");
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
                Show = Ordenada(s);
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

    /// <summary>Se asegura de que la escena en uso exista.</summary>
    private static Show Ordenada(Show s)
    {
        s = s with { Plegadas = s.Plegadas ?? [.. s.Canciones.Where(c => c.Plegada).Select(c => c.Id)] };
        if (s.Escenas.Exists(e => e.Id == s.EscenaActual)) return s;
        var nueva = new Escena { Id = s.EscenaActual == "" ? Cue.Nuevo() : s.EscenaActual, Canciones = s.Canciones };
        return s with { EscenaActual = nueva.Id, Escenas = [nueva, .. s.Escenas] };
    }

    /// <summary>La copia de trabajo es distinta de la escena guardada.</summary>
    public bool SinGuardar { get; private set; }

    private static string Huella(IEnumerable<Cancion> cs) => JsonSerializer.Serialize(cs.OrderBy(c => c.Id, StringComparer.Ordinal)
        .Select(c => c with { Plegada = false, Cues = [.. c.Cues.OrderBy(q => q.Id, StringComparer.Ordinal)] }));
    private void Comparar() => SinGuardar = Huella(Show.Canciones) != Huella(Escena.Canciones);

    private void Aplicar()
    {
        Simulador.Db = Show.SalidaDb;
        Monitor.Con(m =>
        {
            m.Estable = Show.EstableMs / 1000.0;
            m.DuracionMaxima = Show.MaximoMinutos * 60;
            if (m.SinSenal) m.Fps = Show.Fps;
            // un cue sin acciones no existe para el automático: ni se lanza ni aparece como el siguiente
            m.Poner(Show.Canciones.Exists(c => c.Cues.Exists(q => q.Pendiente)) ? [.. Show.Canciones.Select(c => c with { Cues = [.. c.Cues.Where(q => !q.Pendiente)] })] : Show.Canciones);
        });
    }

    /// <summary>Cambia el show, lo guarda y avisa si no se pudo guardar.</summary>
    public void Cambiar(Func<Show, Show> f)
    {
        lock (_llave)
        {
            var antes = Show;
            Show = Ordenada(f(Show));
            if (!ReferenceEquals(antes.Canciones, Show.Canciones) || !ReferenceEquals(antes.Escenas, Show.Escenas)) Comparar();
            Aplicar();
            if (Show.ArenaHost != antes.ArenaHost || Show.ArenaPuerto != antes.ArenaPuerto)
                Arena.Conectar(Show.ArenaHost, Show.ArenaPuerto);
            try { Archivo.Guardar(RutaShow, Show); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { Anotar(Nivel.Error, $"No se pudo guardar el show: {e.Message}"); }
        }
    }

    // ---------- deshacer ----------
    private sealed record Estado(string Que, List<Cancion> Canciones, long Paso);
    private const int MaximoPasos = 100;
    private readonly List<Estado> _deshacer = [], _rehacer = [];
    private long _paso;
    /// <summary>Número del último cambio hecho a mano en canciones o cues.</summary>
    public long UltimoPaso { get { lock (_llave) return _paso; } }

    /// <summary>Un cambio de la persona en canciones o cues. Se puede deshacer.</summary>
    private void Editar(string que, Func<List<Cancion>, List<Cancion>> f)
    {
        lock (_llave)
        {
            var antes = Show.Canciones;
            Cambiar(s => s with { Canciones = f(s.Canciones) });
            if (Huella(antes) == Huella(Show.Canciones)) return;
            _deshacer.Add(new(que, antes, ++_paso));
            if (_deshacer.Count > MaximoPasos) _deshacer.RemoveAt(0);
            _rehacer.Clear();
        }
    }

    /// <summary>Deshace el último cambio, si es posterior al paso indicado. Solo edita: nunca lanza nada. Devuelve qué deshizo.</summary>
    public string? Deshacer(long desde = 0) => Pasar(_deshacer, _rehacer, desde, "Deshecho");
    public string? Rehacer(long desde = 0) => Pasar(_rehacer, _deshacer, desde, "Rehecho");

    private string? Pasar(List<Estado> de, List<Estado> a, long desde, string como)
    {
        lock (_llave)
        {
            if (de.Count == 0 || de[^1].Paso <= desde) return null;
            var x = de[^1];
            de.RemoveAt(de.Count - 1);
            a.Add(x with { Canciones = Show.Canciones });
            Cambiar(s => s with { Canciones = x.Canciones });
            if (Arena.Actual is { } comp) Aprender(comp);
            Anotar(Nivel.Info, $"{como}: {x.Que}");
            return x.Que;
        }
    }

    /// <summary>Dice si una canción cambió desde esa copia. No cuenta lo que CueLine aprende sola de Arena.</summary>
    public bool Cambio(Cancion antes)
    {
        static string H(Cancion c) => Huella([c with { Cues = [.. c.Cues.Select(q => q with { Targets = [.. q.Targets.Select(d => d with { Id = null, Capa = null, Otros = null })] })] }]);
        return Show.Canciones.Find(c => c.Id == antes.Id) is not { } hoy || H(hoy) != H(antes);
    }

    /// <summary>Dice si un cue cambió o se borró desde esa copia. No cuenta lo que CueLine aprende sola de Arena.</summary>
    public bool Cambio(Cue antes)
    {
        static string H(Cue q) => Huella([new Cancion { Id = "", Cues = [q with { Targets = [.. q.Targets.Select(d => d with { Id = null, Capa = null, Otros = null })] }] }]);
        return BuscarCue(antes.Id) is not { } hoy || H(hoy) != H(antes);
    }

    /// <summary>Deja una canción como en esa copia.</summary>
    public void Restaurar(Cancion antes, string que)
    {
        var suyos = antes.Cues.Select(q => q.Id).ToHashSet();
        Editar(que, cs => [.. cs.Select(c => c.Id == antes.Id ? antes : c.Cues.Exists(q => suyos.Contains(q.Id)) ? c with { Cues = [.. c.Cues.Where(q => !suyos.Contains(q.Id))] } : c)]);
        if (Arena.Actual is { } comp) Aprender(comp);
    }

    private string DeCancion(string id) => Show.Canciones.Find(c => c.Id == id)?.Nombre ?? "";
    private static string DeCue(Cue? q) => q is null || q.Nombre == "" ? "cue" : $"cue «{q.Nombre}»";

    /// <summary>Anota dónde está cada elemento mientras se sabe con certeza, para seguirlo cuando lo muevan.</summary>
    private void Aprender(Composicion comp)
    {
        lock (_llave)
        {
            bool cambio = false;
            var vistos = new Dictionary<Destino, Destino>(ReferenceEqualityComparer.Instance);
            Destino D(Destino d)
            {
                if (vistos.TryGetValue(d, out var ya)) return ya;
                var n = vistos[d] = Arena.Aprender(comp, d);
                cambio |= !ReferenceEquals(n, d);
                return n;
            }
            List<Cancion> Todas(List<Cancion> cs) => [.. cs.Select(c => c with { Cues = [.. c.Cues.Select(q => q with { Targets = [.. q.Targets.Select(D)] })] })];
            var nuevas = Todas(Show.Canciones);
            // saber dónde está un video no es un cambio de la persona: se anota también en la escena guardada
            var guardadas = Todas(Escena.Canciones);
            int fps = Monitor.Con(m => m.Fps);
            // al deshacer también hay que saber dónde está cada video ahora
            if (cambio) foreach (var pila in new[] { _deshacer, _rehacer }) for (int i = 0; i < pila.Count; i++) pila[i] = pila[i] with { Canciones = Todas(pila[i].Canciones) };
            if (cambio || fps != Show.Fps) Cambiar(s => s with { Canciones = nuevas, Fps = fps,
                Escenas = [.. s.Escenas.Select(e => e.Id == s.EscenaActual ? e with { Canciones = guardadas } : e)] });
        }
    }

    /// <summary>Hace varias cosas sin que nadie más cambie el show en medio.</summary>
    public T Junto<T>(Func<T> f) { lock (_llave) return f(); }

    private Cancion LaCancion(string id) => Show.Canciones.First(c => c.Id == id);

    public void GuardarCancion(Cancion c)
    {
        Archivo.Revisar(c);
        if (c.Nombre.Trim() == "") throw new FormatException("Ponle un nombre a la canción.");
        lock (_llave)
        {
            if (c.Activa && Show.Canciones.FirstOrDefault(x => x.Id != c.Id && x.Activa && Tc.Parse(x.Inicio) == Tc.Parse(c.Inicio)) is { } otra)
                throw new FormatException($"«{otra.Nombre}» ya empieza a esa hora. Cambia la hora o desactiva una.");
            Editar($"{(Show.Canciones.Exists(x => x.Id == c.Id) ? "editar" : "agregar")} la canción «{c.Nombre}»", cs => [.. cs.Where(x => x.Id != c.Id), c]);
        }
    }

    public void BorrarCancion(string id) => Editar($"borrar la canción «{DeCancion(id)}»", cs => [.. cs.Where(c => c.Id != id)]);

    /// <summary>La copia queda desactivada, porque tiene la misma hora que la original.</summary>
    public void DuplicarCancion(string id)
    {
        var c = LaCancion(id);
        Editar($"duplicar la canción «{c.Nombre}»", cs => [.. cs, c with { Id = Cue.Nuevo(), Nombre = c.Nombre + " (copia)", Activa = false,
            Cues = [.. c.Cues.Select(q => q with { Id = Cue.Nuevo() })] }]);
    }

    public void Ordenar(string como) => Cambiar(s => s with { Orden = como });

    /// <summary>Las canciones en el orden elegido. Las que no tienen final van al último cuando se ordena por duración.</summary>
    public static IEnumerable<Cancion> Ordenadas(IEnumerable<Cancion> canciones, string orden)
    {
        static double Hora(Cancion c) => Tc.Parse(c.Inicio).Segundos(30);
        static double Largo(Cancion c) => string.IsNullOrWhiteSpace(c.Duracion) ? double.MaxValue : Tc.Parse(c.Duracion).Segundos(30);
        return orden switch
        {
            "nombre" => canciones.OrderBy(c => c.Nombre.Trim(), StringComparer.Create(new System.Globalization.CultureInfo("es"), true)).ThenBy(Hora),
            "duracion" => canciones.OrderBy(Largo).ThenBy(Hora),
            _ => canciones.OrderBy(Hora).ThenBy(c => !c.Activa)
        };
    }

    /// <summary>Busca en el nombre sin fijarse en tildes ni mayúsculas. Si se escriben números, también por la hora de inicio.</summary>
    public static bool Coincide(Cancion c, string busca)
    {
        static string Plano(string s) => string.Concat(s.Normalize(System.Text.NormalizationForm.FormD).Where(x => char.GetUnicodeCategory(x) != System.Globalization.UnicodeCategory.NonSpacingMark)).ToLowerInvariant();
        string q = Plano(busca.Trim());
        return Plano(c.Nombre).Contains(q) || q != "" && char.IsDigit(q[0]) && (c.Inicio.StartsWith(q) || c.Inicio.Replace(":", "").StartsWith(q));
    }

    public void Plegar(string id, bool si) => Cambiar(s => s with { Plegadas = [.. s.Plegadas!.Where(x => x != id), .. si ? new[] { id } : []] });

    /// <summary>Guarda un cue en una canción. Si estaba en otra, lo pasa.</summary>
    public void GuardarCue(string cancion, Cue cue, string? que = null)
    {
        lock (_llave)
        {
            if (Arena.Actual is { } comp) cue = cue with { Targets = [.. cue.Targets.Select(d => Arena.Aprender(comp, d))] };
            var c = LaCancion(cancion);
            Archivo.Revisar(c with { Cues = [cue] });
            Editar(que ?? $"{(BuscarCue(cue.Id) is null ? "agregar" : "editar")} el {DeCue(cue)} de «{c.Nombre}»", cs => [.. cs.Select(x => x with
                { Cues = [.. x.Cues.Where(q => q.Id != cue.Id), .. x.Id == cancion ? new[] { cue } : []] })]);
        }
    }

    public void BorrarCue(string id) => Editar($"borrar el {DeCue(BuscarCue(id))}", cs => [.. cs.Select(c => c with { Cues = [.. c.Cues.Where(q => q.Id != id)] })]);

    /// <summary>Cambia la hora de un cue dentro de su canción.</summary>
    public void MoverCue(string cancion, string id, Tc desfase)
    {
        lock (_llave)
            if (LaCancion(cancion).Cues.Find(q => q.Id == id) is { } q)
                GuardarCue(cancion, q with { Desfase = desfase.ToString() }, $"mover el {DeCue(q)}");
    }

    /// <summary>Dice si a esa distancia del inicio la canción todavía suena.</summary>
    public bool Cabe(Cancion c, string desfase)
    {
        int fps = Monitor.Con(m => m.Fps);
        double s = Tc.Parse(desfase).Segundos(fps);
        if (!string.IsNullOrWhiteSpace(c.Duracion) && s >= Tc.Parse(c.Duracion).Segundos(fps)) return false;
        return !(Monitor.Con(m => m.FinDe(c.Id)) - Tc.Parse(c.Inicio).Segundos(fps) <= s);
    }

    /// <summary>Copia un cue a otras canciones, a la misma distancia del inicio. Las copias quedan activas.</summary>
    public void CopiarCue(Cue q, IReadOnlyCollection<string> canciones)
    {
        lock (_llave)
        {
            foreach (var id in canciones)
                if (LaCancion(id) is var c && !Cabe(c, q.Desfase)) throw new FormatException($"«{c.Nombre}» termina antes de +{q.Desfase}: el cue no cabe.");
            Editar($"copiar el {DeCue(q)}", cs => [.. cs.Select(c => canciones.Contains(c.Id) ? c with { Cues = [.. c.Cues, q with { Id = Cue.Nuevo(), Activo = true }] } : c)]);
            Anotar(Nivel.Info, $"{char.ToUpper(DeCue(q)[0])}{DeCue(q)[1..]} copiado a {string.Join(", ", canciones.Select(DeCancion))}");
        }
    }

    public void AlternarCue(string cancion, string id)
    {
        lock (_llave)
            if (LaCancion(cancion).Cues.Find(q => q.Id == id) is { } q)
            {
                Editar($"{(q.Activo ? "desactivar" : "activar")} el {DeCue(q)}", cs => [.. cs.Select(c => c with { Cues = [.. c.Cues.Select(x => x.Id == id ? x with { Activo = !x.Activo } : x)] })]);
                Anotar(Nivel.Info, $"Cue «{(q.Nombre == "" ? LaCancion(cancion).Nombre : q.Nombre)}» {(q.Activo ? "desactivado" : "activado")}");
            }
    }

    // ---------- escenas ----------
    public Escena Escena => Show.Escenas.First(e => e.Id == Show.EscenaActual);

    /// <summary>Pasa la copia de trabajo a la escena en uso.</summary>
    public void GuardarEscena()
    {
        Cambiar(s => s with { Escenas = [.. s.Escenas.Select(e => e.Id == s.EscenaActual ? e with { Canciones = s.Canciones } : e)] });
        Anotar(Nivel.Bien, $"Escena guardada: {Escena.Nombre}");
    }

    /// <summary>Vuelve a la escena como se guardó por última vez.</summary>
    public void DescartarCambios() => Editar("volver a lo guardado", _ => Escena.Canciones);

    private string NombreLibre(string nombre, string? id = null)
    {
        nombre = nombre.Trim();
        if (nombre == "") throw new FormatException("Ponle un nombre a la escena.");
        if (Show.Escenas.Exists(e => e.Id != id && e.Nombre.Equals(nombre, StringComparison.CurrentCultureIgnoreCase))) throw new FormatException($"Ya hay una escena «{nombre}».");
        return nombre;
    }

    private static List<Cancion> Copia(IEnumerable<Cancion> cs) => [.. cs.Select(c => c with { Id = Cue.Nuevo(), Cues = Renombrar(c.Cues) })];

    // los identificadores son nuevos, y los cues que llaman a otro de su canción siguen llamando al correcto
    private static List<Cue> Renombrar(List<Cue> cues)
    {
        var id = cues.ToDictionary(q => q.Id, _ => Cue.Nuevo());
        return [.. cues.Select(q => q with { Id = id[q.Id], Targets = [.. q.Targets.Select(d => d.Accion == "cue" && id.TryGetValue(d.Texto ?? "", out var n) ? d with { Texto = n } : d)] })];
    }

    /// <summary>Crea una escena y pasa a ella: vacía, o con lo que se ve ahora. La anterior queda como se guardó.</summary>
    public void CrearEscena(string nombre, bool copia)
    {
        lock (_llave)
        {
            var e = new Escena { Nombre = NombreLibre(nombre), Canciones = copia ? Copia(Show.Canciones) : [], Deck = copia ? Escena.Deck : null };
            Cambiar(s => s with { Escenas = [.. s.Escenas, e] });
            Usar(e);
        }
    }

    public void LlamarEscena(string id)
    {
        lock (_llave)
            if (id != Show.EscenaActual && Show.Escenas.Find(e => e.Id == id) is { } e) Usar(e);
    }

    private void Usar(Escena e)
    {
        // lo que cambió la escena anterior vuelve a como estaba, y sus videos ya no se cierran solos
        _ = DevolverControles();
        _lanzar.Writer.TryWrite(new Olvido());
        Cambiar(s => s with { EscenaActual = e.Id, Canciones = e.Canciones });
        _deshacer.Clear(); _rehacer.Clear();       // lo anterior era de otra escena
        Anotar(Nivel.Info, $"Escena en uso: {e.Nombre}");
        if (e.Deck is { } d) _lanzar.Writer.TryWrite(new Lanzamiento("Escena " + e.Nombre, [new Paso(d, "", 0)], "manual", false));
        else if (Arena.Actual is { } comp) Aprender(comp);
    }

    public void NombrarEscena(string nombre)
    {
        lock (_llave)
        {
            nombre = NombreLibre(nombre, Show.EscenaActual);
            Cambiar(s => s with { Escenas = [.. s.Escenas.Select(e => e.Id == s.EscenaActual ? e with { Nombre = nombre } : e)] });
        }
    }

    /// <summary>Asocia la escena en uso al deck activo de Arena, o la suelta si ya tenía uno.</summary>
    public void AlternarDeck()
    {
        Destino? d = null;
        if (Escena.Deck is null)
        {
            var e = Arena.Actual?.Elementos.FirstOrDefault(x => x.Kind == "deck" && x.Visible == Arena.Actual.Deck) ?? throw new FormatException("Conecta Arena para saber cuál es el deck activo.");
            d = new Destino { Kind = "deck", Accion = "cambiar", Name = e.Name, Id = e.Id };
        }
        Cambiar(s => s with { Escenas = [.. s.Escenas.Select(x => x.Id == s.EscenaActual ? x with { Deck = d } : x)] });
    }

    public void BorrarEscena(string id)
    {
        lock (_llave)
        {
            if (id == Show.EscenaActual) throw new FormatException("Esa escena está en uso. Llama otra antes de borrarla.");
            Cambiar(s => s with { Escenas = [.. s.Escenas.Where(e => e.Id != id)] });
        }
    }

    public void DuplicarCue(string cancion, Cue q) => GuardarCue(cancion, q with { Id = Cue.Nuevo(), Nombre = (q.Nombre == "" ? "Cue" : q.Nombre) + " (copia)", Activo = false }, $"duplicar el {DeCue(q)}");

    /// <summary>Agrega las canciones de un archivo. No reemplaza las que ya existen a la misma hora.</summary>
    public (int Nuevas, int Omitidas) Importar(string ruta) => Importar(Archivo.Leer(ruta));

    public (int Nuevas, int Omitidas) Importar(Show archivo)
    {
        var leidas = archivo.Canciones;
        var nuevas = new List<Cancion>();
        lock (_llave)
        {
            var horas = Show.Canciones.Select(c => Tc.Parse(c.Inicio)).ToHashSet();
            foreach (var c in leidas)
                if (horas.Add(Tc.Parse(c.Inicio)))
                    nuevas.Add(c with { Id = Cue.Nuevo(), Cues = [.. c.Cues.Select(q => q with { Id = Cue.Nuevo() })] });
            if (nuevas.Count > 0) Editar("importar canciones", cs => [.. cs, .. nuevas]);
        }
        // las demás escenas del archivo se agregan completas
        var otras = archivo.Escenas.Where(e => e.Id != archivo.EscenaActual && !Show.Escenas.Exists(x => x.Id == e.Id || x.Nombre == e.Nombre)).ToList();
        if (otras.Count > 0)
        {
            Cambiar(s => s with { Escenas = [.. s.Escenas, .. otras] });
            Anotar(Nivel.Info, $"Escenas importadas: {string.Join(", ", otras.Select(e => e.Nombre))}");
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

    public void LanzarManual(Cancion c, Cue q)
    {
        string nombre = q.Nombre == "" ? c.Nombre : $"{c.Nombre}, {q.Nombre}";
        if (q.Pendiente) { Anotar(Nivel.Aviso, $"«{nombre}» no tiene acciones todavía"); return; }
        _lanzar.Writer.TryWrite(new Lanzamiento(nombre, [.. q.Targets.Select(d => new Paso(d, q.Id, 0))], "manual", false) { Cancion = c.Id });
    }

    // ---------- grabar cues ----------
    /// <summary>La hora de ahora dentro de una canción, si le está llegando SMPTE.</summary>
    public Tc? Dentro(string cancion, EstadoSmpte e)
    {
        if (e.SinSenal || e.Hora is not { } h || Show.Canciones.Find(c => c.Id == cancion) is not { } c) return null;
        var inicio = Tc.Parse(c.Inicio);
        double s = h.Segundos(e.Fps);
        return s >= inicio.Segundos(e.Fps) && !(Monitor.Con(m => m.FinDe(cancion)) <= s) ? h.Menos(inicio, e.Fps) : null;
    }

    /// <summary>
    /// Marca un cue en la hora de este instante, sin acciones. Nulo si la canción no está sonando o si ya
    /// se marcó ahí mismo: dos toques casi juntos son uno solo.
    /// </summary>
    public Cue? Marcar(string cancion, IReadOnlyCollection<string> marcados)
    {
        var e = Monitor.Estado();
        lock (_llave)
        {
            if (Dentro(cancion, e) is not { } t) return null;
            var cues = LaCancion(cancion).Cues;
            if (cues.Exists(q => marcados.Contains(q.Id) && Math.Abs(Tc.Parse(q.Desfase).Segundos(e.Fps) - t.Segundos(e.Fps)) < 0.15)) return null;
            int n = cues.Select(q => q.Nombre.StartsWith("Cue ") && int.TryParse(q.Nombre[4..], out int k) ? k : 0).DefaultIfEmpty().Max() + 1;
            var nuevo = new Cue { Nombre = $"Cue {n}", Desfase = t.ToString() };
            GuardarCue(cancion, nuevo);
            return nuevo;
        }
    }

    // ---------- registro completo ----------
    public string[] DiasDeRegistro() => [.. Directory.GetFiles(_carpeta, "registro-????-??-??.txt").Order(StringComparer.Ordinal)];

    /// <summary>Copia a un solo archivo el registro del último día, o el de todos.</summary>
    private string CarpetaSaltos => Path.Combine(_carpeta, "saltos");

    /// <summary>Guarda el audio de un salto. Conserva los 200 más recientes, unos 10 MB.</summary>
    private void GuardarRecorte(Recorte x)
    {
        try
        {
            Directory.CreateDirectory(CarpetaSaltos);
            using (var w = new BinaryWriter(File.Create(Path.Combine(CarpetaSaltos, $"{x.Momento:yyyy-MM-dd HH-mm-ss} salto a {x.A.ToString().Replace(':', '-').Replace(';', '-')}.wav"))))
            {
                int n = x.Audio.Length * 2;
                w.Write("RIFF"u8); w.Write(36 + n); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
                w.Write(x.MuestrasPorSegundo); w.Write(x.MuestrasPorSegundo * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n);
                foreach (float v in x.Audio) w.Write((short)(Math.Clamp(v, -1, 1) * 32767));
            }
            foreach (var f in Directory.GetFiles(CarpetaSaltos, "*.wav").Order().SkipLast(200)) File.Delete(f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Anotar(Nivel.Aviso, $"No se pudo guardar el audio del salto: {e.Message}"); }
    }

    /// <summary>Audios de saltos de esos días.</summary>
    public string[] RecortesDe(bool todos)
    {
        if (!Directory.Exists(CarpetaSaltos)) return [];
        var dias = DiasDeRegistro().TakeLast(todos ? int.MaxValue : 1).Select(f => Path.GetFileNameWithoutExtension(f)["registro-".Length..]).ToHashSet();
        return [.. Directory.GetFiles(CarpetaSaltos, "*.wav").Where(f => dias.Contains(Path.GetFileName(f)[..10])).Order()];
    }

    /// <summary>En un .zip van también los audios de los saltos.</summary>
    public void ExportarRegistro(string destino, bool todos, string titulo)
    {
        if (destino.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            string texto = Path.GetTempFileName();
            try
            {
                ExportarRegistro(texto, todos, titulo);
                File.Delete(destino);
                using var zip = System.IO.Compression.ZipFile.Open(destino, System.IO.Compression.ZipArchiveMode.Create);
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, texto, "registro.txt");
                foreach (var f in RecortesDe(todos)) System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, f, "saltos/" + Path.GetFileName(f));
            }
            finally { File.Delete(texto); }
            return;
        }
        var dias = DiasDeRegistro();
        using var w = new StreamWriter(destino, false, new System.Text.UTF8Encoding(true));
        w.WriteLine(titulo);
        foreach (var f in todos ? dias : dias.TakeLast(1))
        {
            w.WriteLine();
            w.WriteLine(Path.GetFileNameWithoutExtension(f)["registro-".Length..]);
            using var r = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            while (r.ReadLine() is { } l) w.WriteLine(l);
        }
    }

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
            if (x is Olvido) { await Ejecutor.OlvidarCierres(); continue; }
            if (x is Vencidos)
            {
                // también bloqueado: lo que ya se activó cumple su tiempo
                try { await Ejecutor.Vencer(Monitor.Con(m => m.Ultimo)); }
                catch (Exception e) { Anotar(Nivel.Error, $"Al soltar lo que cumplió su tiempo: {e.Message}"); }
                _venciendo = false;
                continue;
            }
            if (x is Devolucion v)
            {
                try
                {
                    await (v.Pedida ? Ejecutor.SoltarTodo("se devolvió todo") : Ejecutor.SoltarDe(null, [], "se detuvo el SMPTE"));
                    if (auto || v.Pedida) await Ejecutor.DevolverTodo(); else Ejecutor.CancelarEsperas();
                    if (auto && !v.Pedida) await Ejecutor.Cerrar(Ejecutor.TomarCierres(null, []));     // se detuvo el reloj
                    if (auto && !v.Pedida) Ejecutor.ContarAbiertos(null, []);
                }
                catch (Exception e) { Anotar(Nivel.Error, $"Al devolver los controles: {e.Message}"); }
                v.Lista?.TrySetResult();
                continue;
            }
            if (x is Fin f)
            {
                // bloqueado = nada sale solo, tampoco los valores originales
                try
                {
                    if (!auto) { Ejecutor.CancelarEsperas(); await Ejecutor.SoltarDe(f.Cancion, [], "se salió de la canción"); continue; }
                    _lanzar.Reader.TryPeek(out var sigue);
                    HashSet<long> ocupadas = sigue is Lanzamiento { Motivo: "automático" } s ? Ejecutor.Capas(s.Pasos) : [];
                    await Ejecutor.SoltarDe(f.Cancion, ocupadas, f.Natural ? "terminó la canción" : "se salió de la canción");
                    await (f.Natural ? Ejecutor.Terminar(f.Cancion) : Ejecutor.DevolverTodo());
                    // si la canción que sigue ya va a ocupar esa capa, no se cierra: así no queda en negro
                    var cierres = Ejecutor.TomarCierres(f.Cancion, ocupadas);
                    Ejecutor.ContarAbiertos(f.Cancion, ocupadas);
                    if (cierres.Count > 0) _ = Ejecutor.Cerrar(cierres);
                }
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

    /// <summary>Mira la hora mientras haya algo activo por un tiempo.</summary>
    private async Task VigilarActivos()
    {
        while (!_fin.IsCancellationRequested)
        {
            await Task.Delay(Ejecutor.HayActivos ? 10 : 50, _fin.Token);
            if (_venciendo || !Ejecutor.HayActivos || !Ejecutor.HayVencidos(Monitor.Con(m => m.Ultimo))) continue;
            _venciendo = true;
            _lanzar.Writer.TryWrite(new Vencidos());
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

    /// <summary>Las notas posteriores a esa versión, la más reciente primero, y la versión de ahora.</summary>
    public (int Version, Nota[] Notas) NotasDesde(int version) { lock (_notas) return (VersionNotas, version == VersionNotas ? [] : [.. _notas.Take(VersionNotas - version)]); }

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
