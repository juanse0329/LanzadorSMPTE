using System.Windows;

namespace LanzadorSmpte;

public partial class NombreVentana : Window
{
    private readonly Action<string> _guardar;

    public NombreVentana(string titulo, string valor, Action<string> guardar)
    {
        _guardar = guardar;
        InitializeComponent();
        Efectos.Barra(this);
        Title = titulo;
        Nombre.Text = valor;
        Loaded += (_, _) => { Nombre.Focus(); Nombre.SelectAll(); };
    }

    private void AlGuardar(object s, RoutedEventArgs e)
    {
        try { _guardar(Nombre.Text); Close(); } catch (FormatException x) { Falla.Text = x.Message; }
    }
}
