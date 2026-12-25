using System.Windows;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

/// <summary>Afinar una marca: nombre, hora cuadro a cuadro y el paso a sus acciones.</summary>
public partial class AjusteVentana : Hoja
{
    private readonly Control _c;
    private readonly string _cancion;
    private readonly Cue _antes;
    private readonly Action<Cue> _acciones;
    private readonly Action _alBorrar;

    public AjusteVentana(Control control, string cancion, Cue cue, Action<Cue> acciones, Action alBorrar)
    {
        (_c, _cancion, _antes, _acciones, _alBorrar) = (control, cancion, control.BuscarCue(cue.Id) ?? cue, acciones, alBorrar);
        InitializeComponent();
        (Nombre.Text, Hora.Text) = (_antes.Nombre, _antes.Desfase);
        BotonAcciones.Content = _antes.Pendiente ? "Ponerle acciones…" : "Cambiar acciones…";
    }

    private void AlMover(object s, RoutedEventArgs e) => MainWindow.Intentar(Falla, () =>
    {
        int fps = _c.Monitor.Estado().Fps;
        string que = (string)((FrameworkElement)s).Tag;
        int cuadros = que.EndsWith('s') ? int.Parse(que[..^1]) * fps : int.Parse(que);
        Hora.Text = Tc.DeCuadros(Math.Max(0, Tc.Parse(Hora.Text).Cuadros(fps) + cuadros), fps).ToString();
    });

    private void Guardar(Action<Cue>? despues) => MainWindow.Intentar(Falla, () =>
    {
        // se parte de la versión guardada, por si algo cambió mientras la ventana estaba abierta
        var q = (_c.BuscarCue(_antes.Id) ?? _antes) with { Nombre = Nombre.Text.Trim(), Desfase = Tc.Parse(Hora.Text).ToString() };
        _c.GuardarCue(_cancion, q);
        Close();
        despues?.Invoke(q);
    });

    private void AlGuardar(object s, RoutedEventArgs e) => Guardar(null);
    private void AlAcciones(object s, RoutedEventArgs e) => Guardar(_acciones);
    private void AlBorrar(object s, RoutedEventArgs e) { _c.BorrarCue(_antes.Id); _alBorrar(); Close(); }
}
