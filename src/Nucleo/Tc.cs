using System.Text.RegularExpressions;

namespace LanzadorSmpte.Nucleo;

/// <summary>Una hora de timecode: horas, minutos, segundos y cuadros.</summary>
public readonly partial record struct Tc(int H, int M, int S, int F)
{
    [GeneratedRegex(@"^(\d{1,2}):(\d{1,2}):(\d{1,2})(?:[:;.](\d{1,2}))?$")]
    private static partial Regex Forma();

    public static Tc Parse(string? texto)
    {
        var m = Forma().Match((texto ?? "").Trim());
        if (!m.Success) throw new FormatException($"«{texto}» no es una hora válida. Usa HH:MM:SS:FF.");
        int G(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value) : 0;
        var t = new Tc(G(1), G(2), G(3), G(4));
        if (t.H > 23 || t.M > 59 || t.S > 59 || t.F > 29)
            throw new FormatException($"«{texto}» está fuera de rango.");
        return t;
    }

    public double Segundos(int fps) => H * 3600 + M * 60 + S + (double)F / fps;

    public long Cuadros(int fps) => (H * 3600L + M * 60 + S) * fps + F;

    public static Tc DeCuadros(long c, int fps)
    {
        c = ((c % (86400L * fps)) + 86400L * fps) % (86400L * fps);
        int s = (int)(c / fps);
        return new(s / 3600, s / 60 % 60, s % 60, (int)(c % fps));
    }

    public Tc Mas(Tc otro, int fps) => DeCuadros(Cuadros(fps) + otro.Cuadros(fps), fps);
    public Tc Menos(Tc otro, int fps) => DeCuadros(Cuadros(fps) - otro.Cuadros(fps), fps);

    public override string ToString() => $"{H:00}:{M:00}:{S:00}:{F:00}";
}
