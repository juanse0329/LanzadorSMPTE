using System.Windows;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

public partial class CancionVentana : Hoja
{
    private static readonly string[] Paleta = ["#5FD38A", "#4DB6E5", "#7C8CF8", "#C77DFF", "#F472B6", "#FF7B6E", "#F2B84B", "#C5D24B", "#A0A9B0"];
    private readonly Control _c;
    private readonly Cancion _antes;
    private readonly bool _nueva;

    public CancionVentana(Control control, Cancion? cancion)
    {
        _c = control;
        _antes = cancion ?? new Cancion { Inicio = "", Color = Paleta[control.Show.Canciones.Count % (Paleta.Length - 1)] };
        _nueva = cancion is null;
        InitializeComponent();
        Encabezado.Text = cancion is null ? "Agregar canción" : "Editar canción";
        Nombre.Text = _antes.Nombre;
        Inicio.Text = _antes.Inicio;
        if (_antes.Duracion is { Length: > 0 } d) Fin.Text = Tc.Parse(_antes.Inicio).Mas(Tc.Parse(d), Fps).ToString();
        var colores = Paleta.Contains(_antes.Color) ? Paleta : [_antes.Color, .. Paleta];
        Colores.ItemsSource = colores.Select(MainWindow.Pincel).ToArray();
        Colores.SelectedIndex = Array.IndexOf(colores, _antes.Color);
        Colores.Tag = colores;
        Activa.IsChecked = _antes.Activa;
    }

    private int Fps => _c.Monitor.Estado().Fps;

    // Al cambiar el inicio de una canción que ya existe, el final y los cues se mueven con ella.
    private void AlCambiarHora(object s, RoutedEventArgs e)
    {
        if (Nota is null || _antes.Cues.Count == 0) return;
        bool cambio = Inicio.Text.Trim() != _antes.Inicio;
        Nota.Visibility = cambio ? Visibility.Visible : Visibility.Collapsed;
        Nota.Text = $"Los cues de esta canción ({_antes.Cues.Count}) se moverán con ella. En Arena, cambia también la hora SMPTE de sus videos: la app no puede hacerlo.";
        if (_antes.Duracion is { Length: > 0 } d)
            try { Fin.Text = Tc.Parse(Inicio.Text).Mas(Tc.Parse(d), Fps).ToString(); } catch (FormatException) { }
    }

    private void AlUsarHora(object s, RoutedEventArgs e) { if (_c.Monitor.Estado().Reloj is { } h) Inicio.Text = h.ToString(); }

    private void AlGuardar(object s, RoutedEventArgs e)
    {
        try
        {
            var a = Tc.Parse(Inicio.Text);
            string? dura = null;
            if (Fin.Text.Trim() != "")
            {
                var b = Tc.Parse(Fin.Text);
                if (b.Segundos(30) <= a.Segundos(30)) throw new FormatException("La hora final debe ser mayor que la inicial.");
                dura = b.Menos(a, Fps).ToString();
            }
            // se parte de la versión guardada, por si algo cambió mientras la ventana estaba abierta
            var hoy = _c.Show.Canciones.FirstOrDefault(c => c.Id == _antes.Id);
            if (!_nueva && (hoy is null || (hoy.Nombre, hoy.Inicio, hoy.Duracion, hoy.Color, hoy.Activa) != (_antes.Nombre, _antes.Inicio, _antes.Duracion, _antes.Color, _antes.Activa)) && !CueVentana.Choque(this, hoy is null, "la canción")) return;
            var baseC = hoy ?? _antes;
            _c.GuardarCancion(baseC with { Nombre = Nombre.Text.Trim(), Inicio = a.ToString(), Duracion = dura,
                Color = ((string[])Colores.Tag)[Math.Max(0, Colores.SelectedIndex)], Activa = Activa.IsChecked == true });
            Close();
        }
        catch (FormatException x) { Falla.Text = x.Message; }
    }
}
