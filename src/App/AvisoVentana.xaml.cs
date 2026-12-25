using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LanzadorSmpte;

/// <summary>Avisos y preguntas con el estilo de la app, en lugar de los de Windows.</summary>
public partial class AvisoVentana : Window
{
    private string? _elegido;

    /// <summary>La última respuesta es la principal. Si hay más de una, la primera es para arrepentirse y responde también a Esc.</summary>
    public AvisoVentana(string titulo, string texto, bool cuidado, params string[] respuestas)
    {
        InitializeComponent();
        (Titulo.Text, Texto.Text) = (titulo, texto);
        if (cuidado) Linea.Fill = (Brush)FindResource("Aviso");
        for (int i = 0; i < respuestas.Length; i++)
        {
            // de derecha a izquierda, para que la principal quede en la esquina
            int k = respuestas.Length - 1 - i;
            bool principal = i == 0, salir = k == 0 && respuestas.Length > 1;
            string r = respuestas[k];
            var b = new Button { Content = r, IsDefault = principal, IsCancel = k == 0, Margin = new Thickness(salir ? 0 : 10, 0, 0, 0), Padding = new Thickness(principal ? 22 : 14, 7, principal ? 22 : 14, 7) };
            if (principal) b.Style = (Style)FindResource("BotonLleno");
            DockPanel.SetDock(b, salir ? Dock.Left : Dock.Right);
            b.Click += (_, _) => { _elegido = r; Close(); };
            Botones.Children.Add(b);
        }
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove(); };
    }

    /// <summary>Devuelve la respuesta elegida, o nada si se cerró sin elegir.</summary>
    public static string? Preguntar(Window? dueno, string titulo, string texto, bool cuidado, params string[] respuestas)
    {
        // dentro de la app sale del botón; fuera de ella, en una ventana aparte
        if (dueno is MainWindow { IsVisible: true } app) return app.Ventanas.Preguntar(titulo, texto, cuidado, respuestas);
        var a = new AvisoVentana(titulo, texto, cuidado, respuestas);
        if (dueno is { IsVisible: true }) a.Owner = dueno; else a.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        a.ShowDialog();
        return a._elegido;
    }

    public static void Decir(Window? dueno, string titulo, string texto) => Preguntar(dueno, titulo, texto, false, "Entendido");
}
