using System.Diagnostics;
using LanzadorSmpte.Nucleo;
using LanzadorSmpte.Pruebas;
using Monitor = LanzadorSmpte.Nucleo.Monitor;

if (args is ["--servir", var pto])     // Arena simulado para las capturas de pantalla
{
    using var f = new ArenaFalso(int.Parse(pto));
    string[] nombres = ["Intro", "Olas azules", "Ciudad de noche", "Luces rojas", "Coro final"];
    for (int l = 0; l < 4; l++) f.Capas.Add([.. nombres.Select((n, i) => new ArenaFalso.Clip { Id = 1000 + l * 100 + i, Nombre = l == 0 ? n : $"{n} capa {l + 1}" })]);
    f.Columnas.AddRange(nombres.Select((n, i) => new ArenaFalso.Clip { Id = 10 + i, Nombre = n }));
    f.ColumnasGrupo.AddRange(nombres.Select((n, i) => new ArenaFalso.Clip { Id = 50 + i, Nombre = n }));
    await Task.Delay(Timeout.Infinite);
}
int fallas = 0, hechas = 0;
void Es(bool ok, string que) { hechas++; if (!ok) { fallas++; Console.WriteLine("  FALLA: " + que); } }
async Task<bool> Hasta(Func<bool> f, int ms = 5000)
{
    var t = Stopwatch.StartNew();
    while (t.ElapsedMilliseconds < ms) { if (f()) return true; await Task.Delay(10); }
    return f();
}
bool Lanza<T>(Action a) where T : Exception { try { a(); return false; } catch (T) { return true; } }

// ---------- lectura y generación ----------
var azar = new Random(1);
double Ruido() => Math.Sqrt(-2 * Math.Log(1 - azar.NextDouble())) * Math.Cos(2 * Math.PI * azar.NextDouble());
foreach (var sr in new[] { 44100, 48000, 96000 })
    foreach (var fps in new[] { 24, 25, 29.97, 30 })
        foreach (var (amp, ruido, dc) in new[] { (1f, 0.0, 0f), (0.02f, 0.0006, 0.05f), (-0.5f, 0.02, 0f) })
        {
            var x = new float[sr * 4];
            new GeneradorLtc(sr, fps, new Tc(1, 59, 57, 0)).Escribir(x);
            for (int i = x.Length - 1; i > 1; i--) x[i] = (x[i] + x[i - 1] + x[i - 2]) / 3;
            for (int i = 0; i < x.Length; i++) x[i] = x[i] * amp + (float)(ruido * Ruido()) + dc;
            var l = new LectorLtc(sr);
            var leidos = new List<double>();
            int nom = (int)Math.Round(fps);
            for (int i = 0; i < x.Length; i += 317) l.Leer(x.AsSpan(i, Math.Min(317, x.Length - i)), t => leidos.Add(t.Segundos(nom)));
            var firmes = leidos.Skip(nom).ToList();
            Es(l.Fps == nom && leidos.Count > nom * 3 && firmes.Zip(firmes.Skip(1)).All(p => Math.Abs(p.Second - p.First - 1.0 / nom) < 1e-6),
                $"LTC {sr} {fps} amp {amp}: {leidos.Count} cuadros, fps {l.Fps}");
        }
{
    var r = new float[480000];
    int n = 0;
    for (int i = 0; i < r.Length; i++) r[i] = (float)Ruido() * 0.3f;
    new LectorLtc(48000).Leer(r, _ => n++);
    for (int i = 0; i < r.Length; i++) r[i] = MathF.Sin(i * 0.157f);
    new LectorLtc(48000).Leer(r, _ => n++);
    Es(n == 0, "ruido o tono leído como timecode");
}
Es(Tc.Parse("1:2:3") == new Tc(1, 2, 3, 0) && Tc.Parse("01:02:03;04").F == 4, "leer hora");
Es(Lanza<FormatException>(() => Tc.Parse("25:0:0")) && Lanza<FormatException>(() => Tc.Parse("hola")), "hora inválida");

// ---------- motor ----------
double reloj = 0;
(Motor, List<string>) Nuevo()
{
    var L = new List<string>();
    var m = new Motor(c => L.Add(c.Name), (_, _) => { }) { Automatico = true };
    m.PonerCues([new Cue { Name = "B", Start = "02:00:00:00" }, new Cue { Name = "A", Start = "01:00:00:00", End = "01:03:00:00" }]);
    return (m, L);
}
void Toca(Motor m, double desde, double dura, int fps = 30)
{
    for (int n = 0; n < dura * fps; n++)
    {
        int q = (int)Math.Round(desde * fps) + n, s = q / fps;
        reloj += 1.0 / fps;
        m.Cuadro(new Tc(s / 3600, s / 60 % 60, s % 60, q % fps), reloj, fps);
    }
}
{
    var (m, L) = Nuevo();
    Toca(m, 3595, 10); Es(L.SequenceEqual(["A"]), "lanza al llegar");
    Es(m.Saltos == 0 && m.Perdidas == 0, "conteo limpio");
    reloj += 20; Toca(m, 3605, 5); Es(L.Count == 1 && m.Perdidas == 1, "corte y reanuda: no relanza");
    Toca(m, 3600, 5); Es(L.Count == 2, "reinicio de canción");
    Toca(m, 3700, 3); Es(L.Count == 2, "salto adelante en la misma canción");
    Toca(m, 7230, 3); Es(L.Count == 3 && L[^1] == "B", "entrar a la mitad");
    Toca(m, 3600, 0.2); Es(L.Count == 3, "ráfaga accidental");
    Toca(m, 3900, 3); Es(L.Count == 3, "hora sin cue");
    Toca(m, 7900, 2); Es(L.Count == 3, "duración máxima");
    Toca(m, 7201, 2); Es(L.Count == 4, "vuelve a entrar");
    (m, L) = Nuevo(); m.Automatico = false; Toca(m, 3600, 3); m.Automatico = true; Toca(m, 3603, 3);
    Es(L.Count == 0, "activar en plena canción no lanza"); Toca(m, 7200, 2); Es(L.SequenceEqual(["B"]), "la siguiente sí");
    (m, L) = Nuevo(); Toca(m, 3000, 2); m.PonerCues([new Cue { Name = "Z", Start = "00:49:00:00" }]); Toca(m, 3002, 2);
    Es(L.Count == 0, "editar cues no dispara");
}

// ---------- Arena y control ----------
string carpeta = Path.Combine(Path.GetTempPath(), "lanzador-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(carpeta);
int puerto = 18080;
ArenaFalso.Clip C(long id, string n) => new() { Id = id, Nombre = n };
Destino D(string k, string n, long? id = null, string p = "") => new() { Kind = k, Name = n, Id = id, Parent = p };
void Preparar(ArenaFalso f)
{
    f.Capas.Add([C(11, "Intro"), C(12, "Cancion A"), C(13, "")]);
    f.Capas.Add([C(21, "Cancion B"), C(22, "Loop"), C(23, "Loop")]);
    f.Columnas.AddRange([C(100, "Column #"), C(101, "Final"), C(102, "Column #")]);
    f.ColumnasGrupo.Add(C(200, "Coro"));
}
File.WriteAllText(Path.Combine(carpeta, "show.json"), $$"""{"version":1,"arenaHost":"127.0.0.1","arenaPuerto":{{puerto}},"cues":[]}""");
using (var falso = new ArenaFalso(puerto))
{
    Preparar(falso);
    using var c = new Control(carpeta);
    Es(await Hasta(() => c.Arena.Conectado && c.Arena.Actual is not null), "conecta");
    Es(c.Arena.Actual!.Deck == "Principal" && c.Arena.Actual.Elementos.Count(e => e.Kind == "clip") == 5, "lee la composición");

    async Task<string> Uno(Destino d) { var r = (await c.Arena.Lanzar([d]))[0]; return r.Bien ? r.Texto : "NO " + r.Texto; }
    Es(await Uno(D("clip", "Cancion B", 21)) == "lanzado", "lanza clip");
    Es(await Uno(D("clip", "Cancion B", 21)) == "ya estaba activo", "no relanza lo activo");
    // mover sin aviso: el contenido cambia de espacio y Arena no dice nada
    lock (falso.Ordenes) { falso.Capas[0][1].Nombre = ""; falso.Capas[0][2].Nombre = "Cancion A"; }
    Es(await Uno(D("clip", "Cancion A", 12)) == "lanzado" && falso.Ordenes[^1] == "Cancion A@13", "encuentra el clip movido");
    lock (falso.Ordenes) (falso.Capas[0][0], falso.Capas[1][1]) = (falso.Capas[1][1], falso.Capas[0][0]);
    Es(await Uno(D("clip", "Intro", 11)) == "lanzado" && falso.Ordenes[^1] == "Intro@11", "clip movido de capa");
    Es((await Uno(D("clip", "Loop", 999))).Contains("repetido"), "nombre repetido no se adivina");
    Es(await Uno(D("clip", "Loop", 22)) == "lanzado" && falso.Ordenes[^1] == "Loop@22", "el id desempata");
    int antes = falso.Ordenes.Count;
    Es((await Uno(D("clip", "Borrado", 12))).StartsWith("NO") && falso.Ordenes.Count == antes, "si no existe no lanza otra cosa");
    Es(await Uno(D("column", "Final", 101)) == "lanzado" && await Uno(D("group", "Coro", 200, "Pantallas")) == "lanzado", "columna y grupo");

    // el mismo archivo que guarda el prototipo
    string viejo = Path.Combine(carpeta, "prototipo.json");
    File.WriteAllText(viejo, """
    {"arena_host":"127.0.0.1","device":{"name":"x","api":"ASIO","channel":1},"out":null,"stable_ms":300,"max_minutes":10,"cues":[
     {"id":"a1","name":"Canción A","start":"01:00:00:00","end":"01:03:00:00","targets":[{"kind":"clip","name":"Cancion A","parent":"","id":12},{"kind":"column","name":"Final","parent":"","id":101}]},
     {"id":"b1","name":"Canción B","start":"02:00:00:00","end":"","targets":[{"kind":"clip","name":"Cancion B","parent":"","id":21}]}]}
    """);
    Es(c.Importar(viejo) == (2, 0) && c.Importar(viejo) == (0, 2), "importa sin duplicar");
    Es(Archivo.Leer(c.RutaShow).Cues.Count == 2 && Archivo.Leer(c.RutaShow).Cues[0].Targets[0].Id == 12, "guarda el show");
    Es(Lanza<FormatException>(() => c.GuardarCue(new Cue { Start = "01:00:00", Targets = [D("clip", "x")] })), "hora repetida");
    Es(Lanza<FormatException>(() => c.GuardarCue(new Cue { Start = "03:00:00" })), "cue vacío");

    c.GuardarCue(new Cue { Id = "c1", Start = "05:00:00", Targets = [D("clip", "Intro", 11)] });
    Es(c.Show.Cues.Count == 3 && c.Show.Cues[^1].Name == "Intro", "agrega un cue");

    // recorrido completo con el emulador
    lock (falso.Ordenes) { foreach (var k in falso.Capas.SelectMany(x => x).Concat(falso.Columnas)) k.Activo = false; falso.Ordenes.Clear(); }
    c.PonerAutomatico(true);
    using var ri = new RelojInterno(c.Simulador, c.Monitor.NuevaCola(48000));
    c.Simulador.Iniciar(48000, 30, Tc.Parse("00:59:59:00"));
    Es(await Hasta(() => falso.Ordenes.Count == 2, 4000) && falso.Ordenes.SequenceEqual(["Cancion A@13", "Final@101"]), "automático: " + string.Join(",", falso.Ordenes));
    c.Simulador.Silencio = true; await Task.Delay(700);
    Es(!c.Monitor.Estado().SinSenal, "silencio no corta el timecode");
    c.Simulador.Cortar();
    Es(await Hasta(() => c.Monitor.Estado().SinSenal, 1500), "detecta el corte");
}
{
    using var falso = new ArenaFalso(puerto + 1) { ConWebSocket = false };
    Preparar(falso);
    using var a = new Arena((_, _) => { });
    a.Conectar("127.0.0.1", puerto + 1);
    Es(await Hasta(() => a.Conectado), "funciona sin avisos en vivo");
    Es((await a.Lanzar([D("clip", "Intro", 11)]))[0].Bien, "lanza sin avisos en vivo");
    a.Conectar("127.0.0.1", 1);
    Es(!(await a.Lanzar([D("clip", "Intro", 11)]))[0].Bien && await Hasta(() => a.Estado.StartsWith("Sin"), 12000), "Arena apagado");
}
{
    File.WriteAllText(Path.Combine(carpeta, "show.json"), "{ dañado");
    using var c = new Control(carpeta);
    Es(c.Show.Cues.Count == 2, "recupera la copia anterior");
}

// ---------- volumen ----------
{
    var s = new Simulador { Db = -20 };
    s.Iniciar(48000, 30, default);
    var b = new float[9600];
    s.Generar(b); s.Volumen(b);
    Es(Math.Abs(b[^20..].Max(Math.Abs) - 0.1) < 0.001, "volumen en dB");
    s.Silencio = true; s.Generar(b); s.Volumen(b);
    Es(b[^20..].Max(Math.Abs) < 0.0001, "silencio");
}

// ---------- resistencia: la causa de las caídas del prototipo ----------
int segundos = args.Length > 0 ? int.Parse(args[0]) : 20;
{
    using var falso = new ArenaFalso(puerto + 2) { Relleno = 80 };
    long id = 1;
    for (int l = 0; l < 19; l++) falso.Capas.Add([.. Enumerable.Range(0, 78).Select(k => C(id++, $"Video {l}-{k}"))]);
    falso.Columnas.AddRange(Enumerable.Range(0, 78).Select(k => C(id++, $"Col {k}")));
    double mb = falso.Composicion().Length / 1e6;
    using var a = new Arena((_, _) => { });
    using var m = new Monitor(_ => { }, (_, _) => { });
    using var sim = new RelojInterno(new Simulador() is var s ? s : s, m.NuevaCola(48000));
    s.Iniciar(48000, 30, Tc.Parse("02:31:00:00"));
    a.Conectar("127.0.0.1", puerto + 2);
    await Hasta(() => a.Conectado && !m.Estado().SinSenal);
    m.ReiniciarConteo();
    var t = Stopwatch.StartNew();
    double inicio = m.Estado().Hora!.Value.Segundos(30);
    while (t.Elapsed.TotalSeconds < segundos) { await falso.Avisar(); await a.Actualizar(); await Task.Delay(100); }
    var e = m.Estado();
    double avance = e.Hora!.Value.Segundos(30) - inicio;
    Console.WriteLine($"Resistencia: {segundos} s, composición de 1.482 espacios y {mb:0.0} MB leída {falso.LecturasCompletas} veces. Pérdidas {e.Perdidas}, saltos {e.Saltos}, avance {avance:0.00} s de {t.Elapsed.TotalSeconds:0.00}");
    Es(e.Perdidas == 0 && e.Saltos == 0 && Math.Abs(avance - t.Elapsed.TotalSeconds) < 0.3, "resistencia");
}
try { Directory.Delete(carpeta, true); } catch (IOException) { }
Console.WriteLine($"{hechas - fallas} de {hechas} pruebas correctas");
return fallas == 0 ? 0 : 1;
