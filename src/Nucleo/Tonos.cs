using System.Globalization;

namespace LanzadorSmpte.Nucleo;

public static class Tonos
{
    /// <summary>El blanco de la app.</summary>
    public const string Blanco = "#F1F6F3";

    /// <summary>
    /// El color de la cuenta regresiva: el de la canción, aclarado hasta que se lea bien sobre fondo oscuro.
    /// Si la canción es roja, naranja o amarilla queda blanco, para que no parezca una falla ni un aviso.
    /// </summary>
    public static string Cuenta(string cancion)
    {
        string h = cancion.TrimStart('#');
        if (h.Length is not (6 or 8) || !int.TryParse(h[^6..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int n)) return Blanco;
        double[] c = [(n >> 16 & 255) / 255.0, (n >> 8 & 255) / 255.0, (n & 255) / 255.0];
        double alto = c.Max(), rango = alto - c.Min();
        if (alto > 0 && rango / alto > .25)
        {
            double giro = 60 * (alto == c[0] ? ((c[1] - c[2]) / rango + 6) % 6 : alto == c[1] ? (c[2] - c[0]) / rango + 2 : (c[0] - c[1]) / rango + 4);
            if (giro is >= 345 or < 65) return Blanco;
        }
        for (int paso = 3; paso <= 10; paso++)
        {
            double[] x = [.. c.Select(v => v + (1 - v) * paso / 10)], l = [.. x.Select(v => v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4))];
            if (.2126 * l[0] + .7152 * l[1] + .0722 * l[2] >= .4) return "#" + string.Concat(x.Select(v => $"{(int)Math.Floor(v * 255 + .5):X2}"));
        }
        return Blanco;
    }
}
