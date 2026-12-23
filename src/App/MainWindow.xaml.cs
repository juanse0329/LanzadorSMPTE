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

public sealed record Linea(string Texto, Brush Color);
public sealed record FilaCue(string Cancion, Cue Cue, string Relativa, string Completa, string Nombre, Linea[] Detalles, Brush Fondo, double Opacidad)
{
    public string Alternar => Cue.Activo ? "Desactivar" : "Activar";
}
public sealed record FilaCancion(Cancion C, Brush Color, string Flecha, string Inicio, string Hasta, string Nombre, Linea Resumen, FilaCue[] Cues, double Opacidad);

public partial class MainWindow : Window
{
    private readonly Control _c;
    private readonly ServicioAudio _audio;
    private readonly Actualizador _version;
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private int _notas = -1;
    private object? _huella;
    private bool _listo;

    private Brush B(string n) => (Brush)FindResource(n);

    public MainWindow(Control control, ServicioAudio audio, Actualizador version)
    {
        (_c, _audio, _version) = (control, audio, version);
        InitializeComponent();
        var s = _c.Show;
        (Ip.Text, Puerto.Text, Estable.Text, Maximo.Text) = (s.ArenaHost, $"{s.ArenaPuerto}", $"{s.EstableMs}", $"{s.MaximoMinutos}");
        Volumen.Value = s.SalidaDb;
        MostrarVolumen();
        if (s.Entrada is { } e) CanalEntrada.Text = $"{e.Canal}";
        if (s.Salida is { } o) CanalSalida.Text = $"{o.Canal}";
        LlenarTarjetas();
        _audio.ListaCambio += () => Dispatcher.BeginInvoke(LlenarTarjetas);
        _listo = true;
        _reloj.Tick += (_, _) => Pintar();
        _reloj.Start();
        Pintar();
        TextoVersion.Text = $"Lanzador SMPTE {_version.Version}";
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
        Hora.Text = e.Hora?.ToString() ?? "--:--:--:--";
        Hora.Foreground = e.SinSenal ? B("Suave") : B("Texto");
        Senal.Text = (e.SinSenal ? "Sin señal SMPTE" : $"Señal estable, {e.Fps} fps") + (sim ? ". SIMULADOR ENCENDIDO" : "");
        Senal.Foreground = e.SinSenal || sim ? B("Aviso") : B("Bien");
        Ahora.Text = _c.Show.Canciones.FirstOrDefault(c => c.Id == e.Actual)?.Nombre ?? "Fuera de las canciones";
        Sigue.Text = e.Siguiente is { } n ? $"Sigue {n.Nombre} en {Duracion(n.Falta)}" : "";
        if (_c.UltimoLanzamiento is { } u)
        {
            Ultimo.Text = $"{(u.Bien ? "Último lanzamiento" : "Falló")}: {u.Nombre}, {u.Hora:HH:mm:ss}";
            Ultimo.Foreground = u.Bien ? B("Suave") : B("Falla");
        }
        Armar.Content = e.Automatico ? "AUTOMÁTICO" : "BLOQUEADO";
        Armar.Tag = e.Automatico ? "Clic para bloquear" : "Clic para activar";
        Armar.Background = e.Automatico ? B("Bien") : B("Aviso");

        EstadoEntrada.Text = _audio.EstadoEntrada;
        NivelEntrada.Value = Math.Clamp(60 + 20 * Math.Log10(Math.Max(e.Nivel, 1e-5)), 0, 60);
        Estabilidad.Text = $"Midiendo hace {e.Midiendo:hh\\:mm\\:ss}\nCortes de señal: {e.Perdidas}\nSaltos de timecode: {e.Saltos}\nCortes en la salida del simulador: {_audio.Huecos}";
        Estabilidad.Foreground = e.Perdidas + e.Saltos + _audio.Huecos > 0 ? B("Aviso") : B("Texto");
        EstadoSalida.Text = (sim ? "Reproduciendo. " : "") + _audio.EstadoSalida;
        EstadoSalida.Foreground = sim ? B("Aviso") : B("Texto");
        var comp = _c.Arena.Actual;
        EstadoArena.Text = _c.Arena.Estado + (_c.Arena.Conectado && comp is not null
            ? $"\nDeck {comp.Deck}: {comp.Elementos.Count(x => x.Kind == "clip")} videos, {comp.Elementos.Count(x => x.Kind == "column")} columnas" : "");
        EstadoArena.Foreground = _c.Arena.Conectado ? B("Bien") : B("Falla");

        if (_notas != _c.VersionNotas)
        {
            _notas = _c.VersionNotas;
            Registro.ItemsSource = _c.Notas().Select(x => new Linea($"{x.Hora:HH:mm:ss}  {x.Texto}", B(x.Nivel switch
                { Nivel.Bien => "Bien", Nivel.Aviso => "Aviso", Nivel.Error => "Falla", _ => "Suave" }))).ToArray();
        }
        EstadoVersion.Text = _version.Estado;
        BotonActualizar.Visibility = _version.HayNueva ? Visibility.Visible : Visibility.Collapsed;
        BotonActualizar.IsEnabled = !_version.Ocupado;
        var huella = (_c.Show, comp, e.Actual, e.CueActual, e.Fps);
        if (!huella.Equals(_huella)) { _huella = huella; PintarCanciones(e, comp); }
    }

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
        try { return (Brush)new BrushConverter().ConvertFromString(color)!; } catch (Exception) { return Brushes.Gray; }
    }

    private void PintarCanciones(EstadoSmpte e, Composicion? comp)
    {
        NombreEscena.Text = _c.Escena.Nombre;
        Vacio.Visibility = _c.Show.Canciones.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Lista.ItemsSource = _c.Show.Canciones.OrderBy(c => Tc.Parse(c.Inicio).Segundos(30)).ThenBy(c => !c.Activa).Select(c =>
        {
            var inicio = Tc.Parse(c.Inicio);
            int malos = 0;
            var filas = c.Cues.OrderBy(q => Tc.Parse(q.Desfase).Segundos(30)).Select(q => new FilaCue(c.Id, q,
                "+" + q.Desfase, inicio.Mas(Tc.Parse(q.Desfase), e.Fps).ToString(),
                (q.Nombre == "" ? "Cue" : q.Nombre) + (q.Activo ? "" : " (desactivado)"),
                [.. q.Targets.Select(t =>
                {
                    var (el, falla) = Arena.Buscar(comp, t);
                    if (falla is not null) malos++;
                    return new Linea(Frase(t, el?.Visible ?? t.Name) + (falla is not null ? $". {char.ToUpper(falla[0])}{falla[1..]}" : t.Kind is "clip" or "column" or "group" ? $" ({el!.Donde})" : ""), falla is null ? B("Suave") : B("Falla"));
                })],
                q.Id == e.CueActual ? B("Actual") : Brushes.Transparent, q.Activo ? 1 : 0.55)).ToArray();
            string cuenta = filas.Length == 1 ? "1 cue" : $"{filas.Length} cues";
            string hasta = _c.Monitor.Con(m => m.FinDe(c.Id)) is { } f && (int)Math.Round(f) is var fin ? $"hasta {fin / 3600:00}:{fin / 60 % 60:00}:{fin % 60:00}" : "desactivada";
            return new FilaCancion(c, Pincel(c.Color), c.Plegada ? "▸" : "▾", c.Inicio, hasta, c.Nombre,
                malos > 0 && comp is not null ? new Linea($"{cuenta}, {malos} por revisar", B("Falla")) : new Linea(cuenta + (c.Id == e.Actual ? ", sonando" : ""), c.Id == e.Actual ? B("Bien") : B("Suave")),
                c.Plegada ? [] : filas, c.Activa ? 1 : 0.55);
        }).ToArray();
    }

    private void LlenarTarjetas()
    {
        void Llenar(ComboBox caja, IEnumerable<Dispositivo> lista, Conexion? guardada)
        {
            var antes = caja.SelectedItem as Dispositivo ?? (guardada is null ? null : new Dispositivo(guardada.Api, guardada.Nombre));
            var todos = lista.ToList();
            if (antes is not null && !todos.Contains(antes)) todos.Add(antes);     // elegida, aunque hoy no esté conectada
            caja.ItemsSource = todos;
            caja.SelectedItem = antes ?? todos.FirstOrDefault();
        }
        Llenar(Entradas, _audio.Entradas, _c.Show.Entrada);
        Llenar(Salidas, [new Dispositivo(ServicioAudio.Interno, "Solo dentro de la app"), .. _audio.Salidas], _c.Show.Salida);
    }

    private void MostrarVolumen() => TextoVolumen.Text = $"Volumen de salida: {Volumen.Value:0} dB";

    // ---------- acciones ----------
    private void AlArmar(object s, RoutedEventArgs e) => _c.PonerAutomatico(!_c.Monitor.Estado().Automatico);
    private static FilaCue CueDe(object s) => (FilaCue)((FrameworkElement)s).DataContext;
    private static Cancion CancionDe(object s) => ((FilaCancion)((FrameworkElement)s).DataContext).C;
    private void AlLanzar(object s, RoutedEventArgs e) => _c.LanzarManual(_c.Show.Canciones.First(c => c.Id == CueDe(s).Cancion), CueDe(s).Cue);
    private void AlAgregar(object s, RoutedEventArgs e) => new CancionVentana(_c, null) { Owner = this }.ShowDialog();
    private void AlAgregarCue(object s, RoutedEventArgs e) => new CueVentana(_c, CancionDe(s).Id, null) { Owner = this }.ShowDialog();
    private void AlEditarCue(object s, RoutedEventArgs e) => new CueVentana(_c, CueDe(s).Cancion, CueDe(s).Cue) { Owner = this }.ShowDialog();
    private void AlPlegar(object s, RoutedEventArgs e) => _c.Plegar(CancionDe(s).Id, !CancionDe(s).Plegada);

    private bool Confirmar(string pregunta) => MessageBox.Show(this, pregunta, "Lanzador SMPTE", MessageBoxButton.YesNo) == MessageBoxResult.Yes;

    private void Menu(object s, params (string Texto, Action Hacer)[] opciones)
    {
        var m = new ContextMenu { PlacementTarget = (UIElement)s, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (texto, hacer) in opciones)
        {
            if (texto == "-") { m.Items.Add(new Separator()); continue; }
            var i = new MenuItem { Header = texto };
            i.Click += (_, _) =>
            {
                try { hacer(); } catch (FormatException x) { MessageBox.Show(this, x.Message, "Lanzador SMPTE"); }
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
        opciones.Add(("Nueva escena vacía…", () => { if (PuedeCambiar()) Pedir("Nueva escena vacía", "", n => _c.CrearEscena(n, false)); }));
        opciones.Add(("Guardar esta como otra…", () => { if (PuedeCambiar()) Pedir("Guardar como otra escena", a.Nombre + " (copia)", n => _c.CrearEscena(n, true)); }));
        opciones.Add(("Cambiar el nombre…", () => Pedir("Nombre de la escena", a.Nombre, _c.NombrarEscena)));
        opciones.Add((a.Deck is { } d ? $"Dejar de cambiar al deck «{d.Name}» al llamarla" : "Al llamarla, cambiar al deck activo ahora", _c.AlternarDeck));
        foreach (var x in _c.Show.Escenas.Where(x => x.Id != a.Id).OrderBy(x => x.Nombre))
            opciones.Add(($"Borrar «{x.Nombre}»", () => { if (Confirmar($"¿Borrar la escena «{x.Nombre}» con {Cuantas(x)}? No se puede deshacer.")) _c.BorrarEscena(x.Id); }));
        Menu(s, [.. opciones]);
    }

    private bool PuedeCambiar() => _c.Monitor.Estado().SinSenal || Confirmar("Está llegando SMPTE. Al cambiar de escena, la canción que suena no se lanza sola: se sigue desde el próximo cue. ¿Cambiar de todas formas?");

    private void LlamarEscena(Escena x)
    {
        if (x.Id != _c.Escena.Id && PuedeCambiar()) _c.LlamarEscena(x.Id);
    }

    private VistaVentana? _vista;
    public VistaVentana? Vista => _vista;
    private void AlVista(object s, RoutedEventArgs e) => MostrarVista(_vista is null);

    public void MostrarVista(bool si)
    {
        if (si == _vista is not null) return;
        if (si)
        {
            _vista = new VistaVentana(_c, this);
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
            ("Borrar", () => { if (Confirmar($"¿Borrar «{c.Nombre}» y sus {c.Cues.Count} cues?")) _c.BorrarCancion(c.Id); }));
    }

    private void AlMasCue(object s, RoutedEventArgs e)
    {
        var f = CueDe(s);
        Menu(s, ("Duplicar", () => _c.DuplicarCue(f.Cancion, f.Cue)),
            ("Borrar", () => { if (Confirmar($"¿Borrar el cue «{f.Nombre}»?")) _c.BorrarCue(f.Cue.Id); }));
    }

    private void AlBuscarVersion(object s, RoutedEventArgs e) => _ = _version.Buscar();
    private void AlActualizar(object s, RoutedEventArgs e)
    {
        if (!_c.Monitor.Estado().SinSenal) { MessageBox.Show(this, "Está llegando SMPTE. Actualiza cuando no haya un show en curso.", "Lanzador SMPTE"); return; }
        if (Confirmar("La app se cerrará y volverá a abrirse con la versión nueva. ¿Actualizar ahora?")) _ = _version.Instalar();
    }

    private void AlImportar(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Title = "Importar canciones", Filter = "Show (*.json)|*.json" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            var (n, o) = _c.Importar(d.FileName);
            MessageBox.Show(this, $"Canciones importadas: {n}." + (o > 0 ? $"\nOmitidas porque ya había una a la misma hora: {o}." : ""), "Importar");
        }
        catch (Exception x) when (x is IOException or JsonException or FormatException or UnauthorizedAccessException)
        { MessageBox.Show(this, $"No se pudo importar. {x.Message}", "Importar"); }
    }

    private void AlExportar(object s, RoutedEventArgs e)
    {
        var d = new SaveFileDialog { Title = "Guardar copia del show", Filter = "Show (*.json)|*.json", FileName = $"show {DateTime.Now:yyyy-MM-dd}.json" };
        if (d.ShowDialog(this) != true) return;
        try { Archivo.Guardar(d.FileName, _c.Show); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        { MessageBox.Show(this, $"No se pudo guardar. {x.Message}", "Guardar copia"); }
    }

    private static int Entero(TextBox t, string que, int min, int max) =>
        int.TryParse(t.Text, out int v) && v >= min && v <= max ? v : throw new FormatException($"{que}: escribe un número entre {min} y {max}.");

    private static void Intentar(TextBlock falla, Action f)
    {
        try { falla.Text = ""; f(); } catch (FormatException x) { falla.Text = x.Message; }
    }

    private void AlUsarEntrada(object s, RoutedEventArgs e) => Intentar(FallaEntrada, () =>
    {
        if (Entradas.SelectedItem is not Dispositivo d) return;
        var x = new Conexion(d.Api, d.Nombre, Entero(CanalEntrada, "Canal", 1, 512));
        _c.Cambiar(h => h with { Entrada = x });
        _audio.Elegir(_c.Show.Entrada, _c.Show.Salida);
    });

    private void AlUsarSalida(object s, RoutedEventArgs e) => Intentar(FallaSimulador, () =>
    {
        if (Salidas.SelectedItem is not Dispositivo d) return;
        var x = d.Api == ServicioAudio.Interno ? null : new Conexion(d.Api, d.Nombre, Entero(CanalSalida, "Canal", 1, 512));
        _c.Cambiar(h => h with { Salida = x });
        _audio.Elegir(_c.Show.Entrada, _c.Show.Salida);
    });

    private void AlBuscar(object s, RoutedEventArgs e) => _audio.Buscar();
    private void AlContar(object s, RoutedEventArgs e) { _c.Monitor.ReiniciarConteo(); _audio.ReiniciarHuecos(); }
    private void AlSilenciar(object s, RoutedEventArgs e) => _c.Simulador.Silencio = Silencio.IsChecked == true;

    private void AlVolumen(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_listo) return;
        _c.Simulador.Db = Volumen.Value;
        MostrarVolumen();
    }

    private void AlReproducir(object s, RoutedEventArgs e) => Intentar(FallaSimulador, () =>
    {
        double fps = double.Parse(((string)((ComboBoxItem)Cuadros.SelectedItem).Content).Replace(',', '.'), CultureInfo.InvariantCulture);
        var tc = Tc.Parse(Desde.Text);
        if (tc.F >= fps) throw new FormatException("Ese cuadro no existe a esos cuadros por segundo.");
        _audio.Reproducir(tc, fps);
    });

    private void AlCortar(object s, RoutedEventArgs e) => _audio.Cortar();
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
            MessageBox.Show(this, "Está llegando SMPTE y el lanzamiento está en AUTOMÁTICO. ¿Cerrar de todas formas?", "Lanzador SMPTE", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            e.Cancel = true;
        else if (Volumen.Value != _c.Show.SalidaDb) _c.Cambiar(h => h with { SalidaDb = Volumen.Value });
        base.OnClosing(e);
    }
}
