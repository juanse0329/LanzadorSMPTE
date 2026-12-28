using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LanzadorSmpte.Nucleo;

// Lo que se le cuenta a las tablets y lo que ellas pueden pedir.
public sealed partial class Servidor
{
    private sealed record Seccion(string Tipo, long Version, byte[] Datos);
    private volatile Dictionary<string, Seccion> _secciones = [];
    private volatile byte[]? _reloj;
    private long _ultimaVersion;      // nunca se repite, aunque el servidor se apague y se encienda
    private static double Ahora() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
    private Seccion[] Secciones() => [.. _secciones.Values];

    // ---------- contar ----------
    /// <summary>Prepara una sola vez lo que se manda a todas. Sin tablets no trabaja.</summary>
    private async Task Publicar(CancellationToken c)
    {
        long proxima = 0;
        object? claveShow = null, claveArena = null, claveFallas = null;
        void Poner(string tipo, object datos)
        {
            byte[] b = Renglon(datos);
            if (_secciones.TryGetValue(tipo, out var ya) && ya.Datos.AsSpan().SequenceEqual(b)) return;
            _secciones = new(_secciones) { [tipo] = new(tipo, Interlocked.Increment(ref _ultimaVersion), b) };
        }
        try
        {
            while (true)
            {
                await Task.Delay(50, c);
                bool hay; lock (_llave) hay = _clientes.Exists(x => x.Dentro);
                if (!hay) { (_reloj, claveShow, claveArena, claveFallas) = (null, null, null, null); if (_secciones.Count > 0) _secciones = []; continue; }
                try
                {
                    var e = _c.Monitor.Estado();
                    var show = _c.Show;
                    var k = (show, _c.SinGuardar);
                    if (!k.Equals(claveShow))
                    {
                        claveShow = k;
                        Poner("show", new
                        {
                            tipo = "show", arenaHost = show.ArenaHost, arenaPuerto = show.ArenaPuerto, entrada = show.Entrada, salida = show.Salida, estableMs = show.EstableMs,
                            maximoMinutos = show.MaximoMinutos, canciones = show.Canciones, escenas = show.Escenas, escenaActual = show.EscenaActual, sinGuardar = k.SinGuardar
                        });
                    }
                    if (_c.UltimoLanzamiento is { } u) Poner("ultimo", new { tipo = "ultimo", nombre = u.Nombre, bien = u.Bien, hora = $"{u.Hora:HH:mm:ss}" });
                    var sim = _c.Simulador;
                    Poner("tarjetas", new
                    {
                        tipo = "tarjetas", entradas = _t.Entradas, salidas = _t.Salidas, estadoEntrada = _t.EstadoEntrada, estadoSalida = _t.EstadoSalida, huecos = _t.Huecos,
                        simulador = new { encendido = sim.Encendido, db = (int)Math.Round(sim.Db), silencio = sim.Silencio }
                    });
                    // Arena avisa muchas veces por segundo y su lista es grande: se mira con calma
                    if (Environment.TickCount64 >= proxima)
                    {
                        proxima = Environment.TickCount64 + 500;
                        var comp = _c.Arena.Actual;
                        var a = (comp, _c.Arena.Conectado, _c.Arena.Estado);
                        if (!a.Equals(claveArena))
                        {
                            claveArena = a;
                            Poner("arena", new
                            {
                                tipo = "arena", conectado = a.Conectado, estado = a.Estado, deck = comp?.Deck ?? "",
                                elementos = (comp?.Elementos ?? []).Select(x => new { kind = x.Kind, id = x.Id, name = x.Name, visible = x.Visible, donde = x.Donde, parent = x.Parent, capa = x.Capa })
                            });
                        }
                        var f = (show.Canciones, comp, e.Fps, show.MaximoMinutos);
                        if (!f.Equals(claveFallas))
                        {
                            claveFallas = f;
                            var fines = _c.Monitor.Con(m => show.Canciones.Select(x => (x.Id, Fin: m.FinDe(x.Id))).Where(x => x.Fin is not null).ToArray());
                            Poner("revision", new
                            {
                                tipo = "revision", fines = fines.DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => (int)Math.Round(x.Fin!.Value)),
                                fallas = comp is null ? [] : show.Canciones.SelectMany(x => x.Cues).DistinctBy(q => q.Id).Select(q => (q.Id, F: q.Targets.Select(d => Arena.Buscar(comp, d).Falla).ToArray()))
                                    .Where(x => x.F.Any(y => y is not null)).ToDictionary(x => x.Id, x => x.F)
                            });
                        }
                    }
                    _reloj = Renglon(new
                    {
                        tipo = "reloj", ms = Math.Round(Ahora()), hora = e.Reloj?.ToString(), sinSenal = e.SinSenal, fps = e.Fps, automatico = e.Automatico, cancion = e.EnPausa ? null : e.Actual,
                        cue = e.EnPausa ? null : e.CueActual, vuelta = e.Vuelta, cueBloqueado = e.CueBloqueado, cueHace = Math.Round(e.CueHace, 2), enPausa = e.EnPausa,
                        siguiente = e.Siguiente is { } n ? new { nombre = n.Nombre, id = n.Id, falta = Math.Round(n.Falta, 2) } : null,
                        nivel = Math.Round(e.Nivel, 3), perdidas = e.Perdidas, saltos = e.Saltos, midiendo = (long)e.Midiendo.TotalSeconds, tardes = e.Tardes, mayorTardanza = Math.Round(e.MayorTardanza)
                    });
                }
                catch (Exception x) when (x is not OperationCanceledException)
                {
                    _c.Anotar(Nivel.Error, $"El servidor no pudo contar el estado: {x.Message}");
                    await Task.Delay(2000, c);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    // ---------- pedir ----------
    private sealed record Confirmacion(string Pregunta, string Detalle);

    private async Task Ordenar(string tipo, JsonElement m, Cliente x, CancellationToken c)
    {
        long n = m.TryGetProperty("n", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long k) ? k : 0;
        async Task Responder(Func<Task<object?>> f)
        {
            object r;
            try
            {
                r = await f() switch
                {
                    Confirmacion q => new { tipo = "respuesta", n, confirmar = q },
                    var dato => new { tipo = "respuesta", n, hecho = true, dato }
                };
            }
            catch (FormatException e) { r = new { tipo = "respuesta", n, no = e.Message }; }
            catch (JsonException) { r = new { tipo = "respuesta", n, no = "El computador no entendió la orden. Actualiza la app." }; }
            catch (TimeoutException) { r = new { tipo = "respuesta", n, no = "El computador está ocupado y no se hizo. Inténtalo otra vez." }; }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _c.Anotar(Nivel.Error, $"No se pudo hacer «{tipo}», pedido por «{x.Nombre}»: {e.Message}");
                r = new { tipo = "respuesta", n, no = "No se pudo hacer. El registro del computador dice por qué." };
            }
            await x.Mandar(r, c);
        }
        // lo que espera a Arena va aparte: bloquear nunca hace fila detrás de una consulta
        if (tipo is "controles" or "leerArena" or "devolverControles")
            _ = Task.Run(async () => { try { await Responder(() => Consultar(tipo, m)); } catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or System.Net.Sockets.SocketException) { } }, CancellationToken.None);
        else await Responder(() => Task.FromResult(Hacer(tipo, m, x)));
    }

    private async Task<object?> Consultar(string tipo, JsonElement m)
    {
        if (tipo == "devolverControles") { await _c.DevolverControles().WaitAsync(TimeSpan.FromSeconds(10)); return null; }
        if (tipo == "leerArena") return await _c.Arena.Actualizar() ? null : throw new FormatException("Arena no respondió al leer la composición.");
        string kind = Texto(m, "kind"), name = Texto(m, "name"), parent = m.TryGetProperty("parent", out _) ? Texto(m, "parent") : "";
        long? id = m.TryGetProperty("id", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long k) ? k : null;
        var (e, falla) = Arena.Buscar(_c.Arena.Actual, new Destino { Kind = kind, Name = name, Parent = parent, Id = id });
        if (e is null) throw new FormatException($"{name}: {falla}.");
        var lista = await _c.Arena.Controles(e) ?? throw new FormatException("Arena no respondió. Inténtalo otra vez.");
        return lista.Select(p => new
        {
            ruta = p.Ruta, grupo = p.Grupo, nombre = p.Nombre, tipo = p.Tipo, numero = p.Numero, texto = p.Texto, factor = p.Factor, unidad = p.Unidad, opciones = p.Opciones,
            min = p.Min == double.MinValue ? (double?)null : p.Min, max = p.Max == double.MaxValue ? (double?)null : p.Max
        }).ToArray();
    }

    private static T Dato<T>(JsonElement m, string n) where T : class =>
        m.TryGetProperty(n, out var v) && v.ValueKind != JsonValueKind.Null ? v.Deserialize<T>(Forma)! : throw new JsonException(n);
    private static T? Quiza<T>(JsonElement m, string n) where T : class => m.TryGetProperty(n, out var v) && v.ValueKind != JsonValueKind.Null ? v.Deserialize<T>(Forma) : null;
    private static string Texto(JsonElement m, string n) => Dato<string>(m, n);
    private static int Entero(JsonElement m, string n, string que, int min, int max) =>
        m.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.TryGetInt32(out int x) && x >= min && x <= max ? x : throw new FormatException($"{que}: escribe un número entre {min} y {max}.") : throw new JsonException(n);
    private static bool Si(JsonElement m, string n) => m.TryGetProperty(n, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw new JsonException(n);
    private static bool Confirmado(JsonElement m) => m.TryGetProperty("confirmado", out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>
    /// Una orden que mueve el show dice cuándo se dio, en el reloj del computador. Si la red la retuvo, no se hace:
    /// un cue lanzado segundos después es peor que uno que no salió.
    /// </summary>
    private static void ATiempo(JsonElement m)
    {
        if (!m.TryGetProperty("visto", out var v) || v.ValueKind != JsonValueKind.Number) throw new JsonException("visto");
        double tarde = Ahora() - v.GetDouble();
        if (tarde > TardeMs) throw new FormatException($"La orden llegó {tarde / 1000:0.0} s tarde y no se hizo. Revisa la red e inténtalo otra vez.");
        if (tarde < -TardeMs) throw new JsonException("visto");
    }

    private Cancion LaCancion(string id) => _c.Show.Canciones.Find(c => c.Id == id) ?? throw new FormatException("Esa canción ya no existe.");
    private (Cancion C, Cue Q) ElCue(string id)
    {
        foreach (var c in _c.Show.Canciones) if (c.Cues.Find(q => q.Id == id) is { } q) return (c, q);
        throw new FormatException("Ese cue ya no existe.");
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")] private static partial Regex Color();
    private static readonly string[] Tipos = ["clip", "column", "group", "layer", "layergroup", "deck", "composition", "app"];
    private static readonly string[] Acciones = ["lanzar", "seleccionar", "limpiar", "cambiar", "apagar", "poner", "esperar", "bloquear", "cue"];

    private static Destino Revisar(Destino? d)
    {
        static bool Tiempo(double s) => s is >= 0 and <= 86400;
        if (d is null || !Tipos.Contains(d.Kind) || !Acciones.Contains(d.Accion) || d.Name is null || d.Parent is null || d.Accion == "poner" && string.IsNullOrEmpty(d.Ruta)) throw new JsonException("acción");
        if (!Tiempo(d.Segundos) || !Tiempo(d.Activa) || !Tiempo(d.Vuelve)) throw new FormatException("Los segundos deben estar entre 0 y 86400.");
        return d;
    }

    private static Cue Revisar(Cue? q)
    {
        if (q is null || q.Id is not { Length: > 0 and <= 64 } || q.Nombre is null || q.Desfase is null || q.Targets is null) throw new JsonException("cue");
        foreach (var d in q.Targets) Revisar(d);
        return q;
    }

    private static Cancion Revisar(Cancion? c)
    {
        if (c is null || c.Id is not { Length: > 0 and <= 64 } || c.Nombre is null || c.Inicio is null || c.Cues is null) throw new JsonException("canción");
        if (c.Color is null || !Color().IsMatch(c.Color)) throw new FormatException("Ese color no es válido.");
        foreach (var q in c.Cues) Revisar(q);
        if (c.Cues.DistinctBy(q => q.Id).Count() != c.Cues.Count) throw new JsonException("cues repetidos");
        Archivo.Revisar(c);
        return c;
    }

    // lo que CueLine aprende sola de Arena no es un cambio de la persona
    private static string Huella(Cue q) => JsonSerializer.Serialize(q with { Targets = [.. q.Targets.Select(d => d with { Id = null, Capa = null, Otros = null })] }, Forma);

    /// <summary>Alguien más lo cambió mientras se editaba: se pregunta antes de pisarlo.</summary>
    private static Confirmacion? Choque(string que, bool existe, bool habia, bool igual) =>
        existe ? habia && igual ? null : new($"¿Reemplazar {que}?", "Cambió en el computador o en otra tablet mientras lo editabas. Si sigues, se pierde ese cambio.")
        : habia ? new($"¿Volver a crear {que}?", "Lo borraron en el computador o en otra tablet mientras lo editabas.") : null;

    private object? Hacer(string tipo, JsonElement m, Cliente x)
    {
        bool senal = !_c.Monitor.Estado().SinSenal;
        string Id() => Texto(m, "id");
        switch (tipo)
        {
            case "automatico":
                bool si = Si(m, "si");
                if (si) ATiempo(m);          // bloquear siempre se acepta, aunque llegue tarde
                _c.PonerAutomatico(si);
                return null;
            case "lanzar":
                ATiempo(m);
                var (cancion, cue) = ElCue(Texto(m, "cue"));
                if (cue.Pendiente) throw new FormatException("Ese cue todavía no tiene acciones.");
                _c.Anotar(Nivel.Info, $"«{(cue.Nombre == "" ? cancion.Nombre : cue.Nombre)}» lanzado desde «{x.Nombre}»");
                _c.LanzarManual(cancion, cue);
                return null;
            case "probar":
                ATiempo(m);
                _c.Probar(Revisar(Dato<Destino>(m, "destino")));
                return null;

            case "guardarCancion":
            {
                var nueva = Revisar(Dato<Cancion>(m, "cancion"));
                var antes = Quiza<Cancion>(m, "antes") is { } a ? Revisar(a) : null;
                return _c.Junto<object?>(() =>
                {
                    var hoy = _c.Show.Canciones.Find(c => c.Id == nueva.Id);
                    if (!Confirmado(m) && Choque($"«{nueva.Nombre}»", hoy is not null, antes is not null, antes is not null && !_c.Cambio(antes)) is { } q) return q;
                    var ajenos = _c.Show.Canciones.Where(c => c.Id != nueva.Id).SelectMany(c => c.Cues).Select(k => k.Id).ToHashSet();
                    if (nueva.Cues.Exists(k => ajenos.Contains(k.Id))) throw new FormatException("Uno de esos cues ahora está en otra canción. Ábrela de nuevo.");
                    _c.GuardarCancion(nueva with { Plegada = hoy?.Plegada ?? false });
                    return null;
                });
            }
            case "borrarCancion": _c.BorrarCancion(LaCancion(Id()).Id); return null;
            case "duplicarCancion": _c.DuplicarCancion(LaCancion(Id()).Id); return null;
            case "guardarCue":
            {
                var nuevo = Revisar(Dato<Cue>(m, "cue"));
                var antes = Quiza<Cue>(m, "antes") is { } a ? Revisar(a) : null;
                string donde = Texto(m, "cancion");
                return _c.Junto<object?>(() =>
                {
                    LaCancion(donde);
                    var hoy = _c.BuscarCue(nuevo.Id);
                    if (!Confirmado(m) && Choque(nuevo.Nombre == "" ? "el cue" : $"el cue «{nuevo.Nombre}»", hoy is not null, antes is not null, antes is not null && hoy is not null && Huella(antes) == Huella(hoy)) is { } q) return q;
                    _c.GuardarCue(donde, nuevo);
                    return null;
                });
            }
            case "borrarCue": _c.BorrarCue(ElCue(Id()).Q.Id); return null;
            case "duplicarCue": { var (c, q) = ElCue(Id()); _c.DuplicarCue(c.Id, q); return null; }
            case "alternarCue": { var (c, q) = ElCue(Id()); _c.AlternarCue(c.Id, q.Id); return null; }
            case "moverCue": { var (c, q) = ElCue(Id()); _c.MoverCue(c.Id, q.Id, Tc.Parse(Texto(m, "desfase"))); return null; }
            case "copiarCue":
            {
                var a = Dato<string[]>(m, "canciones");
                foreach (var id in a) LaCancion(id);
                _c.CopiarCue(ElCue(Id()).Q, a);
                return null;
            }
            case "marcar": return _c.Marcar(LaCancion(Texto(m, "cancion")).Id, Dato<string[]>(m, "marcados"))?.Id;
            case "deshacer": return _c.Deshacer();
            case "rehacer": return _c.Rehacer();
            case "importar":
            {
                var canciones = Dato<List<Cancion>>(m, "canciones");
                var escenas = Quiza<List<Escena>>(m, "escenas") ?? [];
                foreach (var e in escenas) if (e is null || string.IsNullOrEmpty(e.Id) || e.Nombre is null || e.Canciones is null) throw new JsonException("escena");
                foreach (var c in canciones.Concat(escenas.SelectMany(e => e.Canciones))) Revisar(c);
                var (nuevas, omitidas) = _c.Importar(new Show { Canciones = canciones, Escenas = escenas });
                return new { nuevas, omitidas };
            }

            case "guardarEscena": _c.GuardarEscena(); return null;
            case "descartarCambios": _c.DescartarCambios(); return null;
            case "crearEscena":
            {
                bool copia = Si(m, "copia");
                if (!Confirmado(m) && Salir(senal, !copia) is { } q) return q;
                _c.CrearEscena(Texto(m, "nombre"), copia);
                return null;
            }
            case "llamarEscena":
            {
                string id = Id();
                if (!_c.Show.Escenas.Exists(e => e.Id == id)) throw new FormatException("Esa escena ya no existe.");
                if (id == _c.Show.EscenaActual) return null;
                if (!Confirmado(m) && Salir(senal, true) is { } q) return q;
                _c.LlamarEscena(id);
                return null;
            }
            case "nombrarEscena": _c.NombrarEscena(Texto(m, "nombre")); return null;
            case "borrarEscena": _c.BorrarEscena(Id()); return null;
            case "alternarDeck": _c.AlternarDeck(); return null;

            case "usarEntrada":
            {
                var e = Tarjeta(Dato<Conexion>(m, "entrada"), _t.Entradas);
                if (e == _c.Show.Entrada && !_c.Simulador.Encendido) return null;
                if (senal && !Confirmado(m)) return new Confirmacion("¿Cambiar de tarjeta?", $"Está llegando SMPTE por «{_c.Show.Entrada?.Nombre}». Si cambias, los cues dejan de lanzarse hasta que llegue señal por la nueva.");
                _t.UsarEntrada(e);
                return null;
            }
            case "usarSalida":
            {
                if (!m.TryGetProperty("salida", out _)) throw new JsonException("salida");
                var s = Quiza<Conexion>(m, "salida") is { Api: not "SIM" } d ? Tarjeta(d, _t.Salidas) : null;
                if (s == _c.Show.Salida) return null;
                // al cambiarla se abren de nuevo las tarjetas, también la que está leyendo
                if (senal && !Confirmado(m)) return new Confirmacion("¿Cambiar la salida ahora?", "Está llegando SMPTE y la entrada se corta un instante mientras se abre la tarjeta.");
                _t.UsarSalida(s);
                return null;
            }
            case "reproducir":
            {
                ATiempo(m);
                var desde = Tc.Parse(Texto(m, "desde"));
                double fps = m.TryGetProperty("fps", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
                if (fps is not (24 or 25 or 29.97 or 30)) throw new FormatException("Elige 24, 25, 29,97 o 30 cuadros por segundo.");
                if (desde.F >= fps) throw new FormatException("Ese cuadro no existe a esos cuadros por segundo.");
                if (senal && !_c.Simulador.Encendido && !Confirmado(m)) return new Confirmacion("¿Encender el simulador?", "Está llegando SMPTE de la consola. El simulador lo reemplaza y puede lanzar cues que no tocan.");
                _t.Reproducir(desde, fps);
                return null;
            }
            case "cortar": _t.Cortar(); return null;
            case "volumen": _c.Simulador.Db = Entero(m, "db", "Volumen", -60, 0); return null;
            case "silencio": _c.Simulador.Silencio = Si(m, "si"); return null;
            case "buscarTarjetas": _t.Buscar(); return null;
            case "reiniciarConteo": _c.Monitor.ReiniciarConteo(); _t.ReiniciarHuecos(); return null;
            case "ajustes":
            {
                string host = Texto(m, "host").Trim();
                if (Uri.CheckHostName(host) == UriHostNameType.Unknown) throw new FormatException("La IP de Arena no es válida.");
                int puerto = Entero(m, "puerto", "Puerto", 1, 65535), estable = Entero(m, "estableMs", "Señal estable", 100, 5000), maximo = Entero(m, "maximoMinutos", "Duración máxima", 1, 240);
                if (senal && !Confirmado(m) && (host != _c.Show.ArenaHost || puerto != _c.Show.ArenaPuerto))
                    return new Confirmacion("¿Cambiar la conexión con Arena?", "Está llegando SMPTE. Los cues no se lanzan hasta que Arena responda en la dirección nueva.");
                _c.Cambiar(h => h with { ArenaHost = host, ArenaPuerto = puerto, EstableMs = estable, MaximoMinutos = maximo });
                return null;
            }
            default: throw new JsonException(tipo);
        }
    }

    private Confirmacion? Salir(bool senal, bool pierde)
    {
        var porque = new List<string>();
        if (pierde && _c.SinGuardar) porque.Add($"La escena «{_c.Escena.Nombre}» tiene cambios sin guardar y se perderían.");
        if (senal) porque.Add("Está llegando SMPTE. La canción que suena no se lanza sola: se sigue desde el próximo cue.");
        return porque.Count == 0 ? null : new("¿Cambiar de escena?", string.Join(" ", porque));
    }

    private static Conexion Tarjeta(Conexion x, Conexion[] hay)
    {
        if (x.Canal is < 1 or > 512) throw new FormatException("Canal: escribe un número entre 1 y 512.");
        return Array.Exists(hay, h => h.Api == x.Api && h.Nombre == x.Nombre) ? x : throw new FormatException($"«{x.Nombre}» no está conectada al computador.");
    }
}
