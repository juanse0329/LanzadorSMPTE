namespace LanzadorSmpte.Nucleo;

public enum Nivel { Info, Bien, Aviso, Error }

public sealed record Destino
{
    public string Kind { get; init; } = "clip";     // clip, column, group
    public string Name { get; init; } = "";
    public string Parent { get; init; } = "";       // nombre del grupo, si Kind = group
    public long? Id { get; init; }
    /// <summary>Capa donde se vio por última vez. Ayuda si hay nombres repetidos.</summary>
    public long? Capa { get; init; }
    /// <summary>Los otros elementos que ya tenían este nombre. Si aparece uno que no está aquí, es este, que se movió.</summary>
    public long[]? Otros { get; init; }
}

public sealed record Cue
{
    public string Id { get; init; } = Nuevo();
    public string Nombre { get; init; } = "";
    /// <summary>Tiempo desde el inicio de la canción.</summary>
    public string Desfase { get; init; } = "00:00:00:00";
    public bool Activo { get; init; } = true;
    public List<Destino> Targets { get; init; } = [];
    public static string Nuevo() => Guid.NewGuid().ToString("N")[..8];
}

public sealed record Cancion
{
    public string Id { get; init; } = Cue.Nuevo();
    public string Nombre { get; init; } = "";
    public string Color { get; init; } = "#5FD38A";
    public string Inicio { get; init; } = "00:00:00:00";
    public string? Duracion { get; init; }
    public bool Activa { get; init; } = true;
    public bool Plegada { get; init; }
    public List<Cue> Cues { get; init; } = [];
}

/// <summary>Lo que hay que lanzar, en orden. Reconstruir = son varios cues pasados y solo importa el resultado final.</summary>
public sealed record Lanzamiento(string Nombre, IReadOnlyList<Destino> Targets, string Motivo, bool Reconstruir);
public sealed record Proximo(string Nombre, IReadOnlyList<Destino> Targets, string Id, double Falta);
