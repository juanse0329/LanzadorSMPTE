namespace LanzadorSmpte.Nucleo;

/// <summary>Decide qué toca según la hora. No conoce el audio ni Arena. No es seguro entre hilos: lo protege Monitor.</summary>
public sealed class Motor(Action<Lanzamiento> lanzar, Action<Nivel, string> anotar)
{
    public const double Perdida = 0.5;     // segundos sin cuadros = sin señal
    public const double Gracia = 5;        // segundos sin señal para volver al estado inicial: un corte breve no se nota
    public const double Pausa = 10;        // segundos sin señal para dejar de mostrar la canción
    public const double Retroceso = 0.2;   // cualquier retroceso real es un cambio de reloj

    private sealed record Marca(Cue Cue, Tc Desfase);
    private sealed record Tramo(Cancion C, Tc Inicio, Tc? Duracion, Marca[] Cues);
    private Tramo[] _tramos = [];
    private readonly HashSet<string> _hechos = [];
    private double? _previo;
    private double _previoReloj, _ultimoAvisoSalto = double.NegativeInfinity;
    private int _seguidos;
    private bool _devuelto = true;

    /// <summary>Avisa que se salió de una canción, antes de lanzar lo que sigue. Verdadero si llegó a su final; falso si el reloj saltó.</summary>
    public Action<string, bool>? AlTerminar { get; set; }
    /// <summary>Avisa que el reloj se detuvo.</summary>
    public Action? AlDetenerse { get; set; }
    /// <summary>Avisa de un salto y dice si fue pequeño: uno grande suele ser un cambio de canción.</summary>
    public Action<Tc, bool>? AlSaltar { get; set; }
    public int Fps { get; set; } = 30;
    public bool Automatico { get; set; }
    public double Estable { get; set; } = 0.3;
    public double DuracionMaxima { get; set; } = 600;
    public bool SinSenal { get; private set; } = true;
    public Tc? Hora { get; private set; }
    public double? Ultimo { get; private set; }
    public string? Actual { get; private set; }
    public string? CueActual { get; private set; }
    /// <summary>Cambia cada vez que entra un cue, aunque sea el mismo.</summary>
    public int Vuelta { get; private set; }
    /// <summary>El cue actual llegó estando bloqueado: no se lanzó.</summary>
    public bool CueBloqueado { get; private set; }
    private double _cueHora;
    public double CueHace => Math.Max(0, (Ultimo ?? 0) - _cueHora);
    public bool EnPausa(double reloj) => SinSenal && reloj - _previoReloj > Pausa;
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
        double quieto = reloj - _previoReloj;
        if (!_devuelto && quieto > Gracia)
        {
            _devuelto = true;
            AlDetenerse?.Invoke();
        }
        if (SinSenal || quieto <= Perdida) return;
        SinSenal = true;
        _seguidos = 0;
        Perdidas++;
        anotar(Nivel.Aviso, "Se perdió la señal SMPTE. Los videos siguen como están.");
    }

    private void Salto(Tc tc, double reloj, bool pequeno)
    {
        Saltos++;
        if (reloj - _ultimoAvisoSalto < 1) return;
        _ultimoAvisoSalto = reloj;
        anotar(Nivel.Aviso, $"El SMPTE saltó de {Hora} a {tc}");
        AlSaltar?.Invoke(tc, pequeno);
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
            // 00:02 es normal en drop-frame. Antes de tener señal estable es el arranque de la canción, no un salto
            if (paso > 1.5 / Fps && !(tc.F == 2 && tc.S == 0) && !SinSenal) Salto(tc, reloj, true);
        }
        else
        {
            if (_seguidos > 0 && !SinSenal) Salto(tc, reloj, paso is > 0 and < 1);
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
        bool adelanto = Ultimo is { } v && t > v + Estable + 0.5;
        bool regreso = _devuelto && Ultimo is not null;
        _devuelto = false;
        Ultimo = t;
        var tramo = Buscar(t);
        bool otra = tramo?.C.Id != Actual;
        if (otra && Actual is { } vieja) AlTerminar?.Invoke(vieja, !atras && !adelanto);
        if (otra || atras) _hechos.Clear();
        Actual = tramo?.C.Id;
        if (tramo is null) { CueActual = null; return; }

        List<Marca>? toca = null;
        foreach (var q in tramo.Cues)
        {
            if (Hora_(tramo, q) > t + 1e-6) break;
            CueActual = q.Cue.Id;
            _cueHora = Hora_(tramo, q);
            if (_hechos.Add(q.Cue.Id)) (toca ??= []).Add(q);
        }
        if (_hechos.Count == 0) CueActual = null;
        if (regreso && !otra && !atras && Automatico)
        {
            // el reloj se había detenido y los controles volvieron a su original: se ponen como iban
            // van todos los cues que ya pasaron: el que reemplazó a otro también cuenta para saber qué quedaba puesto
            var antes = tramo.Cues.Where(q => _hechos.Contains(q.Cue.Id) && toca?.Contains(q) != true && Hora_(tramo, q) <= t).ToArray();
            if (antes.Any(q => q.Cue.Targets.Any(d => d.Accion != "lanzar" || d.Termina))) lanzar(new(tramo.C.Nombre, Pasos(tramo, antes, t), "volvió la señal", true) { Cancion = tramo.C.Id, Hora = t, SoloControles = true });
        }
        if (toca is null && !(atras && !otra)) return;
        if (toca is not null || atras) (Vuelta, CueBloqueado) = (Vuelta + 1, !Automatico);
        toca ??= [];
        string nombre = toca.Count == 0 ? tramo.C.Nombre : Nombre(tramo.C, toca[^1].Cue);
        if (Automatico)
            lanzar(new(nombre, Pasos(tramo, toca, t),
                "automático", toca.Count > 1) { Cancion = tramo.C.Id, Hora = t, Atras = atras && !otra });
        else if (toca.Count > 0) anotar(Nivel.Aviso, $"BLOQUEADO: no se lanzó «{nombre}»");
    }

    private Paso[] Pasos(Tramo tramo, IEnumerable<Marca> cues, double t) =>
        [.. cues.SelectMany(q => q.Cue.Targets.Select(d => new Paso(d, q.Cue.Id, Math.Max(0, t - Hora_(tramo, q)))))];

    public void ReiniciarConteo() => (Perdidas, Saltos) = (0, 0);
}
