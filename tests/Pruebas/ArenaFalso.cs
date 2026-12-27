using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace LanzadorSmpte.Pruebas;

/// <summary>Imita la API de Arena que usa la app. No reemplaza las pruebas con Arena real.</summary>
public sealed class ArenaFalso : IDisposable
{
    public sealed class Clip { public long Id; public string Nombre = ""; public bool Activo, Presionado; public DateTime Suelto; public string Estilo = "Composition Determined"; public Dictionary<string, Par> Pars = []; }
    public sealed class Par { public long Id; public string Tipo = "ParamRange"; public object Valor = 1.0; public double Max = 1, Factor = 100; public string Sufijo = "%"; public string[]? Opciones; }
    private static long _siguiente = 900000;
    public static Par Rango(double v, double max = 1, double factor = 100, string sufijo = "%") => new() { Id = _siguiente++, Valor = v, Max = max, Factor = factor, Sufijo = sufijo };
    public static Par Si(bool v) => new() { Id = _siguiente++, Tipo = "ParamBoolean", Valor = v };
    public static Dictionary<string, Par> Video() => new()
    {
        ["opacidad"] = Rango(1), ["escala"] = Rango(1, 10), ["x"] = Rango(0, 16384, 1, "px"), ["bypass"] = Si(true), ["blur"] = Rango(0),
        ["mezcla"] = new() { Id = _siguiente++, Tipo = "ParamChoice", Valor = "Alpha", Opciones = ["Alpha", "Add", "Multiply"] }
    };
    public readonly List<Clip> Elementos = [];      // capas y grupo, con sus controles
    public readonly List<double> Recorrido = [];     // valores recibidos por WebSocket
    private Par? Buscar(long id) => Capas.SelectMany(x => x).Concat(Elementos).Append(Compo).SelectMany(c => c.Pars.Values).FirstOrDefault(p => p.Id == id);
    private static object Pj(Par p) => new { id = p.Id, valuetype = p.Tipo, value = p.Valor, min = 0.0, max = p.Max, options = p.Opciones, view = new { suffix = p.Sufijo, multiplier = p.Factor } };
    private static object? Video(Dictionary<string, Par> p) => p.Count == 0 ? null : new
    {
        opacity = Pj(p["opacidad"]), width = 1920, mixer = new Dictionary<string, object> { ["Blend Mode"] = Pj(p["mezcla"]) },
        effects = new object[]
        {
            new { id = 1, name = "Transform", display_name = "Transform", @params = new Dictionary<string, object> { ["Position X"] = Pj(p["x"]), ["Scale"] = Pj(p["escala"]) } },
            new { id = 2, name = "Blur", display_name = "Blur", bypassed = Pj(p["bypass"]), mixer = new { opacity = Pj(p["mezcla"]) }, @params = new Dictionary<string, object> { ["Amount"] = Pj(p["blur"]) } }
        }
    };
    private readonly HttpListener _http = new();
    private readonly List<WebSocket> _ws = [];
    public readonly List<Clip[]> Capas = [];
    public readonly List<Clip> Columnas = [];
    public readonly List<Clip> ColumnasGrupo = [];
    public readonly List<string> Ordenes = [];
    public int LecturasCompletas, Relleno, Demora;
    public bool ConWebSocket = true;
    public bool Fallar;              // responde con error, como si se estuviera cerrando
    /// <summary>Si se suelta y se presiona casi a la vez, no alcanza a notarlo.</summary>
    public bool Lento;
    public bool SoltarNoSirve;       // un piano que no obedece al soltarlo
    /// <summary>Modo de disparo de la composición.</summary>
    public readonly Clip Compo = new() { Id = -1, Pars = { ["disparo"] = new() { Id = 777, Tipo = "ParamChoice", Valor = "Normal", Opciones = ["Normal", "Piano", "Toggle"] } } };

    public ArenaFalso(int puerto)
    {
        _http.Prefixes.Add($"http://127.0.0.1:{puerto}/");
        _http.Start();
        _ = Task.Run(async () =>
        {
            while (_http.IsListening)
                try { var c = await _http.GetContextAsync(); _ = Task.Run(() => Atender(c)); } catch { return; }
        });
    }

    private static object V(object v) => new { value = v };
    private object Json(Clip c) => new
    {
        id = c.Id, name = V(c.Nombre), connected = V(c.Nombre == "" ? "Empty" : c.Activo ? "Connected" : "Disconnected"),
        triggerstyle = V(c.Estilo),
        relleno = Enumerable.Range(0, Relleno).Select(i => new { id = i, valuetype = "ParamRange", min = 0.0, max = 1.0, value = 0.5 }).ToArray(),
        video = Video(c.Pars)
    };

    public byte[] Composicion()
    {
        lock (Ordenes)
            return JsonSerializer.SerializeToUtf8Bytes(new
            {
                name = V("Show"), cliptriggerstyle = Pj(Compo.Pars["disparo"]),
                decks = new[] { new { id = 1, name = V("Principal"), selected = V(true) }, new { id = 2, name = V("Deck #"), selected = V(false) } },
                layers = Capas.Select((c, i) => new { id = i, name = V("Layer #"), video = Elementos.Find(e => e.Id == i) is { } el ? Video(el.Pars) : null, clips = c.Select(Json).ToArray() }).ToArray(),
                columns = Columnas.Select(Json).ToArray(),
                layergroups = new[] { new { id = 5, name = V("Pantallas"), video = Elementos.Find(e => e.Id == 1005) is { } eg ? Video(eg.Pars) : null, columns = ColumnasGrupo.Select(Json).ToArray() } }
            });
    }

    public async Task Avisar()
    {
        var b = Composicion();
        WebSocket[] todos; lock (_ws) todos = [.. _ws];
        foreach (var w in todos)
            try { await w.SendAsync(b, WebSocketMessageType.Text, true, default); } catch { }
    }

    private async Task Atender(HttpListenerContext c)
    {
        try
        {
            var ruta = c.Request.Url!.AbsolutePath;
            if (c.Request.IsWebSocketRequest)
            {
                if (!ConWebSocket) { c.Response.StatusCode = 404; c.Response.Close(); return; }
                var w = (await c.AcceptWebSocketAsync(null)).WebSocket;
                await w.SendAsync(Composicion(), WebSocketMessageType.Text, true, default);
                await w.SendAsync(Encoding.UTF8.GetBytes("{\"type\":\"sources_update\",\"value\":{}}"), WebSocketMessageType.Text, true, default);
                lock (_ws) _ws.Add(w);
                var trozo = new byte[4096];
                while (w.State == WebSocketState.Open)
                {
                    var r = await w.ReceiveAsync(trozo, default);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    using var m = JsonDocument.Parse(trozo.AsMemory(0, r.Count));
                    if (m.RootElement.GetProperty("action").GetString() != "set") continue;
                    double v = m.RootElement.GetProperty("value").GetDouble();
                    lock (Ordenes) { Recorrido.Add(v); if (Buscar(long.Parse(m.RootElement.GetProperty("parameter").GetString()!.Split('/')[^1])) is { } q) q.Valor = v; }
                }
                return;
            }
            if (Fallar) { c.Response.StatusCode = 503; c.Response.Close(); return; }
            if (Demora > 0) await Task.Delay(Demora);
            byte[] cuerpo = [];
            if (ruta == "/api/v1/composition") { Interlocked.Increment(ref LecturasCompletas); cuerpo = Composicion(); }
            else if (ruta.StartsWith("/api/v1/parameter/by-id/"))
            {
                Par? x;
                lock (Ordenes) x = Buscar(long.Parse(ruta.Split('/')[^1]));
                if (x is null) c.Response.StatusCode = 404;
                else if (c.Request.HttpMethod == "PUT")
                {
                    using var d = await JsonDocument.ParseAsync(c.Request.InputStream);
                    var v = d.RootElement.GetProperty("value");
                    lock (Ordenes) x.Valor = v.ValueKind switch { JsonValueKind.Number => v.GetDouble(), JsonValueKind.String => v.GetString()!, _ => v.GetBoolean() };
                    c.Response.StatusCode = 204;
                }
                else cuerpo = JsonSerializer.SerializeToUtf8Bytes(Pj(x));
            }
            else if (c.Request.HttpMethod == "POST" && (ruta.EndsWith("/clear") || ruta.EndsWith("/select") || ruta.EndsWith("disconnect-all")))
            {
                lock (Ordenes)
                {
                    Ordenes.Add(ruta["/api/v1/composition/".Length..]);
                    if (ruta.Contains("/layers/") && ruta.EndsWith("/clear")) foreach (var k in Capas[int.Parse(ruta.Split('/')[^2])]) k.Activo = false;
                }
                c.Response.StatusCode = 204;
            }
            else
            {
                var p = ruta.Split('/');      // "", api, v1, composition, clips|columns, by-id, ID, [connect]
                var todos = p[4] == "clips" ? Capas.SelectMany(x => x) : Columnas.Concat(ColumnasGrupo);
                Clip? x;
                lock (Ordenes) x = todos.FirstOrDefault(k => k.Id == long.Parse(p[6]));
                if (x is null) c.Response.StatusCode = 404;
                else if (c.Request.HttpMethod == "POST")
                {
                    string orden = await new StreamReader(c.Request.InputStream).ReadToEndAsync();      // "" = clic, true = presionar, false = soltar
                    lock (Ordenes)
                    {
                        bool piano = (x.Estilo == "Composition Determined" ? (string)Compo.Pars["disparo"].Valor : x.Estilo) == "Piano";
                        Ordenes.Add((orden == "true" ? "+" : orden == "false" ? "-" : "") + x.Nombre + "@" + x.Id);
                        // como el Arena real: uno que quedó presionado no vuelve a responder hasta que lo suelten
                        bool toque = orden != "false" && !x.Presionado && !(Lento && DateTime.UtcNow - x.Suelto < TimeSpan.FromMilliseconds(20));
                        if (toque)
                        {
                            foreach (var k in Capas.FirstOrDefault(q => q.Contains(x)) ?? []) k.Activo = false;
                            x.Activo = !piano || orden == "true" || SoltarNoSirve;
                        }
                        if (orden == "false" && piano && !SoltarNoSirve) x.Activo = false;
                        if (orden == "false" && x.Presionado) x.Suelto = DateTime.UtcNow;
                        if (orden == "true" ? toque : true) x.Presionado = orden == "true";
                    }
                    c.Response.StatusCode = 204;
                }
                else cuerpo = JsonSerializer.SerializeToUtf8Bytes(Json(x));
            }
            if (c.Response.StatusCode != 204) await c.Response.OutputStream.WriteAsync(cuerpo);
            c.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or WebSocketException) { }
    }

    public void Dispose() => _http.Close();
}
