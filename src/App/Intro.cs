using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LanzadorSmpte;

/// <summary>
/// Reproduce la animación de entrada cuadro por cuadro. No es un video a propósito: Windows
/// mostraba gris el fondo negro, y así no depende de los códecs del equipo.
/// Archivo: cuadros por segundo, cantidad y, por cada cuadro, su tamaño y su imagen JPEG.
/// </summary>
public sealed class Intro(Image pantalla, Action<string> fin)
{
    private readonly BlockingCollection<BitmapSource> _listos = new(12);
    private readonly Stopwatch _t = new();
    private double _fps = 36;
    private int _van, _vistos;
    private bool _cerrada;

    public void Empezar(Stream archivo)
    {
        _ = Task.Run(() =>
        {
            try
            {
                using var r = new BinaryReader(archivo);
                _fps = r.ReadInt32();
                int n = r.ReadInt32();
                for (int i = 0; i < n && !_cerrada; i++)
                {
                    var b = new BitmapImage();
                    b.BeginInit();
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.StreamSource = new MemoryStream(r.ReadBytes(r.ReadInt32()));
                    b.EndInit();
                    b.Freeze();
                    while (!_cerrada && !_listos.TryAdd(b, 100)) { }
                }
            }
            catch (Exception) { }        // sin entrada, la app sigue igual
            finally { _listos.CompleteAdding(); }
        });
        CompositionTarget.Rendering += Cuadro;
    }

    private void Cuadro(object? s, EventArgs e)
    {
        if (!_t.IsRunning) { if (_listos.Count < 6 && !_listos.IsAddingCompleted) return; _t.Start(); }
        BitmapSource? b = null;
        for (int toca = (int)(_t.Elapsed.TotalSeconds * _fps) + 1; _van < toca && _listos.TryTake(out var otro); _van++) b = otro;
        if (b is not null) { pantalla.Source = b; _vistos++; }
        else if (_listos.IsCompleted) { Cerrar(); fin($"{_vistos} de {_van} cuadros en {_t.Elapsed.TotalSeconds:0.0} s"); }
    }

    public void Cerrar()
    {
        _cerrada = true;
        CompositionTarget.Rendering -= Cuadro;
    }
}
