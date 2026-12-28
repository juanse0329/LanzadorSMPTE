using System.Diagnostics;
using LanzadorSmpte.Nucleo;
using LanzadorSmpte.Pruebas;
using Monitor = LanzadorSmpte.Nucleo.Monitor;

if (args is ["--servir", var pto])     // Arena simulado para las capturas de pantalla
{
    using var f = new ArenaFalso(int.Parse(pto));
    string[] nombres = ["Intro", "Olas azules", "Ciudad de noche", "Luces rojas", "Coro final"];
    for (int l = 0; l < 4; l++) f.Capas.Add([.. nombres.Select((n, i) => new ArenaFalso.Clip { Pars = l == 0 && i == 4 ? [] : ArenaFalso.Video(), Id = 1000 + l * 100 + i, Nombre = l == 0 ? n : $"{n} capa {l + 1}" })]);
    f.Columnas.AddRange(nombres.Select((n, i) => new ArenaFalso.Clip { Id = 10 + i, Nombre = n }));
    f.ColumnasGrupo.AddRange(nombres.Select((n, i) => new ArenaFalso.Clip { Id = 50 + i, Nombre = n }));
    await Task.Delay(Timeout.Infinite);
}
if (args is ["--ltc", var salidaLtc, var segs])     // SMPTE en crudo para la tarjeta de mentira
{
    var x = new float[48000 * int.Parse(segs)];
    new GeneradorLtc(48000, 30, Tc.Parse("01:00:00:00")).Escribir(x);
    using var w = new BinaryWriter(File.Create(salidaLtc));
    foreach (var v in x) w.Write((int)(v * 500_000_000));
    return 0;
}
if (args is ["--servir-pesado", var pto2])     // una composición del tamaño real que avisa cambios sin parar
{
    using var f = new ArenaFalso(int.Parse(pto2)) { Relleno = 80 };
    long id = 1;
    for (int l = 0; l < 19; l++) f.Capas.Add([.. Enumerable.Range(0, 78).Select(k => new ArenaFalso.Clip { Id = id++, Nombre = $"Video {l}-{k}" })]);
    f.Columnas.AddRange(Enumerable.Range(0, 78).Select(k => new ArenaFalso.Clip { Id = id++, Nombre = $"Col {k}" }));
    while (true) { await f.Avisar(); await Task.Delay(150); }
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

// ---------- color de la cuenta regresiva ----------
Es(Tonos.Cuenta("#F472B6") == "#F79CCC" && Tonos.Cuenta("#0000FF") == "#B3B3FF", "color aclarado");
foreach (var x in new[] { "#E5484D", "#FF0000", "#F2B84B", "#FACC15", "nada", "" }) Es(Tonos.Cuenta(x) == Tonos.Blanco, $"cuenta blanca con {x}");
foreach (var x in new[] { "#4DB6E5", "#5CEB9A", "#000000" }) Es(Tonos.Cuenta(x) != Tonos.Blanco, $"cuenta con color con {x}");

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
{
    // audio cortado en cualquier punto: falta un pedazo, y lo que sigue queda pegado
    var r = new Random(7);
    int falsas = 0, leidos = 0, buenos = 0;
    for (int k = 0; k < 4000; k++)
    {
        var todo = new float[48000 * 2];
        int cuadro0 = r.Next(24 * 3600 * 30 - 100);
        new GeneradorLtc(48000, 30, Tc.DeCuadros(cuadro0, 30)).Escribir(todo);
        int corte = 24000 + r.Next(24000), falta = 32 * r.Next(1, 200);
        var x = todo[..corte].Concat(todo[(corte + falta)..]).ToArray();
        var l = new LectorLtc(48000);
        long esperado = -1;
        for (int i = 0; i < x.Length; i += 128)
        {
            int hasta = i;
            l.Leer(x.AsSpan(i, Math.Min(128, x.Length - i)), t =>
            {
                leidos++;
                long real = cuadro0 + (hasta < corte ? hasta : hasta + falta) / 1600;     // el que está sonando
                long dif = Math.Abs(t.Cuadros(30) - real);
                if (dif > 3) falsas++; else buenos++;
                esperado = t.Cuadros(30);
            });
        }
    }
    Console.WriteLine($"Audio cortado 4.000 veces: {leidos} horas leídas, {falsas} falsas");
    // quedan las de un corte que mide casi justo un cuadro: no hay cómo distinguirlas
    Es(falsas <= 20 && buenos > 200000, "un corte no debe dar horas falsas");
}
{
    // la misma memoria con dos dueños, como el lector de la tarjeta y la app
    var mem = GC.AllocateArray<byte>(ColaAudio.Bytes + 8, pinned: true);
    nint d = (System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(mem, 0) + 7) & ~7;
    var escribe = new ColaAudio(48000, 0, d); var lee = new ColaAudio(48000, 0, d);
    var g1 = new GeneradorLtc(48000, 30, Tc.Parse("05:00:00:00")); var b1 = new float[64]; var b2 = new float[2048];
    var l = new LectorLtc(48000); var vistos = new List<long>();
    for (int i = 0; i < 48000 * 60 / 64; i++) { g1.Escribir(b1); escribe.Escribir(b1); if (i % 40 == 0) while (lee.Leer(b2) is > 0 and var n) l.Leer(b2.AsSpan(0, n), t => vistos.Add(t.Cuadros(30))); }
    Es(vistos.Count > 1790 && vistos.Zip(vistos.Skip(1)).All(p => p.Second == p.First + 1) && lee.Perdidas == 0, $"cola compartida: {vistos.Count} cuadros seguidos");
    long antes = ColaAudio.UltimaLlegada(d);
    for (int i = 0; i < 5000; i++) escribe.Escribir(b1);
    Es(lee.Perdidas > 0 && antes > 0, "cola llena: cuenta lo perdido");
}
Es(Tc.Parse("1:2:3") == new Tc(1, 2, 3, 0) && Tc.Parse("01:02:03;04").F == 4, "leer hora");
Es(Lanza<FormatException>(() => Tc.Parse("25:0:0")) && Lanza<FormatException>(() => Tc.Parse("hola")), "hora inválida");

Es(Tc.Parse("02:31:00:20").Mas(Tc.Parse("00:00:30:10"), 25) == new Tc(2, 31, 31, 5) && Tc.Parse("02:31:31:05").Menos(Tc.Parse("02:31:00:20"), 25) == new Tc(0, 0, 30, 10), "sumar y restar horas");

// ---------- motor ----------
double reloj = 0;
Destino T(string n) => new() { Name = n };
Cue Q(string n, string d = "00:00:00") => new() { Id = n, Nombre = n, Desfase = d, Targets = [T(n)] };
(Motor, List<string>) Nuevo(params Cancion[] cs)
{
    var L = new List<string>();
    var m = new Motor(l => L.Add(string.Join("+", l.Targets.Select(t => t.Name)) + (l.Reconstruir ? "*" : "")), (_, _) => { }) { Automatico = true };
    m.Poner(cs.Length > 0 ? cs : [new Cancion { Id = "b", Nombre = "B", Inicio = "02:00:00:00", Cues = [Q("B")] },
        new Cancion { Id = "a", Nombre = "A", Inicio = "01:00:00:00", Duracion = "00:03:00:00", Cues = [Q("A")] }]);
    return (m, L);
}
void Toca(Motor m, double desde, double dura, int fps = 30)
{
    for (int n = 0; n < dura * fps; n++)
    {
        reloj += 1.0 / fps;
        m.Cuadro(Tc.DeCuadros((long)Math.Round(desde * fps) + n, fps), reloj, fps);
    }
}
{
    var (m, L) = Nuevo();
    Toca(m, 3595, 10); Es(L.SequenceEqual(["A"]), "lanza al llegar");
    Es(m.Saltos == 0 && m.Perdidas == 0, "conteo limpio");
    reloj += 20; Toca(m, 3605, 5); Es(L.Count == 1 && m.Perdidas == 1, "corte y reanuda: no relanza");
    Toca(m, 3600, 5); Es(L.Count == 2, "reinicio de canción");
    Toca(m, 3700, 3); Es(L.Count == 2 && m.Saltos == 2, "salto adelante en la misma canción");
    Toca(m, 7230, 3); Es(L.Count == 3 && L[^1] == "B", "entrar a la mitad");
    Toca(m, 3600, 0.2); Es(L.Count == 3, "ráfaga accidental");
    Toca(m, 3900, 3); Es(L.Count == 3, "hora sin canción");
    Toca(m, 7900, 2); Es(L.Count == 3, "duración máxima");
    Toca(m, 7201, 2); Es(L.Count == 4, "vuelve a entrar");
    (m, L) = Nuevo(); m.Automatico = false; Toca(m, 3600, 3); m.Automatico = true; Toca(m, 3603, 3);
    Es(L.Count == 0, "activar en plena canción no lanza"); Toca(m, 7200, 2); Es(L.SequenceEqual(["B"]), "la siguiente sí");
}
{
    Cancion larga = new() { Id = "x", Nombre = "X", Inicio = "03:00:00:00", Cues = [Q("c3", "00:01:00"), Q("c1"), Q("c2", "00:00:30")] };
    var (m, L) = Nuevo(larga);
    Toca(m, 10799, 95); Es(L.SequenceEqual(["c1", "c2", "c3"]), "varios cues en orden: " + string.Join(",", L));
    Toca(m, 10845, 3); Es(L[^1] == "c1+c2*" && L.Count == 4, "volver a la mitad reconstruye");
    Toca(m, 10848, 20); Es(L[^1] == "c3" && L.Count == 5, "después sigue normal");
    Toca(m, 10847, 0.1); Es(L.Count == 5, "un cuadro suelto no cambia nada");
    (m, L) = Nuevo(larga); Toca(m, 10890, 3); Es(L.SequenceEqual(["c1+c2+c3*"]) && m.CueActual == "c3", "entrar a mitad reconstruye");
    (m, L) = Nuevo(larga); Toca(m, 10801, 3); Toca(m, 10870, 3); Es(L.SequenceEqual(["c1", "c2+c3*"]), "adelantar dentro de la canción");
    (m, L) = Nuevo(larga); Toca(m, 10800, 3);
    m.Poner([larga with { Cues = [.. larga.Cues, Q("nuevo", "00:00:01")] }]); Toca(m, 10803, 3); Es(L.SequenceEqual(["c1"]), "editar en vivo no dispara");
    m.Poner([larga with { Inicio = "04:00:00:00" }]); Toca(m, 14429, 3); Es(L[^1].Contains("c2"), "mover la canción mueve sus cues");
    Es(m.Siguiente() is { Id: "c3" } s && Math.Abs(s.Falta - 28) < 0.5, "el siguiente");
    var fin = new List<string>();
    (m, L) = Nuevo(larga with { Duracion = "00:02:00:00" }); m.AlTerminar = (c, natural) => fin.Add(c + natural);
    Toca(m, 10915, 10); Es(fin.SequenceEqual(["xTrue"]), "avisa al terminar la canción");
    (m, L) = Nuevo(larga with { Duracion = "00:02:00:00" }, new Cancion { Id = "y", Nombre = "Y", Inicio = "05:00:00:00", Cues = [Q("y1")] }); fin.Clear(); m.AlTerminar = (c, natural) => fin.Add(c + natural);
    Toca(m, 10810, 5); Toca(m, 18000, 2); Toca(m, 10810, 2); Es(fin.SequenceEqual(["xFalse", "yFalse"]), "distingue un salto de reloj");
    {
        var ls = new List<Lanzamiento>(); int paradas = 0;
        var k = new Motor(ls.Add, (_, _) => { }) { Automatico = true, AlDetenerse = () => paradas++ };
        k.Poner([larga with { Cues = [new Cue { Id = "p", Targets = [T("v"), T("v") with { Accion = "poner", Ruta = "r" }] }] }]);
        k.Pulso(reloj); Es(paradas == 0, "sin señal desde el principio no hace nada");
        Toca(k, 10800, 5); reloj += 1; k.Pulso(reloj); Toca(k, 10806, 2); Es(paradas == 0 && ls.Count == 1, "un corte breve no toca los controles");
        for (int i = 0; i < 4; i++) { reloj += 1; k.Pulso(reloj); }
        Es(paradas == 0, "espera 5 segundos si falla la señal");
        for (int i = 0; i < 3; i++) { reloj += 1; k.Pulso(reloj); }
        Es(!k.EnPausa(reloj) && k.EnPausa(reloj + 4), "a los 10 segundos deja de mostrar la canción");
        Es(paradas == 1, "el reloj detenido avisa una vez");
        Toca(k, 10808, 2); Es(ls.Count == 2 && ls[1].SoloControles, "al volver pone los controles sin relanzar");
        Toca(k, 10805, 2); Es(ls.Count == 3 && ls[2].Atras, "cualquier retroceso se recalcula");
    }
    var crudos = new List<Lanzamiento>();
    m = new Motor(crudos.Add, (_, _) => { }) { Automatico = true }; m.Poner([larga]); Toca(m, 10845, 1);
    Es(m is { Vuelta: 1, CueBloqueado: false, CueActual: "c2" } && Math.Abs(m.CueHace - 16) < 0.1, "datos para la animación");
    Es(new Cue { Targets = [T("a"), T("x") with { Accion = "esperar", Segundos = 2 }, T("b") with { Accion = "poner", Segundos = 3 }] }.Dura(_ => null) == 5 && Q("z").Dura(_ => null) == 1, "duración de un cue");
    Es(crudos.Count == 1 && Math.Abs(crudos[0].Pasos[1].Hace - 15.27) < 0.1 && !crudos[0].Atras, "sabe hace cuánto era el cue");
    Toca(m, 10805, 1); Es(crudos.Count == 2 && crudos[1].Atras, "sabe que se devolvió");
    (m, L) = Nuevo(larga with { Activa = false }); Toca(m, 10800, 40); Es(L.Count == 0, "canción desactivada");
    (m, L) = Nuevo(larga with { Cues = [Q("c1"), Q("c2", "00:00:05") with { Activo = false }] }); Toca(m, 10800, 10); Es(L.SequenceEqual(["c1"]), "cue desactivado");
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
    Destino Sabe(Destino d) => Arena.Aprender(c.Arena.Actual!, d);
    ArenaFalso.Clip Tomar(int capa, int i) { var x = falso.Capas[capa][i]; falso.Capas[capa][i] = C(x.Id + 5000, ""); return x; }
    Es(await Uno(D("clip", "Cancion B", 21)) == "lanzado", "lanza clip");
    Es(await Uno(D("clip", "Cancion B", 21)) == "ya estaba activo", "no relanza lo activo");
    lock (falso.Ordenes) { falso.Capas[0][1].Nombre = ""; falso.Capas[0][2].Nombre = "Cancion A"; }
    Es(await Uno(D("clip", "Cancion A", 12)) == "lanzado" && falso.Ordenes[^1] == "Cancion A@13", "encuentra el clip movido");
    lock (falso.Ordenes) (falso.Capas[0][0], falso.Capas[1][1]) = (falso.Capas[1][1], falso.Capas[0][0]);
    Es(await Uno(D("clip", "Intro", 11)) == "lanzado" && falso.Ordenes[^1] == "Intro@11", "clip movido de capa");
    Es((await Uno(D("clip", "Loop", 999))).Contains("hay 2"), "nombre repetido no se adivina");
    int antes = falso.Ordenes.Count;
    Es((await Uno(D("clip", "Borrado", 12))).StartsWith("NO") && falso.Ordenes.Count == antes, "si no existe no lanza otra cosa");
    Es(await Uno(D("column", "Final", 101)) == "lanzado" && await Uno(D("group", "Coro", 200, "Pantallas")) == "lanzado", "columna y grupo");

    // el caso real: nombre repetido, se mueve, y Arena le da otro identificador
    await c.Arena.Actualizar();
    var loop = Sabe(D("clip", "Loop", 23));
    lock (falso.Ordenes) { Tomar(1, 2); falso.Capas[0][1] = C(77, "Loop"); }
    Es(await Uno(loop) == "lanzado" && falso.Ordenes[^1] == "Loop@77", "sigue al repetido que se movió: " + falso.Ordenes[^1]);
    await c.Arena.Actualizar();
    loop = Sabe(loop);
    Es(loop.Id == 77, "aprende el nuevo lugar");
    lock (falso.Ordenes) falso.Capas[0][1] = C(5077, "");
    antes = falso.Ordenes.Count;
    Es((await Uno(loop)).Contains("ya no está") && falso.Ordenes.Count == antes, "si borran el elegido no lanza su gemelo");
    lock (falso.Ordenes) { falso.Capas[0][1] = C(901, "Doble"); falso.Capas[1][2] = C(902, "Doble"); }
    await c.Arena.Actualizar();
    var doble = Sabe(D("clip", "Doble", 902));
    lock (falso.Ordenes) { falso.Capas[0][1] = C(911, "Doble"); falso.Capas[1][2] = C(912, "Doble"); }
    Es(await Uno(doble) == "lanzado" && falso.Ordenes[^1] == "Doble@912", "con todos los identificadores nuevos usa la capa");

    // reconstruir: de cada capa solo lo último, y después de una columna no se omite nada
    lock (falso.Ordenes) { falso.Ordenes.Clear(); foreach (var k in falso.Capas.SelectMany(x => x)) k.Activo = k.Nombre == "Cancion A"; }
    Lanzamiento Lz(bool rec, params Destino[] ds) => new("Prueba", [.. ds.Select(d => new Paso(d, "q", 0))], "prueba", rec) { Cancion = "s1" };
    await c.Ejecutor.Ejecutar(Lz(true, D("clip", "Cancion B", 21), D("clip", "Doble", 912), D("column", "Final", 101), D("clip", "Cancion A", 13)));
    Es(falso.Ordenes.SequenceEqual(["Doble@912", "Final@101", "Cancion A@13"]), "reconstruye: " + string.Join(",", falso.Ordenes));

    // ---------- efectos, Transform y demás acciones ----------
    ArenaFalso.Clip fx, capa1, elGrupo;
    lock (falso.Ordenes)
    {
        falso.Capas[1][0].Pars = ArenaFalso.Video(); fx = falso.Capas[1][0];
        falso.Elementos.AddRange([capa1 = new() { Id = 1, Pars = ArenaFalso.Video() }, elGrupo = new() { Id = 1005, Pars = ArenaFalso.Video() }]);
        falso.Ordenes.Clear();
    }
    await c.Arena.Actualizar();
    var comp = c.Arena.Actual!;
    var lista = (await c.Arena.Controles(Arena.Buscar(comp, D("clip", "Cancion B", 21)).E!))!;
    Es(string.Join("|", lista.Select(x => $"{x.Grupo}>{x.Nombre}")) == "Imagen>Opacidad|Imagen>Modo de mezcla|Transform>Position X|Transform>Scale|FX: Blur>Bypass|FX: Blur>Mezcla: Opacidad|FX: Blur>Amount",
        "menú de controles: " + string.Join("|", lista.Select(x => $"{x.Grupo}>{x.Nombre}")));
    var esc = lista.First(x => x.Nombre == "Scale");
    Es(esc.Mostrar(esc.Numero, null) == "100 %" && esc.Entender("120").Numero is 1.2 && esc.Entender("50 %").Numero is 0.5 && Lanza<FormatException>(() => esc.Entender("2000")) && Lanza<FormatException>(() => esc.Entender("x")), "unidades de Arena");
    Destino Pon(string kind, string name, long? id, string control, double? n, string? t = null, double seg = 0, bool volver = false)
    {
        var p = lista.First(x => x.Nombre == control);
        return new() { Kind = kind, Name = name, Id = id, Accion = "poner", Ruta = p.Ruta, Control = $"{p.Grupo}, {p.Nombre}", Numero = n, Texto = t, Muestra = p.Mostrar(n, t), Segundos = seg, Volver = volver };
    }
    double Val(ArenaFalso.Clip k, string q) { lock (falso.Ordenes) return Convert.ToDouble(k.Pars[q].Valor); }
    Es(await c.Ejecutor.Ejecutar(Lz(false, Pon("clip", "Cancion B", 21, "Scale", 1.2), Pon("clip", "Cancion B", 21, "Bypass", 0), Pon("clip", "Cancion B", 21, "Modo de mezcla", null, "Add")))
        && Val(fx, "escala") == 1.2 && Val(fx, "bypass") == 0 && (string)fx.Pars["mezcla"].Valor == "Add", "cambia Transform, enciende un efecto y elige de una lista");
    Es(await c.Ejecutor.Ejecutar(Lz(false, Pon("layer", "Layer #", 1, "Opacidad", 0.3), Pon("layergroup", "Pantallas", 5, "Opacidad", 0.4))) && Val(capa1, "opacidad") == 0.3 && Val(elGrupo, "opacidad") == 0.4, "controles de capa y de grupo");
    // el video cambia de identificadores: se busca el control por su lugar
    lock (falso.Ordenes) { var n = ArenaFalso.Video(); falso.Capas[1][0] = fx = new() { Id = 2121, Nombre = "Cancion B", Pars = n }; }
    Es(await c.Ejecutor.Ejecutar(Lz(false, Pon("clip", "Cancion B", 21, "Amount", 0.7))) && Val(fx, "blur") == 0.7, "encuentra el efecto en el video movido");
    Es(!await c.Ejecutor.Ejecutar(Lz(false, Pon("clip", "Cancion B", 21, "Amount", 0.7) with { Ruta = "video/effects[Glow#1]/params/X" })) && c.Notas()[0].Texto.Contains("ya no existe"), "efecto quitado: avisa");

    falso.Recorrido.Clear();
    await c.Ejecutor.Ejecutar(Lz(false, Pon("clip", "Cancion B", 21, "Scale", 2, seg: 1, volver: true)));
    Es(await Hasta(() => Val(fx, "escala") == 2, 3000) && falso.Recorrido.Count > 15 && falso.Recorrido.Zip(falso.Recorrido.Skip(1)).All(p => p.Second >= p.First), $"transición suave: {falso.Recorrido.Count} pasos");
    await c.Ejecutor.Ejecutar(Lz(false, Pon("clip", "Cancion B", 21, "Scale", 5, seg: 5), Pon("clip", "Cancion B", 21, "Position X", 300)));
    await Task.Delay(300);
    await c.Ejecutor.Terminar("s1");
    await Task.Delay(200);
    Es(Val(fx, "escala") == 1 && Val(fx, "x") == 300, $"al terminar vuelve solo lo marcado: {Val(fx, "escala")} {Val(fx, "x")}");

    await c.Ejecutor.Ejecutar(Lz(false, Pon("clip", "Cancion B", 21, "Position X", 900), Pon("clip", "Cancion B", 21, "Opacidad", 0.2)));
    await c.Ejecutor.Ejecutar(Lz(false, Pon("clip", "Cancion B", 21, "Opacidad", 0.5)) with { Atras = true });
    Es(Val(fx, "x") == 300 && Val(fx, "opacidad") == 0.5, "al devolver la canción deshace lo posterior");

    await c.Ejecutor.Ejecutar(Lz(false, Pon("clip", "Cancion B", 21, "Opacidad", 0.9), Pon("clip", "Cancion B", 21, "Amount", 1, seg: 4), Pon("layer", "Layer #", 1, "Opacidad", 0.8)));
    c.Probar(Pon("clip", "Cancion B", 21, "Position X", 5000)); await Hasta(() => Val(fx, "x") == 5000);
    await c.DevolverControles(); double blur = Val(fx, "blur"); await Task.Delay(150);
    Es(Val(fx, "x") == 300 && Val(capa1, "opacidad") == 0.3 && Val(fx, "blur") == blur && blur == 0.7 && Val(fx, "opacidad") is 1 or 0.5, "devuelve todo, también lo probado y lo que iba en transición");
    falso.Ordenes.Clear();
    Destino App(string accion, double seg = 0, string? cue = null) => new() { Kind = "app", Accion = accion, Segundos = seg, Texto = cue, Name = "x" };
    await c.Ejecutor.Ejecutar(Lz(false, D("layer", "Layer #", 1) with { Accion = "limpiar" }, D("deck", "Deck #", 2) with { Accion = "cambiar" }, D("composition", "Composición") with { Accion = "apagar" },
        App("esperar", 0.5), D("clip", "Cancion B", 21) with { Accion = "seleccionar" }));
    Es(falso.Ordenes.SequenceEqual(["layers/by-id/1/clear", "decks/by-id/2/select", "disconnect-all"]), "órdenes: " + string.Join(",", falso.Ordenes));
    Es(await Hasta(() => falso.Ordenes.Count == 4, 1500) && falso.Ordenes[^1] == "clips/by-id/2121/select", "sigue después de la espera");
    await c.Ejecutor.Ejecutar(Lz(false, App("esperar", 0.4), D("composition", "Composición") with { Accion = "apagar" }));
    await c.Ejecutor.Terminar("s1"); await Task.Delay(700);
    Es(falso.Ordenes.Count == 4, "si termina la canción, la espera se cancela");
    await c.Ejecutor.Ejecutar(new("Prueba", [new(App("esperar", 2), "q", 5), new(D("composition", "Composición") with { Accion = "apagar" }, "q", 5)], "prueba", true));
    Es(falso.Ordenes.Count == 5, "una espera que ya pasó no se repite");
    c.PonerAutomatico(true);
    await c.Ejecutor.Ejecutar(Lz(true, App("bloquear"))); Es(c.Monitor.Estado().Automatico, "reconstruir no bloquea");
    await c.Ejecutor.Ejecutar(Lz(false, App("bloquear"))); Es(!c.Monitor.Estado().Automatico, "bloquear");
    lock (falso.Ordenes) falso.Capas[1][0] = new() { Id = 21, Nombre = "Cancion B" };
    await c.Arena.Actualizar();

    string viejo = Path.Combine(carpeta, "prototipo.json");
    File.WriteAllText(viejo, """
    {"arena_host":"127.0.0.1","device":{"name":"x","api":"ASIO","channel":1},"out":null,"stable_ms":300,"max_minutes":10,"cues":[
     {"id":"a1","name":"Canción A","start":"01:00:00:00","end":"01:03:00:00","targets":[{"kind":"clip","name":"Cancion A","parent":"","id":12},{"kind":"column","name":"Final","parent":"","id":101}]},
     {"id":"b1","name":"Canción B","start":"02:00:00:00","end":"","targets":[{"kind":"clip","name":"Cancion B","parent":"","id":21}]}]}
    """);
    Es(c.Importar(viejo) == (2, 0) && c.Importar(viejo) == (0, 2), "importa sin duplicar");
    var leido = Archivo.Leer(c.RutaShow);
    Es(leido.Canciones.Count == 2 && leido.Canciones[0].Duracion == "00:03:00:00" && leido.Canciones[0].Cues[0].Targets[0] is { Id: 13, Capa: 0 }, "guarda y ubica lo importado");
    var ca = c.Show.Canciones.First(x => x.Nombre == "Canción A");
    var cb = c.Show.Canciones.First(x => x.Nombre == "Canción B");
    Es(Lanza<FormatException>(() => c.GuardarCancion(cb with { Inicio = "01:00:00" })), "dos canciones a la misma hora");
    c.GuardarCue(ca.Id, new Cue { Id = "vacio" }); Es(c.BuscarCue("vacio") is { Pendiente: true }, "un cue sin acciones queda por completar"); c.BorrarCue("vacio");
    Es(Lanza<FormatException>(() => c.GuardarCue(ca.Id, new Cue { Desfase = "00:04:00", Targets = [D("clip", "x")] })), "cue después del final");
    c.GuardarCue(cb.Id, new Cue { Id = "c1", Desfase = "00:00:10", Targets = [D("clip", "Intro", 11)] });
    c.GuardarCue(ca.Id, new Cue { Id = "c1", Desfase = "00:00:10", Targets = [D("clip", "Intro", 11)] });
    Es(c.Show.Canciones.Sum(x => x.Cues.Count(q => q.Id == "c1")) == 1 && c.Show.Canciones.First(x => x.Id == ca.Id).Cues.Count == 2, "pasa un cue a otra canción");
    Es(c.SinGuardar, "avisa que hay cambios sin guardar");
    c.GuardarEscena(); Es(!c.SinGuardar, "guardar");
    c.AlternarCue(ca.Id, "c1"); Es(c.SinGuardar, "desactivar un cue cuenta como cambio"); c.AlternarCue(ca.Id, "c1"); Es(!c.SinGuardar, "volver a activarlo lo deja igual");
    c.Plegar(ca.Id, true); await c.Arena.Actualizar(); Es(!c.SinGuardar, "plegar o ubicar videos no es un cambio"); c.Plegar(ca.Id, false);
    c.BorrarCancion(ca.Id); Es(Archivo.Leer(c.RutaShow) is { } rec && rec.Canciones.Count == 1 && rec.Escenas[0].Canciones.Count == 2, "lo no guardado queda aparte, para recuperarlo");
    c.DescartarCambios(); Es(!c.SinGuardar && c.Show.Canciones.Count == 2, "descartar");
    c.DuplicarCancion(ca.Id); Es(c.Show.Canciones.Count == 3 && c.Show.Canciones[^1] is { Activa: false, Cues.Count: 2 }, "duplica desactivada");

    // ---------- buscar y ordenar ----------
    {
        Cancion K(string id, string n, string ini, string? dur) => new() { Id = id, Nombre = n, Inicio = ini, Duracion = dur! };
        Cancion[] ks = [K("1", "Última", "03:00:00:00", "00:02:00"), K("2", "amanecí", "01:00:00:00", ""), K("3", "Ángel", "02:00:00:00", "00:04:00"), K("4", "Niño", "00:30:00:00", "00:03:00")];
        string O(string como) => string.Concat(Control.Ordenadas(ks, como).Select(x => x.Id));
        Es(O("hora") == "4231" && O("nombre") == "2341" && O("duracion") == "1432", $"ordena por hora, nombre y duración: {O("hora")} {O("nombre")} {O("duracion")}");
        string B(string q) => string.Concat(ks.Where(x => Control.Coincide(x, q)).Select(x => x.Id));
        Es(B("AMANECI") == "2" && B("ultima") == "1" && B("ngel") == "3" && B("nino") == "4" && B("zz") == "" && B("0030") == "4" && B("02:00") == "3" && B(" ") == "1234", "busca sin tildes ni mayúsculas, y por hora");
        c.Ordenar("nombre"); c.GuardarEscena(); Es(Archivo.Leer(c.RutaShow).Orden == "nombre", "recuerda el orden"); c.Ordenar("hora");
    }

    // ---------- deshacer, copiar entre canciones y descartar lo grabado ----------
    string Todo() => string.Join("|", c.Show.Canciones.OrderBy(x => x.Id).Select(x => $"{x.Id} {x.Nombre} {x.Activa}: " + string.Join(";", x.Cues.OrderBy(q => q.Id).Select(q => $"{q.Id} {q.Nombre} {q.Desfase} {q.Activo} {q.Targets.Count}"))));
    {
        string t0 = Todo(); long p0 = c.UltimoPaso;
        c.BorrarCue("c1"); string t1 = Todo(); c.BorrarCancion(cb.Id); string t2 = Todo();
        Es(c.Deshacer()!.StartsWith("borrar la canción") && Todo() == t1 && c.Deshacer()!.StartsWith("borrar el cue") && Todo() == t0, "deshace en orden");
        Es(c.Rehacer() is not null && Todo() == t1 && c.Rehacer() is not null && Todo() == t2 && c.Rehacer() is null, "rehace en orden");
        c.Deshacer(); c.Deshacer(); Es(Todo() == t0, "vuelve a como estaba");
        c.AlternarCue(ca.Id, "c1"); Es(c.Rehacer() is null, "un cambio nuevo olvida lo que se podía rehacer"); c.Deshacer();
        long p1 = c.UltimoPaso; c.AlternarCue(ca.Id, "c1"); Es(c.Deshacer(p1) is not null && c.Deshacer(p1) is null && Todo() == t0, "no deshace lo anterior al paso indicado");
        c.GuardarCue(ca.Id, c.BuscarCue("c1")!); Es(c.UltimoPaso == p1 + 1, "guardar sin cambiar nada no cuenta");
        await c.Arena.Actualizar(); c.Plegar(ca.Id, true); c.Plegar(ca.Id, false); Es(c.UltimoPaso == p1 + 1, "plegar o aprender de Arena no se deshace");
        // el video se movió después del cambio: al deshacer se sigue encontrando
        c.BorrarCue("c1"); long idIntro; lock (falso.Ordenes) { var k = falso.Capas.SelectMany(x => x).First(x => x.Nombre == "Intro"); idIntro = k.Id; k.Id = 7711; }
        await c.Arena.Actualizar(); c.Deshacer(); Es(c.BuscarCue("c1")!.Targets[0].Id == 7711, "al deshacer sigue al video que se movió");
        lock (falso.Ordenes) falso.Capas.SelectMany(x => x).First(x => x.Id == 7711).Id = idIntro; await c.Arena.Actualizar();

        c.MoverCue(ca.Id, "c1", Tc.Parse("00:00:12:05")); Es(c.BuscarCue("c1")!.Desfase == "00:00:12:05" && c.Deshacer()!.StartsWith("mover") && Todo() == t0, "mueve un cue y se deshace");
        var fuente = c.BuscarCue("c1")!; c.AlternarCue(ca.Id, "c1");
        c.CopiarCue(c.BuscarCue("c1")!, [cb.Id]);
        var copia = c.Show.Canciones.First(x => x.Id == cb.Id).Cues.Last();
        Es(copia.Id != "c1" && copia is { Activo: true, Desfase: "00:00:10" } && copia.Targets.SequenceEqual(fuente.Targets) && c.BuscarCue("c1") is not null, "copia un cue a otra canción, activo y a la misma distancia");
        c.Deshacer(); c.Deshacer(); Es(Todo() == t0, "copiar se deshace de una vez");
        Es(!c.Cabe(ca, "00:03:00:00") && c.Cabe(ca, "00:02:59:29") && Lanza<FormatException>(() => c.CopiarCue(fuente with { Desfase = "00:03:30:00" }, [cb.Id, ca.Id])) && Todo() == t0, "si no cabe, no copia en ninguna");
        // grabación descartada
        var alEntrar = c.Show.Canciones.First(x => x.Id == ca.Id);
        Es(!c.Cambio(alEntrar), "sin cambios al entrar");
        c.GuardarCue(ca.Id, new Cue { Id = "m1", Nombre = "Cue 1", Desfase = "00:00:30" }); c.MoverCue(ca.Id, "c1", Tc.Parse("00:00:50")); c.GuardarCue(cb.Id, c.BuscarCue("c1")!);
        Es(c.Cambio(alEntrar), "sabe que cambió"); string t3 = Todo(); c.Restaurar(alEntrar, "descartar");
        Es(Todo() == t0 && !c.Cambio(alEntrar), "descartar deja la canción como al entrar"); c.Deshacer(); Es(Todo() == t3, "y también se puede deshacer"); while (Todo() != t0 && c.Deshacer(p0) is not null) { }
        Es(Todo() == t0, "todo vuelve");
        for (int i = 0; i < 120; i++) c.AlternarCue(ca.Id, "c1"); int n = 0; while (c.Deshacer() is not null) n++; Es(n == 100 && Todo() == t0, $"guarda los últimos 100 cambios: {n}");
    }

    c.GuardarCue(cb.Id, new Cue { Id = "llama", Desfase = "00:00:20", Targets = [App("cue", 0, "c1") with { Name = "otro" }] });
    falso.Ordenes.Clear();
    lock (falso.Ordenes) foreach (var k in falso.Capas.SelectMany(x => x)) k.Activo = false;
    await c.Ejecutor.Ejecutar(Lz(false, App("cue", 0, "c1"))); Es(falso.Ordenes.SequenceEqual(["Intro@11"]), "un cue ejecuta otro");
    c.BorrarCue("llama");

    // cerrar el video al terminar
    int Limpiezas() { lock (falso.Ordenes) return falso.Ordenes.Count(o => o.EndsWith("/clear")); }
    var conCierre = D("clip", "Cancion B", 21) with { Volver = true };
    falso.Ordenes.Clear();
    await c.Ejecutor.Ejecutar(Lz(false, conCierre));
    Es(c.Ejecutor.TomarCierres("s1", [1]).Count == 0, "no cierra si otro va a ocupar la capa");
    await c.Ejecutor.Cerrar(c.Ejecutor.TomarCierres("s1", []));
    Es(falso.Ordenes[^1] == "layers/by-id/1/clear" && c.Ejecutor.TomarCierres("s1", []).Count == 0, "cierra el video al terminar");
    lock (falso.Ordenes) falso.Capas[1][0].Activo = false;
    await c.Ejecutor.Ejecutar(Lz(false, conCierre));
    lock (falso.Ordenes) falso.Capas[1][0].Activo = false;
    int previas = Limpiezas(); await c.Ejecutor.Cerrar(c.Ejecutor.TomarCierres("s1", []));
    Es(Limpiezas() == previas, "si ya lo reemplazó otro no limpia la capa");
    Es(c.Notas()[0].Texto == "Cancion B: no hubo que cerrarlo, ya no estaba activo", "dice que ya no estaba activo: " + c.Notas()[0].Texto);
    await c.Ejecutor.Ejecutar(Lz(false, conCierre with { Volver = false }));
    int NoCierra() => c.Notas().Count(n => n.Texto == "Cancion B: no se cierra, su cue no tiene marcado cerrarlo al terminar");
    c.Ejecutor.ContarAbiertos("otra", []); Es(NoCierra() == 0, "solo cuenta los de esa canción");
    c.Ejecutor.ContarAbiertos("s1", []); Es(NoCierra() == 1 && Limpiezas() == previas, "dice que el cue no pide cerrarlo");
    c.Ejecutor.ContarAbiertos("s1", []); Es(NoCierra() == 1, "lo dice una sola vez");
    lock (falso.Ordenes) falso.Capas[1][0].Activo = false;
    // el registro comprimido lleva los audios de los saltos
    c.Monitor.AlRecortar!(new Recorte(DateTime.Now, Tc.Parse("01:02:03:04"), new float[24000], 48000));
    Es(await Hasta(() => c.RecortesDe(false).Length == 1), "guarda el audio del salto");
    await Task.Delay(300);
    string comprimido = Path.Combine(carpeta, "r.zip"); c.ExportarRegistro(comprimido, false, "título"); c.ExportarRegistro(comprimido, false, "título");
    using (var z = System.IO.Compression.ZipFile.OpenRead(comprimido))
        Es(z.Entries.Count == 2 && z.GetEntry("registro.txt")!.Length > 100 && z.Entries[1].FullName.EndsWith("salto a 01-02-03-04.wav") && z.Entries[1].Length == 48044, "registro comprimido: " + string.Join(", ", z.Entries.Select(x => $"{x.FullName} {x.Length}")));
    await c.Ejecutor.Ejecutar(Lz(false, conCierre)); await c.Ejecutor.Ejecutar(Lz(true, D("clip", "Cancion A", 13)) with { Atras = true });
    Es(Limpiezas() == previas + 1, "al devolver la canción cierra el video de un cue posterior");

    // escenas: cada show con sus canciones
    int mias = c.Show.Canciones.Count; string primera = c.Escena.Id;
    c.GuardarEscena();
    c.NombrarEscena("Gira"); c.AlternarDeck();
    Es(c.Escena is { Nombre: "Gira", Deck.Name: "Principal" }, "nombra la escena y le asocia el deck");
    c.CrearEscena("Boda", false);
    Es(c.Show.Canciones.Count == 0 && c.Show.Escenas.Count == 2 && c.Escena.Nombre == "Boda", "escena nueva vacía");
    c.GuardarCancion(new Cancion { Nombre = "Vals", Inicio = "01:00:00", Cues = [new Cue { Targets = [D("clip", "Intro", 11)] }] });
    Es(Lanza<FormatException>(() => c.CrearEscena("gira", false)) && Lanza<FormatException>(() => c.BorrarEscena(c.Escena.Id)), "ni nombres repetidos ni borrar la que está en uso");
    c.GuardarEscena();
    falso.Ordenes.Clear();
    c.LlamarEscena(primera);
    Es(c.Show.Canciones.Count == mias && c.Show.Canciones.Exists(x => x.Id == ca.Id) && await Hasta(() => falso.Ordenes.Contains("decks/by-id/1/select")), "vuelve a la anterior completa y cambia de deck");
    Es(c.Deshacer() is null, "al cambiar de escena se olvida lo anterior");
    Es(Archivo.Leer(c.RutaShow).Escenas.First(e => e.Nombre == "Boda").Canciones[0].Nombre == "Vals", "la otra queda guardada");
    c.CrearEscena("Gira 2", true);
    Es(c.Show.Canciones.Count == mias && !c.Show.Canciones.Exists(x => x.Id == ca.Id), "guardar como otra");
    string gira2 = c.Escena.Id;
    c.BorrarCancion(c.Show.Canciones[0].Id); c.LlamarEscena(primera); c.BorrarEscena(gira2);
    Es(c.Show.Canciones.Count == mias && c.Show.Escenas.Count == 2, "cambiar la copia no toca la original");
    c.AlternarDeck(); Es(c.Escena.Deck is null, "suelta el deck");
    string respaldo = Path.Combine(carpeta, "respaldo.json"); Archivo.Guardar(respaldo, c.Show);
    c.BorrarEscena(c.Show.Escenas.First(e => e.Nombre == "Boda").Id); c.Importar(respaldo);
    Es(c.Show.Escenas.Exists(e => e.Nombre == "Boda" && e.Canciones.Count == 1), "importa las demás escenas de una copia");
    await Task.Delay(1800);
    c.AlternarCue(ca.Id, "c1"); Es(!c.BuscarCue("c1")!.Activo, "desactivar rápido"); c.AlternarCue(ca.Id, "c1");

    // recorrido completo con el emulador
    lock (falso.Ordenes) { foreach (var k in falso.Capas.SelectMany(x => x).Concat(falso.Columnas)) k.Activo = false; falso.Ordenes.Clear(); }
    c.PonerAutomatico(true);
    using var ri = new RelojInterno(c.Simulador, c.Monitor.NuevaCola(48000));
    c.Simulador.Iniciar(48000, 30, Tc.Parse("00:59:59:00"));
    Es(await Hasta(() => falso.Ordenes.Count == 2, 4000) && falso.Ordenes.SequenceEqual(["Cancion A@13", "Final@101"]), "automático: " + string.Join(",", falso.Ordenes));
    c.Simulador.Silencio = true; await Task.Delay(700);
    Es(!c.Monitor.Estado().SinSenal, "silencio no corta el timecode");
    // el nivel que se muestra: con el simulador como entrada sigue el volumen; con una tarjeta, es el que llega
    {
        var antesEntrada = c.Show.Entrada; double antesDb = c.Show.SalidaDb;
        c.Cambiar(s => s with { Entrada = new("SIM", "Simulador", 1) });
        Es(c.Monitor.Estado().Nivel == 0, "en silencio el nivel queda vacío");
        c.Simulador.Silencio = false; c.Simulador.Db = 0; float lleno = c.Monitor.Estado().Nivel; c.Simulador.Db = -20; float bajo = c.Monitor.Estado().Nivel;
        Es(lleno > .3 && bajo > 0 && Math.Abs(bajo / lleno - .1) < .03 && !c.Monitor.Estado().SinSenal, $"el nivel sigue el volumen: {lleno} y {bajo}");
        c.Cambiar(s => s with { Entrada = new("ASIO", "Una tarjeta", 1) }); c.Simulador.Db = -40;
        Es(c.Monitor.Estado().Nivel > .3, "con una tarjeta el volumen de salida no cambia el nivel");
        c.Cambiar(s => s with { Entrada = antesEntrada, SalidaDb = antesDb }); c.Simulador.Silencio = true;
    }
    // de punta a punta: un efecto cambia y, al cortar el simulador, vuelve
    lock (falso.Ordenes) { falso.Capas[1][0].Pars = ArenaFalso.Video(); fx = falso.Capas[1][0]; }
    c.GuardarCue(cb.Id, new Cue { Id = "ef", Desfase = "00:00:01", Targets = [Pon("clip", "Cancion B", 21, "Opacidad", 0.25)] });
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:00:00"));
    Es(await Hasta(() => Val(fx, "opacidad") == 0.25, 4000), "el cue cambia la opacidad");
    c.Simulador.Cortar();
    Es(await Hasta(() => c.Monitor.Estado().SinSenal, 1500), "detecta el corte");
    Es(await Hasta(() => Val(fx, "opacidad") == 1, 8000), "al cortar el simulador vuelve al original");
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:05:00"));
    Es(await Hasta(() => Val(fx, "opacidad") == 0.25, 4000), "al volver el reloj queda como corresponde a esa hora");
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:00:00")); await Task.Delay(800);
    Es(Val(fx, "opacidad") == 1, "al reiniciar el reloj vuelve al original");
    Es(await Hasta(() => Val(fx, "opacidad") == 0.25, 3000), "y el cue lo cambia de nuevo a su hora");
    c.Simulador.Iniciar(48000, 30, Tc.Parse("06:00:00:00"));
    Es(await Hasta(() => Val(fx, "opacidad") == 1, 3000), "al saltar a otra hora vuelve al original");
    // de canción a canción: el video marcado se cierra al salir
    c.GuardarCue(cb.Id, new Cue { Id = "ci", Desfase = "00:00:01", Targets = [conCierre] });
    lock (falso.Ordenes) { foreach (var k in falso.Capas.SelectMany(x => x)) k.Activo = false; falso.Ordenes.Clear(); }
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:00:15"));
    Es(await Hasta(() => { lock (falso.Ordenes) return falso.Ordenes.Contains("Cancion B@21"); }, 4000), "lanza el marcado");
    await Task.Delay(700); c.Simulador.Iniciar(48000, 30, Tc.Parse("06:00:00:00"));
    Es(await Hasta(() => Limpiezas() == 1, 3000), "y lo cierra al salir de la canción");
    lock (falso.Ordenes) { falso.Capas[1][0].Activo = false; falso.Ordenes.Clear(); }
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:02:00"));
    int Veces() { lock (falso.Ordenes) return falso.Ordenes.Count(o => o == "Cancion B@21"); }
    Es(await Hasta(() => Veces() == 1, 3000), "lanza el marcado otra vez");
    c.Simulador.Cortar(); await Task.Delay(3000); Es(Limpiezas() == 0, "si falla la señal no lo cierra enseguida");
    Es(await Hasta(() => Limpiezas() == 1, 4000), "lo cierra a los 5 segundos");
    lock (falso.Ordenes) falso.Capas[1][0].Activo = false;
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:04:00"));
    Es(await Hasta(() => Veces() == 2, 3000), "y si vuelve la señal lo lanza de nuevo");
    c.Simulador.Cortar();

    // ---------- Queda activa: acciones que duran unos segundos ----------
    await Hasta(() => c.Monitor.Estado().SinSenal, 2000); await Task.Delay(5500);
    c.PonerAutomatico(false);
    ArenaFalso.Clip pi, no;
    lock (falso.Ordenes)
    {
        falso.Capas[1][0] = pi = new() { Id = 21, Nombre = "Cancion B", Estilo = "Piano", Pars = ArenaFalso.Video() };
        no = falso.Capas[0].First(k => k.Nombre == "Cancion A");
    }
    await c.Arena.Actualizar();
    void Limpio() { lock (falso.Ordenes) { foreach (var k in falso.Capas.SelectMany(x => x)) k.Activo = false; falso.Ordenes.Clear(); } }
    string Hechas() { lock (falso.Ordenes) return string.Join(",", falso.Ordenes); }
    Lanzamiento Mano(params Destino[] ds) => Lz(false, ds);
    Destino piano = D("clip", "Cancion B", 21) with { Activa = 0.6 }, normal = D("clip", "Cancion A", no.Id) with { Activa = 0.6 };
    int capaNo = falso.Capas.FindIndex(x => x.Contains(no));
    Limpio();
    var cuenta = System.Diagnostics.Stopwatch.StartNew();
    await c.Ejecutor.Ejecutar(Mano(piano));
    Es(Hechas() == "-Cancion B@21,+Cancion B@21" && pi.Activo && c.Notas()[0].Texto.Contains("presionado, por 0.6 s"), "piano: lo deja presionado: " + c.Notas()[0].Texto);
    Es(await Hasta(() => !pi.Activo, 2000) && Hechas() == "-Cancion B@21,+Cancion B@21,-Cancion B@21" && cuenta.ElapsedMilliseconds is > 560 and < 900, $"piano: lo suelta a los 0,6 s ({cuenta.ElapsedMilliseconds} ms)");
    await Task.Delay(500); Es(Hechas() == "-Cancion B@21,+Cancion B@21,-Cancion B@21" && c.Notas().Any(n => n.Texto == "Cancion B: soltado (cumplió sus 0.6 s)"), "piano: no limpia nada más");
    Limpio(); await c.Ejecutor.Ejecutar(Mano(normal));
    Es(no.Activo && await Hasta(() => !no.Activo, 2000) && Hechas() == $"Cancion A@{no.Id},layers/by-id/{capaNo}/clear", "normal: clic y después lo quita: " + Hechas());
    Limpio(); lock (falso.Ordenes) falso.Compo.Pars["disparo"].Valor = "Piano";
    await c.Ejecutor.Ejecutar(Mano(normal)); await Hasta(() => !no.Activo, 2000);
    Es(Hechas() == $"-Cancion A@{no.Id},+Cancion A@{no.Id},-Cancion A@{no.Id}", "sigue el modo piano de la composición: " + Hechas());
    lock (falso.Ordenes) falso.Compo.Pars["disparo"].Valor = "Normal";
    Limpio(); falso.SoltarNoSirve = true; await c.Ejecutor.Ejecutar(Mano(piano));
    Es(await Hasta(() => !pi.Activo, 2500) && Hechas().EndsWith("-Cancion B@21,layers/by-id/1/clear"), "si no obedece al soltarlo, limpia su capa"); falso.SoltarNoSirve = false;
    Limpio(); await c.Ejecutor.Ejecutar(Mano(piano)); await Task.Delay(200); lock (falso.Ordenes) { pi.Activo = false; falso.Capas[1][1].Activo = true; }
    await Task.Delay(1000); Es(falso.Capas[1][1].Activo && Hechas() == "+Cancion B@21", "si otro ya lo reemplazó no toca nada");
    Limpio(); await c.Ejecutor.Ejecutar(Mano(piano)); await Task.Delay(400); await c.Ejecutor.Ejecutar(Mano(piano)); await Task.Delay(400);
    Es(pi.Activo && await Hasta(() => !pi.Activo, 1000), "repetirlo empieza la cuenta de nuevo");
    // en una misma capa de efectos, uno reemplaza al otro antes de soltarse: todos deben volver a responder
    {
        ArenaFalso.Clip negro = pi, blanco = falso.Capas[1][1]; blanco.Estilo = "Piano";
        Destino N = D("clip", negro.Nombre, negro.Id) with { Activa = 0.5 }, B = D("clip", blanco.Nombre, blanco.Id) with { Activa = 0.5 };
        await Task.Delay(700); Limpio();
        int respondio = 0;
        for (int i = 0; i < 4; i++)
        {
            await c.Ejecutor.Ejecutar(Mano(N)); if (negro.Activo) respondio++; await Task.Delay(150);
            await c.Ejecutor.Ejecutar(Mano(B)); if (blanco.Activo && !negro.Activo) respondio++; await Task.Delay(150);
        }
        Es(respondio == 8, $"strobes seguidos en la misma capa: respondieron {respondio} de 8: " + Hechas());
        Es(await Hasta(() => !blanco.Activo, 1500) && !negro.Presionado && !blanco.Presionado, "y ninguno queda presionado");
        await Task.Delay(400);
        // lo reemplazaron en Arena, a mano, mientras estaba presionado
        Limpio(); await c.Ejecutor.Ejecutar(Mano(N)); await Task.Delay(200); lock (falso.Ordenes) { negro.Activo = false; blanco.Activo = true; }
        await Task.Delay(900); Es(blanco.Activo, "reemplazado a mano: no se toca el otro");
        await c.Ejecutor.Ejecutar(Mano(N)); Es(negro.Activo && await Hasta(() => !negro.Activo, 1500), "y el primero vuelve a responder");
        // quedó presionado de antes, y Arena no nota soltar y presionar tan seguido: se insiste
        await Task.Delay(400); Limpio(); lock (falso.Ordenes) { negro.Presionado = true; falso.Lento = true; }
        await c.Ejecutor.Ejecutar(Mano(N));
        Es(await Hasta(() => negro.Activo, 400) && await Hasta(() => c.Notas().Any(n => n.Texto.Contains("no respondió a la primera")), 400), "si no responde, insiste y lo anota: " + Hechas());
        Es(await Hasta(() => !negro.Activo, 1500) && !negro.Presionado, "y también se suelta"); falso.Lento = false; blanco.Estilo = "Composition Determined"; await Task.Delay(400);
    }
    // sin segundos, en piano: queda presionado hasta que otro lo cambie
    await Task.Delay(700); Limpio(); await c.Ejecutor.Ejecutar(Mano(piano with { Activa = 0 })); await Task.Delay(1200);
    Es(pi.Activo && pi.Presionado, "piano, hasta que otra la cambie: queda presionado");
    { var otra = falso.Capas[1][1]; await c.Ejecutor.Ejecutar(Mano(D("clip", otra.Nombre, otra.Id)));
      Es(!pi.Activo && !pi.Presionado && otra.Activo && await Hasta(() => !c.Ejecutor.HayActivos, 500), "y se suelta cuando otro entra en su capa"); }
    Limpio(); await c.Ejecutor.Ejecutar(Mano(piano with { Activa = 0 })); await c.Ejecutor.SoltarDe("s1", [], "terminó la canción");
    Es(!pi.Activo && !pi.Presionado, "si no llega otro, se suelta al salir de la canción");
    Limpio(); await c.Ejecutor.Ejecutar(Mano(normal with { Activa = 0 })); await Task.Delay(300);
    Es(no.Activo && Hechas() == $"Cancion A@{no.Id}" && !c.Ejecutor.HayActivos, "un clip normal sigue igual: un clic y se queda");

    fx = pi; lock (falso.Ordenes) pi.Pars["opacidad"].Valor = 0.8;
    await c.Ejecutor.Ejecutar(Mano(Pon("clip", "Cancion B", 21, "Opacidad", 0.2) with { Activa = 0.6 }));
    Es(Val(pi, "opacidad") == 0.2 && await Hasta(() => Val(pi, "opacidad") == 0.8, 2000), "un control vuelve al valor que tenía, no al inicial");
    falso.Recorrido.Clear();
    await c.Ejecutor.Ejecutar(Mano(Pon("clip", "Cancion B", 21, "Opacidad", 0.2) with { Activa = 0.5, Vuelve = 0.8 })); await Task.Delay(900);
    Es(Val(pi, "opacidad") is > 0.25 and < 0.75 && await Hasta(() => Val(pi, "opacidad") == 0.8, 2000) && falso.Recorrido.Count > 10, $"vuelve en los segundos pedidos: {falso.Recorrido.Count} pasos");
    await c.Ejecutor.Ejecutar(Mano(Pon("clip", "Cancion B", 21, "Opacidad", 0.2) with { Activa = 0.5 })); await c.Ejecutor.Ejecutar(Mano(Pon("clip", "Cancion B", 21, "Opacidad", 0.4) with { Activa = 0.7 }));
    Es(await Hasta(() => Val(pi, "opacidad") == 0.8, 2000), "dos seguidas vuelven al valor de antes de la primera");
    await c.Ejecutor.Ejecutar(Mano(Pon("clip", "Cancion B", 21, "Opacidad", 0.2) with { Activa = 0.4 })); await c.Ejecutor.Ejecutar(Mano(Pon("clip", "Cancion B", 21, "Opacidad", 0.6))); await Task.Delay(700);
    Es(Val(pi, "opacidad") == 0.6, "si otra acción cambió el control, manda la última");
    await c.Ejecutor.Ejecutar(Mano(Pon("clip", "Cancion B", 21, "Opacidad", 0.3, volver: true) with { Vuelve = 0.6 }));
    falso.Recorrido.Clear(); await c.Ejecutor.Terminar("s1"); await Hasta(() => Val(pi, "opacidad") == 0.8, 2000);
    Es(Val(pi, "opacidad") == 0.8 && falso.Recorrido.Count > 8, "al terminar la canción también vuelve suave");

    // con el SMPTE: un piano de 2 s que empieza al segundo 1
    void Cue2(params Destino[] ds) => c.GuardarCue(cb.Id, new Cue { Id = "ci", Desfase = "00:00:01", Targets = [.. ds] });
    foreach (var q in c.Show.Canciones.First(x => x.Id == cb.Id).Cues.Where(q => q.Id != "ci").ToArray()) c.BorrarCue(q.Id);
    double Suena() => (c.Monitor.Estado().Hora ?? default).Segundos(30) - 7200;
    async Task<bool> Parar() { c.Simulador.Cortar(); await Hasta(() => c.Monitor.Estado().SinSenal, 2000); await Task.Delay(5300); Limpio(); return true; }
    piano = piano with { Activa = 2 };
    Cue2(piano); c.PonerAutomatico(true); Limpio();
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:00:00"));
    Es(await Hasta(() => pi.Activo, 3000), "automático: presiona"); double entro = Suena();
    Es(await Hasta(() => !pi.Activo, 3000) && Suena() is > 2.95 and < 3.25, $"automático: suelta por el SMPTE, de {entro:0.00} a {Suena():0.00}");
    // una pausa corta no cuenta como tiempo
    await Parar(); c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:00:00")); await Hasta(() => Suena() > 1.5 && pi.Activo, 4000);
    c.Simulador.Cortar(); await Task.Delay(2500); Es(pi.Activo, "si el reloj se detiene un momento, sigue presionado");
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:01:20")); Es(await Hasta(() => !pi.Activo, 4000) && Suena() is > 2.95 and < 3.25, $"y termina a su hora ({Suena():0.00})");
    // corte largo y salto
    await Parar(); c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:00:15")); await Hasta(() => pi.Activo, 4000);
    c.Simulador.Cortar(); Es(await Hasta(() => !pi.Activo, 7000), "si se corta la señal lo suelta a los 5 segundos");
    await Parar(); c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:00:15")); await Hasta(() => pi.Activo, 4000);
    c.Simulador.Iniciar(48000, 30, Tc.Parse("06:00:00:00")); Es(await Hasta(() => !pi.Activo, 1500), "si salta a otra parte lo suelta enseguida");
    // entrar a mitad
    await Parar(); c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:01:20")); Es(await Hasta(() => pi.Activo, 2000) && await Hasta(() => !pi.Activo, 3000) && Suena() is > 2.95 and < 3.25, "a mitad: solo por lo que falta");
    await Parar(); c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:04:00")); await Task.Delay(1500); Es(Hechas() == "" && c.Notas().Any(n => n.Texto.Contains("no se activó")), "si su tiempo ya pasó no lo activa: " + Hechas());
    // devolver el reloj a antes del cue
    await Parar(); c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:00:15")); await Hasta(() => pi.Activo, 4000);
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:00:00")); Es(await Hasta(() => !pi.Activo, 900) && await Hasta(() => pi.Activo, 2500), "al devolver el SMPTE lo suelta, y a su hora vuelve");
    // bloqueado
    c.PonerAutomatico(false); Es(await Hasta(() => !pi.Activo, 4000) && Suena() is > 2.95 and < 3.25, "bloqueado: lo que ya estaba cumple su tiempo");
    await Parar(); c.PonerAutomatico(true); c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:00:15")); await Hasta(() => pi.Activo, 4000); c.PonerAutomatico(false);
    c.Simulador.Iniciar(48000, 30, Tc.Parse("06:00:00:00")); Es(await Hasta(() => !pi.Activo, 1500), "bloqueado y con salto: tampoco queda presionado");
    // piano hasta el final de la canción
    c.PonerAutomatico(true); await Parar(); Cue2(piano with { Activa = 0, Volver = true });
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:00:15")); await Hasta(() => pi.Activo, 4000); await Task.Delay(2500);
    Es(pi.Activo, "piano hasta el final: sigue presionado"); c.Simulador.Iniciar(48000, 30, Tc.Parse("06:00:00:00")); Es(await Hasta(() => !pi.Activo, 1500), "y lo suelta al salir de la canción");
    // un efecto, entrando a mitad: primero lo que quedaba puesto y encima lo que dura unos segundos
    await Parar(); lock (falso.Ordenes) pi.Pars["opacidad"].Valor = 1.0;
    c.GuardarCue(cb.Id, new Cue { Id = "base", Desfase = "00:00:00", Targets = [Pon("clip", "Cancion B", 21, "Opacidad", 0.5)] });
    Cue2(Pon("clip", "Cancion B", 21, "Opacidad", 0.1) with { Activa = 2 });
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:01:15"));
    Es(await Hasta(() => Val(pi, "opacidad") == 0.1, 3000) && await Hasta(() => Val(pi, "opacidad") == 0.5, 3000) && Suena() is > 2.95 and < 3.3, $"efecto a mitad: vuelve al valor del cue anterior ({Suena():0.00})");
    c.Simulador.Cortar(); Es(await Hasta(() => Val(pi, "opacidad") == 1, 8000), "y al cortar, al original");
    // al volver la señal no se relanza un video que otro cue ya había reemplazado
    c.BorrarCue("base"); await Parar(); string otroB = falso.Capas[1][1].Nombre; long idB = falso.Capas[1][1].Id;
    Cue2(D("clip", "Cancion B", 21) with { Volver = true });
    c.GuardarCue(cb.Id, new Cue { Id = "tapa", Desfase = "00:00:02", Targets = [D("clip", otroB, idB)] });
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:00:15")); Es(await Hasta(() => falso.Capas[1][1].Activo, 4000), "el segundo cue ocupa la capa");
    c.Simulador.Cortar(); await Task.Delay(6000); lock (falso.Ordenes) falso.Ordenes.Clear();
    c.Simulador.Iniciar(48000, 30, Tc.Parse("02:00:03:00")); await Task.Delay(1500);
    Es(falso.Capas[1][1].Activo && !Hechas().Contains("Cancion B@21"), "al volver la señal no relanza el video ya reemplazado: " + Hechas());
    // al cerrar la app
    Limpio(); c.PonerAutomatico(false); await c.Ejecutor.Ejecutar(Mano(piano with { Activa = 60 })); await c.DevolverControles();
    Es(!pi.Activo, "al cerrar la app nada queda presionado");
    // Arena se cae mientras está presionado
    await c.Ejecutor.Ejecutar(Mano(piano with { Activa = 0.5 })); falso.Fallar = true; await Task.Delay(1500); Es(pi.Activo, "sin Arena no puede soltarlo"); falso.Fallar = false;
    Es(await Hasta(() => !pi.Activo, 5000), "y lo suelta cuando responde");

    // un show guardado con la 0.7.6 se abre igual
    string v076 = Path.Combine(carpeta, "v076.json");
    File.WriteAllText(v076, """
    {"version":2,"canciones":[{"id":"s","nombre":"Uno","inicio":"01:00:00:00","cues":[{"id":"q","desfase":"00:00:00:00","targets":[
      {"kind":"clip","accion":"lanzar","name":"A","id":1,"segundos":0,"volver":false},{"kind":"clip","accion":"lanzar","name":"B","id":2,"segundos":0,"volver":true},
      {"kind":"clip","accion":"poner","name":"A","id":1,"ruta":"r","control":"Transform, Scale","numero":1.2,"muestra":"120 %","segundos":2,"volver":true}]}]}]}
    """);
    var de076 = Archivo.Leer(v076).Canciones[0].Cues[0].Targets;
    Es(string.Join("|", de076.Select(d => d.Describir())) == "lanzar|lanzar, y cerrar al terminar|Transform, Scale a 120 % en 2 s, y volver al final" && de076.All(d => d is { Activa: 0, Vuelve: 0 }), "un show de la 0.7.6 abre igual");
    Es(Archivo.Leer(v076).Orden == "hora", "un show anterior abre ordenado por hora");
    Archivo.Guardar(v076, new Show { Canciones = [new Cancion { Cues = [new Cue { Targets = [piano with { Activa = 6, Vuelve = 1.5 }] }] }] });
    Es(Archivo.Leer(v076).Canciones[0].Cues[0].Targets[0] is { Activa: 6, Vuelve: 1.5 } g6 && g6.Describir() == "lanzar por 6 s" && new Cue { Targets = [g6] }.Dura(_ => null) == 6, "guarda los segundos, y el llenado dura lo mismo");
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
    Es(c.Show.Canciones.Count > 0, "recupera la copia anterior");
}
{
    string otra = Path.Combine(carpeta, "v01");
    Directory.CreateDirectory(otra);
    File.Copy(Path.Combine(carpeta, "prototipo.json"), Path.Combine(otra, "show.json"));
    using var c = new Control(otra);
    Es(c.Show.Canciones.Count == 2 && c.Escena.Canciones.Count == 2 && File.Exists(Path.Combine(otra, "show-version-0.1.json")), "convierte el show de la versión 0.1");
}

// ---------- grabar cues: sin acciones no existen para el automático ----------
{
    string esta = Path.Combine(carpeta, "grabar");
    using var c = new Control(esta);
    c.GuardarCancion(new Cancion { Id = "g", Nombre = "G", Inicio = "01:00:00:00", Duracion = "00:01:00:00" });
    Es(c.Marcar("g", []) is null, "sin señal no marca");
    using var r = new RelojInterno(c.Simulador, c.Monitor.NuevaCola(48000));
    c.Simulador.Iniciar(48000, 30, Tc.Parse("00:59:58:00"));
    await Hasta(() => !c.Monitor.Estado().SinSenal);
    Es(c.Marcar("g", []) is null, "antes de la canción no marca");
    await Hasta(() => c.Monitor.Estado().Hora is { } h && h.H == 1 && h.S >= 1);
    var q = c.Marcar("g", [])!;
    double t = Tc.Parse(q.Desfase).Segundos(30), ahora = c.Monitor.Estado().Hora!.Value.Segundos(30) - 3600;
    Es(q.Nombre == "Cue 1" && q.Pendiente && Math.Abs(t - ahora) < 0.2, "marca en la hora de ese instante");
    Es(c.Marcar("g", [q.Id]) is null, "dos toques juntos son uno");
    await Task.Delay(400);
    var q2 = c.Marcar("g", [q.Id])!;
    Es(q2.Nombre == "Cue 2" && c.Show.Canciones[0].Cues.Count == 2, "la segunda marca sigue la cuenta");
    c.PonerAutomatico(true);
    c.GuardarCue("g", q2 with { Desfase = "00:00:30:00" });
    Es(c.Monitor.Estado().Siguiente is null, "un cue por completar no es el siguiente");
    c.LanzarManual(c.Show.Canciones[0], q);
    Es(c.UltimoLanzamiento is null && c.Notas()[0].Texto.Contains("no tiene acciones"), "tampoco se lanza a mano");
    c.GuardarCue("g", q2 with { Desfase = "00:00:30:00", Targets = [new Destino { Name = "x", Id = 1 }] });
    Es(c.Monitor.Estado().Siguiente?.Id == q2.Id, "con acciones ya cuenta");
    c.Simulador.Cortar();
    var leido = Archivo.Leer(c.RutaShow);
    Es(leido.Canciones[0].Cues.Exists(x => x.Pendiente) && !File.ReadAllText(c.RutaShow).Contains("pendiente"), "se guarda y se vuelve a leer");
    await Task.Delay(300);
    File.WriteAllText(Path.Combine(esta, "registro-2020-01-01.txt"), "viejo\n");
    string sale = Path.Combine(esta, "sale.txt");
    c.ExportarRegistro(sale, false, "Título");
    string hoy = File.ReadAllText(sale);
    c.ExportarRegistro(sale, true, "Título");
    Es(hoy.Contains("AUTOMÁTICO") && !hoy.Contains("viejo") && File.ReadAllText(sale).Contains("viejo"), "exporta el registro de hoy o de todos los días");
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

// ---------- saltos: qué cuenta y por qué ----------
{
    var notas = new List<string>();
    var m = new Motor(_ => { }, (_, t) => notas.Add(t)) ;
    bool? chico = null; m.AlSaltar = (_, x) => chico = x;
    double r = 0;
    void Da(string tc) { r += 1.0 / 30; m.Cuadro(Tc.Parse(tc), r, 30); }
    Da("01:00:00:00"); Da("01:00:00:01"); Da("01:00:00:03");
    for (int i = 4; i < 25; i++) Da($"01:00:00:{i:00}");
    Es(m.Saltos == 0 && !m.SinSenal && !notas.Exists(t => t.Contains("saltó")), "el arranque de una canción no cuenta como salto");
    Da("01:00:00:26");
    Es(m.Saltos == 1 && notas[^1].EndsWith("a 01:00:00:26") && chico == true, "un salto pequeño en marcha cuenta y dice la causa");
    r += 0.1; Da("01:20:00:00"); r += 0.1;
    Es(m.Saltos == 2, "un cambio de canción sigue contando");

    for (int i = 1; i < 25; i++) Da($"01:20:00:{i:00}");
    r += 0.1; for (int i = 0; i < 40; i++) Da($"01:30:{i / 30:00}:{i % 30:00}");
    r += 0.1; Da("01:40:00:00");
    Es(m.Saltos == 4 && notas[^1].EndsWith("a 01:40:00:00") && chico == false, "un cambio de canción no busca culpables: " + notas[^1]);

    long ms = Stopwatch.Frequency / 1000, t0 = 1000 * ms;
    var q = new ColaAudio(48000);
    foreach (int k in (int[])[0, 5, 10, 15, 21]) q.Llego(t0 + k * ms, 240);
    Es(q.Tardes == 0, "entregas a tiempo");
    q.Llego(t0 + 61 * ms, 240); q.Llego(t0 + 62 * ms, 240);
    Es(q.Tardes == 1 && Math.Abs(q.MayorMs - 35) < 0.01 && q.UltimaTarde.Cuando == t0 + 61 * ms, "una entrega 35 ms tarde");
    var w = new ColaAudio(48000, 80); w.Llego(t0, 480); w.Llego(t0 + 60 * ms, 480);
    Es(w.Tardes == 0, "las tarjetas de Windows entregan por tandas");

    Es((new EstadoSmpte(Tc.Parse("01:00:00:29"), false, 30, false, null, null, null, 0, 0, 0, default)).Reloj == Tc.Parse("01:00:01:00"), "el reloj muestra el cuadro que ya suena");

    // la pérdida de un solo bloque se nota aunque las entregas sean irregulares; una demora que se recupera, no
    foreach (var (n, sr, irregular) in new[] { (512, 48000, 4.0), (512, 44100, 4.0), (128, 48000, 0.8), (64, 48000, 0.4) })
    {
        var z = new Random(3); var c1 = new ColaAudio(sr);
        double f = Stopwatch.Frequency, dur = n / (double)sr, reloj1 = 0; long f0 = 5_000_000_000;
        void Pasar(double seg) { for (int k = 0; k < seg / dur; k++) { reloj1 += dur * 1.00005; c1.Llego(f0 + (long)((reloj1 + z.NextDouble() * irregular / 1000) * f), n); } }
        Pasar(600); double antes = c1.Faltante.Ms;
        double g0 = reloj1; c1.Llego(f0 + (long)((reloj1 += dur) * f) + (long)(0.03 * f), n); for (int k = 0; k < 6; k++) c1.Llego(f0 + (long)((reloj1 += dur) * f) + (long)(0.03 * f), n);
        Pasar(5); double demora = c1.Faltante.Ms;
        reloj1 += dur; Pasar(5); double uno = c1.Faltante.Ms;
        Es(antes == 0 && demora == 0 && Math.Abs(uno - dur * 1000) < 0.01, $"falta un bloque de {n} a {sr}: {antes:0.00} {demora:0.00} {uno:0.00} ms");
    }
    var cuadrada = new float[4800]; new GeneradorLtc(48000, 30, Tc.Parse("01:00:00:00")).Escribir(cuadrada);
    int sano = Monitor.Hueco(cuadrada); Array.Clear(cuadrada, 2000, 480);
    Es(sano < 48 && Math.Abs(Monitor.Hueco(cuadrada) - 480) < 30, $"hueco: {sano} y {Monitor.Hueco(cuadrada)}");

    // de punta a punta, a la hora justa y con bloques como los de la LV1
    var vistas = new List<string>(); var recortes = new List<Recorte>();
    using var mon = new Monitor(_ => { }, (_, t) => { lock (vistas) vistas.Add(t); }) { AlRecortar = x => { lock (recortes) recortes.Add(x); } };
    var cola = mon.NuevaCola(48000);
    await Task.Factory.StartNew(() =>
    {
        var g = new GeneradorLtc(48000, 30, Tc.Parse("01:00:00:00")); var b = new float[512];
        var t = Stopwatch.StartNew();
        for (int k = 1; k < 48000 * 13 / 512; k++)
        {
            g.Escribir(b);
            double seg = k * 512 / 48000.0;
            while (t.Elapsed.TotalSeconds < seg) Thread.Sleep(1);
            if (k == 280) continue;                              // la tarjeta no entrega un bloque
            if (k == 560) Array.Clear(b);                        // llega, pero en silencio
            if (k == 840) g.Escribir(b);                         // llega completo, y antes de la tarjeta ya faltaba un pedazo
            cola.Escribir(b);
        }
    }, TaskCreationOptions.LongRunning);
    string[] causas; lock (vistas) causas = [.. vistas.Where(t => t.StartsWith("Causa"))];
    Es(causas.Length == 3 && causas[0].Contains("la tarjeta no entregó") && causas[1].Contains("hueco de 10") && causas[2].Contains("con un corte"), "causa de cada salto: " + string.Join(" | ", vistas));
    Es(recortes.Count == 3 && recortes.TrueForAll(x => x.Audio.Length == 24000) && Monitor.Hueco(recortes[1].Audio) > 480, "medio segundo de audio por salto: " + string.Join(" ", recortes.Select(x => x.Audio.Length)));
}

// ---------- servidor para tablets ----------
await PruebasServidor.Correr(Es, Hasta, puerto + 20);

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
    var pausas0 = GC.GetTotalPauseDuration(); double mayorPausa = 0; var previa = pausas0;
    var t = Stopwatch.StartNew();
    double inicio = m.Estado().Hora!.Value.Segundos(30);
    while (t.Elapsed.TotalSeconds < segundos) { await falso.Avisar(); await a.Actualizar(); await Task.Delay(100); var ya = GC.GetTotalPauseDuration(); mayorPausa = Math.Max(mayorPausa, (ya - previa).TotalMilliseconds); previa = ya; }
    Console.WriteLine($"Pausas de memoria: {(previa - pausas0).TotalMilliseconds:0} ms en total, hasta {mayorPausa:0.0} ms por lectura de Arena");
    var e = m.Estado();
    double real = t.Elapsed.TotalSeconds;      // una sola lectura, junto con la hora
    double avance = e.Hora!.Value.Segundos(30) - inicio;
    Console.WriteLine($"Resistencia: {segundos} s, composición de 1.482 espacios y {mb:0.0} MB leída {falso.LecturasCompletas} veces. Pérdidas {e.Perdidas}, saltos {e.Saltos}, avance {avance:0.00} s de {real:0.00}");
    Es(e.Perdidas == 0 && e.Saltos == 0 && Math.Abs(avance - real) < 0.3, "resistencia");
}
try { Directory.Delete(carpeta, true); } catch (IOException) { }
Console.WriteLine($"{hechas - fallas} de {hechas} pruebas correctas");
return fallas == 0 ? 0 : 1;
