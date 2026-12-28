namespace LanzadorSmpte.Nucleo;

public enum Nivel { Info, Bien, Aviso, Error }

public sealed record Destino
{
    /// <summary>clip, column, group (columna de un grupo), layer, layergroup, deck, composition o app.</summary>
    public string Kind { get; init; } = "clip";
    /// <summary>lanzar, seleccionar, limpiar, cambiar, apagar, poner; y de la app: esperar, bloquear, cue.</summary>
    public string Accion { get; init; } = "lanzar";
    public string Name { get; init; } = "";
    public string Parent { get; init; } = "";       // nombre del grupo, si Kind = group
    public long? Id { get; init; }
    /// <summary>Capa donde se vio por última vez. Ayuda si hay nombres repetidos.</summary>
    public long? Capa { get; init; }
    /// <summary>Los otros elementos que ya tenían este nombre. Si aparece uno que no está aquí, es este, que se movió.</summary>
    public long[]? Otros { get; init; }

    // Solo si Accion = poner
    public string? Ruta { get; init; }
    /// <summary>Cómo se muestra el control: "Transform, Scale".</summary>
    public string? Control { get; init; }
    public double? Numero { get; init; }
    public string? Texto { get; init; }
    /// <summary>Cómo se muestra el valor: "120 %".</summary>
    public string? Muestra { get; init; }
    /// <summary>Duración de la transición, o de la espera.</summary>
    public double Segundos { get; init; }
    /// <summary>Al terminar la canción: volver al valor original o, si lanza un video, cerrarlo.</summary>
    public bool Volver { get; init; }
    /// <summary>Segundos que queda activa, contados desde que empieza. Cero = hasta que otra la cambie, o hasta el final si Volver.</summary>
    public double Activa { get; init; }
    /// <summary>Lo que tarda un control en volver al valor que tenía. Cero = de golpe.</summary>
    public double Vuelve { get; init; }

    /// <summary>Hay que deshacerla en algún momento.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Termina => Volver || Activa > 0;

    private string Regreso => (Activa > 0 ? $", por {Activa:0.##} s, y volver" : Volver ? ", y volver al final" : "") + (Termina && Vuelve > 0 ? $" en {Vuelve:0.##} s" : "");

    public string Describir() => Accion switch
    {
        "lanzar" => Activa > 0 ? $"lanzar por {Activa:0.##} s" : Volver ? "lanzar, y cerrar al terminar" : "lanzar",
        "seleccionar" => "seleccionar",
        "limpiar" => "limpiar",
        "cambiar" => "cambiar a este deck",
        "apagar" => "apagar todo",
        "poner" => $"{Control} a {Muestra}" + (Segundos > 0 ? $" en {Segundos:0.##} s" : "") + Regreso,
        "esperar" => $"esperar {Segundos:0.##} s",
        "bloquear" => "bloquear el automático",
        "cue" => $"ejecutar «{Name}»",
        _ => Accion
    };
}

public sealed record Cue
{
    public string Id { get; init; } = Nuevo();
    public string Nombre { get; init; } = "";
    /// <summary>Tiempo desde el inicio de la canción.</summary>
    public string Desfase { get; init; } = "00:00:00:00";
    public bool Activo { get; init; } = true;
    public List<Destino> Targets { get; init; } = [];
    /// <summary>Marcado al grabar y todavía sin acciones: no se lanza ni cuenta para el automático.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Pendiente => Targets.Count == 0;

    /// <summary>Lo que tarda en completarse: su transición más larga, contando las esperas. Un segundo si es inmediato.</summary>
    public double Dura(Func<string, Cue?> buscar)
    {
        double espera = 0, total = 1;
        foreach (var d in Targets)
        {
            if (d.Accion == "esperar") espera += d.Segundos;
            total = Math.Max(total, espera + (d.Activa > 0 ? d.Activa : d.Accion == "poner" ? d.Segundos : d.Accion == "cue" ? buscar(d.Texto ?? "")?.Dura(_ => null) ?? 0 : 0));
        }
        return total;
    }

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

/// <summary>Todo lo de un show: sus canciones, cues y acciones. Solo una está en uso.</summary>
public sealed record Escena
{
    public string Id { get; init; } = Cue.Nuevo();
    public string Nombre { get; init; } = "Escena 1";
    public List<Cancion> Canciones { get; init; } = [];
    /// <summary>Si tiene un deck, al llamar la escena se cambia a él en Arena.</summary>
    public Destino? Deck { get; init; }
}

/// <summary>Tamaño y lugar de la vista acoplada. Las distancias se miden desde la esquina inferior derecha de Arena.</summary>
public sealed record Vista
{
    public bool Abierta { get; init; }
    public bool Acoplada { get; init; } = true;
    public double Ancho { get; init; } = 380;
    public double Alto { get; init; } = 420;
    public int Derecha { get; init; } = 12;
    public int Abajo { get; init; } = 36;
    public double Escala { get; init; } = 1;
}

/// <summary>Lo que hay que lanzar, en orden. Reconstruir = son varios cues pasados y solo importa el resultado final.</summary>
public sealed record Lanzamiento(string Nombre, IReadOnlyList<Paso> Pasos, string Motivo, bool Reconstruir)
{
    public string Cancion { get; init; } = "";
    /// <summary>La canción se devolvió: hay que deshacer los valores que cambiaron cues posteriores.</summary>
    public bool Atras { get; init; }
    /// <summary>Segundo del SMPTE en que se decidió. Nulo si fue a mano: el tiempo lo cuenta el computador.</summary>
    public double? Hora { get; init; }
    /// <summary>Es la continuación de un cue, después de una espera.</summary>
    public bool Diferido { get; init; }
    /// <summary>Volvió la señal: se ponen otra vez los controles, sin relanzar videos.</summary>
    public bool SoloControles { get; init; }
    public IEnumerable<Destino> Targets => Pasos.Select(p => p.D);
}

/// <summary>Una acción y cuántos segundos hace que debió ocurrir su cue.</summary>
public sealed record Paso(Destino D, string Cue, double Hace);
public sealed record Proximo(string Nombre, IReadOnlyList<Destino> Targets, string Id, double Falta);
