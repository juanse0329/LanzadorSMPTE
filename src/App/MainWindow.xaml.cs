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
    public string Alternar => Cue.Activo ? "Desactivar" : "Activar";
}
public sealed record FilaCancion(Cancion C, Brush Color, string Flecha, string Inicio, string Hasta, string Nombre, Linea Resumen, double Opacidad);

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
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private int _notas = -1;
    private Nota? _ultimaNota;
    private readonly ObservableCollection<Linea> _registro = [];
    private readonly ObservableCollection<Fila> _filas = [];
    private static readonly Dictionary<string, Brush> Pinceles = [];
    private (bool, int, bool)? _textoSenal;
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
        Lista.ItemsSource = _filas;
        Registro.ItemsSource = _registro;
        var s = _c.Show;
        (Ip.Text, Puerto.Text, Estable.Text, Maximo.Text) = (s.ArenaHost, $"{s.ArenaPuerto}", $"{s.EstableMs}", $"{s.MaximoMinutos}");
        PanelEntrada.Iniciar(_c, _audio);
        PanelSimulador.Iniciar(_c, _audio);
        _reloj.Tick += (_, _) => Pintar();
        _reloj.Start();
        Pintar();
        TextoVersion.Text = $"CueLine {_version.Version}";
        _ = _version.Buscar();
        Loaded += (_, _) => { if (s.Vista.Abierta) MostrarVista(true); };
        Closed += (_, _) => _vista?.Close();
    }

    // ---------- mostrar ----------
    public static string Duracion(double s) => s >= 60 ? $"{(int)s / 60} min {(int)s % 60:00} s" : $"{Math.Ceiling(s)} s";

    private void Pintar()
    {
        var e = _c.Monitor.Estado();
        bool sim = _c.Simulador.Encendido;
        _escenario.Actualizar(e);
        PanelEntrada.Pintar(e);
        PanelSimulador.Pintar();
        Hora.Text = e.Hora?.ToString() ?? "--:--:--:--";
        Hora.Foreground = e.SinSenal ? B("Suave") : B("Texto");
        if (_textoSenal != (e.SinSenal, e.Fps, sim))
        {
            _textoSenal = (e.SinSenal, e.Fps, sim);
            Senal.Inlines.Clear();
            Senal.Inlines.Add(new System.Windows.Documents.Run(e.SinSenal ? "Sin señal SMPTE" : $"● Señal estable, {e.Fps} fps") { Foreground = B(e.SinSenal ? "Suave" : "Bien") });
            if (sim) Senal.Inlines.Add(new System.Windows.Documents.Run("   SIMULADOR ENCENDIDO") { Foreground = B("Aviso") });
        }
        Ahora.Text = _c.Show.Canciones.FirstOrDefault(c => c.Id == _escenario.Foco)?.Nombre ?? (e.EnPausa ? "Reloj detenido" : "Fuera de las canciones");
        Sigue.Text = e.Siguiente is { } n ? $"Sigue {n.Nombre} en {Duracion(n.Falta)}" : "";
        if (_c.UltimoLanzamiento is { } u)
        {
            Ultimo.Text = $"{(u.Bien ? "Último lanzamiento" : "Falló")}: {u.Nombre}, {u.Hora:HH:mm:ss}";
            Ultimo.Foreground = u.Bien ? B("Suave") : B("Falla");
        }
        Armar.Tag = e.Automatico ? "Clic para bloquear" : "Clic para activar";
        if (_armado != e.Automatico) { Efectos.Armar(Armar, e.Automatico, _armado is not null); _armado = e.Automatico; }
        if (_senal != !e.SinSenal)
        {
            _senal = !e.SinSenal;
            Efectos.Senal(LineaSenal, !e.SinSenal);
            Efectos.Reloj(Hora, !e.SinSenal);
        }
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
        BotonActualizar.IsEnabled = !_version.Ocupado;
        BotonGuardar.IsEnabled = _c.SinGuardar;
        BotonGuardar.Content = _c.SinGuardar ? "● Guardar" : "Guardado";
        BotonGuardar.Foreground = B(_c.SinGuardar ? "Aviso" : "Suave");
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

    private void PintarCanciones(EstadoSmpte e, Composicion? comp)
    {
        NombreEscena.Text = _c.Escena.Nombre;
        Vacio.Visibility = _c.Show.Canciones.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Fila.Igualar(_filas, _c.Show.Canciones.OrderBy(c => Tc.Parse(c.Inicio).Segundos(30)).ThenBy(c => !c.Activa).Select(c =>
        {
            var inicio = Tc.Parse(c.Inicio);
            int malos = 0;
            var filas = c.Cues.OrderBy(q => Tc.Parse(q.Desfase).Segundos(30)).Select(q => new FilaCue(c.Id, q,
                "+" + q.Desfase, inicio.Mas(Tc.Parse(q.Desfase), e.Fps).ToString(),
                (q.Nombre == "" ? "Cue" : q.Nombre) + (q.Activo ? "" : " (desactivado)"),
                new Detalles(q.Targets.Select(t =>
                {
                    var (el, falla) = Arena.Buscar(comp, t);
                    if (falla is not null) malos++;
                    return new Linea(Frase(t, el?.Visible ?? t.Name) + (falla is not null ? $". {char.ToUpper(falla[0])}{falla[1..]}" : t.Kind is "clip" or "column" or "group" ? $" ({el!.Donde})" : ""), falla is not null ? B("Falla") : B(q.Id == _escenario.Cue ? "SuaveClaro" : "Suave"));
                })),
                _escenario.Avance(q.Id), q.Activo ? 1 : 0.55, B(q.Id == _escenario.Cue ? "SuaveClaro" : "Suave"))).ToArray();
            string cuenta = filas.Length == 1 ? "1 cue" : $"{filas.Length} cues";
            string hasta = _c.Monitor.Con(m => m.FinDe(c.Id)) is { } f && (int)Math.Round(f) is var fin ? $"hasta {fin / 3600:00}:{fin / 60 % 60:00}:{fin % 60:00}" : "desactivada";
            return (c.Id, (object)new FilaCancion(c, Pincel(c.Color), _escenario.Abierta(c.Id) ? "▾" : "▸", c.Inicio, hasta, c.Nombre,
                malos > 0 && comp is not null ? new Linea($"{cuenta}, {malos} por revisar", B("Falla")) : new Linea(cuenta + (c.Id == _escenario.Foco ? ", sonando" : ""), c.Id == _escenario.Foco ? B("Bien") : B("Suave")),
                c.Activa ? 1 : 0.55), _escenario.Abierta(c.Id) ? Array.ConvertAll(filas, f => (f.Cue.Id, (object)f)) : []);
        }).ToArray());
    }

    // ---------- acciones ----------
    private void AlArmar(object s, RoutedEventArgs e) => _c.PonerAutomatico(!_c.Monitor.Estado().Automatico);
    private static FilaCue CueDe(object s) => (FilaCue)((Fila)((FrameworkElement)s).DataContext).V;
    private static Cancion CancionDe(object s) => ((FilaCancion)((Fila)((FrameworkElement)s).DataContext).V).C;
    private void AlLanzar(object s, RoutedEventArgs e) => _c.LanzarManual(_c.Show.Canciones.First(c => c.Id == CueDe(s).Cancion), CueDe(s).Cue);
    private void AlAgregar(object s, RoutedEventArgs e) => new CancionVentana(_c, null) { Owner = this }.ShowDialog();
    private void AlAgregarCue(object s, RoutedEventArgs e) => new CueVentana(_c, CancionDe(s).Id, null) { Owner = this }.ShowDialog();
    private void AlEditarCue(object s, RoutedEventArgs e) => new CueVentana(_c, CueDe(s).Cancion, CueDe(s).Cue) { Owner = this }.ShowDialog();
    private void AlPlegar(object s, RoutedEventArgs e) => _escenario.Alternar(CancionDe(s).Id);

    private bool Confirmar(string pregunta, string detalle, string si) => AvisoVentana.Preguntar(this, pregunta, detalle, true, "Cancelar", si) == si;

    private void Menu(object s, params (string Texto, Action Hacer)[] opciones)
    {
        var m = new ContextMenu { PlacementTarget = (UIElement)s, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (texto, hacer) in opciones)
        {
            if (texto == "-") { m.Items.Add(new Separator()); continue; }
            var i = new MenuItem { Header = texto };
            i.Click += (_, _) =>
            {
                try { hacer(); } catch (FormatException x) { AvisoVentana.Decir(this, "No se pudo", x.Message); }
            };
            m.Items.Add(i);
        }
        m.IsOpen = true;
    }

    private void AlAlternarCue(object s, RoutedEventArgs e) => _c.AlternarCue(CueDe(s).Cancion, CueDe(s).Cue.Id);

    private void AlEscenas(object s, RoutedEventArgs e)
    {
        var a = _c.Escena;
        string Cuantas(Escena x) => x.Canciones.Count == 1 ? "1 canción" : $"{x.Canciones.Count} canciones";
        void Pedir(string titulo, string valor, Action<string> f) => new NombreVentana(titulo, valor, f) { Owner = this }.ShowDialog();
        var opciones = _c.Show.Escenas.OrderBy(x => x.Nombre).Select(x => ((x.Id == a.Id ? "●  " : "     ") + $"{x.Nombre} ({Cuantas(x)})", (Action)(() => LlamarEscena(x)))).ToList();
        opciones.Add(("-", () => { }));
        opciones.Add(("Nueva escena vacía…", () => { if (PuedeCambiar() && SalirDeEscena()) Pedir("Nueva escena vacía", "", n => _c.CrearEscena(n, false)); }));
        opciones.Add(("Guardar lo que ves como otra…", () => { if (PuedeCambiar()) Pedir("Guardar como otra escena", a.Nombre + " (copia)", n => _c.CrearEscena(n, true)); }));
        opciones.Add(("Cambiar el nombre…", () => Pedir("Nombre de la escena", a.Nombre, _c.NombrarEscena)));
        opciones.Add((a.Deck is { } d ? $"Dejar de cambiar al deck «{d.Name}» al llamarla" : "Al llamarla, cambiar al deck activo ahora", _c.AlternarDeck));
        foreach (var x in _c.Show.Escenas.Where(x => x.Id != a.Id).OrderBy(x => x.Nombre))
            opciones.Add(($"Borrar «{x.Nombre}»", () => { if (Confirmar($"¿Borrar «{x.Nombre}»?", $"La escena tiene {Cuantas(x)}. No se puede deshacer.", "Borrar")) _c.BorrarEscena(x.Id); }));
        Menu(s, [.. opciones]);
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
        if (e.Key == System.Windows.Input.Key.S && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            if (_c.SinGuardar) _c.GuardarEscena();
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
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

    private bool? _armado, _senal;

    public void Oscurecer(bool si) => Velo.BeginAnimation(OpacityProperty, Efectos.Hacia(si ? 0.72 : 0, 150));

    // ---------- animación de entrada ----------
    private DispatcherTimer? _finIntro;

    private Intro? _intro;

    /// <summary>Muestra la entrada mientras la app ya trabaja debajo. Un clic, una tecla o la llegada del SMPTE la cierran.</summary>
    public void ReproducirIntro(Action<string>? contar = null)
    {
        if (Application.GetResourceStream(new Uri("Recursos/intro.cuadros", UriKind.Relative))?.Stream is not { } archivo) return;
        CapaIntro.Visibility = Visibility.Visible;
        CapaIntro.BeginAnimation(OpacityProperty, null);
        CapaIntro.Opacity = 1;
        // por si algo la detiene, la app no se queda esperando
        _finIntro = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _finIntro.Tick += (_, _) => { contar?.Invoke("cerrada por tiempo"); CerrarIntro(); };
        _finIntro.Start();
        _intro = new Intro(Cuadros, t => { contar?.Invoke(t); CerrarIntro(); });
        _intro.Empezar(archivo);
    }

    private void AlSaltarIntro(object s, System.Windows.Input.MouseButtonEventArgs e) => CerrarIntro();

    private void CerrarIntro()
    {
        if (_finIntro is null) return;
        _finIntro.Stop();
        _finIntro = null;
        _intro?.Cerrar();
        var a = Efectos.Hacia(0, 350);
        a.Completed += (_, _) => { CapaIntro.Visibility = Visibility.Collapsed; Cuadros.Source = null; };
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
        Menu(s, ("Editar canción…", () => new CancionVentana(_c, c) { Owner = this }.ShowDialog()),
            ("Duplicar", () => _c.DuplicarCancion(c.Id)),
            (c.Activa ? "Desactivar" : "Activar", () => _c.GuardarCancion(c with { Activa = !c.Activa })),
            ("Borrar", () => { if (Confirmar($"¿Borrar «{c.Nombre}»?", c.Cues.Count == 1 ? "También se borra su cue." : $"También se borran sus {c.Cues.Count} cues.", "Borrar")) _c.BorrarCancion(c.Id); }));
    }

    private void AlMasCue(object s, RoutedEventArgs e)
    {
        var f = CueDe(s);
        Menu(s, ("Duplicar", () => _c.DuplicarCue(f.Cancion, f.Cue)),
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

    protected override void OnClosing(CancelEventArgs e)
    {
        var x = _c.Monitor.Estado();
        if (x.Automatico && !x.SinSenal && !Capturas.Activas &&
            !Confirmar("¿Cerrar CueLine?", "Está llegando SMPTE y el lanzamiento está en AUTOMÁTICO. Si la cierras, los cues dejan de lanzarse.", "Cerrar"))
            e.Cancel = true;
        else if (!Capturas.Activas && !SalirDeEscena()) e.Cancel = true;
        else if (Math.Round(_c.Simulador.Db) != Math.Round(_c.Show.SalidaDb)) _c.Cambiar(h => h with { SalidaDb = Math.Round(_c.Simulador.Db) });
        base.OnClosing(e);
    }
}
