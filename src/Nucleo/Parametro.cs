using System.Globalization;
using System.Text.Json;

namespace LanzadorSmpte.Nucleo;

/// <summary>Un control de Arena: un deslizador, un interruptor, una lista, un color o un texto.</summary>
public sealed record Parametro
{
    public required long Id { get; init; }
    /// <summary>Lugar del control dentro de su elemento. No cambia aunque cambie el identificador.</summary>
    public required string Ruta { get; init; }
    public required string Grupo { get; init; }
    public required string Nombre { get; init; }
    /// <summary>rango, si, lista, texto o color.</summary>
    public required string Tipo { get; init; }
    public double? Numero { get; init; }
    public string? Texto { get; init; }
    public double Min { get; init; } = double.MinValue;
    public double Max { get; init; } = double.MaxValue;
    public double Factor { get; init; } = 1;
    public string Unidad { get; init; } = "";
    public string[] Opciones { get; init; } = [];

    private static readonly HashSet<string> Omitir =
        ["name", "colorid", "selected", "connected", "thumbnail", "position", "fileinfo", "description", "clips", "layers", "columns", "layergroups", "decks", "id"];

    private static readonly Dictionary<string, string> Nombres = new()
    {
        ["opacity"] = "Opacidad", ["bypassed"] = "Bypass", ["solo"] = "Solo", ["master"] = "Master", ["speed"] = "Velocidad", ["volume"] = "Volumen",
        ["pan"] = "Paneo", ["width"] = "Ancho", ["height"] = "Alto", ["duration"] = "Duración", ["blend_mode"] = "Modo de mezcla", ["Blend Mode"] = "Modo de mezcla",
        ["tempo"] = "Tempo", ["crossfadergroup"] = "Grupo de crossfader", ["ignorecolumntrigger"] = "Ignorar columnas", ["maskmode"] = "Modo de máscara",
        ["resize"] = "Ajuste de tamaño", ["autosize"] = "Ajuste de tamaño", ["r"] = "Rojo", ["g"] = "Verde", ["b"] = "Azul", ["a"] = "Alfa", ["phase"] = "Fase",
        ["transporttype"] = "Tipo de transporte", ["triggerstyle"] = "Modo de disparo", ["target"] = "Destino", ["beatsnap"] = "Beat snap", ["playdirection"] = "Dirección",
        ["playmode"] = "Modo de reproducción", ["playmodeaway"] = "Al salir", ["faderstart"] = "Fader start"
    };

    public static List<Parametro> Leer(JsonElement elemento)
    {
        var salida = new List<Parametro>();
        Recorrer(elemento, "", "General", "", salida);
        return salida;
    }

    private static string Grupo_(string raiz, string actual, string clave) => (raiz, clave) switch
    {
        ("", "video") => "Imagen", ("", "audio") => "Audio", ("", "transport") => "Reproducción", ("", "dashboard") => "Dashboard",
        ("", "transition") => "Transición", ("", "tempo_controller") => "Tempo", ("", "autopilot") => "Autopilot", ("", "crossfader") => "Crossfader",
        ("video", "sourceparams") => "Fuente", _ => actual
    };

    private static void Recorrer(JsonElement o, string ruta, string grupo, string prefijo, List<Parametro> salida)
    {
        foreach (var p in o.EnumerateObject())
        {
            if (Omitir.Contains(p.Name)) continue;
            string aqui = ruta == "" ? p.Name : $"{ruta}/{p.Name}";
            if (p.Name == "effects" && p.Value.ValueKind == JsonValueKind.Array)
            {
                var veces = new Dictionary<string, int>();
                foreach (var fx in p.Value.EnumerateArray())
                {
                    string T(string n) => fx.TryGetProperty(n, out var v) ? v.ValueKind == JsonValueKind.Object ? (v.TryGetProperty("value", out var w) ? w.ToString() : "") : v.ToString() : "";
                    string clave = T("name"), visto = T("display_name") is { Length: > 0 } d ? d : clave;
                    int n = veces[clave] = veces.GetValueOrDefault(clave) + 1;
                    string g = (ruta == "audio" ? "Audio FX: " : visto == "Transform" ? "" : "FX: ") + visto + (n > 1 ? $" ({n})" : "");
                    foreach (var q in fx.EnumerateObject())
                    {
                        if (q.Name is "name" or "display_name" or "id") continue;
                        string r = $"{aqui}[{clave}#{n}]/{q.Name}";
                        if (Uno(q.Value, r, g, q.Name) is { } solo) salida.Add(solo);
                        else if (q.Value.ValueKind == JsonValueKind.Object) Recorrer(q.Value, r, g, q.Name == "mixer" ? "Mezcla: " : "", salida);
                    }
                }
                continue;
            }
            if (p.Value.ValueKind != JsonValueKind.Object) continue;
            string gr = Grupo_(ruta, grupo, p.Name);
            if (p.Value.TryGetProperty("valuetype", out _))
            {
                if (Uno(p.Value, aqui, gr, p.Name) is { } x) salida.Add(x with { Nombre = prefijo + x.Nombre });
            }
            else Recorrer(p.Value, aqui, gr, prefijo, salida);
        }
    }

    private static Parametro? Uno(JsonElement v, string ruta, string grupo, string nombre)
    {
        if (v.ValueKind != JsonValueKind.Object || !v.TryGetProperty("valuetype", out var tipo) || !v.TryGetProperty("id", out var id) || !id.TryGetInt64(out long n)) return null;
        string? t = tipo.GetString() switch
        {
            "ParamRange" or "ParamNumber" => "rango", "ParamBoolean" => "si", "ParamChoice" => "lista", "ParamColor" => "color", "ParamString" or "ParamText" => "texto", _ => null
        };
        if (t is null) return null;
        double D(JsonElement o, string k, double si) => o.TryGetProperty(k, out var x) && x.ValueKind == JsonValueKind.Number ? x.GetDouble() : si;
        bool hayVista = v.TryGetProperty("view", out var vista) && vista.ValueKind == JsonValueKind.Object;
        double factor = hayVista ? D(vista, "multiplier", 1) : 1;
        return new Parametro
        {
            Id = n, Ruta = ruta, Grupo = grupo, Nombre = Nombres.GetValueOrDefault(nombre, nombre), Tipo = t,
            Min = D(v, "min", double.MinValue), Max = D(v, "max", double.MaxValue), Factor = factor == 0 ? 1 : factor,
            Unidad = hayVista && vista.TryGetProperty("suffix", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()!.Trim() : "",
            Opciones = v.TryGetProperty("options", out var op) && op.ValueKind == JsonValueKind.Array ? [.. op.EnumerateArray().Select(x => x.ToString())] : []
        }.ConValorDe(v);
    }

    public Parametro ConValorDe(JsonElement o)
    {
        if (!o.TryGetProperty("value", out var v)) return this;
        return v.ValueKind switch
        {
            JsonValueKind.Number => this with { Numero = v.GetDouble() },
            JsonValueKind.True => this with { Numero = 1 },
            JsonValueKind.False => this with { Numero = 0 },
            JsonValueKind.String => this with { Texto = v.GetString() },
            _ => this
        };
    }

    public string Mostrar(double? numero, string? texto) => Tipo switch
    {
        "rango" => (numero * Factor)?.ToString("0.##", CultureInfo.CurrentCulture) + (Unidad == "" ? "" : " " + Unidad),
        "si" => numero > 0.5 ? "Sí" : "No",
        _ => texto ?? ""
    };

    /// <summary>Entiende lo que escribe la persona, en las unidades que muestra Arena.</summary>
    public (double? Numero, string? Texto) Entender(string escrito)
    {
        escrito = escrito.Trim();
        if (Tipo == "rango")
        {
            string limpio = (Unidad != "" && escrito.EndsWith(Unidad, StringComparison.OrdinalIgnoreCase) ? escrito[..^Unidad.Length] : escrito).Trim().Replace(',', '.');
            if (!double.TryParse(limpio, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) || !double.IsFinite(x)) throw new FormatException($"{Nombre}: escribe un número.");
            x /= Factor;
            double holgura = 1e-9 * Math.Max(1, Math.Abs(x));
            if (x < Min - holgura || x > Max + holgura) throw new FormatException($"{Nombre}: debe estar entre {Mostrar(Min, null)} y {Mostrar(Max, null)}.");
            return (Math.Clamp(x, Min, Max), null);
        }
        if (Tipo == "color" && (!escrito.StartsWith('#') || escrito.Length is not (4 or 5 or 7 or 9) || !escrito.Skip(1).All(Uri.IsHexDigit)))
            throw new FormatException("Escribe el color así: #FF8800");
        return (null, escrito);
    }

    public byte[] Cuerpo(double? numero, string? texto) => Tipo switch
    {
        "rango" => JsonSerializer.SerializeToUtf8Bytes(new { value = numero }),
        "si" => JsonSerializer.SerializeToUtf8Bytes(new { value = numero > 0.5 }),
        _ => JsonSerializer.SerializeToUtf8Bytes(new { value = texto })
    };

    public bool Tiene(double? numero, string? texto) => Tipo switch
    {
        "rango" => Numero is { } a && numero is { } b && Math.Abs(a - b) <= Math.Max(1e-3 * Math.Max(1, Math.Abs(b)), 1e-3),
        "si" => Numero > 0.5 == numero > 0.5,
        "color" => true,       // Arena puede devolverlo escrito de otra forma
        _ => Texto == texto
    };
}
