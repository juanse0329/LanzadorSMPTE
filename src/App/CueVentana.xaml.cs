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
    private readonly Cue _antes;
    private bool _enlazando;
    private readonly ObservableCollection<Elegido> _elegidos;

    public CueVentana(Control control, string cancion, Cue? cue)
    {
        _c = control;
        _antes = cue ?? new Cue();
        _elegidos = [.. _antes.Targets.Select(t => new Elegido(t))];
        InitializeComponent();
        Title = cue is null ? "Agregar cue" : "Editar cue";
        Nombre.Text = _antes.Nombre;
        var lista = _c.Show.Canciones.OrderBy(c => Tc.Parse(c.Inicio).Segundos(30)).ToArray();
        Canciones.ItemsSource = lista;
        Canciones.SelectedItem = lista.First(c => c.Id == cancion);
        Desfase.Text = _antes.Desfase;
        Elegidos.ItemsSource = _elegidos;
        Filtrar();
        Loaded += async (_, _) =>
        {
            Nombre.Focus();
            if (await _c.Arena.Actualizar()) Filtrar();      // lista fresca, por si movieron algo
        };
    }

    private int Fps => _c.Monitor.Estado().Fps;
    private Tc InicioCancion => Tc.Parse(((Cancion)Canciones.SelectedItem).Inicio);

    // Las dos horas dicen lo mismo: al escribir en una se calcula la otra.
    private void Enlazar(Action f)
    {
        if (_enlazando || Canciones?.SelectedItem is null || Completa is null) return;
        _enlazando = true;
        try { f(); } catch (FormatException) { } finally { _enlazando = false; }
    }

    private void AlCambiarDesfase(object s, RoutedEventArgs e) => Enlazar(() => Completa.Text = InicioCancion.Mas(Tc.Parse(Desfase.Text), Fps).ToString());
    private void AlCambiarCompleta(object s, RoutedEventArgs e) => Enlazar(() => Desfase.Text = Tc.Parse(Completa.Text).Menos(InicioCancion, Fps).ToString());
    private void AlCambiarCancion(object s, RoutedEventArgs e) => AlCambiarDesfase(s, e);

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
        Falla.Text = "";
    }

    private void AlQuitar(object s, RoutedEventArgs e) { if (Elegidos.SelectedItem is Elegido x) _elegidos.Remove(x); }
    private void AlUsarHora(object s, RoutedEventArgs e) { if (_c.Monitor.Estado().Hora is { } h) Completa.Text = h.ToString(); }

    private void AlGuardar(object s, RoutedEventArgs e)
    {
        try
        {
            if (Tc.Parse(Completa.Text).Segundos(30) < InicioCancion.Segundos(30)) throw new FormatException("El cue no puede ir antes del inicio de la canción.");
            _c.GuardarCue(((Cancion)Canciones.SelectedItem).Id, _antes with { Nombre = Nombre.Text.Trim(), Desfase = Tc.Parse(Desfase.Text).ToString(), Targets = [.. _elegidos.Select(x => x.D)] });
            Close();
        }
        catch (FormatException x) { Falla.Text = x.Message; }
    }
}
