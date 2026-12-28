using System.Windows;
using LanzadorSmpte.Nucleo;
using Control = LanzadorSmpte.Nucleo.Control;

namespace LanzadorSmpte;

/// <summary>Duplica acciones de un cue y las pasa todas a otro elemento del mismo tipo, elegido una sola vez.</summary>
public partial class DuplicarVentana : Hoja
{
    private readonly Control _c;
    private readonly IReadOnlyList<Destino> _acciones;
    private readonly Action<List<Destino>> _listo;
    private bool _trabajando;

    public DuplicarVentana(Control c, IReadOnlyList<Destino> acciones, Action<List<Destino>> listo)
    {
        (_c, _acciones, _listo) = (c, acciones, listo);
        InitializeComponent();
        Encabezado.Text = acciones.Count == 1 ? "Duplicar la acción" : $"Duplicar {acciones.Count} acciones";
        Ayuda.Text = (acciones[0].Kind == "clip" ? "¿En qué video van las copias?" : "¿Dónde van las copias?") + " Los valores y los tiempos se conservan.";
        Filtrar();
    }

    private void Filtrar()
    {
        string q = Busca.Text.Trim();
        Elementos.ItemsSource = (_c.Arena.Actual?.Elementos ?? []).Where(x => x.Kind == _acciones[0].Kind &&
            (x.Visible.Contains(q, StringComparison.CurrentCultureIgnoreCase) || x.Donde.Contains(q, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        if (Elementos.Items.Count == 1) Elementos.SelectedIndex = 0;
        Falla.Text = _c.Arena.Actual is null ? "Conecta Arena para elegir." : "";
    }

    private void AlFiltrar(object s, RoutedEventArgs e) { if (Elementos is not null) Filtrar(); }
    private void AlElegir(object s, RoutedEventArgs e) { BotonDuplicar.IsEnabled = Elementos.SelectedItem is not null; Falla.Text = ""; }

    private async void AlDuplicar(object s, RoutedEventArgs e)
    {
        if (_trabajando || Elementos.SelectedItem is not Elemento x) return;
        _trabajando = true;
        try
        {
            if (_acciones.Any(d => d.Accion == "poner"))
            {
                List<Parametro>? tiene = null;
                try { tiene = await _c.Arena.Controles(x); }
                catch (Exception f) when (f is System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or System.IO.IOException) { }
                if (tiene is null) { Falla.Text = "Arena no devolvió los controles de ese elemento."; return; }
                var faltan = _acciones.Where(d => d.Accion == "poner" && !tiene.Exists(p => p.Ruta == d.Ruta)).Select(d => $"«{d.Control}»").Distinct().ToArray();
                if (faltan.Length > 0) { Falla.Text = $"«{x.Visible}» no tiene {string.Join(" ni ", faltan)}. Elige otro, o ponle ese efecto en Arena."; return; }
            }
            if (Suya is { Cerrada: true }) return;      // la cerraron mientras Arena respondía
            _listo([.. _acciones.Select(d => d with { Name = x.Name, Parent = x.Parent, Id = x.Id, Capa = x.Capa, Otros = null })]);
            Close();
        }
        finally { _trabajando = false; }
    }
}
