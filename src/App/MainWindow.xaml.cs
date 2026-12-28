using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LanzadorSmpte.Nucleo;
using Microsoft.Win32;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

public sealed record Linea(string Texto, Brush Color, string Hora = "", Brush? ColorHora = null);
public sealed record FilaCue(string Cancion, Cue Cue, string Relativa, string Completa, string Nombre, Detalles Detalles, Avance? Avance, double Opacidad, Brush Menor)
{
    /// <summary>Tiene algo que lanzar.</summary>
    public bool Listo => !Cue.Pendiente;
    public string Alternar => Cue.Activo ? "Desactivar" : "Activar";
}
public sealed record FilaCancion(Cancion C, Brush Color, string Flecha, string Inicio, string Hasta, string Nombre, Linea Resumen, double Opacidad, Visibility Suena);

/// <summary>Lista de renglones que se compara por contenido, para no volver a dibujar lo que no cambió.</summary>
public sealed class Detalles(IEnumerable<Linea> l) : List<Linea>(l)
{
    public override bool Equals(object? o) => o is Detalles d && this.SequenceEqual(d);
    public override int GetHashCode() => Count;
}

public partial class MainWindow : Window
{
    private readonly Control _c;
    private readonly ServicioAudio _audio;
    private readonly Actualizador _version;
    private readonly DispatcherTimer _vigia = new() { Interval = TimeSpan.FromMinutes(5) };
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private int _notas = -1;
    private Nota? _ultimaNota;
    private readonly ObservableCollection<Linea> _registro = [];
    private readonly ObservableCollection<Fila> _filas = [];
    private static readonly Dictionary<string, Brush> Pinceles = [];
    private object? _huella;
    private readonly Escenario _escenario;
    private double _alturaPrevia;
    private string? _focoVisto;
    private int _vueltaVista = -1;

    private Brush B(string n) => (Brush)FindResource(n);

    public MainWindow(Control control, ServicioAudio audio, Actualizador version)
    {
        (_c, _audio, _version) = (control, audio, version);
        _escenario = new Escenario(control);
        InitializeComponent();
        Efectos.Barra(this);
        Ventanas = new Ventanas(Lienzo);
        Fondo.SetRaiz(Lienzo, Lienzo);
        Paisaje.Dueno = Lienzo;
        Paisaje.MostrarOnda(0);
        PonerEfectos(_c.Show.Efectos);
        PreviewMouseLeftButtonDown += (_, e) => Ventanas.Usado(e.OriginalSource as DependencyObject);
        Lista.ItemsSource = _filas;
        Registro.ItemsSource = _registro;
        var s = _c.Show;
        (Ip.Text, Puerto.Text, Estable.Text, Maximo.Text) = (s.ArenaHost, $"{s.ArenaPuerto}", $"{s.EstableMs}", $"{s.MaximoMinutos}");
        PanelEntrada.Iniciar(_c, _audio);
        PanelSimulador.Iniciar(_c, _audio);
        PanelServidor.Iniciar(App.Servidor);
        _reloj.Tick += (_, _) => Pintar();
        _reloj.Start();
        Pintar();
        Title = App.Nombre;
        TextoVersion.Text = $"{App.Nombre} {_version.Version}";
        _ = _version.Buscar();
        _vigia.Tick += (_, _) => _version.Vigilar();
        _vigia.Start();
        Closed += (_, _) => _vigia.Stop();
        Loaded += (_, _) => { if (s.Vista.Abierta) MostrarVista(true); };
        Closed += (_, _) => _vista?.Close();
    }

    // ---------- mostrar ----------
    public static string Duracion(double s) => s >= 60 ? $"{(int)s / 60} min {(int)s % 60:00} s" : $"{Math.Ceiling(s)} s";

    public static void PintarSenal(TextBlock donde, EstadoSmpte e, bool sim)
    {
        string t = e.SinSenal ? "●  Sin señal SMPTE" : sim ? $"●  Simulador, {e.Fps} fps" : $"●  Señal estable, {e.Fps} fps";
        if (donde.Text == t) return;
        donde.Text = t;
        donde.Foreground = (Brush)donde.FindResource(e.SinSenal ? "Suave" : sim ? "Aviso" : "Bien");
    }

    private void Pintar()
    {
        var e = _c.Monitor.Estado();
        bool sim = _c.Simulador.Encendido;
        _escenario.Actualizar(e);
        Paisaje.Cancion = _c.Show.Canciones.Find(c => c.Id == _escenario.Foco) is { } suena && Pincel(suena.Color) is SolidColorBrush { Color: var tono } ? tono : Fondo.Reposo;
        if (_escenario.Foco is not null) { _cues?.Cerrar(); _cues = null; }
        PanelEntrada.Pintar(e);
        PanelSimulador.Pintar();
        PanelServidor.Pintar();
        Hora.Text = e.Reloj?.ToString() ?? "--:--:--:--";
        Hora.Opacity = e.SinSenal ? .55 : 1;
        PintarSenal(Senal, e, sim);
        Ahora.Text = _c.Show.Canciones.FirstOrDefault(c => c.Id == _escenario.Foco)?.Nombre ?? (e.EnPausa ? "Reloj detenido" : "Fuera de las canciones");
        (Sigue.Text, En.Text, Falta.Text) = e.Siguiente is { } n ? ($"Sigue {n.Nombre}", " en ", Duracion(n.Falta)) : ("", "", "");
        Falta.Foreground = _c.Show.Canciones.Find(c => c.Id == _escenario.Foco) is { } deEsta ? Pincel(Tonos.Cuenta(deEsta.Color)) : B("Suave");
        if (_c.UltimoLanzamiento is { } u)
        {
            Ultimo.Text = $"{(u.Bien ? "Último lanzamiento" : "Falló")}: {u.Nombre}, {u.Hora:HH:mm:ss}";
            Ultimo.Foreground = u.Bien ? B("Suave") : B("Falla");
        }
        Armar.Tag = e.Automatico ? "Clic para bloquear" : "Clic para activar";
        if (_armado != e.Automatico) { Efectos.Armar(Armar, e.Automatico, _armado is not null); _armado = e.Automatico; }
        if (!e.SinSenal && !sim) CerrarIntro();      // si ya hay un show corriendo, la entrada no estorba

        var comp = _c.Arena.Actual;
        EstadoArena.Text = _c.Arena.Estado + (_c.Arena.Conectado && comp is not null
            ? $"\nDeck {comp.Deck}: {comp.Elementos.Count(x => x.Kind == "clip")} videos, {comp.Elementos.Count(x => x.Kind == "column")} columnas" : "");
        EstadoArena.Foreground = _c.Arena.Conectado ? B("Bien") : B("Falla");

        if (_notas != _c.VersionNotas)
        {
            _notas = _c.VersionNotas;
            // solo entran los renglones nuevos, arriba
            var notas = _c.Notas();
            int nuevas = _ultimaNota is null ? -1 : Array.FindIndex(notas, x => ReferenceEquals(x, _ultimaNota));
            if (nuevas < 0) { _registro.Clear(); nuevas = notas.Length; }
            for (int i = nuevas - 1; i >= 0; i--) _registro.Insert(0, Renglon(notas[i]));
            while (_registro.Count > notas.Length) _registro.RemoveAt(_registro.Count - 1);
            _ultimaNota = notas.FirstOrDefault();
        }
        EstadoVersion.Text = _version.Estado;
        BotonActualizar.Visibility = _version.HayNueva ? Visibility.Visible : Visibility.Collapsed;
        BotonActualizar.IsEnabled = BotonBuscar.IsEnabled = !_version.Ocupado;
        TituloApp.Text = _version.HayNueva ? "App ●" : "App";
        if (_version.HayNueva) TituloApp.Foreground = B("BienClaro"); else TituloApp.ClearValue(TextBlock.ForegroundProperty);
        EstadoVersion.Foreground = B(_version.HayNueva ? "BienClaro" : "Suave");
        BotonGuardar.IsEnabled = _c.SinGuardar;
        BotonGuardar.Content = _c.SinGuardar ? "● Guardar" : "Guardado";
        BotonGuardar.Foreground = B(_c.SinGuardar ? "Aviso" : "Suave");
        BotonGuardar.Background = _c.SinGuardar ? B("Boton") : Brushes.Transparent;
        BotonGuardar.BorderThickness = new Thickness(_c.SinGuardar ? 1 : 0);
        var huella = (_c.Show, comp, _escenario.Huella, e.Fps);
        if (!huella.Equals(_huella)) { _huella = huella; PintarCanciones(e, comp); Rodar(); }
    }

    private Linea Renglon(Nota x) => new(x.Texto, B(x.Nivel switch { Nivel.Bien => "Bien", Nivel.Aviso => "Aviso", Nivel.Error => "Falla", _ => "Texto" }),
        $"{x.Hora:HH:mm:ss}", B(x.Nivel switch { Nivel.Bien => "Bien", Nivel.Aviso => "Aviso", Nivel.Error => "Falla", _ => "Suave" }));

    public static string Tipo(string kind) => kind switch
    {
        "clip" => "Video", "column" => "Columna", "group" => "Columna de grupo", "layer" => "Capa", "layergroup" => "Grupo", "deck" => "Deck", _ => "Composición"
    };

    public static string Frase(Destino d, string nombre)
    {
        string hace = d.Describir();
        return d.Kind == "app" ? char.ToUpper(hace[0]) + hace[1..] : d.Kind == "composition" ? $"Composición: {hace}" : $"{Tipo(d.Kind)} «{nombre}»: {hace}";
    }

    public static Brush Pincel(string color)
    {
        if (Pinceles.TryGetValue(color, out var p)) return p;
        try { p = (Brush)new BrushConverter().ConvertFromString(color)!; } catch (Exception) { p = Brushes.Gray; }
        if (p.CanFreeze) p.Freeze();
        return Pinceles[color] = p;
    }

    /// <summary>Los cues de una canción como se muestran en cualquier lista, y cuántos tienen algo por revisar.</summary>
    public FilaCue[] FilasDe(Cancion c, EstadoSmpte e, Composicion? comp, out int malos)
    {
        var inicio = Tc.Parse(c.Inicio);
        int mal = 0;
        var filas = c.Cues.OrderBy(q => Tc.Parse(q.Desfase).Segundos(30)).Select(q =>
        {
            string color = q.Id == _escenario.Cue ? "SuaveClaro" : "Suave";
            return new FilaCue(c.Id, q, "+" + q.Desfase, inicio.Mas(Tc.Parse(q.Desfase), e.Fps).ToString(), (q.Nombre == "" ? "Cue" : q.Nombre) + (q.Activo ? "" : " (desactivado)"),
                new Detalles(q.Pendiente ? [new Linea("Sin acciones, por completar", B("Aviso"))] : q.Targets.Select(t =>
                {
                    var (el, falla) = Arena.Buscar(comp, t);
                    if (falla is not null) mal++;
                    return new Linea(Frase(t, el?.Visible ?? t.Name) + (falla is not null ? $". {char.ToUpper(falla[0])}{falla[1..]}" : t.Kind is "clip" or "column" or "group" ? $" ({el!.Donde})" : ""), B(falla is not null ? "Falla" : color));
                })), _escenario.Avance(q.Id), q.Activo ? 1 : 0.55, B(color));
        }).ToArray();
        malos = mal;
        return filas;
    }

    private readonly Dictionary<string, (Cancion C, Composicion? Comp, HashSet<string> Malos)> _fallas = [];

    /// <summary>Los cues con algo que no está en Arena. Se recuerda mientras no cambien la canción ni la composición.</summary>
    public HashSet<string> Fallas(Cancion c)
    {
        var comp = _c.Arena.Actual;
        if (_fallas.TryGetValue(c.Id, out var x) && ReferenceEquals(x.C, c) && ReferenceEquals(x.Comp, comp)) return x.Malos;
        HashSet<string> malos = comp is null ? [] : [.. c.Cues.Where(q => q.Targets.Exists(t => Arena.Buscar(comp, t).Item2 is not null)).Select(q => q.Id)];
        _fallas[c.Id] = (c, comp, malos);
        return malos;
    }

    private void PintarCanciones(EstadoSmpte e, Composicion? comp)
    {
        NombreEscena.Text = _c.Escena.Nombre;
        Vacio.Visibility = _c.Show.Canciones.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        // si empieza a sonar otra canción, la búsqueda se quita sola: en el show nada debe quedar escondido
        if (_escenario.Foco != _focoBusca) { _focoBusca = _escenario.Foco; if (_focoBusca is not null) _busca = ""; }
        var lista = Control.Ordenadas(_c.Show.Canciones, _c.Show.Orden).ToArray();
        if (_busca != "")
        {
            lista = Array.FindAll(lista, c => Control.Coincide(c, _busca));
            TextoBusca.Text = _busca;
            CuentaBusca.Text = lista.Length switch { 0 => "ninguna canción", 1 => "1 canción", var n => $"{n} canciones" };
        }
        AvisoBusca.Visibility = _busca != "" ? Visibility.Visible : Visibility.Collapsed;
        Fila.Igualar(_filas, lista.Select(c =>
        {
            var filas = FilasDe(c, e, comp, out int malos);
            int faltan = c.Cues.Count(q => q.Pendiente);
            string cuenta = filas.Length == 1 ? "1 cue" : $"{filas.Length} cues";
            string hasta = _c.Monitor.Con(m => m.FinDe(c.Id)) is { } f && (int)Math.Round(f) is var fin ? $"hasta {fin / 3600:00}:{fin / 60 % 60:00}:{fin % 60:00}" : "desactivada";
            return (c.Id, (object)new FilaCancion(c, Pincel(c.Color), _escenario.Abierta(c.Id) ? "▾" : "▸", c.Inicio, hasta, c.Nombre,
                malos > 0 && comp is not null ? new Linea($"{cuenta}, {malos} por revisar", B("Falla")) : new Linea(cuenta + (faltan > 0 ? $", {faltan} por completar" : ""), B(faltan > 0 ? "Aviso" : "Suave")),
                c.Activa ? 1 : 0.55, c.Id == _escenario.Foco ? Visibility.Visible : Visibility.Collapsed), _escenario.Abierta(c.Id) ? Array.ConvertAll(filas, f => (f.Cue.Id, (object)f)) : []);
        }).ToArray());
    }

    // ---------- buscar y ordenar ----------
    private string _busca = "";
    private string? _focoBusca;

    private void Buscar(string texto)
    {
        _busca = texto.TrimStart();
        var e = _c.Monitor.Estado();
        PintarCanciones(e, _c.Arena.Actual);
        if (_busca != "") Rodillo.ScrollToTop();
    }

    /// <summary>Se busca escribiendo, sin abrir nada. No cuenta si se escribe en un campo o en una lista desplegable.</summary>
    private bool PuedeBuscar => _finIntro is null && _pagina is null && !Ventanas.Hay &&
        System.Windows.Input.Keyboard.FocusedElement is not (System.Windows.Controls.Primitives.TextBoxBase or ComboBox or ComboBoxItem);

    protected override void OnPreviewTextInput(System.Windows.Input.TextCompositionEventArgs e)
    {
        if (PuedeBuscar && e.Text is [var x, ..] && (char.IsLetterOrDigit(x) || _busca != "" && !char.IsControl(x)))
        {
            Buscar(_busca + e.Text);
            e.Handled = true;
        }
        base.OnPreviewTextInput(e);
    }

    /// <summary>Teclas de una búsqueda en curso.</summary>
    private bool TeclaBusca(System.Windows.Input.Key k)
    {
        if (_busca == "" || !PuedeBuscar) return false;
        switch (k)
        {
            case System.Windows.Input.Key.Escape: Buscar(""); return true;
            case System.Windows.Input.Key.Back: Buscar(_busca[..^1]); return true;
            case System.Windows.Input.Key.Space: Buscar(_busca + " "); return true;      // que no oprima el último botón tocado
            default: return false;
        }
    }

    private void AlVerTodas(object s, RoutedEventArgs e) => Buscar("");

    private void AlOrden(object s, RoutedEventArgs e)
    {
        (string, Action) O(string texto, string como) => (texto + (_c.Show.Orden == como ? ", en uso" : ""), () => { _c.Ordenar(como); Rodillo.ScrollToTop(); });
        Menu(s, "Ordenar las canciones", O("Por hora SMPTE", "hora"), O("Por orden alfabético", "nombre"), O("Por duración", "duracion"));
    }

    // ---------- acciones ----------
    private void AlArmar(object s, RoutedEventArgs e) => _c.PonerAutomatico(!_c.Monitor.Estado().Automatico);
    private static FilaCue CueDe(object s) => (FilaCue)((Fila)((FrameworkElement)s).DataContext).V;
    private static Cancion CancionDe(object s) => ((FilaCancion)((Fila)((FrameworkElement)s).DataContext).V).C;
    private void AlLanzar(object s, RoutedEventArgs e) => _c.LanzarManual(_c.Show.Canciones.First(c => c.Id == CueDe(s).Cancion), CueDe(s).Cue);
    private void AlAgregar(object s, RoutedEventArgs e) => Ventanas.Abrir(new CancionVentana(_c, null), 540);
    private void AlAgregarCue(object s, RoutedEventArgs e) => Editar(CancionDe(s).Id, null);
    private void AlEditarCue(object s, RoutedEventArgs e) => Editar(CueDe(s).Cancion, CueDe(s).Cue);
    private void AlPlegar(object s, System.Windows.Input.MouseButtonEventArgs e) => _escenario.Alternar(CancionDe(s).Id);
    private void AlPlegarBoton(object s, RoutedEventArgs e) => _escenario.Alternar(CancionDe(s).Id);

    /// <summary>Ventanas y menús que se abren dentro de la app.</summary>
    public Ventanas Ventanas { get; }
    public void Editar(string cancion, Cue? cue) => Ventanas.Abrir(new CueVentana(_c, cancion, cue), 1080, grande: true);

    private bool Confirmar(string pregunta, string detalle, string si) => AvisoVentana.Preguntar(this, pregunta, detalle, true, "Cancelar", si) == si;

    private void Menu(object s, string? titulo, params (string Texto, Action Hacer)[] opciones)
    {
        Ventanas.Usado((DependencyObject)s);
        Ventanas.Menu(titulo, opciones, x => AvisoVentana.Decir(this, "No se pudo", x));
    }

    private void AlEscenas(object s, RoutedEventArgs e)
    {
        var a = _c.Escena;
        string Cuantas(Escena x) => x.Canciones.Count == 1 ? "1 canción" : $"{x.Canciones.Count} canciones";
        void Pedir(string titulo, string valor, Action<string> f) => Ventanas.Abrir(new NombreVentana(titulo, valor, f), 440);
        var opciones = _c.Show.Escenas.OrderBy(x => x.Nombre).Select(x => ($"{x.Nombre} ({Cuantas(x)})" + (x.Id == a.Id ? ", en uso" : ""), (Action)(() => LlamarEscena(x)))).ToList();
        opciones.Add(("-", () => { }));
        opciones.Add(("Nueva escena vacía…", () => { if (PuedeCambiar() && SalirDeEscena()) Pedir("Nueva escena vacía", "", n => _c.CrearEscena(n, false)); }));
        opciones.Add(("Guardar lo que ves como otra…", () => { if (PuedeCambiar()) Pedir("Guardar como otra escena", a.Nombre + " (copia)", n => _c.CrearEscena(n, true)); }));
        opciones.Add(("Cambiar el nombre…", () => Pedir("Nombre de la escena", a.Nombre, _c.NombrarEscena)));
        opciones.Add((a.Deck is { } d ? $"Dejar de cambiar al deck «{d.Name}» al llamarla" : "Al llamarla, cambiar al deck activo ahora", _c.AlternarDeck));
        foreach (var x in _c.Show.Escenas.Where(x => x.Id != a.Id).OrderBy(x => x.Nombre))
            opciones.Add(($"Borrar «{x.Nombre}»", () => { if (Confirmar($"¿Borrar «{x.Nombre}»?", $"La escena tiene {Cuantas(x)}. No se puede deshacer.", "Borrar")) _c.BorrarEscena(x.Id); }));
        Menu(s, "Escenas", [.. opciones]);
    }

    private bool PuedeCambiar() => _c.Monitor.Estado().SinSenal || Confirmar("¿Cambiar de escena?", "Está llegando SMPTE. La canción que suena no se lanza sola: se sigue desde el próximo cue.", "Cambiar");

    private void LlamarEscena(Escena x)
    {
        if (x.Id != _c.Escena.Id && PuedeCambiar() && SalirDeEscena()) _c.LlamarEscena(x.Id);
    }

    private void AlGuardarEscena(object s, RoutedEventArgs e) => _c.GuardarEscena();

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (_finIntro is not null) { CerrarIntro(); e.Handled = true; }
        else if (Ventanas.Hay) e.Handled = Ventanas.Tecla(e);
        else if (TeclaBusca(e.Key)) e.Handled = true;
        else if (_pagina is Grabar g && g.Tecla(e)) e.Handled = true;
        else if (e.Key == System.Windows.Input.Key.Escape && _pagina is not null) { if (_pagina is Grabar q) q.Salir(); else SalirDePagina(); e.Handled = true; }
        else if (_pagina is null && Hoja.Deshace(e) is not 0 and var d) { if (d > 0) _c.Deshacer(); else _c.Rehacer(); e.Handled = true; }
        else if (e.Key == System.Windows.Input.Key.F11) { if (_pagina is not null) PantallaCompleta(!EnPantallaCompleta); e.Handled = true; }
        else if (e.Key == System.Windows.Input.Key.S && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            if (_c.SinGuardar) _c.GuardarEscena();
            e.Handled = true;
        }
        if (!e.Handled && e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space) Ventanas.Usado(System.Windows.Input.Keyboard.FocusedElement as DependencyObject);
        base.OnPreviewKeyDown(e);
    }

    // ---------- En vivo y grabación ----------
    private UserControl? _pagina;
    private EnVivo? _vivo;
    private Ventanas.Capa? _cues;
    private (WindowStyle, WindowState, ResizeMode)? _antesDeLlenar;
    public UserControl? Pagina => _pagina;
    public bool EnPantallaCompleta => _antesDeLlenar is not null;

    private void AlEnVivo(object s, RoutedEventArgs e) => AbrirEnVivo();

    /// <summary>Se abre en la ventana como esté. Pantalla completa solo con su botón, o con F11 desde ahí.</summary>
    public void AbrirEnVivo()
    {
        _vivo ??= new EnVivo(this, _c, _escenario);
        Mostrar(_vivo);
    }

    public void AbrirGrabar(string cancion) => Mostrar(new Grabar(this, _c, _audio, cancion));

    private void Mostrar(UserControl p)
    {
        Paginas.Children.Clear();
        _pagina = p;
        Paginas.Children.Add(p);
        Panel.Visibility = Visibility.Hidden;
        Aparecer(p);
    }

    public void SalirDePagina()
    {
        if (_pagina is null) return;
        Ventanas.CerrarTodo();
        Paginas.Children.Clear();
        _pagina = null;
        PantallaCompleta(false);
        Panel.Visibility = Visibility.Visible;
        Aparecer(Panel);
    }

    private static void Aparecer(FrameworkElement x)
    {
        if (Deslizador.Activo) x.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
    }

    public void PantallaCompleta(bool si)
    {
        if (si == EnPantallaCompleta) return;
        if (si)
        {
            _antesDeLlenar = (WindowStyle, WindowState, ResizeMode);
            WindowState = WindowState.Normal;      // si ya estaba maximizada, Windows no vuelve a medirla
            (WindowStyle, ResizeMode) = (WindowStyle.None, ResizeMode.NoResize);
            WindowState = WindowState.Maximized;
        }
        else
        {
            var (estilo, estado, tamano) = _antesDeLlenar!.Value;
            _antesDeLlenar = null;
            WindowState = WindowState.Normal;
            (WindowStyle, ResizeMode) = (estilo, tamano);
            WindowState = estado;
        }
        _vivo?.PintarPantalla();
    }

    /// <summary>Un botón que se mantuvo presionado: lanza ese cue.</summary>
    public void AlSostener(object s, RoutedEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement { DataContext: Fila { V: FilaCue f } } || _c.Show.Canciones.Find(c => c.Id == f.Cancion) is not { } c) return;
        e.Handled = true;
        _c.LanzarManual(c, f.Cue);
    }

    /// <summary>El botón Activar o Desactivar de un cue en En vivo.</summary>
    public bool AlAlternarVivo(RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { Tag: "alternar", DataContext: Fila { V: FilaCue f } }) return false;
        e.Handled = true;
        _c.AlternarCue(f.Cancion, f.Cue.Id);
        return true;
    }

    /// <summary>Los cues de una canción que no está sonando.</summary>
    public void VerCues(Cancion c) => _cues = Ventanas.Abrir(new ListaCuesVentana(this, c, () => FilasDe(_c.Show.Canciones.Find(x => x.Id == c.Id) ?? c, _c.Monitor.Estado(), _c.Arena.Actual, out _)), 780, suelta: true);

    public void VerCue(Cancion c, Cue q, Rect origen)
    {
        if (FilasDe(c, _c.Monitor.Estado(), _c.Arena.Actual, out _).FirstOrDefault(f => f.Cue.Id == q.Id) is { } f) Ventanas.Abrir(new FichaCue(this, c, f, _c), 430, suelta: true, origen: origen);
    }

    // ---------- apariencia ----------
    private void AlEfectos(object s, RoutedEventArgs e)
    {
        bool si = ConEfectos.IsChecked == true;
        _c.Cambiar(h => h with { Efectos = si });
        PonerEfectos(si);
    }

    private void PonerEfectos(bool si)
    {
        ConEfectos.IsChecked = si;
        Deslizador.Activo = si;
        Paisaje.Activo = si;
        foreach (var r in new[] { Rodillo }) Deslizador.De(r)?.Desvanecer();
    }

    // ---------- registro ----------
    private void AlExportarRegistro(object s, RoutedEventArgs e)
    {
        int dias = _c.DiasDeRegistro().Length;
        void Guardar(bool todos)
        {
            // con saltos, el registro va comprimido junto con sus audios
            int audios = _c.RecortesDe(todos).Length;
            string tipo = audios > 0 ? "zip" : "txt";
            var d = new SaveFileDialog
            {
                Title = "Guardar registro", DefaultExt = tipo,
                Filter = audios > 0 ? "Registro y audio de los saltos (*.zip)|*.zip|Solo texto (*.txt)|*.txt" : "Texto (*.txt)|*.txt",
                FileName = (todos ? "CueLine registro completo" : $"CueLine registro {DateTime.Now:yyyy-MM-dd}") + "." + tipo
            };
            if (d.ShowDialog(this) != true) return;
            try
            {
                _c.ExportarRegistro(d.FileName, todos, $"{App.Nombre} {_version.Version}. Computador: {Environment.MachineName}");
                AvisoVentana.Decir(this, "Registro guardado", d.FileName.EndsWith(".zip") ? $"Quedó en la carpeta que elegiste, con el audio de {audios} salto{(audios == 1 ? "" : "s")}." : "Quedó en la carpeta que elegiste.");
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { AvisoVentana.Decir(this, "No se pudo exportar", x.Message); }
        }
        if (dias < 2) Guardar(true);
        else Menu(s, "Exportar registro", ("El de hoy", () => Guardar(false)), ($"Todos los días ({dias}) en un archivo", () => Guardar(true)));
    }

    /// <summary>Si hay cambios sin guardar, pregunta qué hacer. Falso si la persona prefiere quedarse.</summary>
    private bool SalirDeEscena()
    {
        if (!_c.SinGuardar) return true;
        switch (AvisoVentana.Preguntar(this, "¿Guardar los cambios?", $"La escena «{_c.Escena.Nombre}» tiene cambios sin guardar. Si no los guardas, volverá a como estaba la última vez.", true, "Cancelar", "No guardar", "Guardar"))
        {
            case "Guardar": _c.GuardarEscena(); return true;
            case "No guardar": _c.DescartarCambios(); return true;
            default: return false;
        }
    }

    /// <summary>Al empezar una canción la sube a la vista; al terminar, vuelve a donde estaba la lista.</summary>
    private void Rodar() => Escenario.Rodar(_escenario, Rodillo, Lista, _filas, ref _focoVisto, ref _alturaPrevia, ref _vueltaVista);

    private bool? _armado;

    // ---------- animación de entrada ----------
    private DispatcherTimer? _finIntro;

    /// <summary>Muestra la entrada mientras la app ya trabaja debajo. Un clic, una tecla o la llegada del SMPTE la cierran.</summary>
    public void ReproducirIntro(Action<string>? contar = null)
    {
        CapaIntro.Visibility = Visibility.Visible;
        CapaIntro.BeginAnimation(OpacityProperty, null);
        CapaIntro.Opacity = 1;
        // con efectos, los trazos se ven sobre el degradado de la app; sin ellos, sobre negro
        CapaIntro.Background = Paisaje.Activo ? Brushes.Transparent : Brushes.Black;
        if (Paisaje.Activo)
        {
            Panel.BeginAnimation(OpacityProperty, null);
            Panel.Opacity = 0;
            Paisaje.OcultarOnda();
        }
        // por si algo la detiene, la app no se queda esperando
        _finIntro = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _finIntro.Tick += (_, _) => { contar?.Invoke("cerrada por tiempo"); CerrarIntro(); };
        _finIntro.Start();
        Entrada.Empezar(t => { contar?.Invoke(t); CerrarIntro(); });
    }

    private void AlSaltarIntro(object s, System.Windows.Input.MouseButtonEventArgs e) => CerrarIntro();

    private void CerrarIntro()
    {
        if (_finIntro is null) return;
        _finIntro.Stop();
        _finIntro = null;
        Entrada.Detener();
        if (Paisaje.Activo)
        {
            // al final, la línea del logo aparece en el fondo y la app encima
            Paisaje.MostrarOnda(700);
            Panel.Opacity = 1;
            Panel.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(520)));
        }
        var a = Efectos.Hacia(0, 420);
        a.Completed += (_, _) => { CapaIntro.Visibility = Visibility.Collapsed; Entrada.Limpiar(); };
        CapaIntro.BeginAnimation(OpacityProperty, a);
    }

    private VistaVentana? _vista;
    public VistaVentana? Vista => _vista;
    private void AlVista(object s, RoutedEventArgs e) => MostrarVista(_vista is null);

    public void MostrarVista(bool si)
    {
        if (si == _vista is not null) return;
        if (si)
        {
            _vista = new VistaVentana(_c, this, _audio, _escenario);
            _vista.Closed += (_, _) => { _vista = null; BotonVista.Content = "Vista acoplada"; };
            _vista.Show();
            BotonVista.Content = "Cerrar vista";
        }
        else _vista!.Close();
        _c.Cambiar(h => h with { Vista = h.Vista with { Abierta = si } });
    }

    private void AlMasCancion(object s, RoutedEventArgs e)
    {
        var c = CancionDe(s);
        Menu(s, c.Nombre, ("Editar canción…", () => Ventanas.Abrir(new CancionVentana(_c, c), 540)),
            ("Grabar cues…", () => AbrirGrabar(c.Id)),
            ("Duplicar", () => _c.DuplicarCancion(c.Id)),
            (c.Activa ? "Desactivar" : "Activar", () => _c.GuardarCancion(c with { Activa = !c.Activa })),
            ("Borrar", () => { if (Confirmar($"¿Borrar «{c.Nombre}»?", c.Cues.Count == 1 ? "También se borra su cue." : $"También se borran sus {c.Cues.Count} cues.", "Borrar")) _c.BorrarCancion(c.Id); }));
    }

    private void AlMasCue(object s, RoutedEventArgs e)
    {
        var f = CueDe(s);
        Menu(s, f.Nombre, ("Editar cue…", () => Editar(f.Cancion, f.Cue)),
            (f.Cue.Activo ? "Desactivar" : "Activar", () => _c.AlternarCue(f.Cancion, f.Cue.Id)),
            ("Duplicar", () => _c.DuplicarCue(f.Cancion, f.Cue)),
            ("Copiar a otra canción…", () => Ventanas.Abrir(new CopiarVentana(_c, f.Cancion, f.Cue), 460)),
            ("Borrar", () => { if (Confirmar($"¿Borrar el cue «{f.Nombre}»?", "Se quita de la canción. Queda sin guardar hasta que guardes la escena.", "Borrar")) _c.BorrarCue(f.Cue.Id); }));
    }

    private void AlBuscarVersion(object s, RoutedEventArgs e) => _ = _version.Buscar();
    private void AlActualizar(object s, RoutedEventArgs e)
    {
        if (!_c.Monitor.Estado().SinSenal) { AvisoVentana.Decir(this, "Hay un show en curso", "Está llegando SMPTE. Actualiza cuando se detenga."); return; }
        if (SalirDeEscena() && Confirmar("¿Actualizar ahora?", "CueLine se cerrará y volverá a abrirse con la versión nueva.", "Actualizar")) _ = _version.Instalar();
    }

    private void AlImportar(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Title = "Importar canciones", Filter = "Show (*.json)|*.json" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            var (n, o) = _c.Importar(d.FileName);
            AvisoVentana.Decir(this, $"Canciones importadas: {n}", o > 0 ? $"Omitidas porque ya había una a la misma hora: {o}." : "Quedaron en la escena actual. Guárdala para conservarlas.");
        }
        catch (Exception x) when (x is IOException or JsonException or FormatException or UnauthorizedAccessException)
        { AvisoVentana.Decir(this, "No se pudo importar", x.Message); }
    }

    private void AlExportar(object s, RoutedEventArgs e)
    {
        var d = new SaveFileDialog { Title = "Guardar copia del show", Filter = "Show (*.json)|*.json", FileName = $"show {DateTime.Now:yyyy-MM-dd}.json" };
        if (d.ShowDialog(this) != true) return;
        try { Archivo.Guardar(d.FileName, _c.Show); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        { AvisoVentana.Decir(this, "No se pudo exportar", x.Message); }
    }

    internal static int Entero(TextBox t, string que, int min, int max) =>
        int.TryParse(t.Text, out int v) && v >= min && v <= max ? v : throw new FormatException($"{que}: escribe un número entre {min} y {max}.");

    internal static void Intentar(TextBlock falla, Action f)
    {
        try { falla.Text = ""; f(); } catch (FormatException x) { falla.Text = x.Message; }
    }

    private async void AlLeerArena(object s, RoutedEventArgs e)
    {
        if (!await _c.Arena.Actualizar()) _c.Anotar(Nivel.Error, "Arena no respondió al leer la composición");
    }

    private void AlDevolver(object s, RoutedEventArgs e) => _ = _c.DevolverControles();

    private void AlAjustes(object s, RoutedEventArgs e) => Intentar(FallaAjustes, () =>
    {
        string ip = Ip.Text.Trim();
        if (Uri.CheckHostName(ip) == UriHostNameType.Unknown) throw new FormatException("La IP de Arena no es válida.");
        int puerto = Entero(Puerto, "Puerto", 1, 65535), est = Entero(Estable, "Señal estable", 100, 5000), max = Entero(Maximo, "Duración máxima", 1, 240);
        _c.Cambiar(h => h with { ArenaHost = ip, ArenaPuerto = puerto, EstableMs = est, MaximoMinutos = max });
    });

    private bool _cerrando;

    protected override void OnClosing(CancelEventArgs e)
    {
        var x = _c.Monitor.Estado();
        if (_cerrando) { e.Cancel = true; base.OnClosing(e); return; }      // ya se está preguntando
        _cerrando = true;
        if (Ventanas.HayGrande && !Capturas.Activas && !Confirmar("¿Cerrar sin guardar el cue?", "Estás editando un cue. Lo que no hayas guardado se pierde.", "Cerrar")) e.Cancel = true;
        else if (x.Automatico && !x.SinSenal && !Capturas.Activas &&
            !Confirmar("¿Cerrar CueLine?", "Está llegando SMPTE y el lanzamiento está en AUTOMÁTICO. Si la cierras, los cues dejan de lanzarse.", "Cerrar"))
            e.Cancel = true;
        else if (!Capturas.Activas && !SalirDeEscena()) e.Cancel = true;
        else if (Math.Round(_c.Simulador.Db) != Math.Round(_c.Show.SalidaDb)) _c.Cambiar(h => h with { SalidaDb = Math.Round(_c.Simulador.Db) });
        _cerrando = false;
        base.OnClosing(e);
    }
}
