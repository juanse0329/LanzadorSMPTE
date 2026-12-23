using System.Net;
using System.Net.WebSockets;
using System.Text.Json;

namespace LanzadorSmpte.Nucleo;

public sealed record Elemento(string Kind, long? Id, string Name, string Parent, string Donde, bool Activo, string Ruta, long? Capa = null);
public sealed record Composicion(Elemento[] Elementos, string? Deck, DateTime Leida);
public sealed record Resultado(Destino Destino, bool Bien, string Texto);

/// <summary>
/// Conexión con Resolume Arena 7.8 o superior. Arena avisa los cambios por WebSocket; la composición
/// completa no se consulta periódicamente. Antes de lanzar se verifica solo el elemento que toca.
/// </summary>
public sealed class Arena : IDisposable
{
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(2) })
        { Timeout = Timeout.InfiniteTimeSpan };
    private readonly SemaphoreSlim _turno = new(1, 1);
    private readonly Action<Nivel, string> _anotar;
    private CancellationTokenSource _corte = new();
    private volatile Composicion? _comp;

    /// <summary>Avisa cada composición nueva, venga de Arena o de una lectura pedida.</summary>
    public event Action<Composicion>? Cambio;
    private void Recibir(Composicion c) { _comp = c; Cambio?.Invoke(c); }

    public string Host { get; private set; } = "127.0.0.1";
    public int Puerto { get; private set; } = 8080;
    public bool Conectado { get; private set; }
    public string Estado { get; private set; } = "Sin conectar";
    public Composicion? Actual => _comp;

    public Arena(Action<Nivel, string> anotar) => _anotar = anotar;

    public void Conectar(string host, int puerto)
    {
        _corte.Cancel();
        _corte = new CancellationTokenSource();
        (Host, Puerto, _comp, Conectado, Estado) = (host, puerto, null, false, "Conectando…");
        var c = _corte.Token;
        _ = Task.Run(() => Escuchar(c));
    }

    private Uri Url(string ruta, string esquema = "http") => new UriBuilder(esquema, Host, Puerto, "/api/v1" + ruta).Uri;

    private void Marcar(bool ok, string estado)
    {
        if (ok != Conectado || (!ok && Estado == "Conectando…")) _anotar(ok ? Nivel.Info : Nivel.Error, estado);
        (Conectado, Estado) = (ok, estado);
    }

    private async Task Escuchar(CancellationToken c)
    {
        while (!c.IsCancellationRequested)
        {
            try
            {
                using var ws = new ClientWebSocket();
                ws.Options.Proxy = null;
                using var plazo = CancellationTokenSource.CreateLinkedTokenSource(c);
                plazo.CancelAfter(4000);
                await ws.ConnectAsync(Url("", "ws"), plazo.Token);
                Marcar(true, "Arena conectado");
                if (_comp is null) _ = Actualizar(c);
                var datos = new MemoryStream();
                var trozo = new byte[1 << 16];
                while (true)
                {
                    datos.SetLength(0);
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await ws.ReceiveAsync(trozo, c);
                        if (r.MessageType == WebSocketMessageType.Close) throw new WebSocketException("Arena cerró la conexión");
                        datos.Write(trozo, 0, r.Count);
                    } while (!r.EndOfMessage);
                    try
                    {
                        using var doc = JsonDocument.Parse(datos.GetBuffer().AsMemory(0, (int)datos.Length));
                        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("layers", out _)
                            && !c.IsCancellationRequested)
                            Recibir(Interpretar(doc.RootElement));
                    }
                    catch (JsonException) { }
                }
            }
            catch (OperationCanceledException) when (c.IsCancellationRequested) { return; }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or HttpRequestException or IOException)
            {
                if (c.IsCancellationRequested) return;
                // Sin avisos en vivo todavía se puede trabajar: se lee una vez y se verifica al lanzar.
                if (await Actualizar(c)) Marcar(true, "Arena conectado, sin avisos en vivo");
                else if (!c.IsCancellationRequested) Marcar(false, $"Sin conexión con Arena en {Host}:{Puerto}");
            }
            try { await Task.Delay(Conectado ? 10000 : 2000, c); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Lee la composición completa. Solo al conectar, a pedido, o si algo cambió de lugar.</summary>
    public async Task<bool> Actualizar(CancellationToken c = default)
    {
        var pedido = DateTime.UtcNow;
        try
        {
            await _turno.WaitAsync(c);
            try
            {
                if (_comp is { } ya && ya.Leida > pedido) return true;     // alguien la leyó mientras esperábamos
                using var plazo = CancellationTokenSource.CreateLinkedTokenSource(c);
                plazo.CancelAfter(8000);
                using var r = await _http.GetAsync(Url("/composition"), HttpCompletionOption.ResponseHeadersRead, plazo.Token);
                if (!r.IsSuccessStatusCode) return false;
                await using var s = await r.Content.ReadAsStreamAsync(plazo.Token);
                using var doc = await JsonDocument.ParseAsync(s, default, plazo.Token);
                var leida = Interpretar(doc.RootElement);
                if (c.IsCancellationRequested) return false;
                Recibir(leida);
                return true;
            }
            finally { _turno.Release(); }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException) { return false; }
    }

    private static string Valor(JsonElement o, string nombre) =>
        !o.TryGetProperty(nombre, out var p) ? ""
        : p.ValueKind == JsonValueKind.Object ? (p.TryGetProperty("value", out var v) ? v.ToString() : "")
        : p.ToString();

    private static IEnumerable<JsonElement> Lista(JsonElement o, string nombre) =>
        o.TryGetProperty(nombre, out var p) && p.ValueKind == JsonValueKind.Array ? p.EnumerateArray() : [];

    private static long? IdDe(JsonElement o) => o.TryGetProperty("id", out var p) && p.TryGetInt64(out var v) ? v : null;
    private static bool EstaActivo(JsonElement o) => Valor(o, "connected").StartsWith("Connected", StringComparison.Ordinal);
    private static string RutaDe(string kind, long id) => $"/composition/{(kind == "clip" ? "clips" : "columns")}/by-id/{id}";

    public static Composicion Interpretar(JsonElement comp)
    {
        var salida = new List<Elemento>();
        void Poner(string kind, JsonElement o, string donde, string padre = "", long? capaId = null)
        {
            string nombre = Valor(o, "name");
            if (IdDe(o) is not { } id || nombre == "" || (kind == "clip" && Valor(o, "connected") == "Empty")) return;
            salida.Add(new(kind, id, nombre, padre, donde, EstaActivo(o), RutaDe(kind, id), capaId));
        }
        string Visible(JsonElement o, int i, string defecto) => (Valor(o, "name") is { Length: > 0 } n ? n : defecto).Replace("#", i.ToString());

        int capa = 0, col = 0, grupo = 0;
        foreach (var l in Lista(comp, "layers"))
        {
            string nombre = Visible(l, ++capa, "Layer #");
            int j = 0;
            foreach (var c in Lista(l, "clips")) Poner("clip", c, $"{nombre}, posición {++j}", "", IdDe(l));
        }
        foreach (var c in Lista(comp, "columns")) Poner("column", c, $"posición {++col}");
        foreach (var g in Lista(comp, "layergroups"))
        {
            string crudo = Valor(g, "name") is { Length: > 0 } n ? n : "Group #", visible = crudo.Replace("#", (++grupo).ToString());
            int j = 0;
            foreach (var c in Lista(g, "columns")) Poner("group", c, $"{visible}, posición {++j}", crudo);
            if (j == 0)       // versiones que no publican las columnas del grupo: solo por posición
                for (int i = 1; i <= col; i++)
                    salida.Add(new("group", null, $"Columna {i}", crudo, $"{visible}, posición {i}", false,
                        $"/composition/layergroups/{grupo}/columns/{i}"));
        }
        string? deck = null;
        foreach (var d in Lista(comp, "decks")) if (Valor(d, "selected") == "True") deck = Valor(d, "name");
        return new([.. salida], deck, DateTime.UtcNow);
    }

    /// <summary>
    /// Busca por nombre. Si hay varios iguales usa, en orden: el identificador, el que apareció nuevo
    /// (es el mismo, que se movió) y el único que haya en su capa. Si no hay certeza, no elige.
    /// </summary>
    public static (Elemento? E, string? Falla) Buscar(Composicion? comp, Destino d)
    {
        if (comp is null) return (null, "Arena sin conexión");
        var iguales = Array.FindAll(comp.Elementos, e => e.Kind == d.Kind && e.Name == d.Name && e.Parent == d.Parent);
        if (iguales.Length == 0) return (null, "no está en el deck activo");
        if (Array.Find(iguales, e => e.Id is not null && e.Id == d.Id) is { } exacto) return (exacto, null);
        if (d.Otros is { } otros)
        {
            var nuevos = Array.FindAll(iguales, e => e.Id is not { } id || !otros.Contains(id));
            if (nuevos.Length == 1) return (nuevos[0], null);
            if (nuevos.Length == 0) return (null, "ya no está; queda otro con el mismo nombre. Edita el cue y elígelo");
            iguales = nuevos;
        }
        if (iguales.Length == 1) return (iguales[0], null);
        if (d.Capa is not null && Array.FindAll(iguales, e => e.Capa == d.Capa) is { Length: 1 } enCapa) return (enCapa[0], null);
        return (null, $"hay {iguales.Length} con ese nombre. Edita el cue y elige cuál");
    }

    /// <summary>Actualiza lo que se sabe del elemento, para poder seguirlo si lo mueven.</summary>
    public static Destino Aprender(Composicion comp, Destino d)
    {
        if (Buscar(comp, d).E is not { Id: { } id } e) return d;
        var otros = comp.Elementos.Where(x => x.Kind == d.Kind && x.Name == d.Name && x.Parent == d.Parent && x.Id is not null && x.Id != id)
                                  .Select(x => x.Id!.Value).Order().ToArray();
        return d.Id == id && d.Capa == e.Capa && d.Otros is { } o && o.SequenceEqual(otros) ? d : d with { Id = id, Capa = e.Capa, Otros = otros };
    }

    private async Task<(int Codigo, string? Nombre, bool Activo)> Consultar(string ruta)
    {
        using var plazo = new CancellationTokenSource(1500);
        using var r = await _http.GetAsync(Url(ruta), plazo.Token);
        if (!r.IsSuccessStatusCode) return ((int)r.StatusCode, null, false);
        using var doc = JsonDocument.Parse(await r.Content.ReadAsByteArrayAsync(plazo.Token));
        return (200, Valor(doc.RootElement, "name"), EstaActivo(doc.RootElement));
    }

    /// <summary>Confirma con Arena que el elemento sigue siendo el que creemos, donde quiera que esté.</summary>
    public async Task<(Elemento? E, string? Falla)> Verificar(Destino d)
    {
        var (e, falla) = Buscar(_comp, d);
        if (e is null && d.Id is { } id) e = new(d.Kind, id, d.Name, d.Parent, "", false, RutaDe(d.Kind, id), d.Capa);
        if (e?.Id is not null)
        {
            var (codigo, nombre, activo) = await Consultar(e.Ruta);
            if (codigo == 200 && nombre == d.Name) return (e with { Activo = activo }, null);
        }
        if (!await Actualizar()) return (null, "Arena no respondió al buscarlo");
        return Buscar(_comp, d);
    }

    /// <summary>
    /// Lanza en orden. Al reconstruir, de cada capa, grupo y columna general solo se lanza lo último,
    /// para que Arena quede como debería estar sin repetir todo lo anterior.
    /// </summary>
    public async Task<List<Resultado>> Lanzar(IReadOnlyList<Destino> destinos, bool reconstruir = false)
    {
        // Primero se verifica todo en paralelo y luego se lanza seguido, para que salgan juntos.
        var listos = (await Task.WhenAll(destinos.Select(async d =>
        {
            try { var (e, falla) = await Verificar(d); return (D: d, E: e, Falla: falla); }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException)
            { return (D: d, E: null, Falla: "Arena no responde"); }
        }))).ToList();
        if (reconstruir)
        {
            var vistos = new HashSet<string>();
            for (int i = listos.Count - 1; i >= 0; i--)
            {
                var (d, e, _) = listos[i];
                string? lugar = d.Kind switch { "column" => "columna", "group" => "grupo " + d.Parent, _ => (e?.Capa ?? d.Capa) is { } c ? $"capa {c}" : null };
                if (lugar is not null && !vistos.Add(lugar)) listos.RemoveAt(i);
            }
        }
        var salida = new List<Resultado>();
        bool desplazado = false;      // una columna recién lanzada pudo cambiar lo que estaba activo
        foreach (var (d, e, falla) in listos)
        {
            string texto = falla ?? "";
            bool bien = false;
            if (e is { Activo: true, Kind: "clip" } && !desplazado) (bien, texto) = (true, "ya estaba activo");
            else if (e is not null)
            {
                try
                {
                    using var plazo = new CancellationTokenSource(2000);
                    // sin cuerpo = un clic completo (presionar y soltar)
                    using var r = await _http.PostAsync(Url(e.Ruta + "/connect"), null, plazo.Token);
                    (bien, texto) = r.IsSuccessStatusCode ? (true, "lanzado") : (false, $"Arena respondió {(int)r.StatusCode}");
                }
                catch (HttpRequestException) { texto = "Arena no responde"; }
                catch (OperationCanceledException) { texto = "sin confirmación de Arena"; }
                desplazado |= e.Kind != "clip";
            }
            salida.Add(new(d, bien, texto));
        }
        return salida;
    }

    public void Dispose() { _corte.Cancel(); _http.Dispose(); }
}
