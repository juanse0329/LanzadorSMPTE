using System.Net;
using System.Net.WebSockets;
using System.Text.Json;

namespace LanzadorSmpte.Nucleo;

public sealed record Elemento(string Kind, long? Id, string Name, string Parent, string Donde, bool Activo, string Ruta, long? Capa = null)
{
    public string Visible { get; init; } = Name;
    /// <summary>Cómo responde el video al clic: "Piano", "Normal"… Otro valor significa que usa el de la composición.</summary>
    public string Disparo { get; init; } = "";
}
public sealed record Composicion(Elemento[] Elementos, string? Deck, DateTime Leida)
{
    /// <summary>Modo de disparo general, el de los videos que no tienen uno propio.</summary>
    public (long? Id, string Valor) Disparo { get; init; }
    /// <summary>Controles de capas, grupos y composición, por tipo e identificador. Los de cada video se piden aparte.</summary>
    public Dictionary<(string Kind, long? Id), List<Parametro>> Controles { get; init; } = [];
}
public sealed record Resultado(Destino Destino, bool Bien, string Texto)
{
    /// <summary>Quedó presionado: hay que soltarlo.</summary>
    public bool Piano { get; init; }
    /// <summary>Arena no alcanzó a confirmar: pudo haber quedado activo.</summary>
    public bool Dudoso { get; init; }
}

/// <summary>
/// Conexión con Resolume Arena 7.8 o superior. Arena avisa los cambios por WebSocket; la composición
/// completa no se consulta periódicamente. Antes de lanzar se verifica solo el elemento que toca.
/// </summary>
public sealed class Arena : IDisposable
{
    public const string SinRespuesta = "Arena no respondió al buscarlo";
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(2) })
        { Timeout = Timeout.InfiniteTimeSpan };
    private readonly SemaphoreSlim _turno = new(1, 1);
    private readonly Action<Nivel, string> _anotar;
    private CancellationTokenSource _corte = new();
    private volatile Composicion? _comp;
    private volatile ClientWebSocket? _ws;
    private readonly SemaphoreSlim _envio = new(1, 1);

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
                _ws = ws;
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
    private static string RutaDe(string kind, long id) => $"/composition/{kind switch
        { "clip" => "clips", "layer" => "layers", "layergroup" => "layergroups", "deck" => "decks", _ => "columns" }}/by-id/{id}";

    public static Composicion Interpretar(JsonElement comp)
    {
        var salida = new List<Elemento>();
        var controles = new Dictionary<(string, long?), List<Parametro>>();
        void Poner(string kind, JsonElement o, string donde, string padre = "", long? capaId = null)
        {
            string nombre = Valor(o, "name");
            if (IdDe(o) is not { } id || nombre == "" || (kind == "clip" && Valor(o, "connected") == "Empty")) return;
            salida.Add(new(kind, id, nombre, padre, donde, EstaActivo(o), RutaDe(kind, id), capaId) { Disparo = Valor(o, "triggerstyle") });
        }
        void PonerFijo(string kind, JsonElement o, string crudo, string visible, string donde)
        {
            long? id = IdDe(o);
            if (id is null && kind != "composition") return;
            salida.Add(new(kind, id, crudo, "", donde, false, id is { } i ? RutaDe(kind, i) : "/composition") { Visible = visible });
            if (kind != "deck") controles[(kind, id)] = Parametro.Leer(o);
        }
        PonerFijo("composition", comp, "Composición", "Composición", Valor(comp, "name"));
        string Visible(JsonElement o, int i, string defecto) => (Valor(o, "name") is { Length: > 0 } n ? n : defecto).Replace("#", i.ToString());

        int capa = 0, col = 0, grupo = 0;
        foreach (var l in Lista(comp, "layers"))
        {
            string nombre = Visible(l, ++capa, "Layer #");
            PonerFijo("layer", l, Valor(l, "name") is { Length: > 0 } cn ? cn : "Layer #", nombre, $"capa {capa}");
            int j = 0;
            foreach (var c in Lista(l, "clips")) Poner("clip", c, $"{nombre}, posición {++j}", "", IdDe(l));
        }
        foreach (var c in Lista(comp, "columns")) Poner("column", c, $"posición {++col}");
        foreach (var g in Lista(comp, "layergroups"))
        {
            string crudo = Valor(g, "name") is { Length: > 0 } n ? n : "Group #", visible = crudo.Replace("#", (++grupo).ToString());
            PonerFijo("layergroup", g, crudo, visible, $"grupo {grupo}");
            int j = 0;
            foreach (var c in Lista(g, "columns")) Poner("group", c, $"{visible}, posición {++j}", crudo);
            if (j == 0)       // versiones que no publican las columnas del grupo: solo por posición
                for (int i = 1; i <= col; i++)
                    salida.Add(new("group", null, $"Columna {i}", crudo, $"{visible}, posición {i}", false,
                        $"/composition/layergroups/{grupo}/columns/{i}"));
        }
        string? deck = null;
        int nd = 0;
        foreach (var d in Lista(comp, "decks"))
        {
            string crudo = Valor(d, "name") is { Length: > 0 } dn ? dn : "Deck #", visible = crudo.Replace("#", (++nd).ToString());
            bool activo = Valor(d, "selected") == "True";
            PonerFijo("deck", d, crudo, visible, activo ? "activo" : $"deck {nd}");
            if (activo) deck = visible;
        }
        // a los nombres por defecto ("Column #") se les pone su número, como los muestra Arena
        for (int i = 0; i < salida.Count; i++)
            if (salida[i].Kind is "column" or "group" && salida[i].Name.Contains('#') && salida[i].Donde.LastIndexOf(' ') is var k)
                salida[i] = salida[i] with { Visible = salida[i].Name.Replace("#", salida[i].Donde[(k + 1)..]) };
        string general = comp.TryGetProperty("cliptriggerstyle", out _) ? "cliptriggerstyle" : "triggerstyle";
        long? idGeneral = comp.TryGetProperty(general, out var g0) && g0.ValueKind == JsonValueKind.Object ? IdDe(g0) : null;
        return new([.. salida], deck, DateTime.UtcNow) { Controles = controles, Disparo = (idGeneral, Valor(comp, general)) };
    }

    /// <summary>
    /// Busca por nombre. Si hay varios iguales usa, en orden: el identificador, el que apareció nuevo
    /// (es el mismo, que se movió) y el único que haya en su capa. Si no hay certeza, no elige.
    /// </summary>
    public static (Elemento? E, string? Falla) Buscar(Composicion? comp, Destino d)
    {
        if (d.Kind == "app") return (new("app", null, d.Name, "", "", false, ""), null);
        if (comp is null) return (null, "Arena sin conexión");
        var iguales = Array.FindAll(comp.Elementos, e => e.Kind == d.Kind && e.Name == d.Name && e.Parent == d.Parent);
        if (iguales.Length == 0) return (null, d.Kind is "clip" or "column" or "group" ? "no está en el deck activo" : "ya no existe en Arena");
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
        if (d.Kind is "app" or "composition" || Buscar(comp, d).E is not { Id: { } id } e) return d;
        var otros = comp.Elementos.Where(x => x.Kind == d.Kind && x.Name == d.Name && x.Parent == d.Parent && x.Id is not null && x.Id != id)
                                  .Select(x => x.Id!.Value).Order().ToArray();
        return d.Id == id && d.Capa == e.Capa && d.Otros is { } o && o.SequenceEqual(otros) ? d : d with { Id = id, Capa = e.Capa, Otros = otros };
    }

    private async Task<(int Codigo, string? Nombre, bool Activo, string Disparo)> Consultar(string ruta)
    {
        using var plazo = new CancellationTokenSource(1500);
        using var r = await _http.GetAsync(Url(ruta), plazo.Token);
        if (!r.IsSuccessStatusCode) return ((int)r.StatusCode, null, false, "");
        using var doc = JsonDocument.Parse(await r.Content.ReadAsByteArrayAsync(plazo.Token));
        return (200, Valor(doc.RootElement, "name"), EstaActivo(doc.RootElement), Valor(doc.RootElement, "triggerstyle"));
    }

    /// <summary>Confirma con Arena que el elemento sigue siendo el que creemos, donde quiera que esté.</summary>
    public async Task<(Elemento? E, string? Falla)> Verificar(Destino d)
    {
        var (e, falla) = Buscar(_comp, d);
        if (e is null && d.Id is { } id) e = new(d.Kind, id, d.Name, d.Parent, "", false, RutaDe(d.Kind, id), d.Capa);
        if (e is not null && d.Kind is not ("clip" or "column" or "group")) return (e, null);     // estos vienen en los avisos de Arena
        if (e?.Id is not null)
        {
            var (codigo, nombre, activo, disparo) = await Consultar(e.Ruta);
            if (codigo == 200 && nombre == d.Name) return (e with { Activo = activo, Disparo = disparo }, null);
        }
        if (!await Actualizar()) return (null, SinRespuesta);
        return Buscar(_comp, d);
    }

    /// <summary>Qué parte de Arena cambia una acción. Dos acciones con el mismo lugar se pisan: vale la última.</summary>
    public static string? Lugar(Composicion? comp, Destino d) => d.Accion switch
    {
        "poner" => $"control {d.Kind}|{d.Parent}|{d.Name}|{d.Id}|{d.Ruta}",
        "limpiar" => d.Kind == "layer" ? $"capa {d.Id}" : $"grupo {d.Name}",
        "apagar" => "columna",
        "cambiar" => "deck",
        "seleccionar" => "selección",
        "lanzar" => d.Kind switch
        {
            "column" => "columna", "group" => $"grupo {d.Parent}",
            _ => (Buscar(comp, d).E?.Capa ?? d.Capa) is { } c ? $"capa {c}" : null
        },
        _ => null
    };

    /// <summary>Una orden sin valor: limpiar, seleccionar, cambiar de deck o apagar todo.</summary>
    public async Task<string?> Ordenar(string ruta)
    {
        using var plazo = new CancellationTokenSource(2000);
        using var r = await _http.PostAsync(Url(ruta), null, plazo.Token);
        return r.IsSuccessStatusCode ? null : $"Arena respondió {(int)r.StatusCode}";
    }

    /// <summary>Controles de un elemento, con su valor actual si es un video.</summary>
    public async Task<List<Parametro>?> Controles(Elemento e)
    {
        if (e.Kind != "clip") return _comp?.Controles.GetValueOrDefault((e.Kind, e.Id));
        using var plazo = new CancellationTokenSource(2000);
        using var r = await _http.GetAsync(Url(e.Ruta), plazo.Token);
        if (!r.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await r.Content.ReadAsByteArrayAsync(plazo.Token));
        return Parametro.Leer(doc.RootElement);
    }

    /// <summary>Lee el valor actual de un control. Nulo si Arena ya no lo conoce.</summary>
    public async Task<Parametro?> LeerControl(Parametro p)
    {
        using var plazo = new CancellationTokenSource(2000);
        using var r = await _http.GetAsync(Url($"/parameter/by-id/{p.Id}"), plazo.Token);
        if (!r.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await r.Content.ReadAsByteArrayAsync(plazo.Token));
        return p.ConValorDe(doc.RootElement);
    }

    public async Task<string?> Escribir(Parametro p, double? numero, string? texto)
    {
        using var plazo = new CancellationTokenSource(2000);
        using var cuerpo = new ByteArrayContent(p.Cuerpo(numero, texto));
        cuerpo.Headers.ContentType = new("application/json");
        using var r = await _http.PutAsync(Url($"/parameter/by-id/{p.Id}"), cuerpo, plazo.Token);
        return r.IsSuccessStatusCode ? null : $"Arena respondió {(int)r.StatusCode}";
    }

    /// <summary>Envío rápido para transiciones. No confirma: el valor final se escribe y se comprueba aparte.</summary>
    public async Task Deslizar(Parametro p, double numero)
    {
        if (_ws is not { State: WebSocketState.Open } ws) { await Escribir(p, numero, null); return; }
        var datos = JsonSerializer.SerializeToUtf8Bytes(new { action = "set", parameter = $"/parameter/by-id/{p.Id}", value = numero });
        await _envio.WaitAsync();
        try { await ws.SendAsync(datos, WebSocketMessageType.Text, true, CancellationToken.None); }
        finally { _envio.Release(); }
    }

    /// <summary>Un video en modo piano solo suena mientras está presionado. Si no tiene modo propio, manda el de la composición.</summary>
    private async Task<bool> EsPiano(Elemento e)
    {
        static bool Piano(string s) => s.Contains("Piano", StringComparison.OrdinalIgnoreCase);
        if (e.Kind != "clip") return false;
        if (Piano(e.Disparo)) return true;
        if (e.Disparo is "Normal" or "Toggle" || _comp?.Disparo is not { } general) return false;
        if (general.Id is not { } id) return Piano(general.Valor);
        try      // Arena no avisa cuando cambia: se lee el actual
        {
            using var plazo = new CancellationTokenSource(1500);
            using var r = await _http.GetAsync(Url($"/parameter/by-id/{id}"), plazo.Token);
            if (!r.IsSuccessStatusCode) return Piano(general.Valor);
            using var doc = JsonDocument.Parse(await r.Content.ReadAsByteArrayAsync(plazo.Token));
            return Piano(Valor(doc.RootElement, "value"));
        }
        catch (Exception x) when (x is HttpRequestException or OperationCanceledException or JsonException or IOException) { return Piano(general.Valor); }
    }

    /// <summary>Presiona o suelta un video, como el dedo en una tecla. Sin valor es un clic completo.</summary>
    private Task<HttpResponseMessage> Tocar(string ruta, bool? presionar, CancellationToken c) =>
        _http.PostAsync(Url(ruta + "/connect"), presionar is { } si ? new StringContent(si ? "true" : "false", System.Text.Encoding.UTF8, "application/json") : null, c);

    // Para Arena, un video en piano sigue presionado hasta que lo suelten, aunque otro ya ocupe su capa. Y uno presionado no responde.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, Elemento> _presionados = [];
    /// <summary>Los que se sabe que quedaron sueltos. De los demás no hay certeza: pudieron quedar presionados antes.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _sueltos = [];


    /// <summary>Presiona un video en piano y devuelve la respuesta. Si pudo haber quedado presionado, primero lo suelta.</summary>
    private async Task<HttpResponseMessage> Presionar(Elemento e, CancellationToken c)
    {
        if (!e.Activo && !_sueltos.ContainsKey(e.Ruta)) (await Tocar(e.Ruta, false, c)).Dispose();
        _sueltos.TryRemove(e.Ruta, out _);
        if (e.Capa is { } capa) _presionados[capa] = e;
        return await Tocar(e.Ruta, true, c);
    }

    /// <summary>Suelta el que estaba presionado en esa capa, porque otro lo va a reemplazar. Se hace antes: al soltar uno en piano, Arena vacía la capa.</summary>
    private async Task SoltarAnterior(Elemento nuevo, CancellationToken c)
    {
        if (nuevo.Capa is not { } capa || !_presionados.TryGetValue(capa, out var viejo) || viejo.Ruta == nuevo.Ruta) return;
        _presionados.TryRemove(capa, out _);
        try
        {
            // si ya no está activo, lo reemplazaron desde Arena: no se toca lo que haya ahora. Se soltará antes de volver a usarlo
            if (!(await Consultar(viejo.Ruta)).Activo) return;
            using var r = await Tocar(viejo.Ruta, false, c);
            if (r.IsSuccessStatusCode) _sueltos[viejo.Ruta] = true;
        }
        catch (Exception x) when (x is HttpRequestException or JsonException or IOException) { }
    }

    /// <summary>Lo suelta y lo vuelve a presionar, con una pausa para que Arena lo note.</summary>
    public async Task Insistir(Elemento e)
    {
        using var plazo = new CancellationTokenSource(2000);
        (await Tocar(e.Ruta, false, plazo.Token)).Dispose();
        await Task.Delay(50, plazo.Token);
        (await Presionar(e with { Activo = true }, plazo.Token)).Dispose();
    }

    public async Task<string?> Soltar(Elemento e)
    {
        using var plazo = new CancellationTokenSource(2000);
        using var r = await Tocar(e.Ruta, false, plazo.Token);
        if (r.IsSuccessStatusCode)
        {
            _sueltos[e.Ruta] = true;
            if (e.Capa is { } capa && _presionados.TryGetValue(capa, out var p) && p.Ruta == e.Ruta) _presionados.TryRemove(capa, out _);
        }
        return r.IsSuccessStatusCode ? null : $"Arena respondió {(int)r.StatusCode}";
    }

    /// <summary>Dice si ese mismo video sigue activo.</summary>
    public async Task<bool> SigueActivo(Elemento e) => (await Consultar(e.Ruta)).Activo;

    /// <summary>Lanza en orden videos y columnas. Los de modo piano que tienen un final quedan presionados.</summary>
    public async Task<List<Resultado>> Lanzar(IReadOnlyList<Destino> destinos)
    {
        // Primero se verifica todo en paralelo y luego se lanza seguido, para que salgan juntos.
        var listos = (await Task.WhenAll(destinos.Select(async d =>
        {
            try { var (e, falla) = await Verificar(d); return (D: d, E: e, Falla: falla, Piano: d.Termina && e is not null && await EsPiano(e)); }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException)
            { return (D: d, E: null, Falla: "Arena no responde", Piano: false); }
        }))).ToList();
        var salida = new List<Resultado>();
        bool desplazado = false;      // una columna recién lanzada pudo cambiar lo que estaba activo
        foreach (var (d, e, falla, piano) in listos)
        {
            string texto = falla ?? "";
            bool bien = false, dudoso = false;
            if (e is { Activo: true, Kind: "clip" } && !desplazado && !piano) (bien, texto) = (true, "ya estaba activo");
            else if (e is not null)
            {
                try
                {
                    using var plazo = new CancellationTokenSource(2000);
                    if (e.Kind == "clip") await SoltarAnterior(e, plazo.Token);
                    using var r = piano ? await Presionar(e, plazo.Token) : await Tocar(e.Ruta, null, plazo.Token);
                    (bien, texto) = r.IsSuccessStatusCode ? (true, piano ? "presionado" : "lanzado") : (false, $"Arena respondió {(int)r.StatusCode}");
                }
                catch (HttpRequestException) { texto = "Arena no responde"; }
                catch (OperationCanceledException) { (texto, dudoso) = ("sin confirmación de Arena", true); }
                desplazado |= e.Kind != "clip";
            }
            salida.Add(new(d, bien, texto) { Piano = piano, Dudoso = dudoso });
        }
        return salida;
    }

    public void Dispose() { _corte.Cancel(); _http.Dispose(); }
}
