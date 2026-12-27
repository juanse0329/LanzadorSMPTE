using System.Diagnostics;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;

namespace LanzadorSmpte.Nucleo;

/// <summary>Hace en Arena lo que pide cada cue. Trabaja de a un lanzamiento; las transiciones corren aparte.</summary>
public sealed class Ejecutor(Arena arena, Action<Nivel, string> anotar, Func<string, Cue?> buscarCue, Action bloquear, Action<Lanzamiento> despues)
{
    private sealed record Original(string Cancion, Destino D, Parametro P) { public bool Volver { get; set; } }
    private readonly Dictionary<string, Original> _originales = [];
    private readonly Dictionary<string, CancellationTokenSource> _transiciones = [];
    private CancellationTokenSource _esperas = new();
    /// <summary>Videos que hay que cerrar al terminar su canción, por capa.</summary>
    private readonly Dictionary<long, (string Cancion, Destino D)> _cerrar = [];
    /// <summary>Videos lanzados por un cue que no pide cerrarlos. Solo para contarlo en el registro.</summary>
    private readonly Dictionary<long, (string Cancion, string Nombre)> _sinCerrar = [];
    public readonly record struct Cierre(long Capa, Destino D);

    private static bool Fallo(Exception e) => e is HttpRequestException or OperationCanceledException or JsonException or IOException or WebSocketException or InvalidOperationException;

    /// <summary>Devuelve si todo salió bien.</summary>
    public async Task<bool> Ejecutar(Lanzamiento l)
    {
        if (l.Atras) CancelarEsperas();
        var ahora = Ordenar(l, out var luego);
        if (l.SoloControles) ahora = ahora.FindAll(p => p.D.Accion == "poner" || p.D is { Accion: "lanzar", Kind: "clip", Volver: true });
        if (l.Reconstruir || l.Atras) ahora = Depurar(ahora);
        bool bien = true;
        if (l.Atras)
        {
            await Devolver(o => o.Cancion == l.Cancion, [.. ahora.Select(p => Arena.Lugar(null, p.D)!)]);
            // los videos de cues que ahora no han llegado se cierran, salvo que algo vaya a ocupar su capa
            var capas = Capas(ahora);
            await Cerrar([.. TomarCierres(l.Cancion, capas)]);
        }

        foreach (var (espera, pasos) in luego)
        {
            var c = _esperas.Token;
            _ = Task.Delay(TimeSpan.FromSeconds(espera), c).ContinueWith(_ => despues(new(l.Nombre, pasos, l.Motivo, false) { Cancion = l.Cancion }),
                c, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        }

        for (int i = 0; i < ahora.Count; i++)
        {
            if (ahora[i].D is { Accion: "lanzar" })
            {
                // los lanzamientos seguidos van juntos, para que salgan a la vez
                int j = i;
                while (j + 1 < ahora.Count && ahora[j + 1].D.Accion == "lanzar") j++;
                foreach (var r in await arena.Lanzar([.. ahora.GetRange(i, j - i + 1).Select(p => p.D)]))
                {
                    bien &= Contar(l, r.Destino, r.Bien ? null : r.Texto, r.Texto);
                    if (!r.Bien || Arena.Buscar(arena.Actual, r.Destino).E is not { Kind: "clip", Capa: { } capa }) continue;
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
        var salida = new List<Paso>();
        for (int i = pasos.Count - 1; i >= 0; i--)
        {
            if (pasos[i].D.Accion == "bloquear") continue;
            string? lugar = Arena.Lugar(arena.Actual, pasos[i].D);
            if (lugar is null || vistos.Add(lugar)) salida.Insert(0, pasos[i]);
        }
        return salida;
    }

    private async Task<string?> Una(Paso paso, Lanzamiento l)
    {
        var d = paso.D;
        if (d.Accion == "bloquear") { bloquear(); return null; }
        if (d.Accion == "apagar") return await arena.Ordenar("/composition/disconnect-all");
        if (d.Accion == "poner") return await Poner(d, l.Cancion, d.Segundos - paso.Hace);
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

    private async Task<string?> Poner(Destino d, string cancion, double segundos)
    {
        string clave = Arena.Lugar(null, d)!;
        Detener(clave);
        var (p, falla) = await Encontrar(d);
        if (p is null) return falla;
        {
            if (!_originales.TryGetValue(clave, out var o)) _originales[clave] = o = new(cancion, d, p);
            else if (o.Cancion != cancion) _originales[clave] = o = o with { Cancion = cancion };
            o.Volver |= d.Volver;
        }
        double? meta = d.Numero is { } n ? Math.Clamp(n, p.Min, p.Max) : null;
        if (p.Tipo != "rango" || segundos <= 0.05 || p.Numero is not { } desde) return await Fijar(p, meta, d.Texto);
        var corte = _transiciones[clave] = new();
        _ = Deslizar(p, desde, meta ?? desde, segundos, d, corte.Token);
        return null;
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

    private void Detener(string clave) { if (_transiciones.Remove(clave, out var c)) c.Cancel(); }
    public void CancelarEsperas() { _esperas.Cancel(); _esperas = new(); }

    /// <summary>La canción llegó a su final: devuelve los controles marcados y olvida los demás.</summary>
    public async Task Terminar(string cancion)
    {
        CancelarEsperas();
        await Devolver(o => o.Cancion == cancion && o.Volver, []);
        foreach (var (clave, _) in _originales.Where(x => x.Value.Cancion == cancion).ToArray()) _originales.Remove(clave);
    }

    /// <summary>Dice en el registro qué videos quedan abiertos porque su cue no pide cerrarlos.</summary>
    public void ContarAbiertos(string? cancion, HashSet<long> ocupadas)
    {
        foreach (var (capa, x) in _sinCerrar.Where(x => cancion is null || x.Value.Cancion == cancion).ToArray())
        {
            _sinCerrar.Remove(capa);
            if (!ocupadas.Contains(capa)) anotar(Nivel.Info, $"{x.Nombre}: queda abierto, su cue no tiene marcado cerrarlo al terminar");
        }
    }

    public void OlvidarCierres() { _cerrar.Clear(); _sinCerrar.Clear(); }

    /// <summary>El reloj se detuvo o saltó: todo lo que cambió la app vuelve a como estaba.</summary>
    public Task DevolverTodo() { CancelarEsperas(); return Devolver(_ => true, []); }

    private async Task Devolver(Func<Original, bool> cuales, HashSet<string> salvo)
    {
        int devueltos = 0;
        foreach (var (clave, o) in _originales.Where(x => cuales(x.Value) && !salvo.Contains(x.Key)).ToArray())
        {
            _originales.Remove(clave);
            Detener(clave);
            try
            {
                var (p, falla) = await Encontrar(o.D);
                if (p is not null) falla = await Fijar(p, o.P.Numero, o.P.Texto);
                if (falla is null) devueltos++;
                else anotar(Nivel.Error, $"{o.D.Name}, {o.D.Control}: no volvió a su valor original, {falla}");
            }
            catch (Exception e) when (Fallo(e)) { anotar(Nivel.Error, $"{o.D.Name}, {o.D.Control}: no volvió a su valor original, Arena no responde"); }
        }
        if (devueltos > 0) anotar(Nivel.Info, devueltos == 1 ? "Un control volvió a su valor original" : $"{devueltos} controles volvieron a su valor original");
    }
}
