using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LanzadorSmpte.Nucleo;

namespace LanzadorSmpte;

/// <summary>Enciende el servidor y decide qué tablets entran y qué pueden hacer.</summary>
public partial class PanelServidor : UserControl
{
    private const string Todas = "Todas las redes";
    private Servidor? _s;
    private (string Red, string Ip)[] _redes = [];
    private long _miradas = -10000;
    private bool _mirando, _llenando;
    private string? _huellaRedes, _huellaTablets;

    public PanelServidor() => InitializeComponent();

    public void Iniciar(Servidor? s) { _s = s; if (s is not null) Nombre.Text = s.Equipo; Pintar(); }

    private Brush B(string n) => (Brush)FindResource(n);

    public void Pintar()
    {
        if (_s is not { } s || !IsVisible && _huellaTablets is not null) return;
        var a = s.Ajustes;
        var dentro = s.Conectadas;
        Encendido.IsChecked = a.Encendido;
        Abierto.Visibility = a.Encendido ? Visibility.Visible : Visibility.Collapsed;
        Estado.Text = !a.Encendido ? "Apagado. CueLine no recibe nada por la red."
            : !s.Abierto || s.Estado != $"Atendiendo en el puerto {a.Puerto}" ? s.Estado
            : dentro.Length switch { 0 => "Encendido. Ninguna tablet conectada.", 1 => "Encendido. 1 tablet conectada.", var n => $"Encendido. {n} tablets conectadas." };
        Estado.Foreground = B(!a.Encendido ? "Suave" : s.Abierto ? "BienClaro" : "Aviso");
        BotonAgregar.IsEnabled = s.Abierto;

        string pin = s.Pin;
        CajaPin.Visibility = pin == "" || !a.Encendido ? Visibility.Collapsed : Visibility.Visible;
        BotonAgregar.Visibility = pin == "" ? Visibility.Visible : Visibility.Collapsed;
        if (pin != "") (Pin.Text, Vence.Text) = ($"{pin[..3]} {pin[3..]}", $"Vence en {s.PinSegundos / 60}:{s.PinSegundos % 60:00}");

        MirarRedes();
        string h = $"{a.Red}|{a.Puerto}|" + string.Join("|", _redes);
        if (h != _huellaRedes) { _huellaRedes = h; PintarRedes(a); }
        h = DateTime.Today + string.Join("|", a.Tablets.Select(t => $"{t.Id},{t.Nombre},{t.SoloVer},{t.Vista:yyyyMMddHHmm},{dentro.Any(d => d.Id == t.Id)}"));
        if (h != _huellaTablets) { _huellaTablets = h; PintarTablets(a, dentro); }
    }

    // preguntarle a Windows por las redes puede tardar: va aparte
    private async void MirarRedes()
    {
        if (_mirando || Environment.TickCount64 - _miradas < 3000) return;
        _mirando = true;
        try { _redes = await Task.Run(() => Servidor.Redes().Where(r => !r.Ip.StartsWith("169.254.")).ToArray()); }
        finally { (_mirando, _miradas) = (false, Environment.TickCount64); }
    }

    private void PintarRedes(AjustesServidor a)
    {
        _llenando = true;
        string[] nombres = [Todas, .. _redes.Select(r => r.Red).Append(a.Red).Where(r => r != "").Distinct()];
        Redes.ItemsSource = nombres;
        Redes.SelectedItem = a.Red == "" ? Todas : a.Red;
        _llenando = false;
        Direcciones.Children.Clear();
        foreach (var r in _redes.Where(r => a.Red == "" || r.Red == a.Red))
        {
            string ip = $"{r.Ip}:{a.Puerto}";
            var copiar = new Button { Content = "Copiar", Margin = new Thickness(8, 0, 0, 0) };
            copiar.Click += (_, _) => Intentar(() => { try { Clipboard.SetText(ip); copiar.Content = "Copiado"; } catch (System.Runtime.InteropServices.ExternalException) { throw new FormatException("Windows no dejó copiar. Intenta otra vez."); } });
            DockPanel.SetDock(copiar, Dock.Right);
            var texto = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texto.Children.Add(new TextBlock { Text = ip, FontFamily = (FontFamily)FindResource("Numeros"), FontSize = 15 });
            if (a.Red == "") texto.Children.Add(new TextBlock { Text = r.Red, Foreground = B("Suave"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            Direcciones.Children.Add(new DockPanel { Margin = new Thickness(0, 4, 0, 4), Children = { copiar, texto } });
        }
        if (Direcciones.Children.Count == 0) Direcciones.Children.Add(new TextBlock { Text = "Esta red no está conectada.", Foreground = B("Aviso") });
    }

    private void PintarTablets(AjustesServidor a, (string Id, string Nombre, string Ip)[] dentro)
    {
        Lista.Children.Clear();
        SinTablets.Visibility = a.Tablets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var t in a.Tablets)
        {
            bool esta = dentro.Any(d => d.Id == t.Id);
            var permiso = new Button { Content = t.SoloVer ? "Solo ver" : "Control completo", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            permiso.Click += (_, _) => Opciones(t);
            System.Windows.Automation.AutomationProperties.SetName(permiso, $"Permiso de {t.Nombre}");
            DockPanel.SetDock(permiso, Dock.Right);
            var texto = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texto.Children.Add(new TextBlock { Text = t.Nombre, TextTrimming = TextTrimming.CharacterEllipsis });
            texto.Children.Add(new TextBlock { Text = esta ? "Conectada" : Vista(t.Vista), Foreground = B(esta ? "BienClaro" : "Suave"), FontSize = 12 });
            Lista.Children.Add(new DockPanel { Margin = new Thickness(0, 6, 0, 6), Children = { permiso, texto } });
        }
    }

    private static string Vista(DateTime d) => (DateTime.Today - d.Date).Days switch { 0 => $"Vista hoy, {d:HH:mm}", 1 => "Vista ayer", _ => $"Vista el {d:dd/MM/yyyy}" };

    private void Opciones(LanzadorSmpte.Nucleo.Tablet t)
    {
        if (Window.GetWindow(this) is not MainWindow v) return;
        v.Ventanas.Menu(t.Nombre,
        [
            ((t.SoloVer ? "" : "✓ ") + "Control completo", () => _s!.Permitir(t.Id, false)),
            ((t.SoloVer ? "✓ " : "") + "Solo ver", () => _s!.Permitir(t.Id, true)),
            ("-", () => { }),
            ("Quitar esta tablet", () =>
            {
                if (AvisoVentana.Preguntar(v, $"¿Quitar {t.Nombre}?", "Para volver a entrar necesitará un PIN nuevo.", true, "Cancelar", "Quitar") == "Quitar") _s!.Olvidar(t.Id);
            })
        ], x => Decir(x));
    }

    private void Decir(string? x) => (Falla.Text, Falla.Visibility) = (x ?? "", x is null ? Visibility.Collapsed : Visibility.Visible);

    private void Intentar(Action hacer)
    {
        Decir(null);
        try { hacer(); } catch (FormatException x) { Decir(x.Message); }
        Pintar();
    }

    private void AlEncender(object s, RoutedEventArgs e) => Intentar(() =>
    {
        bool si = Encendido.IsChecked == true;
        if (!si && _s!.Conectadas.Length > 0 && AvisoVentana.Preguntar(Window.GetWindow(this), "¿Apagar el servidor?", "Las tablets conectadas se desconectan. El show sigue igual en este computador.", true, "Cancelar", "Apagar") != "Apagar") return;
        if (!si) _s!.DejarDeAgregar();
        _s!.Encender(si);
        if (si) Decir(null);
    });

    private void AlAgregar(object s, RoutedEventArgs e) => Intentar(() => _s!.Agregar());
    private void AlCancelar(object s, RoutedEventArgs e) => Intentar(() => _s!.DejarDeAgregar());
    internal void AlNombrar(object s, RoutedEventArgs e) { _s?.Nombrar(Nombre.Text); if (_s is not null) Nombre.Text = _s.Equipo; }
    private void AlTeclaNombre(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { AlNombrar(s, e); e.Handled = true; } }

    private void AlElegirRed(object s, SelectionChangedEventArgs e)
    {
        if (_llenando || Redes.SelectedItem is not string r) return;
        Intentar(() => _s!.Configurar(_s.Ajustes.Puerto, r == Todas ? "" : r));
    }
}
