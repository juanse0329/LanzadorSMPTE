using System.IO;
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
            ed.Close();
            var can = new CancionVentana(c, c.Show.Canciones[0]) { Owner = v };
            can.Show();
            can.Inicio.Text = "01:10:00:00";
            await Task.Delay(500);
            Foto(can, "cancion");
            can.Close();
            audio.Cortar();
            await Task.Delay(1000);
            File.WriteAllLines(Path.Combine(destino, "registro.txt"), c.Notas().Reverse().Select(n => $"{n.Hora:HH:mm:ss.fff} {n.Nivel} {n.Texto}"));
        }
        catch (Exception e) { File.WriteAllText(Path.Combine(destino, "error.txt"), e.ToString()); }
        Application.Current.Shutdown();
    }
}
