using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LanzadorSmpte;

/// <summary>Contenido de una ventana interior. Se cierra a sí mismo.</summary>
public class Hoja : UserControl
{
    internal Ventanas.Capa? Suya;
    public void Close() => Suya?.Cerrar();
    protected void AlCancelar(object s, RoutedEventArgs e) => Close();
    /// <summary>Teclas propias de esta ventana. Verdadero si la usó.</summary>
    public virtual bool Tecla(KeyEventArgs e) => false;

    /// <summary>1 si es deshacer, -1 si es rehacer y 0 si no es ninguna, o si es para el texto que se está escribiendo.</summary>
    public static int Deshace(KeyEventArgs e)
    {
        int que = (Keyboard.Modifiers, e.Key) switch
        {
            (ModifierKeys.Control, Key.Z) => 1,
            (ModifierKeys.Control, Key.Y) or (ModifierKeys.Control | ModifierKeys.Shift, Key.Z) => -1,
            _ => 0
        };
        return que != 0 && Keyboard.FocusedElement is TextBox t && (que > 0 ? t.CanUndo : t.CanRedo) ? 0 : que;
    }
}

/// <summary>
/// Ventanas y menús que salen del botón que los abre, quedan cerca de él y vuelven a él al cerrarse. Lo de atrás
/// queda difuminado: es una foto pequeña que se toma una sola vez, así que mientras están abiertas no cuesta nada.
/// </summary>
public sealed class Ventanas(Grid raiz)
{
    private static readonly Resorte Sale = new(.82, 380);
    private const double Aire = 10, Margen = 14;
    private readonly List<Capa> _pila = [];
    private Rect? _origen;

    /// <summary>El botón principal de una ventana: el que responde a Enter.</summary>
    public static readonly DependencyProperty PrincipalProperty = DependencyProperty.RegisterAttached("Principal", typeof(bool), typeof(Ventanas), new PropertyMetadata(false));
    public static bool GetPrincipal(DependencyObject o) => (bool)o.GetValue(PrincipalProperty);
    public static void SetPrincipal(DependencyObject o, bool v) => o.SetValue(PrincipalProperty, v);

    public bool Hay => _pila.Exists(c => !c.Cerrada);
    public bool HayGrande => _pila.Exists(c => !c.Cerrada && c.Grande);

    /// <summary>Recuerda el botón que se acaba de usar: de ahí sale la próxima ventana.</summary>
    public void Usado(DependencyObject? o)
    {
        for (; o is not null && o != raiz; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
            if (o is ButtonBase b)
            {
                // las opciones de un menú desaparecen con él: sigue valiendo el botón que abrió el menú
                if (b.Tag as string != "opcion" && raiz.IsAncestorOf(b)) _origen = b.TransformToAncestor(raiz).TransformBounds(new Rect(b.RenderSize));
                return;
            }
    }

    public void Origen(Rect r) => _origen = r;

    public Capa Abrir(FrameworkElement contenido, double ancho, bool grande = false, bool suelta = false, Rect? origen = null)
    {
        foreach (var vieja in _pila.Where(c => c.Cerrada).ToArray()) vieja.Quitar();
        var c = new Capa(this, contenido, ancho, grande, suelta, origen ?? _origen);
        if (contenido is Hoja h) h.Suya = c;
        _pila.Add(c);
        c.Mostrar();
        return c;
    }

    public void CerrarTodo() { foreach (var c in _pila.ToArray()) c.Cerrar(); }

    /// <summary>Atiende Esc y Enter en la ventana de encima.</summary>
    public bool Tecla(KeyEventArgs e)
    {
        if (_pila.LastOrDefault(c => !c.Cerrada) is not { } c) return false;
        if (c.Hoja?.Tecla(e) == true) return true;
        if (e.Key == Key.Escape && !(Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true } or ComboBoxItem)) { c.Cerrar(); return true; }
        if (e.Key == Key.Enter && Keyboard.FocusedElement is not (ButtonBase or ComboBox or ComboBoxItem or ListBoxItem) && c.Principal() is { IsEnabled: true } b)
        {
            b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));
            return true;
        }
        return false;
    }

    /// <summary>Un menú cerca del botón. Un renglón con «-» es una separación.</summary>
    public void Menu(string? titulo, IEnumerable<(string Texto, Action Hacer)> opciones, Action<string> alFallar)
    {
        var lista = new StackPanel();
        Capa? c = null;
        if (titulo is not null) lista.Children.Add(new TextBlock { Text = titulo, Style = (Style)raiz.FindResource("TituloVentana"), Margin = new Thickness(12, 6, 12, 10) });
        foreach (var (texto, hacer) in opciones)
        {
            if (texto == "-") { lista.Children.Add(new Border { Height = 1, Margin = new Thickness(12, 6, 12, 6), Background = (Brush)raiz.FindResource("Linea") }); continue; }
            var b = new Button { Style = (Style)raiz.FindResource(texto.StartsWith("Borrar") || texto.StartsWith("Quitar esta") ? "OpcionPeligro" : "Opcion"), Content = new TextBlock { Text = texto, TextTrimming = TextTrimming.CharacterEllipsis } };
            b.Click += (_, _) => { c!.Cerrar(); try { hacer(); } catch (FormatException x) { alFallar(x.Message); } };
            lista.Children.Add(b);
        }
        c = Abrir(lista, 400, suelta: true);
        c.Relleno(8);
    }

    /// <summary>Pregunta y espera la respuesta, sin detener la app. La última respuesta es la principal; la primera, la de arrepentirse.</summary>
    public string? Preguntar(string titulo, string texto, bool cuidado, string[] respuestas)
    {
        string? elegido = null;
        var hoja = new StackPanel();
        hoja.Children.Add(new TextBlock { Text = titulo, Style = (Style)raiz.FindResource("TituloVentana"), TextWrapping = TextWrapping.Wrap });
        hoja.Children.Add(new TextBlock { Text = texto, Foreground = (Brush)raiz.FindResource("Suave"), TextWrapping = TextWrapping.Wrap, FontSize = 15, LineHeight = 22, Margin = new Thickness(0, 8, 0, 20) });
        var fila = new UniformGrid { Rows = 1 };
        hoja.Children.Add(fila);
        Capa? c = null;
        for (int i = 0; i < respuestas.Length; i++)
        {
            string r = respuestas[i];
            bool principal = i == respuestas.Length - 1;
            var b = new Button { Content = r, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(i == 0 ? 0 : 5, 0, principal ? 0 : 5, 0), Padding = new Thickness(10, 10, 10, 10) };
            if (principal) { b.Style = (Style)raiz.FindResource(r == "Borrar" ? "BotonPeligro" : "BotonLleno"); b.Padding = new Thickness(10); SetPrincipal(b, true); }
            b.Click += (_, _) => { elegido = r; c!.Cerrar(); };
            fila.Children.Add(b);
        }
        c = Abrir(hoja, respuestas.Length > 2 ? 520 : 460, suelta: !cuidado);
        var espera = new DispatcherFrame();
        c.AlCerrar += () => espera.Continue = false;
        Dispatcher.PushFrame(espera);
        return elegido;
    }

    /// <summary>Foto de lo que se ve, a un cuarto de tamaño y difuminada.</summary>
    private BitmapSource Foto()
    {
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        const double k = .25;
        int w = Math.Max(4, (int)(raiz.ActualWidth * k)), h = Math.Max(4, (int)(raiz.ActualHeight * k));
        var foto = new RenderTargetBitmap(w, h, 96 * k, 96 * k, PixelFormats.Pbgra32);
        foto.Render(raiz);
        var a = new byte[w * h * 4];
        foto.CopyPixels(a, w * 4, 0);
        var b = new byte[a.Length];
        for (int vez = 0; vez < 3; vez++) { Correr(a, b, w, h, 4, w * 4, 4); Correr(b, a, h, w, w * 4, 4, 4); }
        for (int i = 3; i < a.Length; i += 4) a[i] = 255;
        var r = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, a, w * 4);
        r.Freeze();
        MsFoto = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        return r;
    }

    /// <summary>Lo que tardó la última foto. Lo miran las pruebas.</summary>
    public double MsFoto { get; private set; }

    /// <summary>Promedia cada punto con sus vecinos a lo largo de una línea. Tres pasadas equivalen a un difuminado suave.</summary>
    private static void Correr(byte[] de, byte[] a, int largo, int lineas, int paso, int salto, int radio)
    {
        int n = radio * 2 + 1;
        for (int l = 0; l < lineas; l++)
            for (int canal = 0; canal < 3; canal++)
            {
                int o = l * salto + canal, suma = 0;
                for (int i = -radio; i <= radio; i++) suma += de[o + Math.Clamp(i, 0, largo - 1) * paso];
                for (int i = 0; i < largo; i++)
                {
                    a[o + i * paso] = (byte)(suma / n);
                    suma += de[o + Math.Min(i + radio + 1, largo - 1) * paso] - de[o + Math.Max(i - radio, 0) * paso];
                }
            }
    }

    public sealed class Capa : Grid
    {
        private readonly Ventanas _v;
        private readonly FrameworkElement _contenido;
        private readonly Grid _placa = new();
        private readonly Border _dentro = new() { Padding = new Thickness(22) };
        private readonly ScaleTransform _escala = new();
        private readonly double _ancho;
        private readonly bool _suelta;
        private readonly Rect? _origen;
        private readonly IInputElement? _foco = Keyboard.FocusedElement;
        private readonly Rectangle _sombra = new() { Fill = new SolidColorBrush(Color.FromRgb(5, 9, 8)), Opacity = 0 };
        private bool _quitada, _abierta;
        public bool Grande { get; }
        internal Hoja? Hoja => _contenido as Hoja;
        public bool Cerrada { get; private set; }
        /// <summary>Se cerró, por el camino que sea. Llega antes de la animación.</summary>
        public event Action? AlCerrar;

        internal Capa(Ventanas v, FrameworkElement contenido, double ancho, bool grande, bool suelta, Rect? origen)
        {
            (_v, _contenido, _ancho, Grande, _suelta, _origen) = (v, contenido, ancho, grande, suelta, origen);
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetControlTabNavigation(this, KeyboardNavigationMode.Cycle);
        }

        public void Relleno(double d) => _dentro.Padding = new Thickness(d);

        internal void Mostrar()
        {
            var raiz = _v.RaizGrid;
            bool vidrio = Deslizador.Activo;
            Fondo.SetTextura(this, null);
            if (vidrio)
            {
                var foto = _v.Foto();
                var imagen = new Image { Source = foto, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(imagen, BitmapScalingMode.Linear);
                imagen.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190)));
                Children.Add(imagen);
                var textura = new ImageBrush(foto) { Stretch = Stretch.Fill };
                textura.Freeze();
                Fondo.SetTextura(_placa, textura);
                Fondo.SetRaiz(_placa, raiz);
            }
            _sombra.BeginAnimation(OpacityProperty, new DoubleAnimation(vidrio ? .5 : .72, TimeSpan.FromMilliseconds(190)));
            Children.Add(_sombra);

            _placa.Children.Add(new Cristal { Velo = .085, Brillo = .70 });
            // lo que va dentro de una ventana no lleva más láminas de vidrio
            Fondo.SetTextura(_dentro, null);
            if (Grande) _dentro.Child = _contenido;
            else
            {
                var s = new ScrollViewer { Content = _contenido, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
                Deslizador.SetSuave(s, true);
                _dentro.Child = s;
            }
            _placa.Children.Add(_dentro);
            _placa.RenderTransform = _escala;
            _placa.Opacity = 0;
            var lienzo = new Canvas();
            lienzo.Children.Add(_placa);
            Children.Add(lienzo);
            MouseLeftButtonDown += (_, e) => { if (_suelta && !_placa.IsMouseOver) Cerrar(); e.Handled = true; };
            SizeChanged += (_, _) => Colocar();
            _placa.SizeChanged += (_, _) => Colocar();
            raiz.Children.Add(this);
            Loaded += (_, _) => Dispatcher.BeginInvoke(Enfocar, DispatcherPriority.Input);
        }

        private void Enfocar()
        {
            if (Cerrada || IsKeyboardFocusWithin) return;
            // si hay algo que escribir, ahí; si no, a la ventana misma, para que ningún botón aparezca marcado
            if (Buscar<TextBox>(_contenido, t => t.IsVisible && t.IsEnabled) is { } campo) { campo.Focus(); campo.SelectAll(); return; }
            (Focusable, FocusVisualStyle) = (true, null);
            Focus();
        }

        private void Colocar()
        {
            double w = ActualWidth - Margen * 2, h = ActualHeight - Margen * 2;
            if (w < 50 || h < 50) return;
            _placa.MaxHeight = h;
            _placa.Width = Math.Min(_ancho, w);
            if (Grande) _placa.Height = Math.Min(h, 940);
            double pw = _placa.ActualWidth, ph = _placa.ActualHeight;
            if (pw < 1 || ph < 1) return;
            var o = _origen is { } r ? new Rect(r.X - Margen, r.Y - Margen, r.Width, r.Height) : new Rect(w / 2, h / 2, 0, 0);
            var en = Grande || _origen is null ? new Point((w - pw) / 2, (h - ph) / 2) : Junto(o, pw, ph, w, h);
            Canvas.SetLeft(_placa, Math.Round(en.X + Margen));
            Canvas.SetTop(_placa, Math.Round(en.Y + Margen));
            _escala.CenterX = o.X + o.Width / 2 - en.X;
            _escala.CenterY = o.Y + o.Height / 2 - en.Y;
            if (!_abierta) { _abierta = true; Crecer(); }
        }

        /// <summary>Debajo del botón, encima, a un lado o, si no cabe, donde menos lo tape. Nunca se sale.</summary>
        private static Point Junto(Rect o, double w, double h, double ancho, double alto)
        {
            double x = Math.Clamp(o.X + o.Width / 2 - w / 2, 0, Math.Max(0, ancho - w)), y = Math.Clamp(o.Y + o.Height / 2 - h / 2, 0, Math.Max(0, alto - h));
            if (o.Bottom + Aire + h <= alto) return new(x, Math.Max(0, o.Bottom + Aire));
            if (o.Top - Aire - h >= 0) return new(x, o.Top - Aire - h);
            if (o.Left - Aire - w >= 0) return new(o.Left - Aire - w, y);
            if (o.Right + Aire + w <= ancho) return new(o.Right + Aire, y);
            return new(x, y);
        }

        private void Crecer()
        {
            if (!Deslizador.Activo) { _placa.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(100))); return; }
            _placa.CacheMode = new BitmapCache();      // mientras crece se mueve una imagen, no se vuelve a dibujar
            _placa.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
            var a = Sale.Hacia(1, .1);
            a.Completed += (_, _) => { if (Cerrada) return; _placa.CacheMode = null; Cristal.Avisar(); };
            _escala.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            _escala.BeginAnimation(ScaleTransform.ScaleYProperty, Sale.Hacia(1, .1));
        }

        public void Cerrar()
        {
            if (Cerrada) return;
            Cerrada = true;
            IsHitTestVisible = false;
            AlCerrar?.Invoke();
            if (_foco is UIElement { IsVisible: true } f) f.Focus();
            var t = TimeSpan.FromMilliseconds(Deslizador.Activo ? 200 : 90);
            var va = new DoubleAnimation(0, t);
            va.Completed += (_, _) => Quitar();
            BeginAnimation(OpacityProperty, va);
            if (!Deslizador.Activo) return;
            _placa.CacheMode = new BitmapCache();
            var acelera = new QuadraticEase { EasingMode = EasingMode.EaseIn };
            _escala.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(.1, t) { EasingFunction = acelera });
            _escala.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.1, t) { EasingFunction = acelera });
        }

        internal void Quitar()
        {
            if (_quitada) return;
            _quitada = true;
            _v.RaizGrid.Children.Remove(this);
            _v._pila.Remove(this);
        }

        internal Button? Principal() => Buscar<Button>(_contenido, GetPrincipal);
        private static T? Buscar<T>(DependencyObject o, Func<T, bool> cual) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var h = VisualTreeHelper.GetChild(o, i);
                if (h is T b && cual(b)) return b;
                if (Buscar(h, cual) is { } x) return x;
            }
            return null;
        }
    }

    private Grid RaizGrid => raiz;
}
