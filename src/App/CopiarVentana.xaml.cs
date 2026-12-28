using System.Windows;
using System.Windows.Controls;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

/// <summary>Copia un cue a una o varias canciones.</summary>
public partial class CopiarVentana : Hoja
{
    private readonly Control _c;
    private readonly Cue _cue;

    public CopiarVentana(Control c, string cancion, Cue cue)
    {
        (_c, _cue) = (c, cue);
        InitializeComponent();
        Encabezado.Text = cue.Nombre == "" ? "Copiar el cue" : $"Copiar «{cue.Nombre}»";
        Ayuda.Text = $"Queda a +{cue.Desfase} del inicio de cada canción, con las mismas acciones.";
        foreach (var x in Control.Ordenadas(c.Show.Canciones.Where(x => x.Id != cancion), c.Show.Orden))
        {
            bool cabe = c.Cabe(x, cue.Desfase);
            var caja = new CheckBox { Tag = x, IsEnabled = cabe, Margin = new Thickness(0, 5, 0, 5), Content = x.Nombre + (cabe ? "" : ", termina antes: no cabe") + (x.Activa ? "" : ", desactivada") };
            caja.Click += (_, _) => Contar();
            Lista.Children.Add(caja);
        }
        if (Lista.Children.Count == 0) Falla.Text = "No hay otras canciones en esta escena.";
    }

    private IEnumerable<string> Elegidas => Lista.Children.OfType<CheckBox>().Where(x => x.IsChecked == true).Select(x => ((Cancion)x.Tag).Id);

    /// <summary>Las elegidas siguen elegidas aunque la búsqueda las esconda: por eso el botón dice cuántas son.</summary>
    private void Contar()
    {
        int van = Elegidas.Count();
        BotonCopiar.IsEnabled = van > 0;
        BotonCopiar.Content = van > 1 ? $"Copiar a {van}" : "Copiar";
    }

    private void AlFiltrar(object s, RoutedEventArgs e)
    {
        bool hay = false;
        foreach (var x in Lista.Children.OfType<CheckBox>())
        {
            bool si = Control.Coincide((Cancion)x.Tag, Busca.Text);
            x.Visibility = si ? Visibility.Visible : Visibility.Collapsed;
            hay |= si;
        }
        Ninguna.Visibility = hay || Lista.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AlCopiar(object s, RoutedEventArgs e) => MainWindow.Intentar(Falla, () => { _c.CopiarCue(_cue, [.. Elegidas]); Close(); });
}
