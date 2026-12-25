using System.Windows;

namespace LanzadorSmpte;

public partial class NombreVentana : Hoja
{
    private readonly Action<string> _guardar;

    public NombreVentana(string titulo, string valor, Action<string> guardar)
    {
        _guardar = guardar;
        InitializeComponent();
        Encabezado.Text = titulo;
        Nombre.Text = valor;
    }

    private void AlGuardar(object s, RoutedEventArgs e)
    {
        try { _guardar(Nombre.Text); Close(); } catch (FormatException x) { Falla.Text = x.Message; }
    }
}
