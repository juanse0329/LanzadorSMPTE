using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

public partial class CueVentana : Window
{
    private sealed record Elegido(Destino D)
    {
        public override string ToString() => $"{MainWindow.Tipo(D.Kind)}: {D.Name}" + (D.Parent == "" ? "" : $" ({D.Parent})");
    }

    private readonly Control _c;
    private readonly string _id;
    private readonly ObservableCollection<Elegido> _elegidos;

    public CueVentana(Control control, Cue? cue)
    {
        _c = control;
        _id = cue?.Id ?? new Cue().Id;
        _elegidos = [.. (cue?.Targets ?? []).Select(t => new Elegido(t))];
        InitializeComponent();
        Title = cue is null ? "Agregar cue" : "Editar cue";
        (Nombre.Text, Inicio.Text, Fin.Text) = (cue?.Name ?? "", cue?.Start ?? "", cue?.End ?? "");
        Elegidos.ItemsSource = _elegidos;
        Filtrar();
        Loaded += async (_, _) =>
        {
            Nombre.Focus();
            if (await _c.Arena.Actualizar()) Filtrar();      // lista fresca, por si movieron algo
        };
    }

    public void Mostrar(int tipo) => Tipo.SelectedIndex = tipo;
    private void AlFiltrar(object s, RoutedEventArgs e) { if (Opciones is not null) Filtrar(); }

    private void Filtrar()
    {
        string tipo = (string)((ComboBoxItem)Tipo.SelectedItem).Tag, q = Busca.Text.Trim();
        var comp = _c.Arena.Actual;
        Opciones.ItemsSource = comp?.Elementos.Where(x => x.Kind == tipo &&
            (x.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || x.Donde.Contains(q, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        Falla.Text = comp is null ? "Conecta Arena para ver sus videos." : "";
    }

    private void AlAnadir(object s, RoutedEventArgs e)
    {
        if (Opciones.SelectedItem is not Elemento x) return;
        if (_elegidos.Any(k => (k.D.Kind, k.D.Name, k.D.Parent, k.D.Id) == (x.Kind, x.Name, x.Parent, x.Id))) return;
        _elegidos.Add(new(new Destino { Kind = x.Kind, Name = x.Name, Parent = x.Parent, Id = x.Id }));
        int iguales = _c.Arena.Actual?.Elementos.Count(k => (k.Kind, k.Name, k.Parent) == (x.Kind, x.Name, x.Parent)) ?? 1;
        Falla.Text = iguales > 1 ? $"Hay {iguales} con el nombre «{x.Name}». Ponle uno distinto en Arena para que siempre se encuentre." : "";
    }

    private void AlQuitar(object s, RoutedEventArgs e) { if (Elegidos.SelectedItem is Elegido x) _elegidos.Remove(x); }
    private void AlUsarHora(object s, RoutedEventArgs e) { if (_c.Monitor.Estado().Hora is { } h) Inicio.Text = h.ToString(); }

    private void AlGuardar(object s, RoutedEventArgs e)
    {
        try
        {
            _c.GuardarCue(new Cue { Id = _id, Name = Nombre.Text.Trim(), Start = Inicio.Text, End = Fin.Text, Targets = [.. _elegidos.Select(x => x.D)] });
            Close();
        }
        catch (FormatException x) { Falla.Text = x.Message; }
    }
}
