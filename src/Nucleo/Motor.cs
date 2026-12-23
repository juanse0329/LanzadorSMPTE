namespace LanzadorSmpte.Nucleo;

/// <summary>Decide qué toca según la hora. No conoce el audio ni Arena. No es seguro entre hilos: lo protege Monitor.</summary>
public sealed class Motor(Action<Lanzamiento> lanzar, Action<Nivel, string> anotar)
{
    public const double Perdida = 0.5;     // segundos sin cuadros = sin señal
    public const double Retroceso = 2;     // retroceso que cuenta como "reiniciaron la canción"

    private sealed record Marca(Cue Cue, Tc Desfase);
    private sealed record Tramo(Cancion C, Tc Inicio, Tc? Duracion, Marca[] Cues);
    private Tramo[] _tramos = [];
    private readonly HashSet<string> _hechos = [];
    private double? _previo;
    private double _previoReloj, _ultimoAvisoSalto = double.NegativeInfinity;
    private int _seguidos;

    /// <summary>Avisa que se salió de una canción, antes de lanzar lo que sigue.</summary>
    public Action<string>? AlTerminar { get; set; }
    public int Fps { get; set; } = 30;
    public bool Automatico { get; set; }
    public double Estable { get; set; } = 0.3;
    public double DuracionMaxima { get; set; } = 600;
    public bool SinSenal { get; private set; } = true;
    public Tc? Hora { get; private set; }
    public double? Ultimo { get; private set; }
    public string? Actual { get; private set; }
    public string? CueActual { get; private set; }
    public int Perdidas { get; private set; }
    public int Saltos { get; private set; }

    public void Poner(IEnumerable<Cancion> canciones)
    {
        _tramos = [.. canciones.Where(c => c.Activa)
            .Select(c => new Tramo(c, Tc.Parse(c.Inicio), string.IsNullOrWhiteSpace(c.Duracion) ? null : Tc.Parse(c.Duracion),
                [.. c.Cues.Where(q => q.Activo).Select(q => new Marca(q, Tc.Parse(q.Desfase))).OrderBy(q => q.Desfase.Segundos(30))]))
            .OrderBy(t => t.Inicio.Segundos(30))];
        // editar en vivo nunca dispara nada por sí solo
        if (Ultimo is not { } u) return;
        var t = Buscar(u);
        Actual = t?.C.Id;
        _hechos.Clear();
        if (t is not null) foreach (var q in Pasados(t, u)) _hechos.Add(q.Cue.Id);
        CueActual = t is null ? null : Pasados(t, u).LastOrDefault()?.Cue.Id;
    }

    private double Hora_(Tramo t, Marca q) => t.Inicio.Segundos(Fps) + q.Desfase.Segundos(Fps);
    private IEnumerable<Marca> Pasados(Tramo t, double ahora) => t.Cues.Where(q => Hora_(t, q) <= ahora + 1e-6);

    private (double Inicio, double Fin) Ventana(int i)
    {
        var t = _tramos[i];
        double a = t.Inicio.Segundos(Fps);
        double b = a + (t.Duracion?.Segundos(Fps)
                        ?? Math.Max(DuracionMaxima, t.Cues.Length == 0 ? 0 : t.Cues[^1].Desfase.Segundos(Fps) + 60));
        if (i + 1 < _tramos.Length) b = Math.Min(b, _tramos[i + 1].Inicio.Segundos(Fps));
        return (a, b);
    }

    /// <summary>Segundo en que termina una canción activa.</summary>
    public double? FinDe(string id) => Array.FindIndex(_tramos, t => t.C.Id == id) is >= 0 and var i ? Ventana(i).Fin : null;

    private Tramo? Buscar(double t)
    {
        for (int i = _tramos.Length - 1; i >= 0; i--)
        {
            var (a, b) = Ventana(i);
            if (t >= a - 1e-6) return t < b - 1e-6 ? _tramos[i] : null;
        }
        return null;
    }

    private static string Nombre(Cancion c, Cue q) => q.Nombre == "" || q.Nombre == c.Nombre ? c.Nombre : $"{c.Nombre}, {q.Nombre}";

    public Proximo? Siguiente()
    {
        if (Ultimo is not { } u || SinSenal) return null;
        for (int i = 0; i < _tramos.Length; i++)
        {
            var (_, fin) = Ventana(i);
            if (fin <= u) continue;
            foreach (var q in _tramos[i].Cues)
                if (Hora_(_tramos[i], q) is var a && a > u && a < fin)
                    return new(Nombre(_tramos[i].C, q.Cue), q.Cue.Targets, q.Cue.Id, a - u);
        }
        return null;
    }

    public void Pulso(double reloj)
    {
        if (SinSenal || reloj - _previoReloj <= Perdida) return;
        SinSenal = true;
        _seguidos = 0;
        Perdidas++;
        anotar(Nivel.Aviso, "Se perdió la señal SMPTE. No se lanza ni se detiene nada.");
    }

    private void Salto(Tc tc, double reloj)
    {
        Saltos++;
        if (reloj - _ultimoAvisoSalto < 1) return;
        _ultimoAvisoSalto = reloj;
        anotar(Nivel.Aviso, $"El SMPTE saltó de {Hora} a {tc}");
    }

    public void Cuadro(Tc tc, double reloj, int fps)
    {
        Pulso(reloj);
        if (fps > 0) Fps = fps;
        double t = tc.Segundos(Fps);
        double paso = t - (_previo ?? double.NegativeInfinity);
        if (_seguidos > 0 && paso > 0 && paso <= 4.5 / Fps)
        {
            _seguidos++;
            if (paso > 1.5 / Fps && !(tc.F == 2 && tc.S == 0)) Salto(tc, reloj);   // 00:02 es normal en drop-frame
        }
        else
        {
            if (_seguidos > 0 && !SinSenal) Salto(tc, reloj);
            _seguidos = 1;
        }
        (_previo, _previoReloj, Hora) = (t, reloj, tc);
        if (_seguidos < Math.Max(3, (int)Math.Round(Estable * Fps))) return;
        if (SinSenal)
        {
            SinSenal = false;
            anotar(Nivel.Info, $"Señal SMPTE estable en {tc} ({Fps} fps)");
        }
        bool atras = Ultimo is { } u && t < u - Retroceso;
        Ultimo = t;
        var tramo = Buscar(t);
        bool otra = tramo?.C.Id != Actual;
        if (otra && Actual is { } vieja) AlTerminar?.Invoke(vieja);
        if (otra || atras) _hechos.Clear();
        Actual = tramo?.C.Id;
        if (tramo is null) { CueActual = null; return; }

        List<Marca>? toca = null;
        foreach (var q in tramo.Cues)
        {
            if (Hora_(tramo, q) > t + 1e-6) break;
            CueActual = q.Cue.Id;
            if (_hechos.Add(q.Cue.Id)) (toca ??= []).Add(q);
        }
        if (_hechos.Count == 0) CueActual = null;
        if (toca is null && !(atras && !otra)) return;
        toca ??= [];
        string nombre = toca.Count == 0 ? tramo.C.Nombre : Nombre(tramo.C, toca[^1].Cue);
        if (Automatico)
            lanzar(new(nombre, [.. toca.SelectMany(q => q.Cue.Targets.Select(d => new Paso(d, q.Cue.Id, Math.Max(0, t - Hora_(tramo, q)))))],
                "automático", toca.Count > 1) { Cancion = tramo.C.Id, Atras = atras && !otra });
        else if (toca.Count > 0) anotar(Nivel.Aviso, $"BLOQUEADO: no se lanzó «{nombre}»");
    }

    public void ReiniciarConteo() => (Perdidas, Saltos) = (0, 0);
}
