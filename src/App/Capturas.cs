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

    public static async Task Hacer(MainWindow v, Control c, ServicioAudio audio, string destino)
    {
        Activas = true;
        Directory.CreateDirectory(destino);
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
            for (int i = 0; i < 4; i++) { v.Pestanas.SelectedIndex = i; await Task.Delay(400); Foto(v, $"principal-{i + 1}"); }
            var ed = new CueVentana(c, c.Show.Canciones[0].Id, c.Show.Canciones[0].Cues[0]) { Owner = v };
            ed.Show();
            await Task.Delay(1200);
            ed.Elementos.SelectedIndex = 1;
            await Task.Delay(800);
            ed.Grupos.SelectedItem = "Transform";
            await Task.Delay(300);
            ed.Controles.SelectedIndex = 1;
            ed.Valor.Text = "120 %";
            ed.Tiempo.Text = "2";
            ed.Volver.IsChecked = true;
            ed.BotonAnadir.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(300);
            Foto(ed, "editor");
            // editar la acción recién cargada: debe volver a mostrar sus valores y conservar su lugar
            int antes = ed.Elegidos.Items.Count;
            ed.Tipo.SelectedIndex = 1;
            ed.Elegidos.SelectedIndex = antes - 1;
            ed.BotonEditar.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(1000);
            if (ed.Valor.Text != "120 %" || ed.Tiempo.Text != "2" || ed.Volver.IsChecked != true) throw new InvalidOperationException($"Editar no cargó los valores: {ed.Valor.Text}, {ed.Tiempo.Text}");
            ed.Valor.Text = "80";
            Foto(ed, "editando");
            ed.BotonAnadir.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(300);
            string final = ed.Elegidos.Items[antes - 1]!.ToString()!;
            if (ed.Elegidos.Items.Count != antes || !final.Contains("80 %")) throw new InvalidOperationException("Editar no reemplazó la acción: " + final);
            ed.Tipo.SelectedIndex = 2;
            ed.Close();
            var can = new CancionVentana(c, c.Show.Canciones[0]) { Owner = v };
            can.Show();
            can.Inicio.Text = "01:10:00:00";
            await Task.Delay(500);
            Foto(can, "cancion");
            can.Close();
            // la animación: a la mitad de un cue de 4 segundos el verde va por la mitad
            audio.Reproducir(Tc.Parse("01:59:59:00"), 30);
            v.Pestanas.SelectedIndex = 0;
            (v.MinWidth, v.MinHeight) = (1360, 840);      // tamaño normal, aunque la pantalla de la prueba sea menor
            await Task.Delay(3000);
            Foto(v.Vista!, "vista-llenando");
            Foto(v, "llenando");
            c.PonerAutomatico(false);
            audio.Reproducir(Tc.Parse("02:00:00:00"), 30);
            await Task.Delay(6000);
            Foto(v.Vista!, "vista-bloqueada");
            v.Oscurecer(true);
            await Task.Delay(300);
            Foto(v, "oscura");
            var av = new AvisoVentana("¿Guardar los cambios?", "La escena «Show de prueba» tiene cambios sin guardar. Si no los guardas, volverá a como estaba la última vez.", true, "Cancelar", "No guardar", "Guardar") { Owner = v };
            av.Show();
            await Task.Delay(400);
            Foto(av, "aviso");
            av.Close();
            v.Oscurecer(false);
            v.ReproducirIntro(t => c.Anotar(Nivel.Info, "Intro: " + t));
            await Task.Delay(1800);
            Foto(v, "intro");
            await Task.Delay(4500);
            audio.Cortar();
            await Task.Delay(11500);
            Foto(v.Vista!, "vista-general");
            File.WriteAllLines(Path.Combine(destino, "registro.txt"), c.Notas().Reverse().Select(n => $"{n.Hora:HH:mm:ss.fff} {n.Nivel} {n.Texto}"));
        }
        catch (Exception e) { File.WriteAllText(Path.Combine(destino, "error.txt"), e.ToString()); }
        Application.Current.Shutdown();
    }
}
