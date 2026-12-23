using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

public partial class CueVentana : Window
{
    private sealed record Elegido(Destino D)
    {
        public override string ToString() => MainWindow.Frase(D, D.Name);
    }
    public sealed record Opcion(string Texto, string Ahora, Destino? Accion, Parametro? P)
    {
        public Visibility VerAhora => Ahora == "" ? Visibility.Collapsed : Visibility.Visible;
    }
    private const string Acciones = "Acciones";

    private readonly Control _c;
    private readonly Cue _antes;
    private bool _enlazando;
    private List<Parametro> _controles = [];
    private int _pedido;
    private Elegido? _editando;
    private bool _cargando;
    private readonly ObservableCollection<Elegido> _elegidos;

    public CueVentana(Control control, string cancion, Cue? cue)
    {
        _c = control;
        _antes = cue ?? new Cue();
        _elegidos = [.. _antes.Targets.Select(t => new Elegido(t))];
        InitializeComponent();
        Efectos.Barra(this);
        Title = cue is null ? "Agregar cue" : "Editar cue";
        Nombre.Text = _antes.Nombre;
        var lista = _c.Show.Canciones.OrderBy(c => Tc.Parse(c.Inicio).Segundos(30)).ToArray();
        Canciones.ItemsSource = lista;
        Canciones.SelectedItem = lista.First(c => c.Id == cancion);
        Desfase.Text = _antes.Desfase;
        Elegidos.ItemsSource = _elegidos;
        Filtrar();
        MostrarValor();
        Loaded += async (_, _) =>
        {
            Nombre.Focus();
            if (await _c.Arena.Actualizar() && Elementos.SelectedItem is null && _editando is null) Filtrar();      // lista fresca, por si movieron algo
        };
    }

    private int Fps => _c.Monitor.Estado().Fps;
    private Tc InicioCancion => Tc.Parse(((Cancion)Canciones.SelectedItem).Inicio);

    // Las dos horas dicen lo mismo: al escribir en una se calcula la otra.
    private void Enlazar(Action f)
    {
        if (_enlazando || Canciones?.SelectedItem is null || Completa is null) return;
        _enlazando = true;
        try { f(); } catch (FormatException) { } finally { _enlazando = false; }
    }

    private void AlCambiarDesfase(object s, RoutedEventArgs e) => Enlazar(() => Completa.Text = InicioCancion.Mas(Tc.Parse(Desfase.Text), Fps).ToString());
    private void AlCambiarCompleta(object s, RoutedEventArgs e) => Enlazar(() => Desfase.Text = Tc.Parse(Completa.Text).Menos(InicioCancion, Fps).ToString());
    private void AlCambiarCancion(object s, RoutedEventArgs e) => AlCambiarDesfase(s, e);

    public void Mostrar(int tipo) => Tipo.SelectedIndex = tipo;
    private void AlFiltrar(object s, RoutedEventArgs e) { if (Elementos is not null) Filtrar(); }

    private static readonly Elemento[] DeLaApp =
    [
        new("app", null, "Esperar", "", "antes de seguir con lo que está debajo", false, "esperar"),
        new("app", null, "Bloquear el automático", "", "desde ahí nada sale solo", false, "bloquear"),
        new("app", null, "Ejecutar otro cue", "", "hace todo lo de ese cue", false, "cue")
    ];

    private string Clase => (string)((ComboBoxItem)Tipo.SelectedItem).Tag;

    private void Filtrar()
    {
        string clase = Clase, q = Busca.Text.Trim();
        var comp = _c.Arena.Actual;
        var antes = Elementos.SelectedItem as Elemento;
        var lista = (clase == "app" ? DeLaApp : comp?.Elementos ?? []).Where(x => x.Kind == clase &&
            (x.Visible.Contains(q, StringComparison.CurrentCultureIgnoreCase) || x.Donde.Contains(q, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        Elementos.ItemsSource = lista;
        Elementos.SelectedItem = lista.FirstOrDefault(x => antes is not null && x.Id == antes.Id && x.Name == antes.Name) ?? (lista.Length == 1 ? lista[0] : null);
        Falla.Text = comp is null && clase != "app" ? "Conecta Arena para ver sus videos." : "";
    }

    private void AlElegirElemento(object s, RoutedEventArgs e) { if (!_cargando) _ = CargarElemento(); }

    private async Task CargarElemento()
    {
        int pedido = ++_pedido;
        _controles = [];
        if (Elementos.SelectedItem is not Elemento x) { Grupos.ItemsSource = null; return; }
        Grupos.ItemsSource = new[] { Acciones };
        Grupos.SelectedIndex = 0;
        if (x.Kind is not ("clip" or "layer" or "layergroup" or "composition")) return;
        List<Parametro>? leidos = null;
        try { leidos = await _c.Arena.Controles(x); }
        catch (Exception f) when (f is System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException) { }
        if (pedido != _pedido) return;       // ya eligió otro
        if (leidos is null) { Falla.Text = "Arena no devolvió los controles de ese elemento."; return; }
        _controles = leidos;
        Grupos.ItemsSource = new[] { Acciones }.Concat(leidos.Select(p => p.Grupo).Distinct()).ToArray();
        Grupos.SelectedIndex = 0;
    }

    private void AlElegirGrupo(object s, RoutedEventArgs e)
    {
        if (Grupos.SelectedItem is not string g || Elementos.SelectedItem is not Elemento x) { Controles.ItemsSource = null; return; }
        Controles.ItemsSource = g != Acciones
            ? _controles.Where(p => p.Grupo == g).Select(p => new Opcion(p.Nombre, "ahora " + p.Mostrar(p.Numero, p.Texto), null, p)).ToArray()
            : [.. AccionesDe(x)];
        if (Controles.Items.Count > 0) Controles.SelectedIndex = 0;
    }

    private IEnumerable<Opcion> AccionesDe(Elemento x)
    {
        Opcion O(string texto, string accion) => new(texto, "", new Destino { Kind = x.Kind, Name = x.Name, Parent = x.Parent, Id = x.Id, Capa = x.Capa, Accion = accion }, null);
        if (x.Kind == "app")
            return x.Ruta != "cue" ? [O(x.Name, x.Ruta)]
                : _c.Show.Canciones.OrderBy(c => c.Inicio).SelectMany(c => c.Cues.Where(q => q.Id != _antes.Id).Select(q =>
                {
                    string n = q.Nombre == "" ? c.Nombre : $"{c.Nombre}, {q.Nombre}";
                    return new Opcion(n, "+" + q.Desfase, new Destino { Kind = "app", Name = n, Accion = "cue", Texto = q.Id }, null);
                }));
        return x.Kind switch
        {
            "clip" or "column" => [O("Lanzar", "lanzar"), O("Seleccionar", "seleccionar")],
            "group" => [O("Lanzar", "lanzar")],
            "layer" or "layergroup" => [O("Limpiar (quitar lo que suena)", "limpiar"), O("Seleccionar", "seleccionar")],
            "deck" => [O("Cambiar a este deck", "cambiar")],
            _ => [O("Apagar todo", "apagar")]
        };
    }

    private void AlElegirControl(object s, RoutedEventArgs e) => MostrarValor();

    private void MostrarValor()
    {
        static Visibility V(bool si) => si ? Visibility.Visible : Visibility.Collapsed;
        var o = Controles.SelectedItem as Opcion;
        var p = o?.P;
        bool espera = o?.Accion?.Accion == "esperar", lista = p?.Tipo is "si" or "lista";
        Indicacion.Visibility = V(p is null && !espera);
        Indicacion.Text = o is null ? "Elige dónde, qué efecto u opción y qué control." : "Listo para añadir.";
        PanelValor.Visibility = V(p is not null);
        Valor.Visibility = V(!lista);
        Lista.Visibility = V(lista);
        PanelTiempo.Visibility = V(p?.Tipo == "rango" || espera);
        TituloTiempo.Text = espera ? "Esperar (segundos)" : "En (segundos)";
        bool video = o?.Accion is { Accion: "lanzar", Kind: "clip" };
        Volver.Visibility = V(p is not null || video);
        TextoVolver.Text = video ? "Cerrar el video\nal terminar la canción" : "Volver al valor original\nal terminar la canción";
        if (video) Indicacion.Visibility = Visibility.Collapsed;
        BotonAnadir.IsEnabled = BotonProbar.IsEnabled = o is not null;
        BotonProbar.Visibility = V(!espera);
        if (p is null) return;
        TituloValor.Text = p.Tipo == "rango" && p.Min > double.MinValue && p.Max < double.MaxValue ? $"{p.Nombre}: de {p.Mostrar(p.Min, null)} a {p.Mostrar(p.Max, null)}" : p.Nombre;
        Valor.Text = p.Mostrar(p.Numero, p.Texto);
        Lista.ItemsSource = p.Tipo == "si" ? ["Sí", "No"] : p.Opciones;
        Lista.SelectedItem = p.Mostrar(p.Numero, p.Texto);
    }

    private Destino Armar()
    {
        if (Controles.SelectedItem is not Opcion o || Elementos.SelectedItem is not Elemento x) throw new FormatException("Elige primero un control.");
        double Seg(double min) => double.TryParse(Tiempo.Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)
            && v >= min && v <= 600 ? v : throw new FormatException($"Escribe los segundos, entre {min:0.#} y 600.");
        if (o.Accion is { } a) return a.Accion == "esperar" ? a with { Segundos = Seg(0.1) } : a is { Accion: "lanzar", Kind: "clip" } ? a with { Volver = Volver.IsChecked == true } : a;
        var p = o.P!;
        double? n = null;
        string? t = null;
        if (p.Tipo == "si") n = Lista.SelectedItem as string == "Sí" ? 1 : 0;
        else if (p.Tipo == "lista") t = Lista.SelectedItem as string ?? throw new FormatException("Elige un valor de la lista.");
        else (n, t) = p.Entender(Valor.Text);
        return new Destino
        {
            Kind = x.Kind, Name = x.Name, Parent = x.Parent, Id = x.Id, Capa = x.Capa, Accion = "poner", Ruta = p.Ruta, Control = p.Grupo == "General" ? p.Nombre : $"{p.Grupo}, {p.Nombre}",
            Numero = n, Texto = t, Muestra = p.Mostrar(n, t), Segundos = p.Tipo == "rango" ? Seg(0) : 0, Volver = Volver.IsChecked == true
        };
    }

    private void Hacer(Action<Destino> f)
    {
        try { Falla.Text = ""; f(Armar()); } catch (FormatException x) { Falla.Text = x.Message; }
    }

    private int Lugar(Elegido x)
    {
        for (int i = 0; i < _elegidos.Count; i++) if (ReferenceEquals(_elegidos[i], x)) return i;
        return -1;
    }

    /// <summary>Agrega la acción, o reemplaza la que se está editando sin cambiarla de lugar.</summary>
    private void Poner(Destino d)
    {
        var nuevo = new Elegido(d);
        if (_editando is { } x && Lugar(x) is >= 0 and var i) _elegidos[i] = nuevo; else _elegidos.Add(nuevo);
        Editando(null);
        Elegidos.SelectedItem = nuevo;
        Elegidos.ScrollIntoView(nuevo);
    }

    private void AlAnadir(object s, RoutedEventArgs e) => Hacer(Poner);
    private void AlDejar(object s, RoutedEventArgs e) { Editando(null); Falla.Text = ""; }

    private void Editando(Elegido? x)
    {
        _editando = x;
        BotonAnadir.Content = x is null ? "Añadir al cue" : "Guardar cambio";
        BotonDejar.Visibility = x is null ? Visibility.Collapsed : Visibility.Visible;
        Barra.BorderBrush = x is null ? (System.Windows.Media.Brush)FindResource("Linea") : (System.Windows.Media.Brush)FindResource("Aviso");
    }

    private void AlEditar(object s, RoutedEventArgs e)
    {
        if (Elegidos.SelectedItem is Elegido x) _ = Editar(x);
        else Falla.Text = "Elige primero una acción de la lista.";
    }

    /// <summary>Lleva el menú hasta el control de una acción ya cargada, con sus valores.</summary>
    private async Task Editar(Elegido x)
    {
        var d = x.D;
        Editando(x);
        _cargando = true;
        try
        {
            Busca.Text = "";
            Tipo.SelectedItem = Tipo.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == d.Kind);
            Filtrar();
            var en = Arena.Buscar(_c.Arena.Actual, d).E;
            Elementos.SelectedItem = Elementos.Items.Cast<Elemento>().FirstOrDefault(k => d.Kind == "app" ? k.Ruta == d.Accion : en is not null && k.Id == en.Id && k.Ruta == en.Ruta);
        }
        finally { _cargando = false; }
        await CargarElemento();
        if (!ReferenceEquals(_editando, x)) return;
        if (Elementos.SelectedItem is null) { Falla.Text = $"No encuentro «{d.Name}» en Arena. Elige otro para reemplazarlo."; return; }
        Elementos.ScrollIntoView(Elementos.SelectedItem);
        var p = d.Accion == "poner" ? _controles.Find(k => k.Ruta == d.Ruta) : null;
        if (d.Accion == "poner" && p is null) { Falla.Text = $"Ese video ya no tiene «{d.Control}». Elige otro control."; return; }
        Grupos.SelectedItem = p?.Grupo ?? Acciones;
        Controles.SelectedItem = Controles.Items.Cast<Opcion>().FirstOrDefault(o => p is not null ? o.P?.Ruta == p.Ruta
            : o.Accion is { } a && a.Accion == d.Accion && (d.Accion != "cue" || a.Texto == d.Texto));
        if (Controles.SelectedItem is null) { Falla.Text = "Esa acción ya no existe. Elige otra."; return; }
        Controles.ScrollIntoView(Controles.SelectedItem);
        if (p is not null)
        {
            Valor.Text = p.Mostrar(d.Numero, d.Texto);
            Lista.SelectedItem = p.Mostrar(d.Numero, d.Texto);
        }
        Tiempo.Text = d.Segundos.ToString("0.##");
        Volver.IsChecked = d.Volver;
        Falla.Text = "";
    }

    private void AlProbar(object s, RoutedEventArgs e) => Hacer(_c.Probar);
    private void Mover(int paso)
    {
        int i = Elegidos.SelectedIndex;
        if (i >= 0 && i + paso >= 0 && i + paso < _elegidos.Count) _elegidos.Move(i, i + paso);
    }
    private void AlSubir(object s, RoutedEventArgs e) => Mover(-1);
    private void AlBajar(object s, RoutedEventArgs e) => Mover(1);
    private void AlQuitar(object s, RoutedEventArgs e) { if (Elegidos.SelectedIndex is >= 0 and var i) { if (ReferenceEquals(_elegidos[i], _editando)) Editando(null); _elegidos.RemoveAt(i); } }
    private void AlUsarHora(object s, RoutedEventArgs e) { if (_c.Monitor.Estado().Hora is { } h) Completa.Text = h.ToString(); }

    private void AlGuardar(object s, RoutedEventArgs e)
    {
        try
        {
            if (_editando is not null) Poner(Armar());      // no perder un cambio que quedó a medias
            if (Tc.Parse(Completa.Text).Segundos(30) < InicioCancion.Segundos(30)) throw new FormatException("El cue no puede ir antes del inicio de la canción.");
            _c.GuardarCue(((Cancion)Canciones.SelectedItem).Id, _antes with { Nombre = Nombre.Text.Trim(), Desfase = Tc.Parse(Desfase.Text).ToString(), Targets = [.. _elegidos.Select(x => x.D)] });
            Close();
        }
        catch (FormatException x) { Falla.Text = x.Message; }
    }
}
