using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;

namespace LanzadorSmpte.Nucleo;

/// <summary>Hace en Arena lo que pide cada cue. Trabaja de a un lanzamiento; las transiciones corren aparte.</summary>
public sealed class Ejecutor(Arena arena, Action<Nivel, string> anotar, Func<string, Cue?> buscarCue, Action bloquear, Action<Lanzamiento> despues)
{
    private sealed record Original(string Cancion, Destino D, Parametro P) { public bool Volver { get; set; } public double Vuelve { get; set; } }
    private readonly Dictionary<string, Original> _originales = [];
    private sealed class Transicion { public readonly CancellationTokenSource Corte = new(); public double Meta; public volatile bool Lista; }
    private readonly Dictionary<string, Transicion> _transiciones = [];
    private CancellationTokenSource _esperas = new();
    /// <summary>Videos que hay que cerrar al terminar su canción, por capa.</summary>
    private readonly Dictionary<long, (string Cancion, Destino D)> _cerrar = [];
    /// <summary>Videos lanzados por un cue que no pide cerrarlos. Solo para contarlo en el registro.</summary>
    private readonly Dictionary<long, (string Cancion, string Nombre)> _sinCerrar = [];
    public readonly record struct Cierre(long Capa, Destino D);

    /// <summary>Algo que queda activo un tiempo. Desde y Hasta son horas del SMPTE, o del reloj del computador si se lanzó a mano.</summary>
    private sealed record Activo(string Cancion, Destino D, double Desde, double Hasta, bool AMano)
    {
        public bool Piano { get; init; }
        /// <summary>El control como estaba antes, si es un control.</summary>
        public Parametro? Antes { get; init; }
        public int Fallas { get; init; }
        public double Reintento { get; init; }
    }
    private readonly ConcurrentDictionary<string, Activo> _activos = [];
    /// <summary>Cuántas veces se ha usado cada capa: para no limpiarla si ya la ocupó otro lanzamiento.</summary>
    private readonly ConcurrentDictionary<long, int> _usos = [];
    private static double Reloj() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    private static bool Fallo(Exception e) => e is HttpRequestException or OperationCanceledException or JsonException or IOException or WebSocketException or InvalidOperationException;

    /// <summary>Devuelve si todo salió bien.</summary>
    public async Task<bool> Ejecutar(Lanzamiento l)
    {
        if (l.Atras) CancelarEsperas();
        var ahora = Ordenar(l, out var luego);
        if (l.Reconstruir || l.Atras) ahora = Depurar(ahora);
        if (l.SoloControles) ahora = ahora.FindAll(p => p.D.Accion == "poner" || p.D is { Accion: "lanzar", Kind: "clip", Termina: true });
        // lo que ya cumplió su tiempo no se activa: se llegó tarde
        ahora.RemoveAll(p =>
        {
            if (p.D.Activa <= 0 || p.Hace < p.D.Activa - 0.05) return false;
            anotar(Nivel.Info, $"«{l.Nombre}» → {p.D.Name}: no se activó, sus {p.D.Activa:0.##} s ya habían pasado");
            return true;
        });
        bool bien = true;
        if (l.Atras)
        {
            var siguen = ahora.Select(p => Arena.Lugar(arena.Actual, p.D)).ToHashSet();
            await SoltarLos(x => x.Value.Cancion == l.Cancion && !x.Value.AMano && !siguen.Contains(x.Key), "la canción se devolvió");
            await Devolver(o => o.Cancion == l.Cancion, [.. ahora.Select(p => Arena.Lugar(null, p.D)!)]);
            // los videos de cues que ahora no han llegado se cierran, salvo que algo vaya a ocupar su capa
            var capas = Capas(ahora);
            await Cerrar([.. TomarCierres(l.Cancion, capas)]);
        }

        foreach (var (espera, pasos) in luego)
        {
            var c = _esperas.Token;
            _ = Task.Delay(TimeSpan.FromSeconds(espera), c).ContinueWith(_ => despues(new(l.Nombre, pasos, l.Motivo, false) { Cancion = l.Cancion, Hora = l.Hora + espera }),
                c, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        }

        for (int i = 0; i < ahora.Count; i++)
        {
            if (ahora[i].D is { Accion: "lanzar" })
            {
                // los lanzamientos seguidos van juntos, para que salgan a la vez
                int j = i;
                while (j + 1 < ahora.Count && ahora[j + 1].D.Accion == "lanzar") j++;
                var hechos = await arena.Lanzar([.. ahora.GetRange(i, j - i + 1).Select(p => p.D)]);
                for (int k = 0; k < hechos.Count; k++)
                {
                    var (r, hace) = (hechos[k], ahora[i + k].Hace);
                    bien &= Contar(l, r.Destino, r.Bien ? null : r.Texto, r.Texto + (r.Destino.Activa > 0 ? $", por {r.Destino.Activa - hace:0.#} s" : ""));
                    if (!r.Bien && !(r.Dudoso && (r.Destino.Termina || r.Piano)) || Arena.Buscar(arena.Actual, r.Destino).E is not { Kind: "clip", Capa: { } capa }) continue;
                    _usos.AddOrUpdate(capa, 1, (_, n) => n + 1);
                    _activos.TryRemove($"capa {capa}", out _);       // lo que hubiera ahí ya fue reemplazado
                    // uno en piano sin segundos también queda presionado, hasta que otro lo cambie o se salga de la canción; al probarlo suelto se suelta a los 3 segundos
                    if (r.Destino.Activa > 0 || r.Piano)
                    {
                        double dura = r.Destino.Activa > 0 ? r.Destino.Activa : l.Cancion == "" ? 3 : double.PositiveInfinity;
                        var activo = _activos[$"capa {capa}"] = Vigencia(l, r.Destino, hace, dura) with { Piano = r.Piano };
                        if (r.Piano && r.Bien) _ = Confirmar(capa, activo);
                        _cerrar.Remove(capa); _sinCerrar.Remove(capa);
                        continue;
                    }
                    if (!r.Destino.Volver && l.Cancion != "") _sinCerrar[capa] = (l.Cancion, r.Destino.Name); else _sinCerrar.Remove(capa);
                    if (r.Destino.Volver && l.Cancion != "") _cerrar[capa] = (l.Cancion, r.Destino); else _cerrar.Remove(capa);
                }
                i = j;
                continue;
            }
            var paso = ahora[i];
            string? falla;
            try { falla = await Una(paso, l); }
            catch (Exception e) when (Fallo(e)) { falla = "Arena no responde"; }
            bien &= Contar(l, paso.D, falla, paso.D.Describir());
        }
        return bien;
    }

    private bool Contar(Lanzamiento l, Destino d, string? falla, string hecho)
    {
        string que = d.Kind == "app" ? "" : $" → {d.Name}";
        anotar(falla is null ? Nivel.Bien : Nivel.Error, falla is null
            ? $"«{l.Nombre}»{que}: {hecho} ({l.Motivo})"
            : $"«{l.Nombre}»{que}: NO se pudo {(d.Accion == "poner" ? "cambiar " + d.Control : d.Describir())}, {falla} ({l.Motivo})");
        return falla is null;
    }

    /// <summary>Separa lo que toca ya de lo que va después de una espera, y abre los cues que llaman a otros.</summary>
    private List<Paso> Ordenar(Lanzamiento l, out List<(double Espera, List<Paso> Pasos)> luego)
    {
        var ahora = new List<Paso>();
        luego = [];
        foreach (var cue in l.Pasos.GroupBy(p => p.Cue))
        {
            double espera = 0;
            foreach (var p in cue.SelectMany(p => Abrir(p.D).Select(d => p with { D = d })))
            {
                if (p.D.Accion == "esperar") { espera += p.D.Segundos; continue; }
                double falta = espera - p.Hace;
                if (espera == 0 || falta <= 0.02) ahora.Add(p with { Hace = Math.Max(0, p.Hace - espera) });
                else if (luego.Count > 0 && Math.Abs(luego[^1].Espera - falta) < 0.001) luego[^1].Pasos.Add(p with { Hace = 0 });
                else luego.Add((falta, [p with { Hace = 0 }]));
            }
        }
        return ahora;
    }

    // Un cue llamado por otro no llama a un tercero: así nunca se forma un círculo.
    private IEnumerable<Destino> Abrir(Destino d, bool deOtro = false) => d.Accion switch
    {
        "cue" => deOtro ? [] : (buscarCue(d.Texto ?? "")?.Targets ?? []).SelectMany(t => Abrir(t, true)),
        _ => [d]
    };

    /// <summary>De varias acciones sobre lo mismo deja solo la última: Arena queda como debería estar.</summary>
    private List<Paso> Depurar(List<Paso> pasos)
    {
        var vistos = new HashSet<string>();
        var breves = new HashSet<string>();
        var salida = new List<Paso>();
        for (int i = pasos.Count - 1; i >= 0; i--)
        {
            if (pasos[i].D.Accion == "bloquear") continue;
            string? lugar = Arena.Lugar(arena.Actual, pasos[i].D);
            // un control que cambia por unos segundos vuelve al valor de antes: ese también hay que ponerlo
            if (lugar is not null && pasos[i].D is { Accion: "poner", Activa: > 0 })
            {
                if (!vistos.Contains(lugar) && breves.Add(lugar)) salida.Insert(0, pasos[i]);
                continue;
            }
            if (lugar is null || vistos.Add(lugar)) salida.Insert(0, pasos[i]);
        }
        return salida;
    }

    private async Task<string?> Una(Paso paso, Lanzamiento l)
    {
        var d = paso.D;
        if (d.Accion == "bloquear") { bloquear(); return null; }
        if (d.Accion == "apagar") return await arena.Ordenar("/composition/disconnect-all");
        if (d.Accion == "poner") return await Poner(paso, l);
        var (e, falla) = await arena.Verificar(d);
        if (e is null) return falla;
        string orden = d.Accion switch { "limpiar" when d.Kind is "layer" or "layergroup" => "/clear", "seleccionar" => "/select", "cambiar" when d.Kind == "deck" => "/select", _ => "" };
        if (orden == "") return "acción desconocida";
        falla = await arena.Ordenar(e.Ruta + orden);
        if (falla is null && d.Accion == "cambiar") { await Task.Delay(300); await arena.Actualizar(); }    // los videos del otro deck son otros
        return falla;
    }

    private async Task<(Parametro? P, string? Falla)> Encontrar(Destino d)
    {
        for (int intento = 0; ; intento++)
        {
            var (e, falla) = await arena.Verificar(d);
            if (e is null) return (null, falla);
            var p = (await arena.Controles(e))?.Find(x => x.Ruta == d.Ruta);
            // en capas y grupos el valor puede ser viejo: se lee el actual
            if (p is not null && (e.Kind == "clip" ? p : await arena.LeerControl(p)) is { } listo) return (listo, null);
            if (intento > 0) return (null, "ese control ya no existe. ¿Quitaste el efecto?");
            await arena.Actualizar();
        }
    }

    /// <summary>Para avisar antes de tiempo si a un cue le falta algo.</summary>
    public async Task<string?> Comprobar(Destino d)
    {
        if (d.Kind == "app") return d.Accion == "cue" && buscarCue(d.Texto ?? "") is null ? "ese cue ya no existe" : null;
        return d.Accion == "poner" ? (await Encontrar(d)).Falla : (await arena.Verificar(d)).Falla;
    }

    /// <summary>Capas que va a ocupar un lanzamiento.</summary>
    public HashSet<long> Capas(IEnumerable<Paso> pasos) =>
        [.. pasos.SelectMany(p => Abrir(p.D)).Where(d => d is { Accion: "lanzar", Kind: "clip" }).Select(d => Arena.Buscar(arena.Actual, d).E?.Capa ?? d.Capa ?? -1)];

    /// <summary>Saca de la lista los videos por cerrar de una canción, menos los de capas que se van a ocupar.</summary>
    public List<Cierre> TomarCierres(string? cancion, HashSet<long> ocupadas)
    {
        var lista = _cerrar.Where(x => (cancion is null || x.Value.Cancion == cancion) && !ocupadas.Contains(x.Key)).Select(x => new Cierre(x.Key, x.Value.D)).ToList();
        foreach (var c in lista) _cerrar.Remove(c.Capa);
        return lista;
    }

    /// <summary>Cierra esos videos si siguen activos. Si ya los reemplazó otro, no toca nada.</summary>
    public async Task Cerrar(IReadOnlyList<Cierre> lista)
    {
        foreach (var c in lista)
        {
            string? falla;
            try
            {
                var (e, _) = await arena.Verificar(c.D);
                if (e is not { Activo: true })
                {
                    anotar(e is null ? Nivel.Aviso : Nivel.Info, e is null ? $"{c.D.Name}: no se cerró, ya no está en Arena" : $"{c.D.Name}: no hubo que cerrarlo, ya no estaba activo");
                    continue;
                }
                falla = await arena.Ordenar($"/composition/layers/by-id/{e.Capa ?? c.Capa}/clear");
            }
            catch (Exception x) when (Fallo(x)) { falla = "Arena no responde"; }
            anotar(falla is null ? Nivel.Bien : Nivel.Error, falla is null ? $"{c.D.Name}: cerrado" : $"{c.D.Name}: NO se pudo cerrar, {falla}");
        }
    }

    private static Activo Vigencia(Lanzamiento l, Destino d, double hace, double dura)
    {
        double desde = (l.Hora ?? Reloj()) - hace;
        return new(l.Cancion, d, desde, desde + dura, l.Hora is null);
    }

    private static bool Vencio(Activo a, double? hora, bool conectado)
    {
        if (a.Fallas > 0) return conectado && Reloj() >= a.Reintento;
        if (a.AMano) return Reloj() >= a.Hasta;
        // antes de su inicio = el reloj se devolvió
        return hora is { } h && (h >= a.Hasta - 1e-6 || h < a.Desde - 0.3);
    }

    /// <summary>Dice si algo ya cumplió su tiempo. Se puede llamar desde cualquier hilo.</summary>
    public bool HayVencidos(double? hora) => !_activos.IsEmpty && _activos.Values.Any(a => Vencio(a, hora, arena.Conectado));
    public bool HayActivos => !_activos.IsEmpty;

    /// <summary>Suelta lo que cumplió su tiempo.</summary>
    public async Task Vencer(double? hora)
    {
        await SoltarLos(x => x.Value is { AMano: false, Fallas: 0 } a && hora < a.Desde - 0.3, "el SMPTE se devolvió");
        await SoltarLos(x => Vencio(x.Value, hora, arena.Conectado), null);
    }

    /// <summary>Se salió de la canción, o se detuvo el reloj si no se dice cuál: nada queda presionado. Lo lanzado a mano sigue con su propio tiempo.</summary>
    public Task SoltarDe(string? cancion, HashSet<long> ocupadas, string motivo) =>
        SoltarLos(x => (cancion is null || x.Value.Cancion == cancion) && (!x.Value.AMano || double.IsInfinity(x.Value.Hasta)) && !ocupadas.Any(c => x.Key == $"capa {c}"), motivo);

    public Task SoltarTodo(string motivo) => SoltarLos(_ => true, motivo);

    private async Task SoltarLos(Func<KeyValuePair<string, Activo>, bool> cuales, string? motivo)
    {
        foreach (var x in _activos.Where(cuales).ToArray())
        {
            if (!_activos.TryRemove(x.Key, out var a)) continue;
            string? falla;
            try { falla = await Deshacer(x.Key, a, motivo); }
            catch (Exception e) when (Fallo(e)) { falla = "Arena no responde"; }
            if (falla is null) continue;
            if (a.Fallas == 0) anotar(Nivel.Error, $"{a.D.Name}: NO se pudo {(a.Antes is null ? "soltar" : $"devolver {a.D.Control}")}, {falla}. Se sigue intentando");
            if (a.Fallas < 10) _activos.TryAdd(x.Key, a with { Fallas = a.Fallas + 1, Reintento = Reloj() + 1 });
            else anotar(Nivel.Error, $"{a.D.Name}: no se pudo después de varios intentos. Revísalo en Arena");
        }
    }

    private async Task<string?> Deshacer(string clave, Activo a, string? motivo)
    {
        string porque = motivo ?? (a.Fallas > 0 ? "tarde, Arena no respondía" : double.IsInfinity(a.Hasta) ? "se salió de la canción" : $"cumplió sus {a.Hasta - a.Desde:0.##} s");
        if (a.Antes is { } antes)
        {
            Detener(clave);
            var (p, falla) = await Encontrar(a.D);
            if (p is null) return falla;
            if (motivo is null && a.D.Vuelve > 0.05 && p is { Tipo: "rango", Numero: { } desde } && antes.Numero is { } hasta) Empezar(clave, p, desde, hasta, a.D.Vuelve, a.D);
            else if (await Fijar(p, antes.Numero, antes.Texto) is { } mal) return mal;
            anotar(Nivel.Bien, $"{a.D.Name}, {a.D.Control}: vuelve a {antes.Mostrar(antes.Numero, antes.Texto)} ({porque})");
            return null;
        }
        var (e, nadie) = await arena.Verificar(a.D);
        if (e is not { Activo: true })
        {
            if (e is null && (nadie == Arena.SinRespuesta || !arena.Conectado)) return "Arena no responde";
            anotar(e is null ? Nivel.Aviso : Nivel.Info, e is null ? $"{a.D.Name}: no se soltó, ya no está en Arena" : $"{a.D.Name}: no hubo que soltarlo, ya no estaba activo");
            return null;
        }
        string capa = $"/composition/layers/by-id/{e.Capa ?? long.Parse(clave[5..])}/clear";
        if (!a.Piano)
        {
            if (await arena.Ordenar(capa) is { } no) return no;
            anotar(Nivel.Bien, $"{a.D.Name}: quitado ({porque})");
            return null;
        }
        if (await arena.Soltar(e) is { } nada) return nada;
        anotar(Nivel.Bien, $"{a.D.Name}: soltado ({porque})");
        _ = Comprobar(e, capa, a.D.Name);
        return null;
    }

    /// <summary>Mira si Arena de verdad activó un video en piano. Si no, insiste una vez y lo deja anotado.</summary>
    private async Task Confirmar(long capa, Activo a)
    {
        bool Vigente() => _activos.TryGetValue($"capa {capa}", out var x) && ReferenceEquals(x, a);
        try
        {
            await Task.Delay(80);
            if (!Vigente() || Arena.Buscar(arena.Actual, a.D).E is not { } e || await arena.SigueActivo(e) || !Vigente()) return;
            await arena.Insistir(e);
            // si mientras tanto cumplió su tiempo, que no quede presionado
            if (!Vigente()) { if (_activos.ContainsKey($"capa {capa}")) return; await arena.Soltar(e); return; }
            await Task.Delay(80);
            if (!Vigente()) return;
            bool ya = await arena.SigueActivo(e);
            if (Vigente()) anotar(ya ? Nivel.Info : Nivel.Aviso, ya ? $"{a.D.Name}: no respondió a la primera, se volvió a presionar" : $"{a.D.Name}: se presionó dos veces y Arena no lo muestra activo");
        }
        catch (Exception x) when (Fallo(x)) { anotar(Nivel.Aviso, $"{a.D.Name}: no se pudo comprobar que quedó activo"); }
    }

    /// <summary>Si al soltarlo sigue activo, limpia su capa: nada debe quedar presionado.</summary>
    private async Task Comprobar(Elemento e, string limpiar, string nombre)
    {
        long capa = e.Capa ?? -1;
        int uso = _usos.GetValueOrDefault(capa);
        try
        {
            await Task.Delay(300);
            if (_usos.GetValueOrDefault(capa) != uso || !await arena.SigueActivo(e) || _usos.GetValueOrDefault(capa) != uso) return;
            string? falla = await arena.Ordenar(limpiar);
            anotar(falla is null ? Nivel.Aviso : Nivel.Error, falla is null ? $"{nombre}: seguía activo después de soltarlo, se limpió su capa" : $"{nombre}: sigue activo, {falla}");
        }
        catch (Exception x) when (Fallo(x)) { anotar(Nivel.Aviso, $"{nombre}: no se pudo comprobar que se soltó"); }
    }

    private async Task<string?> Poner(Paso paso, Lanzamiento l)
    {
        var (d, cancion, segundos) = (paso.D, l.Cancion, paso.D.Segundos - paso.Hace);
        string clave = Arena.Lugar(null, d)!;
        var iba = Detener(clave);
        var (p, falla) = await Encontrar(d);
        if (p is null) return falla;
        var antes = iba is null ? p : p with { Numero = iba };      // si iba a medio camino, cuenta a dónde iba
        _activos.TryRemove(clave, out var otro);
        if (d.Activa > 0) _activos[clave] = Vigencia(l, d, paso.Hace, d.Activa) with { Antes = otro?.Antes ?? antes };
        else
        {
            if (!_originales.TryGetValue(clave, out var o)) _originales[clave] = o = new(cancion, d, otro?.Antes ?? antes);
            else if (o.Cancion != cancion) _originales[clave] = o = o with { Cancion = cancion };
            o.Volver |= d.Volver;
            if (d.Volver) o.Vuelve = d.Vuelve;
        }
        double? meta = d.Numero is { } n ? Math.Clamp(n, p.Min, p.Max) : null;
        if (p.Tipo != "rango" || segundos <= 0.05 || p.Numero is not { } desde) return await Fijar(p, meta, d.Texto);
        Empezar(clave, p, desde, meta ?? desde, segundos, d);
        return null;
    }

    private void Empezar(string clave, Parametro p, double desde, double hasta, double segundos, Destino d)
    {
        var t = _transiciones[clave] = new() { Meta = hasta };
        _ = Deslizar(p, desde, hasta, segundos, d, t.Corte.Token).ContinueWith(_ => t.Lista = true, TaskScheduler.Default);
    }

    private async Task<string?> Fijar(Parametro p, double? numero, string? texto)
    {
        if (await arena.Escribir(p, numero, texto) is { } falla) return falla;
        return await arena.LeerControl(p) is { } leido && !leido.Tiene(numero, texto) ? "Arena no tomó el valor" : null;
    }

    private async Task Deslizar(Parametro p, double desde, double hasta, double segundos, Destino d, CancellationToken c)
    {
        try
        {
            var t = Stopwatch.StartNew();
            while (t.Elapsed.TotalSeconds < segundos)
            {
                await arena.Deslizar(p, desde + (hasta - desde) * t.Elapsed.TotalSeconds / segundos);
                await Task.Delay(33, c);
            }
            c.ThrowIfCancellationRequested();
            if (await Fijar(p, hasta, null) is { } falla) anotar(Nivel.Error, $"{d.Name}, {d.Control}: la transición no terminó bien, {falla}");
        }
        catch (OperationCanceledException) when (c.IsCancellationRequested) { }
        catch (Exception e) when (Fallo(e)) { anotar(Nivel.Error, $"{d.Name}, {d.Control}: la transición se interrumpió, Arena no responde"); }
    }

    /// <summary>Corta la transición de un control. Si iba a medio camino, dice a qué valor iba.</summary>
    private double? Detener(string clave)
    {
        if (!_transiciones.Remove(clave, out var t)) return null;
        t.Corte.Cancel();
        return t.Lista ? null : t.Meta;
    }
    public void CancelarEsperas() { _esperas.Cancel(); _esperas = new(); }

    /// <summary>La canción llegó a su final: devuelve los controles marcados y olvida los demás.</summary>
    public async Task Terminar(string cancion)
    {
        CancelarEsperas();
        await Devolver(o => o.Cancion == cancion && o.Volver, [], suave: true);
        foreach (var (clave, _) in _originales.Where(x => x.Value.Cancion == cancion).ToArray()) _originales.Remove(clave);
    }

    /// <summary>Dice en el registro qué videos no se cierran porque su cue no pide cerrarlos.</summary>
    public void ContarAbiertos(string? cancion, HashSet<long> ocupadas)
    {
        foreach (var (capa, x) in _sinCerrar.Where(x => cancion is null || x.Value.Cancion == cancion).ToArray())
        {
            _sinCerrar.Remove(capa);
            if (!ocupadas.Contains(capa)) anotar(Nivel.Info, $"{x.Nombre}: no se cierra, su cue no tiene marcado cerrarlo al terminar");
        }
    }

    /// <summary>Cambió la escena: sus canciones ya no están. Lo que tiene un tiempo lo cumple; lo demás se suelta.</summary>
    public Task OlvidarCierres() { _cerrar.Clear(); _sinCerrar.Clear(); return SoltarLos(x => double.IsInfinity(x.Value.Hasta), "cambió la escena"); }

    /// <summary>El reloj se detuvo o saltó: todo lo que cambió la app vuelve a como estaba.</summary>
    public Task DevolverTodo() { CancelarEsperas(); return Devolver(_ => true, []); }

    private async Task Devolver(Func<Original, bool> cuales, HashSet<string> salvo, bool suave = false)
    {
        int devueltos = 0;
        foreach (var (clave, o) in _originales.Where(x => cuales(x.Value) && !salvo.Contains(x.Key)).ToArray())
        {
            _originales.Remove(clave);
            _activos.TryRemove(clave, out _);
            Detener(clave);
            try
            {
                var (p, falla) = await Encontrar(o.D);
                if (p is { Tipo: "rango", Numero: { } desde } && suave && o.Vuelve > 0.05 && o.P.Numero is { } hasta) Empezar(clave, p, desde, hasta, o.Vuelve, o.D);
                else if (p is not null) falla = await Fijar(p, o.P.Numero, o.P.Texto);
                if (falla is null) devueltos++;
                else anotar(Nivel.Error, $"{o.D.Name}, {o.D.Control}: no volvió a su valor original, {falla}");
            }
            catch (Exception e) when (Fallo(e)) { anotar(Nivel.Error, $"{o.D.Name}, {o.D.Control}: no volvió a su valor original, Arena no responde"); }
        }
        if (devueltos > 0) anotar(Nivel.Info, devueltos == 1 ? "Un control volvió a su valor original" : $"{devueltos} controles volvieron a su valor original");
    }
}
