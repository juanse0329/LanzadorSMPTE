using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LanzadorSmpte.Nucleo;

namespace LanzadorSmpte.Pruebas;

/// <summary>Tarjetas de mentira: el simulador suena dentro del programa y se oye como si llegara por una de ellas.</summary>
internal sealed class TarjetasFalsas(Control c) : ITarjetas, IDisposable
{
    private readonly RelojInterno _reloj = new(c.Simulador, c.Monitor.NuevaCola(48000));
    public readonly List<string> Pedidos = [];
    public bool Ocupado;
    public Conexion[] Entradas { get; } = [new("ASIO", "SoundGrid", 1), new("SIM", "Simulador", 1)];
    public Conexion[] Salidas { get; } = [new("ASIO", "SoundGrid", 1)];
    public string EstadoEntrada => "Escuchando";
    public string EstadoSalida => "Solo dentro de la app";
    public long Huecos => 0;
    public void Buscar() => Pedidos.Add("buscar");
    public void ReiniciarHuecos() { }
    public void UsarEntrada(Conexion x) { if (Ocupado) throw new TimeoutException(); Pedidos.Add($"entrada {x.Nombre} {x.Canal}"); c.Cambiar(s => s with { Entrada = x }); }
    public void UsarSalida(Conexion? x) { Pedidos.Add($"salida {x?.Nombre}"); c.Cambiar(s => s with { Salida = x }); }
    public void Reproducir(Tc desde, double fps) => c.Simulador.Iniciar(48000, fps, desde);
    public void Cortar() => c.Simulador.Cortar();
    public void Dispose() => _reloj.Dispose();
}

/// <summary>Una tablet de mentira. Habla lo que dice docs/PROTOCOLO.md, sin usar el código del servidor.</summary>
internal sealed class TabletFalsa : IDisposable
{
    private readonly TcpClient _tcp = new();
    private readonly StreamReader _lee;
    private readonly NetworkStream _red;
    private readonly Dictionary<long, TaskCompletionSource<JsonNode>> _esperan = [];
    private readonly Stopwatch _desde = Stopwatch.StartNew();
    private double _diferencia = double.NegativeInfinity;
    private long _n;
    public readonly Dictionary<string, JsonNode> Sabe = [];
    public readonly List<string> Notas = [];
    public JsonNode Hola = null!;
    public string? Clave;
    public int Relojes, Repetidas;
    public volatile bool Cortada, Callada;

    public TabletFalsa(int puerto) { _tcp.Connect(IPAddress.Loopback, puerto); _red = _tcp.GetStream(); _lee = new(_red, Encoding.UTF8); }
    public async Task Crudo(string x) => await _red.WriteAsync(Encoding.UTF8.GetBytes(x));
    public Task Mandar(object o) { lock (_red) { _red.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(o) + "\n")); } return Task.CompletedTask; }
    public async Task<JsonNode?> Leer()
    {
        try { return await _lee.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)) is { } l ? JsonNode.Parse(l) : null; }
        catch (IOException) { return null; }
    }

    public async Task<JsonNode?> Vincular(string id, string pin, int protocolo = 1)
    {
        Hola ??= (await Leer())!;
        await Mandar(new { tipo = "vincular", protocolo, tablet = id, nombre = "Prueba " + id[^1], pin });
        return Adentro(await Leer());
    }

    public async Task<JsonNode?> Entrar(string id, string clave)
    {
        Hola ??= (await Leer())!;
        string prueba = Convert.ToHexString(HMACSHA256.HashData(Convert.FromHexString(clave), Encoding.ASCII.GetBytes((string)Hola["reto"]!)));
        await Mandar(new { tipo = "entrar", protocolo = 1, tablet = id, nombre = "Prueba " + id[^1], prueba });
        return Adentro(await Leer());
    }

    private JsonNode? Adentro(JsonNode? r)
    {
        if ((string?)r?["tipo"] != "adentro") return r;
        Clave = (string?)r["clave"] ?? Clave;
        _ = Task.Run(Oir);
        _ = Task.Run(async () => { try { while (!Cortada) { if (!Callada) await Mandar(new { tipo = "latido" }); await Task.Delay(300); } } catch (Exception) { } });
        return r;
    }

    private async Task Oir()
    {
        try
        {
            while (await _lee.ReadLineAsync() is { } l)
            {
                var m = JsonNode.Parse(l)!;
                string tipo = (string)m["tipo"]!;
                lock (Sabe)
                {
                    if (tipo == "reloj") { Relojes++; _diferencia = Math.Max(_diferencia, (double)m["ms"]! - _desde.Elapsed.TotalMilliseconds); }
                    if (tipo == "notas") foreach (var x in m["notas"]!.AsArray().Reverse()) Notas.Add((string)x!["texto"]!);
                    if (tipo is not ("reloj" or "notas" or "respuesta") && Sabe.TryGetValue(tipo, out var ya) && ya.ToJsonString() == m.ToJsonString()) Repetidas++;
                    Sabe[tipo] = m;
                }
                if (tipo == "respuesta") lock (_esperan) if (_esperan.Remove((long)m["n"]!, out var t)) t.SetResult(m);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        Cortada = true;
    }

    public JsonNode? Ve(string tipo) { lock (Sabe) return Sabe.GetValueOrDefault(tipo); }
    public double Visto { get { lock (Sabe) return _diferencia + _desde.Elapsed.TotalMilliseconds; } }

    /// <summary>Pide algo. Devuelve «hecho», «no: …» o «confirmar: …».</summary>
    public async Task<string> Pedir(string tipo, object? datos = null, bool conHora = true)
    {
        var o = JsonSerializer.SerializeToNode(datos ?? new { }, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        long n = Interlocked.Increment(ref _n);
        (o["tipo"], o["n"]) = (tipo, n);
        if (conHora && !o.ContainsKey("visto")) o["visto"] = Visto;
        var t = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_esperan) _esperan[n] = t;
        await Mandar(o);
        JsonNode r;
        try { r = await t.Task.WaitAsync(TimeSpan.FromSeconds(12)); } catch (TimeoutException) { return "nunca respondió"; }
        Dato = r["dato"];
        return r["hecho"] is not null ? "hecho" : r["no"] is { } no ? $"no: {no}" : $"confirmar: {r["confirmar"]!["pregunta"]} {r["confirmar"]!["detalle"]}";
    }
    public JsonNode? Dato;
    public void Dispose() { Cortada = true; _tcp.Dispose(); }
}

internal static class PruebasServidor
{
    public static async Task Correr(Action<bool, string> es, Func<Func<bool>, int, Task<bool>> hasta, int puerto)
    {
        string carpeta = Directory.CreateTempSubdirectory("servidor").FullName;
        using var falso = new ArenaFalso(puerto);
        falso.Capas.Add([new() { Id = 100, Nombre = "Olas", Pars = ArenaFalso.Video() }, new() { Id = 101, Nombre = "Luces", Pars = ArenaFalso.Video() }]);
        string Ordenes() { lock (falso.Ordenes) return string.Join(" ", falso.Ordenes); }
        using var c = new Control(carpeta);
        c.Cambiar(s => s with { ArenaPuerto = puerto });
        await hasta(() => c.Arena.Actual is not null, 5000);
        using var tarjetas = new TarjetasFalsas(c);
        int p = puerto + 1;
        var cue = new Cue { Id = "q1", Nombre = "Entrada", Desfase = "00:00:02:00", Targets = [new() { Name = "Olas", Activa = 6, Vuelve = 1 }] };
        c.GuardarCancion(new() { Id = "c1", Nombre = "Canción uno", Inicio = "01:00:00:00", Duracion = "00:03:00:00", Cues = [cue] });
        c.GuardarEscena();

        // ---------- apagado hasta que lo pidan ----------
        var s = new Servidor(c, tarjetas, carpeta, "1.0.0", "PC de prueba") { SilencioMs = 1500 };
        es(!s.Abierto && !File.Exists(Path.Combine(carpeta, "servidor.json")), "el servidor arranca apagado");
        s.Configurar(p, "");
        s.Encender(true);
        es(await hasta(() => s.Abierto, 3000), "abre el puerto: " + s.Estado);

        // ---------- encontrarlo ----------
        using (var udp = new UdpClient(0))
        {
            await udp.SendAsync("otra cosa"u8.ToArray(), "127.0.0.1", p);
            await udp.SendAsync(Encoding.ASCII.GetBytes("CUELINE?"), "127.0.0.1", p);
            var r = await udp.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(3));
            var yo = JsonNode.Parse(r.Buffer)!;
            es((string)yo["equipo"]! == "PC de prueba" && (int)yo["puerto"]! == p && (string)yo["version"]! == "1.0.0" && (int)yo["protocolo"]! == 1, "contesta quién es");
            await Task.Delay(100);
            es(udp.Available == 0, "solo contesta a su pregunta, una vez");
        }

        // ---------- entrar ----------
        using var t = new TabletFalsa(p);
        using (var temprano = new TabletFalsa(p)) es(s.Pin == "" && (string)(await temprano.Vincular("tablet-a", "123456"))!["motivo"]! == "cerrado", "sin pulsar «Agregar tablet» no hay PIN ni entra nadie");
        s.Agregar(150);
        await Task.Delay(300);
        es(s.Pin == "" && s.PinSegundos == 0, "el PIN vence solo");
        es(s.Agregar().Length == 6 && s.PinSegundos is > 100 and <= 120, "el PIN dura dos minutos");
        string malo = s.Pin == "000000" ? "000001" : "000000", primero = s.Pin;
        es((string)(await t.Vincular("tablet-a", malo))!["motivo"]! == "pin", "PIN equivocado no entra");
        es((string)(await t.Vincular("tablet-a", s.Pin, 99))!["motivo"]! == "version", "otra versión del idioma no entra");
        es((string)(await t.Vincular("tablet-a", s.Pin))!["tipo"]! == "adentro" && t.Clave?.Length == 64, "con el PIN entra");
        using (var repite = new TabletFalsa(p)) es(s.Pin == "" && (string)(await repite.Vincular("tablet-r", primero))!["motivo"]! == "cerrado", "el PIN sirve una sola vez");
        es(await hasta(() => t.Ve("show") is not null && t.Ve("arena") is not null && t.Ve("reloj") is not null && t.Ve("tarjetas") is not null && t.Ve("revision") is not null && t.Notas.Count > 0, 3000), "recibe todo el estado");
        es((string)t.Ve("show")!["canciones"]![0]!["nombre"]! == "Canción uno" && (double)t.Ve("show")!["canciones"]![0]!["cues"]![0]!["targets"]![0]!["activa"]! == 6, "canciones y cues completos");
        es(t.Ve("arena")!["elementos"]!.AsArray().Any(x => (string)x!["name"]! == "Luces") && (int)t.Ve("revision")!["fines"]!["c1"]! == 3780, "elementos de Arena y finales");

        // ---------- nombre y permisos ----------
        es(await hasta(() => t.Ve("permiso") is { } x && !(bool)x["soloVer"]!, 2000), "una tablet nueva entra con control completo");
        s.Permitir("tablet-a", true);
        es(await hasta(() => (bool)t.Ve("permiso")!["soloVer"]!, 2000), "se entera enseguida de que solo puede ver");
        string antesDe = Ordenes(); bool armadoDe = c.Monitor.Estado().Automatico;
        foreach (var (que, con) in new (string, object)[] { ("lanzar", new { cue = "q1" }), ("automatico", new { si = !armadoDe }), ("borrarCue", new { id = "q1" }), ("cortar", new { }) })
            es((await t.Pedir(que, con)).StartsWith("no: Esta tablet solo puede ver"), $"solo ver: «{que}» no se hace");
        es(Ordenes() == antesDe && c.Monitor.Estado().Automatico == armadoDe && c.BuscarCue("q1") is not null, "solo ver no cambió nada");
        s.Permitir("tablet-a", false);
        es(await t.Pedir("alternarCue", new { id = "q1" }) == "hecho" && await t.Pedir("alternarCue", new { id = "q1" }) == "hecho", "al devolverle el control vuelve a mandar");
        s.Nombrar("  Mesa de video \n");
        es(s.Equipo == "Mesa de video" && File.ReadAllText(Path.Combine(carpeta, "servidor.json")).Contains("Mesa de video"), "el nombre se cambia y se guarda");
        s.Nombrar("");
        es(s.Equipo == "PC de prueba", "sin nombre vuelve al del computador");
        var copiaCue = c.BuscarCue("q1")!;
        es(!c.Cambio(copiaCue) && c.Cambio(copiaCue with { Nombre = "Otro" }) && c.Cambio(copiaCue with { Id = "no-existe" }), "se nota si un cue cambió o se borró");
        es(!File.ReadAllText(c.RutaShow).Contains(t.Clave!) && !JsonSerializer.Serialize(c.Show).Contains(t.Clave!), "la clave no queda en el show, que se comparte");

        using (var otra = new TabletFalsa(p))
        {
            es((string)(await otra.Entrar("tablet-b", t.Clave!))!["motivo"]! == "clave", "una tablet desconocida no entra sin PIN");
            es((string)(await otra.Entrar("tablet-a", new string('A', 64)))!["motivo"]! == "clave", "una clave falsa no entra");
        }
        using (var otra = new TabletFalsa(p))
        {
            await otra.Leer();
            await otra.Mandar(new { tipo = "lanzar", n = 1, cue = "q1", visto = 0 });
            es(await otra.Leer() is null, "sin entrar no se puede pedir nada");
        }

        // ---------- lanzar y bloquear ----------
        es(await t.Pedir("lanzar", new { cue = "q1" }) == "hecho" && await hasta(() => Ordenes().Contains("Olas@100"), 3000), "lanzar llega a Arena");
        es(await hasta(() => (string?)t.Ve("ultimo")?["nombre"] == "Canción uno, Entrada", 2000), "la tablet ve el último lanzamiento");
        int antes = falso.Ordenes.Count(x => x.Contains("Olas"));
        es((await t.Pedir("lanzar", new { cue = "q1", visto = t.Visto - 3000 })).StartsWith("no: La orden llegó"), "una orden retenida por la red no lanza");
        es((await t.Pedir("lanzar", new { cue = "q1" }, conHora: false)).StartsWith("no:"), "sin hora no lanza");
        es((await t.Pedir("lanzar", new { cue = "nada" })) == "no: Ese cue ya no existe.", "cue inexistente");
        es((await t.Pedir("automatico", new { si = true, visto = t.Visto - 3000 })).StartsWith("no:") && !c.Monitor.Estado().Automatico, "AUTOMÁTICO tarde no se activa");
        es(await t.Pedir("automatico", new { si = true }) == "hecho" && await hasta(() => (bool)t.Ve("reloj")!["automatico"]!, 1000), "AUTOMÁTICO");
        es(await t.Pedir("automatico", new { si = false, visto = t.Visto - 60000 }) == "hecho" && !c.Monitor.Estado().Automatico, "BLOQUEAR se acepta siempre");
        es(falso.Ordenes.Count(x => x.StartsWith("Olas") || x.StartsWith("+Olas")) == antes, "lo rechazado no llegó a Arena");
        falso.Demora = 1200;
        var lenta = t.Pedir("leerArena");
        var reloj = Stopwatch.StartNew();
        es(await t.Pedir("automatico", new { si = false }) == "hecho" && reloj.ElapsedMilliseconds < 600, $"bloquear no espera a Arena: {reloj.ElapsedMilliseconds} ms");
        es(await lenta == "hecho", "leer Arena"); falso.Demora = 0;

        // ---------- editar los dos a la vez ----------
        JsonNode Cue1() => t.Ve("show")!["canciones"]![0]!["cues"]![0]!;
        await hasta(() => (long?)Cue1()["targets"]![0]!["id"] == 100, 2000);
        var viejo = Cue1().DeepClone();
        var mio = viejo.DeepClone(); mio["nombre"] = "De la tablet";
        es(await t.Pedir("guardarCue", new { cancion = "c1", cue = mio, antes = viejo }) == "hecho" && c.BuscarCue("q1") is { Nombre: "De la tablet" } g && g.Targets[0] is { Activa: 6, Vuelve: 1, Capa: 0 }, "guardar un cue conserva todo");
        es(await hasta(() => (string)Cue1()["nombre"]! == "De la tablet" && (bool)t.Ve("show")!["sinGuardar"]!, 2000), "el cambio vuelve a la tablet");
        c.GuardarCue("c1", c.BuscarCue("q1")! with { Nombre = "Del computador" });
        es((await t.Pedir("guardarCue", new { cancion = "c1", cue = mio, antes = viejo })).StartsWith("confirmar: ¿Reemplazar") && c.BuscarCue("q1")!.Nombre == "Del computador", "no pisa lo que cambió el computador");
        es(await t.Pedir("guardarCue", new { cancion = "c1", cue = mio, antes = viejo, confirmado = true }) == "hecho" && c.BuscarCue("q1")!.Nombre == "De la tablet", "confirmado sí lo reemplaza");
        var cancion = t.Ve("show")!["canciones"]![0]!.DeepClone();
        es((await t.Pedir("guardarCancion", new { cancion })).StartsWith("confirmar:"), "una canción que existe pide decir cómo estaba");
        await hasta(() => (string)Cue1()["nombre"]! == "De la tablet", 2000);
        var deAhora = t.Ve("show")!["canciones"]![0]!.DeepClone(); var otroColor = deAhora.DeepClone(); otroColor["color"] = "#112233";
        es(await t.Pedir("guardarCancion", new { cancion = otroColor, antes = deAhora }) == "hecho" && c.Show.Canciones[0].Color == "#112233", "guardar canción");
        otroColor["color"] = "red; x";
        es((await t.Pedir("guardarCancion", new { cancion = otroColor, confirmado = true })) == "no: Ese color no es válido.", "revisa los datos");
        es((await t.Pedir("guardarCue", new { cancion = "c1", cue = new { id = "z", targets = new object?[] { null } } })).StartsWith("no:") && c.BuscarCue("z") is null, "un cue dañado no entra");
        es((await t.Pedir("guardarCue", new { cancion = "c1", cue = new Cue { Id = "largo", Desfase = "00:05:00:00" } })).Contains("después del final"), "un cue fuera de la canción no entra");
        es(await t.Pedir("deshacer") == "hecho" && t.Dato is not null && c.Show.Canciones[0].Color != "#112233", "deshacer");
        es(await t.Pedir("duplicarCue", new { id = "q1" }) == "hecho" && c.Show.Canciones[0].Cues.Count == 2, "duplicar cue");
        es(await t.Pedir("importar", new { canciones = new[] { new Cancion { Nombre = "Importada", Inicio = "02:00:00:00" }, new Cancion { Nombre = "Choca", Inicio = "01:00:00:00" } } }) == "hecho" && (int)t.Dato!["nuevas"]! == 1 && (int)t.Dato["omitidas"]! == 1, "importar");
        es(await t.Pedir("controles", new { kind = "clip", name = "Olas", id = 100 }) == "hecho" && t.Dato!.AsArray().Any(x => (string)x!["tipo"]! == "rango"), "controles de un video");

        // ---------- escenas y tarjetas ----------
        es((await t.Pedir("crearEscena", new { nombre = "Otra", copia = false })).Contains("cambios sin guardar") && c.Show.Escenas.Count == 1, "no pierde cambios sin avisar");
        es(await t.Pedir("guardarEscena") == "hecho" && await t.Pedir("crearEscena", new { nombre = "Otra", copia = false }) == "hecho" && c.Show.Canciones.Count == 0, "crear escena");
        es(await t.Pedir("llamarEscena", new { id = c.Show.Escenas.First(e => e.Nombre != "Otra").Id }) == "hecho" && c.Show.Canciones.Count == 2, "llamar escena");
        es(await t.Pedir("usarEntrada", new { entrada = new Conexion("ASIO", "SoundGrid", 3) }) == "hecho" && tarjetas.Pedidos.Contains("entrada SoundGrid 3"), "cambiar de tarjeta");
        es((await t.Pedir("usarEntrada", new { entrada = new Conexion("ASIO", "Inventada", 1) })).Contains("no está conectada"), "tarjeta inexistente");
        tarjetas.Ocupado = true;
        es((await t.Pedir("usarEntrada", new { entrada = new Conexion("SIM", "Simulador", 1) })).Contains("ocupado"), "computador ocupado"); tarjetas.Ocupado = false;

        // ---------- con SMPTE llegando ----------
        c.Simulador.Db = -20;
        es(await t.Pedir("reproducir", new { desde = "01:00:01:00", fps = 30 }) == "hecho" && await hasta(() => !(bool)t.Ve("reloj")!["sinSenal"]! && (string?)t.Ve("reloj")!["cancion"] == "c1", 4000), "el simulador se enciende y la hora llega");
        es((await t.Pedir("usarEntrada", new { entrada = new Conexion("SIM", "Simulador", 1) })).StartsWith("confirmar: ¿Cambiar de tarjeta?"), "con SMPTE pregunta antes de cambiar de tarjeta");
        es((await t.Pedir("ajustes", new { host = "10.0.0.9", puerto = 8080, estableMs = 300, maximoMinutos = 10 })).StartsWith("confirmar:") && c.Show.ArenaHost == "127.0.0.1", "con SMPTE pregunta antes de cambiar Arena");
        es((await t.Pedir("ajustes", new { host = "a b", puerto = 8080, estableMs = 300, maximoMinutos = 10 })) == "no: La IP de Arena no es válida.", "IP dañada");
        int r0 = t.Relojes; await Task.Delay(1000);
        es(t.Relojes - r0 is > 10 and < 25, $"la hora llega unas 20 veces por segundo: {t.Relojes - r0}");
        await hasta(() => c.Monitor.Estado().Hora is { } h && h.Segundos(30) > 3603, 4000);
        es(await t.Pedir("marcar", new { cancion = "c1", marcados = Array.Empty<string>() }) == "hecho" && t.Dato is not null && c.BuscarCue((string)t.Dato!) is { Pendiente: true }, "marcar un cue mientras suena");

        // ---------- desactivar en vivo el cue que suena, y volverlo a activar: no lanza ninguno ----------
        {
            c.PonerAutomatico(false);
            c.GuardarCancion(new() { Id = "cv", Nombre = "Viva", Inicio = "05:00:00:00", Duracion = "00:01:00:00", Cues = [
                new() { Id = "v1", Nombre = "Uno", Desfase = "00:00:01:00", Targets = [new() { Name = "Olas" }] }, new() { Id = "v2", Nombre = "Dos", Desfase = "00:00:02:00", Targets = [new() { Name = "Luces" }] },
                new() { Id = "v3", Nombre = "Tres", Desfase = "00:00:06:00", Targets = [new() { Name = "Olas" }] }] });
            tarjetas.Reproducir(Tc.Parse("05:00:00:10"), 30);
            c.PonerAutomatico(true);
            es(await hasta(() => c.Monitor.Estado().CueActual == "v2", 5000), "suena el segundo cue"); await Task.Delay(300);
            string hasta2 = Ordenes();
            es(await t.Pedir("alternarCue", new { id = "v2" }) == "hecho", "desactivar el que suena"); await Task.Delay(700);
            es(Ordenes() == hasta2, "desactivar el que suena no lanza el anterior");
            await t.Pedir("alternarCue", new { id = "v2" }); await Task.Delay(700);
            es(Ordenes() == hasta2, "volver a activarlo no lo lanza otra vez: " + Ordenes()[hasta2.Length..]);
            await t.Pedir("alternarCue", new { id = "v3" });
            es(await hasta(() => c.Monitor.Estado().Hora is { } h && h.Segundos(30) > 18007, 6000) && Ordenes() == hasta2, "un cue desactivado en vivo no se lanza al llegar su hora");
            c.PonerAutomatico(false); tarjetas.Cortar(); c.BorrarCancion("cv");
            tarjetas.Reproducir(Tc.Parse("01:00:03:00"), 30); await Task.Delay(500);
        }

        // ---------- cuatro tablets, Arena grande y una que no recibe: el SMPTE no se entera ----------
        for (int i = 0; i < 12; i++) falso.Capas.Add([.. Enumerable.Range(0, 60).Select(k => new ArenaFalso.Clip { Id = 1000 + i * 100 + k, Nombre = $"V{i}-{k}" })]);
        var varias = new List<TabletFalsa>();
        for (int i = 0; i < 3; i++) { var x = new TabletFalsa(p); varias.Add(x); es((string)(await x.Vincular("tablet-" + (char)('p' + i), s.Agregar()))!["tipo"]! == "adentro", $"entra la tablet {i + 2}"); }
        using (var quinta = new TabletFalsa(p)) es((string)(await quinta.Vincular("tablet-z", s.Agregar()))!["motivo"]! == "lleno", "la quinta no cabe");
        c.Monitor.ReiniciarConteo();
        for (int i = 0; i < 40; i++) { await falso.Avisar(); if (i % 5 == 0) await t.Pedir("alternarCue", new { id = "q1" }); await Task.Delay(75); }
        var est = c.Monitor.Estado();
        es(est is { Perdidas: 0, Saltos: 0 }, $"con cuatro tablets: {est.Perdidas} cortes, {est.Saltos} saltos");
        es(varias.TrueForAll(x => x.Relojes > 30) && t.Repetidas == 0, $"todas reciben, y nada se repite sin cambiar: {t.Repetidas}");
        es(await t.Pedir("cortar") == "hecho" && !c.Simulador.Encendido, "cortar el simulador");
        foreach (var x in varias) x.Dispose();
        es(await hasta(() => s.Conectadas.Length == 1, 3000), "se nota cuando se van");

        // ---------- perder la conexión y volver ----------
        string clave = t.Clave!;
        c.PonerAutomatico(true);
        t.Callada = true;
        es(await hasta(() => t.Cortada && s.Conectadas.Length == 0, 5000), "una tablet que calla se da por perdida");
        es(c.Monitor.Estado().Automatico, "perder la tablet no cambia el show"); c.PonerAutomatico(false);
        using var vuelve = new TabletFalsa(p);
        es((string)(await vuelve.Entrar("tablet-a", clave))!["tipo"]! == "adentro" && await hasta(() => vuelve.Ve("show") is not null, 2000), "vuelve sin PIN");
        using (var doble = new TabletFalsa(p))
        {
            es((string)(await doble.Entrar("tablet-a", clave))!["tipo"]! == "adentro" && await hasta(() => vuelve.Cortada, 2000) && s.Conectadas.Length == 1, "la misma tablet reemplaza a su conexión anterior");

            // ---------- basura ----------
            foreach (var basura in new[] { "GET / HTTP/1.1\r\n\r\n", "{\n", "[]\n", "{\"tipo\":5}\n", new string('x', 6000), "\0\0\0\n", "{\"tipo\":\"vincular\",\"protocolo\":\"1\"}\n{\"tipo\":\"entrar\",\"protocolo\":1e99}\n" })
                using (var b = new TabletFalsa(p)) { await b.Leer(); await b.Crudo(basura); }
            foreach (var tipo in new[] { "nada", "lanzar", "guardarCue", "guardarCancion", "importar", "volumen", "ajustes", "controles", "copiarCue", "marcar", "reproducir", "usarEntrada", "usarSalida", "probar" })
                es((await doble.Pedir(tipo, tipo == "volumen" ? new { db = 1.5 } : new { })) is var x && x.StartsWith("no:"), $"«{tipo}» sin datos no se hace: {x}");
            es(await hasta(() => s.Conectadas.Length == 1, 1000) && !doble.Cortada, "la basura no tumba a nadie");

            // ---------- olvidar ----------
            s.Olvidar("tablet-a");
            es(await hasta(() => doble.Cortada, 2000), "olvidar una tablet la saca");
        }
        using (var olvidada = new TabletFalsa(p)) es((string)(await olvidada.Entrar("tablet-a", clave))!["motivo"]! == "clave", "la olvidada necesita PIN");

        // ---------- adivinar el PIN ----------
        string bueno = s.Agregar();
        using (var ladron = new TabletFalsa(p))
        {
            for (int i = 0; i < 4; i++) await ladron.Vincular("tablet-x", bueno == "123456" ? "654321" : "123456");
            es((string)(await ladron.Vincular("tablet-x", bueno == "123456" ? "654321" : "123456"))!["motivo"]! == "espera", "cinco intentos y hay que esperar");
        }
        using (var ladron = new TabletFalsa(p)) es((string)(await ladron.Vincular("tablet-x", s.Pin))!["motivo"]! == "espera", "ni el PIN bueno entra durante la espera");

        // ---------- apagar, volver a abrir y puerto ocupado ----------
        s.Dispose();
        using (var ocupa = new TcpListener(IPAddress.Any, p) { ExclusiveAddressUse = true })
        {
            bool libre = await hasta(() => { try { ocupa.Start(); return true; } catch (SocketException) { return false; } }, 3000);
            es(libre, "al cerrar suelta el puerto");
            using var s2 = new Servidor(c, tarjetas, carpeta, "1.0.0", "PC");
            es(await hasta(() => s2.Estado.Contains("otro programa usa el puerto"), 3000) && !s2.Abierto, "recuerda que estaba encendido y dice si el puerto está ocupado: " + s2.Estado);
            ocupa.Stop();
            es(await hasta(() => s2.Abierto, 8000), "abre solo cuando el puerto se libera");
            es(s2.Ajustes.Tablets.Count == 3, $"recuerda las tablets: {s2.Ajustes.Tablets.Count}");
            s2.Configurar(p, "Red que no existe");
            es(await hasta(() => s2.Estado.Contains("no está conectada"), 3000) && !s2.Abierto, "si su red no está, no atiende por otra");
            s2.Encender(false);
            es(s2.Estado == "Apagado" && !s2.Ajustes.Encendido, "apagar");
        }
        // ---------- varias redes ----------
        {
            // 127.0.0.1 hace de wifi, y las otras, de las direcciones que va teniendo el cable USB
            RedLocal wifi = new("Wi-Fi", "127.0.0.1", "Wi-Fi"), sonido = new("SoundGrid", "127.0.0.9", "SoundGrid");
            RedLocal Cable(string ip) => new(Servidor.PorUsb, ip, "Ethernet 5");
            RedLocal[] hay = [wifi, sonido];
            bool Oye(string ip) { try { using var k = new TcpClient(); return k.ConnectAsync(ip, p).Wait(500); } catch (AggregateException) { return false; } }
            async Task<bool> Contesta(string ip)
            {
                using var u = new UdpClient(new IPEndPoint(IPAddress.Parse("127.0.0.1"), 0));
                await u.SendAsync(Encoding.ASCII.GetBytes("CUELINE?"), ip, p);
                try { await u.ReceiveAsync().WaitAsync(TimeSpan.FromMilliseconds(600)); return true; } catch (Exception e) when (e is TimeoutException or SocketException) { return false; }
            }
            File.WriteAllText(Path.Combine(carpeta, "servidor.json"), "{\"encendido\":false,\"red\":\"Wi-Fi\"}");
            using (var s4 = new Servidor(c, tarjetas, carpeta, "1.0.0", "PC") { VerRedes = () => hay, MirarRedMs = 100, SilencioMs = 60000 })
            {
                es(s4.Ajustes.Redes.SequenceEqual(["Wi-Fi"]) && s4.Ajustes.Red == "", "la red elegida en la 1.1 se conserva");
                s4.Configurar(p, "Wi-Fi", Servidor.PorUsb);
                s4.Encender(true);
                es(await hasta(() => s4.Abierto, 3000) && Oye("127.0.0.1"), "atiende por el wifi aunque el cable no esté");
                es(await hasta(() => s4.Estado == $"Atendiendo en el puerto {p}", 2000), "el cable suelto no es una falla: " + s4.Estado);
                es(!Oye("127.0.0.9") && !await Contesta("127.0.0.9"), "por la red de sonido no atiende");
                using var mia = new TabletFalsa(p);
                es((string)(await mia.Vincular("tablet-redes", s4.Agregar()))!["tipo"]! == "adentro", "entra por el wifi");
                hay = [wifi, sonido, Cable("127.0.0.2")];
                es(await hasta(() => Oye("127.0.0.2"), 3000) && await Contesta("127.0.0.2"), "al conectar el cable atiende también por él");
                hay = [wifi, sonido, Cable("127.0.0.3")];
                es(await hasta(() => Oye("127.0.0.3"), 3000) && !Oye("127.0.0.2"), "si el cable cambia de dirección, lo sigue");
                hay = [wifi, sonido];
                es(await hasta(() => !Oye("127.0.0.3"), 3000) && s4.Abierto && Oye("127.0.0.1"), "al soltar el cable sigue por el wifi");
                es(s4.Conectadas.Length == 1, "la tablet del wifi nunca se cortó");
                s4.Configurar(p, "Ethernet 5"); hay = [wifi, sonido, Cable("127.0.0.2")];
                es(await hasta(() => Oye("127.0.0.2"), 3000) && !Oye("127.0.0.1"), "el cable elegido antes por su nombre de Windows también sirve");
                es(s4.Ajustes.Redes.SequenceEqual(["Ethernet 5"]), "guarda las redes");
            }
            using (var s5 = new Servidor(c, tarjetas, carpeta, "1.0.0", "PC")) es(s5.Ajustes.Redes.SequenceEqual(["Ethernet 5"]), "recuerda las redes");
            es(Servidor.EsAnclajeUsb("Remote NDIS based Internet Sharing Device #2") && Servidor.EsAnclajeUsb("UsbNcm Host Device") && !Servidor.EsAnclajeUsb("Realtek USB GbE Family Controller"), "distingue el anclaje USB de un adaptador de red");
        }
        File.WriteAllText(Path.Combine(carpeta, "servidor.json"), "{ dañado");
        using (var s3 = new Servidor(c, tarjetas, carpeta, "1.0.0")) es(!s3.Ajustes.Encendido && s3.Ajustes.Tablets.Count == 0, "con ajustes dañados queda apagado");
    }
}
