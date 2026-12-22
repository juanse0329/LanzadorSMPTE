namespace LanzadorSmpte.Nucleo;

public enum Nivel { Info, Bien, Aviso, Error }

public sealed record Destino
{
    public string Kind { get; init; } = "clip";     // clip, column, group
    public string Name { get; init; } = "";
    public string Parent { get; init; } = "";       // nombre del grupo, si Kind = group
    public long? Id { get; init; }
}

public sealed record Cue
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; init; } = "";
    public string Start { get; init; } = "";
    public string? End { get; init; }
    public List<Destino> Targets { get; init; } = [];
}

/// <summary>Decide qué cue toca. No conoce el audio ni Arena. No es seguro entre hilos: lo protege Monitor.</summary>
public sealed class Motor(Action<Cue> lanzar, Action<Nivel, string> anotar)
{
    public const double Perdida = 0.5;     // segundos sin cuadros = sin señal
    public const double Retroceso = 2;     // retroceso que cuenta como "reiniciaron la canción"

    private sealed record Tramo(Cue Cue, Tc Inicio, Tc? Fin);
    private Tramo[] _tramos = [];
    private double? _previo;
    private double _previoReloj;
    private int _seguidos;

    public int Fps { get; private set; } = 30;
    public bool Automatico { get; set; }
    public double Estable { get; set; } = 0.3;
    public double DuracionMaxima { get; set; } = 600;
    public bool SinSenal { get; private set; } = true;
    public Tc? Hora { get; private set; }
    public double? Ultimo { get; private set; }
    public string? Actual { get; private set; }
    public int Perdidas { get; private set; }
    public int Saltos { get; private set; }

    public void PonerCues(IEnumerable<Cue> cues)
    {
        _tramos = [.. cues.Select(c => new Tramo(c, Tc.Parse(c.Start), string.IsNullOrWhiteSpace(c.End) ? null : Tc.Parse(c.End)))
                          .OrderBy(t => t.Inicio.Segundos(30))];
        // editar la lista en vivo nunca dispara nada por sí solo
        if (Ultimo is { } u) Actual = Buscar(u)?.Id;
    }

    public (double Inicio, double Fin) Ventana(int i)
    {
        double a = _tramos[i].Inicio.Segundos(Fps);
        double b = _tramos[i].Fin?.Segundos(Fps) ?? a + DuracionMaxima;
        if (i + 1 < _tramos.Length) b = Math.Min(b, _tramos[i + 1].Inicio.Segundos(Fps));
        return (a, b);
    }

    public double FinDe(string id) => Ventana(Array.FindIndex(_tramos, t => t.Cue.Id == id)).Fin;

    private Cue? Buscar(double t)
    {
        for (int i = _tramos.Length - 1; i >= 0; i--)
        {
            var (a, b) = Ventana(i);
            if (t >= a - 1e-6) return t < b - 1e-6 ? _tramos[i].Cue : null;
        }
        return null;
    }

    public (Cue? Cue, double Falta) Siguiente()
    {
        if (Ultimo is { } u && !SinSenal)
            foreach (var t in _tramos)
                if (t.Inicio.Segundos(Fps) is var a && a > u) return (t.Cue, a - u);
        return (null, 0);
    }

    public void Pulso(double reloj)
    {
        if (SinSenal || reloj - _previoReloj <= Perdida) return;
        SinSenal = true;
        _seguidos = 0;
        Perdidas++;
        anotar(Nivel.Aviso, "Se perdió la señal SMPTE. No se lanza ni se detiene nada.");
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
            if (paso > 1.5 / Fps && !(tc.F == 2 && tc.S == 0)) Saltos++;   // 00:02 es normal en drop-frame
        }
        else
        {
            if (_seguidos > 0 && !SinSenal) Saltos++;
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
        var cue = Buscar(t);
        bool cambio = cue?.Id != Actual;
        Actual = cue?.Id;
        if (cue is null || !(cambio || atras)) return;
        if (Automatico) lanzar(cue);
        else anotar(Nivel.Aviso, $"BLOQUEADO: no se lanzó «{cue.Name}»");
    }

    public void ReiniciarConteo() => (Perdidas, Saltos) = (0, 0);
}
