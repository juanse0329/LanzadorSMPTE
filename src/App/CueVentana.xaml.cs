using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

public partial class CueVentana : Hoja
{
    // clase y no registro: dos acciones iguales siguen siendo dos renglones distintos
    private sealed class Elegido(Destino d)
    {
        public Destino D { get; } = d;
        public override string ToString() => MainWindow.Frase(D, D.Name);
    }
    public sealed record Opcion(string Texto, string Ahora, Destino? Accion, Parametro? P)
    {
        public Visibility VerAhora => Ahora == "" ? Visibility.Collapsed : Visibility.Visible;
    }
    private const string Acciones = "Acciones";

    private readonly Control _c;
    private readonly Cue _antes;
    private readonly bool _nuevo;
    private bool _enlazando;
    private List<Parametro> _controles = [];
    private int _pedido;
    private Elegido? _editando;
    private bool _cargando, _leyendo;
    private Quiere? _quiere;
    /// <summary>Lo que debe quedar elegido cuando lleguen los controles de otro elemento.</summary>
    private sealed record Quiere(string? Ruta, string Control, string Accion, string? Cue, string Valor, string Tiempo, int Queda, string Cuantos, string Regreso);
    private readonly ObservableCollection<Elegido> _elegidos;
    private readonly List<Elegido[]> _deshacer = [], _rehacer = [];

    public CueVentana(Control control, string cancion, Cue? cue)
    {
        _c = control;
        (_antes, _nuevo) = (cue ?? new Cue(), cue is null);
        _elegidos = [.. _antes.Targets.Select(t => new Elegido(t))];
        InitializeComponent();
        Encabezado.Text = cue is null ? "Agregar cue" : "Editar cue";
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

    private void AlElegirElemento(object s, RoutedEventArgs e)
    {
        if (_cargando) return;
        // al reemplazar un video, grupo o capa por otro se conserva lo que hacía
        if (_editando is null) _quiere = null;
        else if (!_leyendo && Controles.SelectedItem is Opcion o)
            _quiere = new(o.P?.Ruta, o.Texto, o.Accion?.Accion ?? "poner", o.Accion?.Texto, o.P?.Tipo is "si" or "lista" ? Lista.SelectedItem as string ?? "" : Valor.Text, Tiempo.Text, Queda.SelectedIndex, Cuantos.Text, Regreso.Text);
        _ = Reemplazar();
    }

    private async Task Reemplazar()
    {
        if (await CargarElemento() && _editando is not null && _quiere is { } q && Elementos.SelectedItem is not null) Aplicar(q);
    }

    /// <summary>Elige el mismo control u opción en el elemento actual. Si no lo tiene, lo dice y no elige otro por su cuenta.</summary>
    private bool Aplicar(Quiere q)
    {
        var p = q.Ruta is null ? null : _controles.Find(k => k.Ruta == q.Ruta);
        if (q.Ruta is not null && p is null) { Falla.Text = $"Ese elemento no tiene «{q.Control}». Elige otro control."; Controles.SelectedIndex = -1; return false; }
        Grupos.SelectedItem = p?.Grupo ?? Acciones;
        var o = Controles.Items.Cast<Opcion>().FirstOrDefault(k => p is not null ? k.P?.Ruta == p.Ruta : k.Accion is { } a && a.Accion == q.Accion && (q.Accion != "cue" || a.Texto == q.Cue));
        if (o is null) { Falla.Text = "Elige qué debe hacer."; Controles.SelectedIndex = -1; return false; }
        Controles.SelectedItem = o;
        Controles.ScrollIntoView(o);
        if (p is not null) { Valor.Text = q.Valor; Lista.SelectedItem = q.Valor; }
        Tiempo.Text = q.Tiempo;
        (Queda.SelectedIndex, Cuantos.Text, Regreso.Text) = (q.Queda, q.Cuantos, q.Regreso);
        Falla.Text = "";
        return true;
    }

    /// <summary>Dice si los controles que quedaron son los del elemento pedido.</summary>
    private async Task<bool> CargarElemento()
    {
        int pedido = ++_pedido;
        _controles = [];
        // vaciar primero: si «Acciones» siguiera elegida, el panel conservaría las opciones del elemento anterior
        Grupos.ItemsSource = null;
        Controles.ItemsSource = null;
        _leyendo = false;
        if (Elementos.SelectedItem is not Elemento x) return true;
        Grupos.ItemsSource = new[] { Acciones };
        Grupos.SelectedIndex = 0;
        if (x.Kind is not ("clip" or "layer" or "layergroup" or "composition")) return true;
        // mientras llega el control que se está editando no queda otro elegido en su lugar
        if (_editando is not null && _quiere?.Ruta is not null) Controles.SelectedIndex = -1;
        _leyendo = true;
        List<Parametro>? leidos = null;
        try { leidos = await _c.Arena.Controles(x); }
        catch (Exception f) when (f is System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException) { }
        if (pedido != _pedido) return false;       // ya eligió otro
        _leyendo = false;
        if (leidos is null) { Falla.Text = "Arena no devolvió los controles de ese elemento."; return _quiere?.Ruta is null; }
        _controles = leidos;
        Grupos.ItemsSource = null;
        Grupos.ItemsSource = new[] { Acciones }.Concat(leidos.Select(p => p.Grupo).Distinct()).ToArray();
        Grupos.SelectedIndex = 0;
        return true;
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
        PanelQueda.Visibility = V(p is not null || video);
        PanelQueda.Margin = new(0, p is null ? 0 : 10, 0, 0);
        MostrarQueda();
        if (video) Indicacion.Visibility = Visibility.Collapsed;
        BotonAnadir.IsEnabled = BotonProbar.IsEnabled = o is not null;
        BotonProbar.Visibility = V(!espera);
        if (p is null) return;
        TituloValor.Text = p.Tipo == "rango" && p.Min > double.MinValue && p.Max < double.MaxValue ? $"{p.Nombre}: de {p.Mostrar(p.Min, null)} a {p.Mostrar(p.Max, null)}" : p.Nombre;
        Valor.Text = p.Mostrar(p.Numero, p.Texto);
        Lista.ItemsSource = p.Tipo == "si" ? ["Sí", "No"] : p.Opciones;
        Lista.SelectedItem = p.Mostrar(p.Numero, p.Texto);
    }

    private void AlElegirQueda(object s, RoutedEventArgs e) => MostrarQueda();

    /// <summary>Los segundos solo aparecen cuando hacen falta.</summary>
    private void MostrarQueda()
    {
        if (PanelRegreso is null) return;
        PanelCuantos.Visibility = Queda.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        // volver poco a poco solo tiene sentido en un control con recorrido, no en un sí o no
        PanelRegreso.Visibility = Queda.SelectedIndex > 0 && (Controles?.SelectedItem as Opcion)?.P?.Tipo == "rango" ? Visibility.Visible : Visibility.Collapsed;
    }

    private Destino Armar()
    {
        if (Controles.SelectedItem is not Opcion o || Elementos.SelectedItem is not Elemento x) throw new FormatException("Elige primero un control.");
        double Seg(double min, TextBox? de = null) => double.TryParse((de ?? Tiempo).Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)
            && v >= min && v <= 600 ? v : throw new FormatException($"Escribe los segundos, entre {min:0.#} y 600.");
        Destino Durar(Destino d)
        {
            if (Queda.SelectedIndex == 1) d = d with { Activa = Seg(0.1, Cuantos) }; else if (Queda.SelectedIndex == 2) d = d with { Volver = true };
            if (d.Termina && PanelRegreso.Visibility == Visibility.Visible) d = d with { Vuelve = Seg(0, Regreso) };
            return d.Activa > 0 && d.Activa < d.Segundos ? throw new FormatException($"Tarda {d.Segundos:0.##} s en llegar al valor: debe quedar activa al menos ese tiempo.") : d;
        }
        if (o.Accion is { } a) return a.Accion == "esperar" ? a with { Segundos = Seg(0.1) } : a is { Accion: "lanzar", Kind: "clip" } ? Durar(a) : a;
        var p = o.P!;
        double? n = null;
        string? t = null;
        if (p.Tipo == "si") n = Lista.SelectedItem as string == "Sí" ? 1 : 0;
        else if (p.Tipo == "lista") t = Lista.SelectedItem as string ?? throw new FormatException("Elige un valor de la lista.");
        else (n, t) = p.Entender(Valor.Text);
        return Durar(new Destino
        {
            Kind = x.Kind, Name = x.Name, Parent = x.Parent, Id = x.Id, Capa = x.Capa, Accion = "poner", Ruta = p.Ruta, Control = p.Grupo == "General" ? p.Nombre : $"{p.Grupo}, {p.Nombre}",
            Numero = n, Texto = t, Muestra = p.Mostrar(n, t), Segundos = p.Tipo == "rango" ? Seg(0) : 0
        });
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
        Recordar();
        if (_editando is { } x && Lugar(x) is >= 0 and var i) _elegidos[i] = nuevo; else _elegidos.Add(nuevo);
        Editando(null);
        Elegidos.UnselectAll();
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
        if (Elegidos.SelectedItems.Count > 1) Falla.Text = "Elige una sola acción para editarla.";
        else if (Elegidos.SelectedItem is Elegido x) _ = Editar(x);
        else Falla.Text = "Elige primero una acción de la lista.";
    }

    /// <summary>Lleva el menú hasta el control de una acción ya cargada, con sus valores.</summary>
    private async Task Editar(Elegido x)
    {
        var d = x.D;
        Editando(x);
        bool lista = d.Texto is not null && d.Accion == "poner";
        _quiere = new(d.Accion == "poner" ? d.Ruta : null, d.Control ?? "", d.Accion, d.Accion == "cue" ? d.Texto : null, lista ? d.Texto! : d.Muestra ?? "", d.Segundos.ToString("0.##"),
            d.Activa > 0 ? 1 : d.Volver ? 2 : 0, d.Activa > 0 ? d.Activa.ToString("0.##") : "6", d.Vuelve.ToString("0.##"));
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
        if (!await CargarElemento() || !ReferenceEquals(_editando, x)) return;
        if (Elementos.SelectedItem is null) { Falla.Text = $"No encuentro «{d.Name}» en Arena. Elige otro para reemplazarlo."; return; }
        Elementos.ScrollIntoView(Elementos.SelectedItem);
        // el valor guardado manda sobre el texto con que se mostraba
        if (_quiere.Ruta is { } ruta && _controles.Find(k => k.Ruta == ruta) is { } p) _quiere = _quiere with { Valor = p.Mostrar(d.Numero, d.Texto) };
        Aplicar(_quiere);
    }

    private void AlProbar(object s, RoutedEventArgs e) => Hacer(_c.Probar);
    /// <summary>Lo elegido en la lista, en el orden del cue.</summary>
    private List<int> Marcadas() => [.. Elegidos.SelectedItems.Cast<Elegido>().Select(_elegidos.IndexOf).Order()];

    private void Mover(int paso)
    {
        var son = Marcadas();
        if (son.Count == 0 || son[0] + paso < 0 || son[^1] + paso >= _elegidos.Count) return;
        Recordar();
        foreach (int i in paso < 0 ? son : son.AsEnumerable().Reverse()) _elegidos.Move(i, i + paso);
        Marcar(son.Select(i => _elegidos[i + paso]));
    }

    private void Marcar(IEnumerable<Elegido> cuales)
    {
        var lista = cuales.ToArray();
        Elegidos.UnselectAll();
        foreach (var x in lista) Elegidos.SelectedItems.Add(x);
        if (lista.Length > 0) Elegidos.ScrollIntoView(lista[^1]);
    }

    private void AlSubir(object s, RoutedEventArgs e) => Mover(-1);
    private void AlBajar(object s, RoutedEventArgs e) => Mover(1);

    private void AlQuitar(object s, RoutedEventArgs e)
    {
        var son = Marcadas();
        if (son.Count == 0) return;
        Recordar();
        foreach (int i in son.AsEnumerable().Reverse()) { if (ReferenceEquals(_elegidos[i], _editando)) Editando(null); _elegidos.RemoveAt(i); }
    }

    /// <summary>Copia lo elegido debajo. Si todo es del mismo tipo, pregunta una sola vez dónde aplicar las copias.</summary>
    private void AlDuplicar(object s, RoutedEventArgs e)
    {
        var son = Marcadas().Select(i => _elegidos[i]).ToList();
        if (son.Count == 0) { Falla.Text = "Elige primero una o varias acciones de la lista."; return; }
        Falla.Text = "";
        void Copiar(List<Destino> copias)
        {
            var ultima = son.Select(_elegidos.IndexOf).Max();      // -1 si las quitaron mientras tanto
            Recordar();
            var nuevas = copias.ConvertAll(d => new Elegido(d));
            for (int i = 0; i < nuevas.Count; i++) _elegidos.Insert(ultima < 0 ? _elegidos.Count : ultima + 1 + i, nuevas[i]);
            Marcar(nuevas);
        }
        var acciones = son.ConvertAll(x => x.D);
        if (acciones[0].Kind is "app" or "composition" || acciones.Exists(d => d.Kind != acciones[0].Kind)) Copiar(acciones);
        else ((MainWindow)Window.GetWindow(this)).Ventanas.Abrir(new DuplicarVentana(_c, acciones, Copiar), 480);
    }

    // ---------- deshacer dentro del editor ----------
    private void Recordar() { _deshacer.Add([.. _elegidos]); _rehacer.Clear(); }

    private void Pasar(List<Elegido[]> de, List<Elegido[]> a)
    {
        if (de.Count == 0) return;
        a.Add([.. _elegidos]);
        var x = de[^1];
        de.RemoveAt(de.Count - 1);
        Editando(null);
        Falla.Text = "";
        _elegidos.Clear();
        foreach (var k in x) _elegidos.Add(k);
    }

    public override bool Tecla(System.Windows.Input.KeyEventArgs e)
    {
        int que = Deshace(e);
        if (que != 0) Pasar(que > 0 ? _deshacer : _rehacer, que > 0 ? _rehacer : _deshacer);
        return que != 0;
    }

    private void AlUsarHora(object s, RoutedEventArgs e) { if (_c.Monitor.Estado().Reloj is { } h) Completa.Text = h.ToString(); }

    /// <summary>Pregunta antes de reemplazar lo que otra persona cambió o borró. Verdadero si se sigue.</summary>
    public static bool Choque(FrameworkElement desde, bool borrado, string que) => AvisoVentana.Preguntar(Window.GetWindow(desde), borrado ? $"¿Volver a crear {que}?" : $"¿Reemplazar {que}?",
        borrado ? "Lo borraron mientras lo editabas, quizá desde una tablet." : "Cambió mientras lo editabas, quizá desde una tablet. Si sigues, se pierde ese cambio.", true, "Volver al editor", borrado ? "Crear" : "Reemplazar") is "Crear" or "Reemplazar";

    private void AlGuardar(object s, RoutedEventArgs e)
    {
        try
        {
            if (_editando is not null) Poner(Armar());      // no perder un cambio que quedó a medias
            if (Tc.Parse(Completa.Text).Segundos(30) < InicioCancion.Segundos(30)) throw new FormatException("El cue no puede ir antes del inicio de la canción.");
            // alguien más pudo cambiarlo desde una tablet: no se pisa sin preguntar
            if (!_nuevo && _c.Cambio(_antes) && !Choque(this, _c.BuscarCue(_antes.Id) is null, "el cue")) return;
            _c.GuardarCue(((Cancion)Canciones.SelectedItem).Id, _antes with { Nombre = Nombre.Text.Trim(), Desfase = Tc.Parse(Desfase.Text).ToString(), Targets = [.. _elegidos.Select(x => x.D)] });
            Close();
        }
        catch (FormatException x) { Falla.Text = x.Message; }
    }
}
