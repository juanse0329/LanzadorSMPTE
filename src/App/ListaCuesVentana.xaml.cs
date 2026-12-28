using LanzadorSmpte.Nucleo;

namespace LanzadorSmpte;

/// <summary>Los cues de una canción que no está sonando. Si empieza a sonar algo, se cierra sola: manda el show.</summary>
public partial class ListaCuesVentana : Hoja
{
    public ListaCuesVentana(MainWindow app, Cancion c, Func<FilaCue[]> leer)
    {
        var filas = leer();
        InitializeComponent();
        Titulo.Text = c.Nombre;
        Aviso.Text = $"No está sonando. Empieza en {c.Inicio}";
        Ayuda.Text = filas.Length == 0 ? "Esta canción no tiene cues." : "Mantén presionado Lanzar para hacerlo a mano";
        Rodillo.MaxHeight = Math.Max(160, app.ActualHeight * .58);
        var lista = new System.Collections.ObjectModel.ObservableCollection<Fila>();
        void Poner(FilaCue[] fs) => Fila.Igualar(lista, Array.ConvertAll(fs, f => (f.Cue.Id, (object)f, Array.Empty<(string, object)>())));
        Poner(filas);
        Cues.ItemsSource = lista;
        AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new System.Windows.RoutedEventHandler((_, e) => { if (app.AlAlternarVivo(e)) Poner(leer()); }));
        AddHandler(BotonSostenido.SostenidoEvent, new System.Windows.RoutedEventHandler(app.AlSostener));
    }
}

/// <summary>Un cue de la línea de tiempo: qué hace, y lanzarlo a mano.</summary>
public sealed class FichaCue : Hoja
{
    public FichaCue(MainWindow app, Cancion c, FilaCue f, Nucleo.Control control)
    {
        var p = new System.Windows.Controls.StackPanel();
        Content = p;
        p.Children.Add(new System.Windows.Controls.TextBlock { Text = f.Nombre, Style = (System.Windows.Style)app.FindResource("TituloVentana"), TextWrapping = System.Windows.TextWrapping.Wrap, Margin = new(0, 0, 0, 8) });
        foreach (var l in f.Detalles) p.Children.Add(new System.Windows.Controls.TextBlock { Text = l.Texto, Foreground = l.Color, FontSize = 15, TextWrapping = System.Windows.TextWrapping.Wrap });
        var lanzar = new BotonSostenido { Content = "Mantén presionado para lanzar", Margin = new(0, 18, 0, 10), Height = 50, IsEnabled = f.Listo };
        lanzar.Sostenido += (_, e) => { e.Handled = true; Close(); control.LanzarManual(c, f.Cue); };
        p.Children.Add(lanzar);
        var fila = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        System.Windows.Controls.Button B(string t, Action a, System.Windows.Thickness m)
        {
            var b = new System.Windows.Controls.Button { Content = t, HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch, Padding = new(8, 11, 8, 11), Margin = m };
            b.Click += (_, _) => { Close(); a(); };
            return b;
        }
        fila.Children.Add(B(f.Cue.Activo ? "Desactivar" : "Activar", () => control.AlternarCue(c.Id, f.Cue.Id), new(0, 0, 5, 0)));
        fila.Children.Add(B("Cerrar", () => { }, new(5, 0, 0, 0)));
        p.Children.Add(fila);
    }
}
