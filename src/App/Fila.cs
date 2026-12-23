using System.Collections.ObjectModel;
using System.ComponentModel;

namespace LanzadorSmpte;

/// <summary>
/// Una fila que se actualiza en su sitio. Si la lista se volviera a crear con cada aviso de Arena,
/// el llenado del cue empezaría de nuevo y se verían saltos.
/// </summary>
public sealed class Fila(string id, object v) : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs Cambio = new(nameof(V));
    public string Id { get; } = id;
    public object V { get; private set; } = v;
    public ObservableCollection<Fila> Hijas { get; } = [];
    public event PropertyChangedEventHandler? PropertyChanged;

    private void Poner(object v)
    {
        if (V.Equals(v)) return;
        V = v;
        PropertyChanged?.Invoke(this, Cambio);
    }

    /// <summary>Deja la lista como la nueva, conservando las filas que siguen.</summary>
    public static void Igualar(ObservableCollection<Fila> lista, IReadOnlyList<(string Id, object V, (string Id, object V)[] Hijas)> nueva)
    {
        for (int i = 0; i < nueva.Count; i++)
        {
            var (id, v, hijas) = nueva[i];
            int j = i;
            while (j < lista.Count && lista[j].Id != id) j++;
            if (j == lista.Count) lista.Insert(i, new Fila(id, v));
            else
            {
                if (j != i) lista.Move(j, i);
                lista[i].Poner(v);
            }
            Igualar(lista[i].Hijas, Array.ConvertAll(hijas, h => (h.Id, h.V, Array.Empty<(string, object)>())));
        }
        while (lista.Count > nueva.Count) lista.RemoveAt(lista.Count - 1);
    }
}
