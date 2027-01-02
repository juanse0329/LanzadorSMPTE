using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

/// <summary>Solo para revisión: maneja la app con datos ficticios y guarda imágenes de las ventanas.</summary>
internal static class Capturas
{
    public static bool Activas { get; private set; }

    [DllImport("user32.dll")] private static extern bool MoveWindow(IntPtr h, int x, int y, int an, int al, bool pintar);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint op, int x, int y, int dato, IntPtr extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte tecla, byte codigo, uint op, IntPtr extra);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int como);

    /// <summary>Usa el Bloc de notas en lugar de Arena para comprobar que la vista sigue a otra ventana.</summary>
    private static async Task ProbarAcople(MainWindow v, Control c)
    {
        VistaVentana.Programa = "notepad";
        using var p = Process.Start("notepad.exe");
        for (int i = 0; i < 50 && p.MainWindowHandle == 0; i++) { await Task.Delay(100); p.Refresh(); }
        IntPtr h = p.MainWindowHandle, yo = new System.Windows.Interop.WindowInteropHelper(v.Vista!).Handle;
        try
        {
            if (h == 0) throw new InvalidOperationException("no abrió la ventana de prueba");
            async Task Lugar(int x, int y, int an, int al)
            {
                MoveWindow(h, x, y, an, al, true);
                await Task.Delay(2600);
                VistaVentana.GetWindowRect(h, out var a);
                VistaVentana.GetWindowRect(yo, out var r);
                int dx = a.Derecha - r.Derecha, dy = a.Abajo - r.Abajo;
                c.Anotar(Nivel.Info, $"Acople: ventana en {a.Izquierda},{a.Arriba} a {a.Derecha},{a.Abajo}; vista a {dx} y {dy} de la esquina; visible {v.Vista!.IsVisible}");
                if (dx != c.Show.Vista.Derecha || dy != c.Show.Vista.Abajo) throw new InvalidOperationException($"La vista no siguió a la ventana: {dx}, {dy}");
            }
            await Lugar(20, 20, 700, 560);
            await Lugar(120, 60, 800, 620);
            ShowWindow(h, 6);
            await Task.Delay(500);
            if (v.Vista!.IsVisible) throw new InvalidOperationException("La vista no se escondió al minimizar");
            ShowWindow(h, 9);
            await Task.Delay(500);
            if (!v.Vista!.IsVisible) throw new InvalidOperationException("La vista no volvió al restaurar");
        }
        finally { p.Kill(); }
        await Task.Delay(300);
    }

    /// <summary>El llenado corre una sola vez en cada ventana, aunque el show cambie y Arena avise en la mitad.</summary>
    private static async Task MedirLlenado(MainWindow v, Control c, ServicioAudio audio)
    {
        static Relleno? Activo(DependencyObject o)
        {
            if (o is Relleno { Avance: not null } r) return r;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) if (Activo(VisualTreeHelper.GetChild(o, i)) is { } x) return x;
            return null;
        }
        int antes = Relleno.Inicios;
        var pasos = new List<(double T, double App, double Vista)>();
        audio.Reproducir(Tc.Parse("01:59:59:00"), 30);
        await Task.Delay(1900);
        if (Activo(v) is not { } a || Activo(v.Vista!) is not { } b) throw new InvalidOperationException("No hay llenado");
        void Cuadro(object? s, EventArgs e) => pasos.Add((((RenderingEventArgs)e).RenderingTime.TotalMilliseconds, a.Escala?.ScaleX ?? -1, b.Escala?.ScaleX ?? -1));
        CompositionTarget.Rendering += Cuadro;
        await Task.Delay(500);
        c.AlternarCue("c", "c2");
        await c.Arena.Actualizar();
        await Task.Delay(700);
        c.AlternarCue("c", "c2");
        await Task.Delay(700);
        CompositionTarget.Rendering -= Cuadro;
        // cuánto se aparta de una línea recta
        var x = pasos.DistinctBy(p => p.T).ToArray();
        double Desvio(Func<(double T, double App, double Vista), double> f) => x.Max(p => Math.Abs(f(p) - (f(x[0]) + (p.T - x[0].T) / 4000)));
        double pausa = x.Zip(x.Skip(1), (p, q) => q.T - p.T).Max(), d1 = Desvio(p => p.App), d2 = Desvio(p => p.Vista);
        c.Anotar(Nivel.Info, $"Llenado: {Relleno.Inicios - antes} inicios en 2 ventanas, {x.Length} cuadros en {(x[^1].T - x[0].T) / 1000:0.0} s, mayor pausa {pausa:0} ms, desvío {d1:P1} y {d2:P1}");
        if (Relleno.Inicios - antes != 2 || d1 > 0.01 || d2 > 0.01) throw new InvalidOperationException("El llenado no es continuo");
    }

    /// <summary>Enciende el servidor desde la pestaña App, deja entrar una tablet, le cambia el permiso y la quita, todo con los botones.</summary>
    private static async Task ProbarServidor(MainWindow v, Control c, Action<System.Windows.Controls.Primitives.ButtonBase> clic, Func<string, System.Windows.Controls.Button> boton, Action<string> foto)
    {
        var s = App.Servidor!;
        var p = v.PanelServidor;
        async Task Hasta(Func<bool> f, string que) { for (int i = 0; i < 60 && !f(); i++) await Task.Delay(100); if (!f()) throw new InvalidOperationException("Servidor: " + que); }
        void Poner(bool si) { p.Encendido.IsChecked = si; clic(p.Encendido); }
        v.Pestanas.SelectedIndex = 4;
        await Task.Delay(400);
        if (s.Abierto || s.Ajustes.Encendido) throw new InvalidOperationException("El servidor no arrancó apagado");
        Poner(true);
        await Hasta(() => s.Abierto && p.Estado.Text.StartsWith("Encendido. Ninguna") && p.Direcciones.Children.Count > 0, "no encendió: " + s.Estado);
        p.Nombre.Text = "Mesa de video"; p.AlNombrar(p, new RoutedEventArgs());
        if (s.Equipo != "Mesa de video") throw new InvalidOperationException("No cambió el nombre");
        System.Windows.Controls.CheckBox Red(string n) => p.Redes.Children.OfType<System.Windows.Controls.CheckBox>().First(x => System.Windows.Automation.AutomationProperties.GetName(x) == $"Red: {n}");
        await Hasta(() => p.Redes.Children.Count >= 3, "no mostró las redes");
        string una = s.VerRedes().First(r => !r.Ip.StartsWith("169.254.")).Nombre;
        clic(Red(una)); await Hasta(() => s.Ajustes.Redes.SequenceEqual([una]) && s.Abierto && Red(una).IsChecked == true && Red("Todas las redes").IsChecked == false, "no eligió una red");
        clic(Red(una)); if (s.Ajustes.Redes.Count != 1 || !p.Falla.IsVisible || Red(una).IsChecked != true) throw new InvalidOperationException("Servidor: dejó quitar la última red");
        clic(Red(Servidor.PorUsb)); await Hasta(() => s.Ajustes.Redes.Count == 2 && s.Abierto && !p.Falla.IsVisible && p.Estado.Text.StartsWith("Encendido. Ninguna"), "no sumó el USB: " + s.Estado);
        p.Redes.BringIntoView(); await Task.Delay(400); foto("servidor-redes");
        clic(Red("Todas las redes")); await Hasta(() => s.Ajustes.Redes.Count == 0 && s.Abierto, "no volvió a todas las redes");
        clic(p.BotonAgregar);
        await Hasta(() => s.Pin.Length == 6 && p.CajaPin.IsVisible && p.Vence.Text.StartsWith("Vence en"), "no mostró el PIN");
        p.CajaPin.BringIntoView(); await Task.Delay(400); foto("servidor-pin");
        using (var t = new System.Net.Sockets.TcpClient())
        {
            await t.ConnectAsync("127.0.0.1", s.Ajustes.Puerto);
            var r = new StreamReader(t.GetStream());
            await r.ReadLineAsync();
            await t.GetStream().WriteAsync(System.Text.Encoding.UTF8.GetBytes($"{{\"tipo\":\"vincular\",\"protocolo\":1,\"tablet\":\"tablet-de-prueba\",\"nombre\":\"Tablet de prueba\",\"pin\":\"{s.Pin}\"}}\n"));
            await Hasta(() => s.Conectadas.Length == 1 && !p.CajaPin.IsVisible && p.Lista.Children.Count == 1 && p.Estado.Text == "Encendido. 1 tablet conectada.", "no entró la tablet");
            p.Lista.BringIntoView(); await Task.Delay(400); foto("servidor-conectada");
            clic(boton("Control completo")); await Task.Delay(700); foto("servidor-permiso");
            clic(boton("Solo ver")); await Task.Delay(700);
            await Hasta(() => s.Ajustes.Tablets[0].SoloVer, "no quedó en solo ver");
        }
        s.Olvidar("tablet-de-prueba");
        await Hasta(() => p.Lista.Children.Count == 0 && p.SinTablets.IsVisible, "no se quitó la tablet");
        Poner(false);
        await Hasta(() => !s.Abierto && !p.Abierto.IsVisible, "no apagó");
        c.Anotar(Nivel.Info, "Servidor: encender, PIN, permiso, quitar y apagar desde la pestaña App");
    }

    public static async Task Hacer(MainWindow v, Control c, ServicioAudio audio, string destino)
    {
        Activas = true;
        Directory.CreateDirectory(destino);
        void Clic(System.Windows.Controls.Primitives.ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b));
        void Rueda(UIElement u, int delta) => u.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
        T Buscar<T>(DependencyObject o, Func<T, bool> cual) where T : DependencyObject
        {
            T? B(DependencyObject d)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                {
                    var h = VisualTreeHelper.GetChild(d, i);
                    if (h is T t && cual(t)) return t;
                    if (B(h) is { } x) return x;
                }
                return null;
            }
            return B(o) ?? throw new InvalidOperationException($"No apareció un {typeof(T).Name}");
        }
        System.Windows.Controls.Button Boton(string texto) => Buscar<System.Windows.Controls.Button>(v.Lienzo, b => b.IsVisible && (b.Content as string == texto || b.Content is System.Windows.Controls.TextBlock t && t.Text == texto));
        void Foto(Window w, string n)
        {
            w.UpdateLayout();
            var raiz = (FrameworkElement)w.Content;
            var img = new RenderTargetBitmap((int)raiz.ActualWidth + 40, (int)raiz.ActualHeight + 40, 96, 96, PixelFormats.Pbgra32);
            var fondo = new DrawingVisual();
            using (var d = fondo.RenderOpen())
            {
                d.DrawRectangle(w.Background, null, new Rect(0, 0, img.Width, img.Height));
                d.DrawRectangle(new VisualBrush(raiz) { Stretch = Stretch.None }, null, new Rect(20, 20, raiz.ActualWidth, raiz.ActualHeight));
            }
            img.Render(fondo);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(img));
            using var f = File.Create(Path.Combine(destino, n + ".png"));
            png.Save(f);
        }
        try
        {
            await Task.Delay(3000);
            void Tecla(byte t, bool ctrl = false)
            {
                SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(v).Handle);
                if (ctrl) keybd_event(0x11, 0, 0, 0);
                keybd_event(t, 0, 0, 0); keybd_event(t, 0, 2, 0);
                if (ctrl) keybd_event(0x11, 0, 2, 0);
            }
            string Cues() => string.Join("|", c.Show.Canciones.OrderBy(x => x.Id).SelectMany(x => x.Cues.OrderBy(q => q.Id).Select(q => $"{x.Id} {q.Id} {q.Nombre} {q.Desfase} {q.Activo} {q.Targets.Count}")));
            // En vivo recién abierta la app, sin que haya sonado nada: ya se ven las canciones
            v.AbrirEnVivo();
            await Task.Delay(900);
            if (Buscar<System.Windows.Controls.ItemsControl>(v.Lienzo, x => x.Name == "Canciones" && x.IsVisible) is { } vacias && (vacias.Items.Count != 3 || vacias.ActualHeight < 40)) throw new InvalidOperationException("En vivo no muestra las canciones al abrir");
            Foto(v, "vivo-al-abrir");
            v.SalirDePagina();
            c.PonerAutomatico(true);
            audio.Reproducir(Tc.Parse("00:59:58:00"), 30);
            await Task.Delay(5000);
            v.MostrarVista(true);
            await Task.Delay(600);
            Foto(v.Vista!, "vista");
            v.Vista!.Pestana(1); await Task.Delay(300); Foto(v.Vista!, "vista-entrada");
            v.Vista!.Pestana(2); await Task.Delay(300); Foto(v.Vista!, "vista-simulador");
            v.Vista!.Pestana(0);
            await ProbarAcople(v, c);
            for (int i = 0; i < 5; i++) { v.Pestanas.SelectedIndex = i; await Task.Delay(400); Foto(v, $"principal-{i + 1}"); }
            await ProbarServidor(v, c, Clic, Boton, n => Foto(v, n));
            v.Pestanas.SelectedIndex = 0; await Task.Delay(300);
            v.Ventanas.Usado(Boton("Editar"));
            var ed = new CueVentana(c, c.Show.Canciones[0].Id, c.Show.Canciones[0].Cues[0]);
            v.Ventanas.Abrir(ed, 1080, grande: true);
            await Task.Delay(120);
            Foto(v, "ventana-saliendo");
            await Task.Delay(1200);
            ed.Elementos.SelectedIndex = 1;
            await Task.Delay(800);
            ed.Grupos.SelectedItem = "Transform";
            await Task.Delay(300);
            ed.Controles.SelectedIndex = 1;
            ed.Valor.Text = "120 %";
            ed.Tiempo.Text = "2";
            ed.Queda.SelectedIndex = 1;
            ed.Cuantos.Text = "1";
            ed.Regreso.Text = "1.5";
            ed.BotonAnadir.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (!ed.Falla.Text.Contains("al menos ese tiempo")) throw new InvalidOperationException("Dejó una acción más corta que su transición: " + ed.Falla.Text);
            ed.Cuantos.Text = "6";
            ed.BotonAnadir.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(300);
            Foto(v, "editor");
            // editar la acción recién cargada: debe volver a mostrar sus valores y conservar su lugar
            int antes = ed.Elegidos.Items.Count;
            ed.Tipo.SelectedIndex = 1;
            ed.Elegidos.SelectedIndex = antes - 1;
            ed.BotonEditar.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(1000);
            if (ed.Valor.Text != "120 %" || ed.Tiempo.Text != "2" || ed.Queda.SelectedIndex != 1 || ed.Cuantos.Text != "6" || ed.Regreso.Text.Replace(',', '.') != "1.5") throw new InvalidOperationException($"Editar no cargó los valores: {ed.Valor.Text}, {ed.Tiempo.Text}");
            ed.Valor.Text = "80";
            Foto(v, "editando");
            ed.BotonAnadir.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(300);
            string final = ed.Elegidos.Items[antes - 1]!.ToString()!;
            if (ed.Elegidos.Items.Count != antes || !final.Contains("80 %") || !final.Contains("por 6 s, y volver en 1")) throw new InvalidOperationException("Editar no reemplazó la acción: " + final);
            // reemplazar el video de una acción: cambia el elemento y se conserva lo que hacía
            async Task Cambiar(int accion, string por, string hace)
            {
                ed.Elegidos.SelectedIndex = accion;
                ed.BotonEditar.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Task.Delay(1000);
                ed.Elementos.SelectedItem = ed.Elementos.Items.Cast<Elemento>().First(x => x.Name.StartsWith(por));
                await Task.Delay(1000);
                if (accion > 0) Foto(v, "reemplazando");
                ed.BotonAnadir.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Task.Delay(200);
                string t = ed.Elegidos.Items[accion]!.ToString()!;
                c.Anotar(Nivel.Info, "Reemplazo: " + t);
                if (ed.Elegidos.Items.Count != antes || !t.Contains(por) || !t.Contains(hace)) throw new InvalidOperationException("Reemplazar el elemento no funcionó: " + t);
            }
            await Cambiar(0, "Ciudad de noche", "lanzar");
            await Cambiar(antes - 1, "Ciudad de noche", "80 %");
            // un video por unos segundos, y uno hasta el final
            ed.Elementos.SelectedIndex = 0;
            await Task.Delay(600);
            ed.Queda.SelectedIndex = 1;
            ed.Cuantos.Text = "30";
            await Task.Delay(200);
            Foto(v, "queda-video");
            ed.Queda.IsDropDownOpen = true;
            await Task.Delay(400);
            ed.Queda.IsDropDownOpen = false;
            ed.BotonAnadir.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            string breve = ed.Elegidos.Items[^1]!.ToString()!;
            if (!breve.EndsWith("lanzar por 30 s")) throw new InvalidOperationException("No guardó los segundos del video: " + breve);
            ed.Queda.SelectedIndex = 2;
            ed.BotonAnadir.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (!ed.Elegidos.Items[^1]!.ToString()!.Contains("al terminar")) throw new InvalidOperationException("No guardó cerrar al final: " + ed.Elegidos.Items[^1]);
            // duplicar dos acciones a la vez, pasándolas a otro video
            int van = ed.Elegidos.Items.Count;
            ed.Elegidos.UnselectAll();
            ed.Elegidos.SelectedItems.Add(ed.Elegidos.Items[van - 3]);
            ed.Elegidos.SelectedItems.Add(ed.Elegidos.Items[van - 2]);
            string dos = $"{ed.Elegidos.Items[van - 3]}|{ed.Elegidos.Items[van - 2]}";
            Clic(ed.BotonDuplicar);
            await Task.Delay(900);
            var du = Buscar<DuplicarVentana>(v.Lienzo, _ => true);
            // un video que no tiene ese control: lo dice y no duplica nada
            du.Elementos.SelectedItem = du.Elementos.Items.Cast<Elemento>().First(x => x.Name == "Coro final");
            Clic(du.BotonDuplicar);
            await Task.Delay(600);
            if (!du.Falla.Text.Contains("no tiene") || ed.Elegidos.Items.Count != van) throw new InvalidOperationException("No avisó que falta el control: " + du.Falla.Text);
            du.Elementos.SelectedItem = du.Elementos.Items.Cast<Elemento>().First(x => x.Name == "Olas azules");
            await Task.Delay(200);
            Foto(v, "duplicar");
            Clic(du.BotonDuplicar);
            await Task.Delay(1200);
            string quedo = $"{ed.Elegidos.Items[van - 1]}|{ed.Elegidos.Items[van]}";
            c.Anotar(Nivel.Info, $"Duplicadas: {dos} → {quedo}");
            if (ed.Elegidos.Items.Count != van + 2 || quedo.Split("Olas azules").Length != 3 || !quedo.Contains("lanzar por 30 s") || !quedo.Contains("80 %") || ed.Elegidos.SelectedItems.Count != 2) throw new InvalidOperationException("Duplicar acciones no funcionó: " + quedo);
            Foto(v, "duplicadas");
            ed.BotonEditar.Focus();
            Tecla(0x5A, true);
            await Task.Delay(400);
            if (ed.Elegidos.Items.Count != van) throw new InvalidOperationException("Ctrl+Z no deshizo dentro del editor");
            Tecla(0x59, true);
            await Task.Delay(400);
            if (ed.Elegidos.Items.Count != van + 2) throw new InvalidOperationException("Ctrl+Y no rehízo dentro del editor");
            ed.Tipo.SelectedIndex = 2;
            ed.Close();
            await Task.Delay(500);
            // buscar escribiendo, sin abrir nada
            {
                var lista = Buscar<System.Windows.Controls.ItemsControl>(v.Lienzo, x => x.Name == "Lista" && x.IsVisible && x.Items.Count == 3);
                System.Windows.Input.Keyboard.Focus(v);
                foreach (var t in new byte[] { 0x50, 0x52, 0x55, 0x45, 0x42, 0x41, 0x20, 0x32 }) { Tecla(t); await Task.Delay(60); }      // «prueba 2»
                await Task.Delay(400);
                Foto(v, "buscar");
                if (lista.Items.Count != 1 || v.TextoBusca.Text != "prueba 2") throw new InvalidOperationException($"Buscar escribiendo no funcionó: «{v.TextoBusca.Text}», {lista.Items.Count}");
                Tecla(0x08); await Task.Delay(300);
                if (lista.Items.Count != 3 || v.TextoBusca.Text != "prueba ") throw new InvalidOperationException("Borrar una letra no funcionó");
                Tecla(0x1B); await Task.Delay(300);
                if (v.AvisoBusca.IsVisible || lista.Items.Count != 3) throw new InvalidOperationException("Esc no quitó la búsqueda");
                string[] Van() => [.. lista.Items.Cast<Fila>().Select(f => ((FilaCancion)f.V).C.Id)];
                c.Ordenar("duracion"); await Task.Delay(300);
                var porDuracion = Van();
                Clic(v.BotonOrden); await Task.Delay(700); Foto(v, "ordenar"); Tecla(0x1B); await Task.Delay(500);
                c.Ordenar("hora"); await Task.Delay(300);
                if (!porDuracion.SequenceEqual(Control.Ordenadas(c.Show.Canciones, "duracion").Select(x => x.Id)) || !Van().SequenceEqual(Control.Ordenadas(c.Show.Canciones, "hora").Select(x => x.Id))) throw new InvalidOperationException("La lista no siguió el orden elegido");
                c.Anotar(Nivel.Info, "Buscar y ordenar: bien");
            }
            // copiar un cue a otra canción, y deshacerlo con el teclado
            string cuesAntes = Cues();
            var cop = new CopiarVentana(c, "a", c.BuscarCue("a2")!);
            v.Ventanas.Abrir(cop, 460);
            await Task.Delay(900);
            var casilla = Buscar<System.Windows.Controls.CheckBox>(cop, x => ((Cancion)x.Tag).Id == "c");
            cop.Busca.Text = ((Cancion)casilla.Tag).Nombre.ToUpperInvariant();
            await Task.Delay(300);
            if (cop.Lista.Children.OfType<System.Windows.Controls.CheckBox>().Count(x => x.IsVisible) != 1 || !casilla.IsVisible) throw new InvalidOperationException("El buscador de copiar no filtró");
            casilla.IsChecked = true;
            Clic(casilla);
            Foto(v, "copiar");
            Clic(cop.BotonCopiar);
            await Task.Delay(500);
            if (c.Show.Canciones.First(x => x.Id == "c").Cues.Count(q => q.Nombre == "Coro" && q.Activo) != 1) throw new InvalidOperationException("No copió el cue a la otra canción");
            Tecla(0x5A, true);
            await Task.Delay(400);
            if (Cues() != cuesAntes) throw new InvalidOperationException("Ctrl+Z no deshizo la copia");
            c.Anotar(Nivel.Info, "Copiar entre canciones, duplicar acciones y Ctrl+Z: bien");
            await Task.Delay(500);
            v.Ventanas.Usado(Boton("+ Canción"));
            var can = new CancionVentana(c, c.Show.Canciones[0]);
            v.Ventanas.Abrir(can, 540);
            can.Inicio.Text = "01:10:00:00";
            await Task.Delay(900);
            Foto(v, "cancion");
            can.Close();
            await Task.Delay(400);
            // la animación: a la mitad de un cue de 4 segundos el verde va por la mitad
            audio.Reproducir(Tc.Parse("01:59:59:00"), 30);
            v.Pestanas.SelectedIndex = 0;
            (v.MinWidth, v.MinHeight) = (1360, 840);      // tamaño normal, aunque la pantalla de la prueba sea menor
            await Task.Delay(3000);
            Foto(v.Vista!, "vista-llenando");
            Foto(v, "llenando");
            await Task.Delay(2500);
            await MedirLlenado(v, c, audio);
            c.PonerAutomatico(false);
            audio.Reproducir(Tc.Parse("02:00:00:00"), 30);
            await Task.Delay(6000);
            Foto(v.Vista!, "vista-bloqueada");
            // una pregunta espera la respuesta sin detener la app
            string? dijo = null;
            _ = v.Dispatcher.BeginInvoke(async () => { await Task.Delay(900); Foto(v, "aviso"); Clic(Boton("No guardar")); });
            dijo = AvisoVentana.Preguntar(v, "¿Guardar los cambios?", "La escena «Show de prueba» tiene cambios sin guardar. Si no los guardas, volverá a como estaba la última vez.", true, "Cancelar", "No guardar", "Guardar");
            if (dijo != "No guardar") throw new InvalidOperationException("La pregunta no devolvió la respuesta: " + dijo);
            await Task.Delay(400);
            Clic(Buscar<System.Windows.Controls.Button>(v.Lista, b => b.Content as string == "···"));
            await Task.Delay(700);
            Foto(v, "menu");
            v.Ventanas.CerrarTodo();
            await Task.Delay(400);
            v.ReproducirIntro(t => c.Anotar(Nivel.Info, "Intro: " + t));
            await Task.Delay(700);
            Foto(v, "intro");
            await Task.Delay(4500);
            // instantes fijos de la entrada, en 1440p, para revisar el dibujo sin depender de la velocidad del equipo
            foreach (var t in new[] { .45, .62, 1.12 })
            {
                var entrada = new Intro();
                entrada.Measure(new Size(2560, 1440));
                entrada.Arrange(new Rect(0, 0, 2560, 1440));
                entrada.Mostrar(t);
                var img = new RenderTargetBitmap(2560, 1440, 96, 96, PixelFormats.Pbgra32);
                img.Render(entrada);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(img));
                using var f = File.Create(Path.Combine(destino, $"entrada-{t * 100:0}.png"));
                png.Save(f);
            }
            audio.Cortar();
            await Task.Delay(1500);
            // En vivo sin nada sonando: las canciones, y los cues de una en su ventana
            // En vivo respeta la ventana; llenar la pantalla solo ocurre con su botón, y salir la deja como estaba
            var antesVivo = (v.WindowState, v.WindowStyle, v.ActualWidth, v.ActualHeight);
            v.AbrirEnVivo();
            await Task.Delay(700);
            if (v.EnPantallaCompleta || antesVivo != (v.WindowState, v.WindowStyle, v.ActualWidth, v.ActualHeight)) throw new InvalidOperationException("En vivo cambió la ventana");
            var pantalla = Buscar<System.Windows.Controls.Button>(v.Lienzo, b => b.Name == "BotonPantalla");
            pantalla.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(700);
            if (!v.EnPantallaCompleta || (string)pantalla.Content != "Ventana") throw new InvalidOperationException("El botón no llenó la pantalla");
            v.SalirDePagina();
            await Task.Delay(700);
            if (antesVivo != (v.WindowState, v.WindowStyle, v.ActualWidth, v.ActualHeight)) throw new InvalidOperationException("Al salir, la ventana no volvió a como estaba");
            v.AbrirEnVivo();
            await Task.Delay(700);
            if (v.EnPantallaCompleta || (string)pantalla.Content != "Pantalla completa") throw new InvalidOperationException("En vivo recordó la pantalla completa");
            c.Anotar(Nivel.Info, "En vivo: respeta la ventana y llena la pantalla solo con su botón");
            await Task.Delay(8800);
            Foto(v, "vivo-reposo");
            v.PantallaCompleta(true);
            await Task.Delay(500);
            v.VerCues(c.Show.Canciones[0]);
            await Task.Delay(800);
            Foto(v, "vivo-cues-de-una");
            c.Anotar(Nivel.Info, $"Foto difuminada: {v.Ventanas.MsFoto:0} ms");
            // con el mouse de verdad: un toque corto no lanza; sostenido, sí
            SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(v).Handle);
            var sostenido = Buscar<BotonSostenido>(v.Lienzo, b => b.IsVisible);
            var centro = sostenido.PointToScreen(new Point(sostenido.ActualWidth / 2, sostenido.ActualHeight / 2));
            async Task Apretar(int ms)
            {
                SetCursorPos((int)centro.X, (int)centro.Y);
                await Task.Delay(250);
                mouse_event(2, 0, 0, 0, 0);
                await Task.Delay(Math.Min(ms, 400));
                if (ms > 400) { Foto(v, "sosteniendo"); await Task.Delay(ms - 400); }
                mouse_event(4, 0, 0, 0, 0);
                await Task.Delay(700);
            }
            var previo = c.UltimoLanzamiento;
            await Apretar(120);
            await Apretar(300);
            // un toque corto mientras la pantalla se congela casi un segundo
            mouse_event(2, 0, 0, 0, 0);
            await Task.Delay(100);
            Thread.Sleep(150);
            mouse_event(4, 0, 0, 0, 0);
            Thread.Sleep(800);
            await Task.Delay(900);
            if (c.UltimoLanzamiento != previo) throw new InvalidOperationException("Un toque corto lanzó el cue");
            await Apretar(900);
            if (c.UltimoLanzamiento == previo) throw new InvalidOperationException("Mantener presionado no lanzó el cue");
            c.Anotar(Nivel.Info, "Mantener presionado: el toque corto no lanza y el sostenido sí");
            // Esc cierra la ventana, no la pantalla
            keybd_event(0x1B, 0, 0, 0); keybd_event(0x1B, 0, 2, 0);
            await Task.Delay(500);
            if (v.Ventanas.Hay || v.Pagina is null) throw new InvalidOperationException("Esc no cerró solo la ventana");
            v.VerCues(c.Show.Canciones[0]);
            await Task.Delay(500);
            // empieza a sonar: esa ventana se cierra sola
            c.PonerAutomatico(true);
            audio.Reproducir(Tc.Parse("00:59:59:00"), 30);
            await Task.Delay(4200);
            if (v.Ventanas.Hay) throw new InvalidOperationException("La ventana de cues no se cerró al empezar la canción");
            Foto(v, "vivo");
            var vivo = (EnVivo)v.Pagina!;
            Rueda(vivo, -120);
            await Task.Delay(900);
            Foto(v, "vivo-lista");
            if (vivo.Pliegue < .99) throw new InvalidOperationException($"La lista de cues no subió: {vivo.Pliegue}");
            Rueda(vivo, 120);
            await Task.Delay(900);
            if (vivo.Pliegue > .01) throw new InvalidOperationException($"La línea no volvió: {vivo.Pliegue}");
            // el cue que suena queda arriba en las tres listas, también cuando es de los últimos
            {
                long antesDe = c.UltimoPaso;
                for (int i = 1; i <= 14; i++)
                    c.GuardarCue("a", new Cue { Id = $"x{i}", Nombre = $"Paso {i}", Desfase = Tc.DeCuadros(i * 150, 30).ToString(), Targets = [new Destino { Kind = "app", Accion = "esperar", Segundos = .1 }] });
                double Altura(DependencyObject donde, System.Windows.Controls.ScrollViewer rodillo, string cue)
                {
                    var r = Buscar<FrameworkElement>(donde, x => x.IsVisible && x.DataContext is Fila f && f.Id == cue);
                    return r.TranslatePoint(default, rodillo).Y;
                }
                async Task Arriba(string que, DependencyObject donde, System.Windows.Controls.ScrollViewer rodillo, Window w, int paso)
                {
                    audio.Reproducir(Tc.Parse("01:00:00:00").Mas(Tc.DeCuadros(paso * 150 - 60, 30), 30), 30);
                    await Task.Delay(4600);
                    double y = Altura(donde, rodillo, $"x{paso}");
                    Foto(w, $"arriba-{que}-{paso}");
                    c.Anotar(Nivel.Info, $"Cue actual en {que}, Paso {paso}: a {y:0} puntos del borde de arriba, de {rodillo.ViewportHeight:0}");
                    if (y is < -3 or > 34) throw new InvalidOperationException($"El cue actual no quedó arriba en {que}: {y:0} de {rodillo.ViewportHeight:0}");
                }
                audio.Reproducir(Tc.Parse("01:00:01:00"), 30);
                await Task.Delay(1500);
                Rueda(vivo, -120);
                await Task.Delay(900);
                // activar y desactivar desde En vivo, al lado de Lanzar
                var alterna = Buscar<System.Windows.Controls.Button>(vivo, b => b.IsVisible && b.Tag as string == "alternar" && b.DataContext is Fila { Id: "x3" });
                Clic(alterna); await Task.Delay(300); Foto(v, "vivo-desactivado");
                if (c.BuscarCue("x3")!.Activo || (string)alterna.Content != "Activar") throw new InvalidOperationException("No desactivó el cue desde En vivo");
                Clic(alterna); await Task.Delay(300);
                if (!c.BuscarCue("x3")!.Activo || (string)alterna.Content != "Desactivar") throw new InvalidOperationException("No activó el cue desde En vivo");
                foreach (int paso in new[] { 7, 14 }) await Arriba("En vivo", vivo, vivo.Rodillo, v, paso);
                v.SalirDePagina();
                v.MostrarVista(true);
                await Task.Delay(500);
                foreach (int paso in new[] { 7, 14 }) await Arriba("la vista acoplada", v.Vista!.Rodillo, v.Vista!.Rodillo, v.Vista!, paso);
                foreach (int paso in new[] { 7, 14 }) await Arriba("el panel", v.Rodillo, v.Rodillo, v, paso);
                while (c.Deshacer(antesDe) is not null) { }
            }
            // grabar cues en la canción 2, con el simulador
            string alEntrar = Cues();
            v.AbrirGrabar("b");
            var gr = (Grabar)v.Pagina!;
            await Task.Delay(300);
            gr.Marcar();
            if (gr.Van != 0) throw new InvalidOperationException("Marcó con el reloj fuera de la canción");
            audio.Reproducir(Tc.Parse("01:04:00:00"), 30);
            for (int i = 0; i < 3; i++) { await Task.Delay(1300); gr.Marcar(); gr.Marcar(); }
            await Task.Delay(1300);
            keybd_event(0x20, 0, 0, 0); keybd_event(0x20, 0, 2, 0);      // la barra espaciadora también
            await Task.Delay(200);
            if (gr.Van != 4) throw new InvalidOperationException($"Se marcaron {gr.Van} cues, y debían ser 4");
            await Task.Delay(500);
            Foto(v, "grabar");
            Clic(gr.BotonDeshacer);
            if (gr.Van != 3 || c.Show.Canciones.First(x => x.Id == "b").Cues.Count(q => q.Pendiente) != 3) throw new InvalidOperationException("Deshacer no quitó la última marca");
            var marca = c.Show.Canciones.First(x => x.Id == "b").Cues.Last(q => q.Pendiente);
            v.Ventanas.Usado(gr.BotonDeshacer);
            v.Ventanas.Abrir(new AjusteVentana(c, "b", marca, _ => { }, () => { }), 420);
            await Task.Delay(800);
            Foto(v, "ajustar");
            Clic(Boton("+1 cuadro"));
            Clic(Boton("Guardar"));
            await Task.Delay(400);
            if (c.BuscarCue(marca.Id)!.Desfase == marca.Desfase) throw new InvalidOperationException("Ajustar no movió el cue un cuadro");
            // arrastrar un cue en la línea, con el mouse de verdad
            (v.Left, v.Top) = (0, 0);      // la ventana es más ancha que la pantalla de la prueba: que lo que se toca quede a la vista
            await Task.Delay(300);
            var arrastra = c.Show.Canciones.First(x => x.Id == "b").Cues.First(q => q.Pendiente && gr.Linea.Lugar(q.Id) is not null);
            var lugar = gr.Linea.Lugar(arrastra.Id)!.Value;
            var aqui = gr.Linea.PointToScreen(new Point(lugar.X + lugar.Width / 2, lugar.Y + lugar.Height / 2));
            SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(v).Handle);
            async Task Llevar(int cuanto, bool soltar = true)
            {
                SetCursorPos((int)aqui.X, (int)aqui.Y); await Task.Delay(200);
                mouse_event(2, 0, 0, 0, 0); await Task.Delay(100);
                for (int i = 1; i <= 8; i++) { SetCursorPos((int)aqui.X + cuanto * i / 8, (int)aqui.Y); await Task.Delay(40); }
                if (cuanto > 50) Foto(v, "arrastrar");
                if (!soltar) { Tecla(0x1B); await Task.Delay(150); }
                mouse_event(4, 0, 0, 0, 0); await Task.Delay(400);
            }
            await Llevar(2);
            if (!v.Ventanas.Hay) throw new InvalidOperationException("Un toque en el nombre no abrió su ajuste");
            Tecla(0x1B); await Task.Delay(600);
            await Llevar(120, false);
            if (v.Pagina is not Grabar || v.Ventanas.Hay || c.BuscarCue(arrastra.Id)!.Desfase != arrastra.Desfase) throw new InvalidOperationException("Esc no canceló el arrastre");
            await Llevar(120);
            string corrido = c.BuscarCue(arrastra.Id)!.Desfase;
            c.Anotar(Nivel.Info, $"Arrastrado de +{arrastra.Desfase} a +{corrido}");
            if (Tc.Parse(corrido).Segundos(30) <= Tc.Parse(arrastra.Desfase).Segundos(30)) throw new InvalidOperationException("Arrastrar no corrió el cue");
            Tecla(0x5A, true); await Task.Delay(400);
            if (c.BuscarCue(arrastra.Id)!.Desfase != arrastra.Desfase) throw new InvalidOperationException("Ctrl+Z no devolvió el cue arrastrado");
            // uno sin nombre a la vista, porque está muy junto a otro, se toma por su marca
            var oculto = c.Show.Canciones.First(x => x.Id == "b").Cues.First(q => q.Pendiente && gr.Linea.Lugar(q.Id) is null);
            var marcaDe = gr.Linea.Barra(oculto.Id)!.Value;
            aqui = gr.Linea.PointToScreen(new Point(marcaDe.X + marcaDe.Width / 2, marcaDe.Y + marcaDe.Height * .7));
            await Llevar(160);
            c.Anotar(Nivel.Info, $"Tomado por su marca: de +{oculto.Desfase} a +{c.BuscarCue(oculto.Id)!.Desfase}");
            if (Tc.Parse(c.BuscarCue(oculto.Id)!.Desfase).Segundos(30) <= Tc.Parse(oculto.Desfase).Segundos(30)) throw new InvalidOperationException("No se pudo arrastrar un cue por su marca");
            // deshacer desde la grabación no toca lo de antes de entrar
            for (int i = 0; i < 12; i++) { Tecla(0x5A, true); await Task.Delay(80); }
            await Task.Delay(300);
            if (Cues() != alEntrar || gr.Van != 0) throw new InvalidOperationException("Deshacer en la grabación pasó de donde debía");
            gr.Marcar(); await Task.Delay(400);
            // Esc con cambios pregunta; seguir grabando no sale
            _ = v.Dispatcher.BeginInvoke(() => Tecla(0x1B));
            await Task.Delay(900);
            Foto(v, "salir-de-grabar");
            Clic(Boton("Seguir grabando")); await Task.Delay(500);
            if (v.Pagina is not Grabar || Cues() == alEntrar) throw new InvalidOperationException("Seguir grabando no conservó la grabación");
            _ = v.Dispatcher.BeginInvoke(() => Clic(gr.BotonDescartar));
            await Task.Delay(900);
            Clic(Buscar<System.Windows.Controls.Button>(v.Lienzo, b => b.IsVisible && b != gr.BotonDescartar && b.Content as string == "Descartar"));
            await Task.Delay(600);
            if (v.Pagina is not null || Cues() != alEntrar) throw new InvalidOperationException("Descartar no dejó la canción como estaba");
            c.Anotar(Nivel.Info, "Grabación: arrastrar, deshacer y descartar, bien");
            // sin efectos la app queda plana
            v.ConEfectos.IsChecked = false;
            Clic(v.ConEfectos);
            v.Pestanas.SelectedIndex = 4;
            await Task.Delay(600);
            Foto(v, "sin-efectos");
            v.ConEfectos.IsChecked = true;
            Clic(v.ConEfectos);
            audio.Cortar();
            await Task.Delay(1000);
            // el simulador ocupa el lugar de la tarjeta solo mientras suena
            c.Cambiar(h => h with { Entrada = new Conexion("Windows", "Tarjeta de prueba", 1), Salida = null });
            audio.Elegir(c.Show.Entrada, null);
            await Task.Delay(1500);
            Simulacion.Reproducir(v, c, audio, Tc.Parse("05:00:00:00"), 30);
            await Task.Delay(1800);
            if (c.Monitor.Estado().SinSenal || c.Show.Entrada?.Nombre != "Tarjeta de prueba") throw new InvalidOperationException("El simulador no reemplazó a la tarjeta");
            Simulacion.Cortar(c, audio);
            await Task.Delay(1800);
            if (audio.EstadoEntrada.Contains("simulador")) throw new InvalidOperationException("No volvió la tarjeta: " + audio.EstadoEntrada);
            c.Anotar(Nivel.Info, "Al cortar el simulador volvió la tarjeta");
            Foto(v.Vista!, "vista-general");
            File.WriteAllLines(Path.Combine(destino, "registro.txt"), c.Notas().Reverse().Select(n => $"{n.Hora:HH:mm:ss.fff} {n.Nivel} {n.Texto}"));
        }
        catch (Exception e) { File.WriteAllText(Path.Combine(destino, "error.txt"), e.ToString()); }
        Application.Current.Shutdown();
    }
}
