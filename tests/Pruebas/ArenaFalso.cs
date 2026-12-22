using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace LanzadorSmpte.Pruebas;

/// <summary>Imita la API de Arena que usa la app. No reemplaza las pruebas con Arena real.</summary>
public sealed class ArenaFalso : IDisposable
{
    public sealed class Clip { public long Id; public string Nombre = ""; public bool Activo; }
    private readonly HttpListener _http = new();
    private readonly List<WebSocket> _ws = [];
    public readonly List<Clip[]> Capas = [];
    public readonly List<Clip> Columnas = [];
    public readonly List<Clip> ColumnasGrupo = [];
    public readonly List<string> Ordenes = [];
    public int LecturasCompletas, Relleno, Demora;
    public bool ConWebSocket = true;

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
        video = Enumerable.Range(0, Relleno).Select(i => new { id = i, valuetype = "ParamRange", min = 0.0, max = 1.0, value = 0.5 }).ToArray()
    };

    public byte[] Composicion()
    {
        lock (Ordenes)
            return JsonSerializer.SerializeToUtf8Bytes(new
            {
                name = V("Show"),
                decks = new[] { new { id = 1, name = V("Principal"), selected = V(true) } },
                layers = Capas.Select((c, i) => new { id = i, name = V("Layer #"), clips = c.Select(Json).ToArray() }).ToArray(),
                columns = Columnas.Select(Json).ToArray(),
                layergroups = new[] { new { id = 5, name = V("Pantallas"), columns = ColumnasGrupo.Select(Json).ToArray() } }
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
                return;
            }
            if (Demora > 0) await Task.Delay(Demora);
            byte[] cuerpo = [];
            if (ruta == "/api/v1/composition") { Interlocked.Increment(ref LecturasCompletas); cuerpo = Composicion(); }
            else
            {
                var p = ruta.Split('/');      // "", api, v1, composition, clips|columns, by-id, ID, [connect]
                var todos = p[4] == "clips" ? Capas.SelectMany(x => x) : Columnas.Concat(ColumnasGrupo);
                Clip? x;
                lock (Ordenes) x = todos.FirstOrDefault(k => k.Id == long.Parse(p[6]));
                if (x is null) c.Response.StatusCode = 404;
                else if (c.Request.HttpMethod == "POST")
                {
                    lock (Ordenes) { Ordenes.Add(x.Nombre + "@" + x.Id); x.Activo = true; }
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
