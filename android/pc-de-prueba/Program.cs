using System.Net;
using System.Net.Sockets;
using System.Text;
using LanzadorSmpte.Nucleo;
using LanzadorSmpte.Pruebas;

/// <summary>
/// Un computador para probar la app de tablet: el servidor es el de verdad; Arena, las tarjetas y el show son inventados.
/// Por el puerto siguiente se le dan órdenes de un renglón, como si alguien estuviera frente al computador.
/// </summary>
internal static class PcDePrueba
{
    private static async Task Main(string[] a)
    {
        int puerto = a.Length > 0 ? int.Parse(a[0]) : Servidor.PuertoNormal, arena = puerto + 2;
        string carpeta = Directory.CreateTempSubdirectory("pc").FullName;
        using var falso = new ArenaFalso(arena);
        falso.Capas.Add([new() { Id = 100, Nombre = "Olas", Pars = ArenaFalso.Video() }, new() { Id = 101, Nombre = "Luces", Pars = ArenaFalso.Video() }]);
        falso.Capas.Add([new() { Id = 200, Nombre = "Humo", Pars = ArenaFalso.Video() }]);
        falso.Columnas.Add(new() { Id = 300, Nombre = "Final" });
        using var c = new Control(carpeta);
        c.Cambiar(s => s with { ArenaPuerto = arena, Entrada = new("SIM", "Simulador", 1) });
        c.Simulador.Db = -20;
        Cue Q(string id, string nombre, string desfase, params Destino[] d) => new() { Id = id, Nombre = nombre, Desfase = desfase, Targets = [.. d] };
        c.GuardarCancion(new()
        {
            Id = "c1", Nombre = "Canción uno", Color = "#4DB6E5", Inicio = "01:00:00:00", Duracion = "00:03:00:00",
            Cues = [Q("q1", "Entrada", "00:00:02:00", new Destino { Name = "Olas", Activa = 6, Vuelve = 1 }), Q("q2", "Coro", "00:00:20:00", new Destino { Name = "Luces" }),
                .. Enumerable.Range(3, 8).Select(i => Q($"q{i}", $"Paso {i}", $"00:00:{i * 4 + 16:00}:00", new Destino { Name = i % 2 == 0 ? "Olas" : "Luces" }))]
        });
        c.GuardarCancion(new() { Id = "c2", Nombre = "Canción dos", Color = "#F472B6", Inicio = "02:00:00:00", Cues = [Q("r1", "Entrada", "00:00:00:00", new Destino { Name = "Humo" })] });
        c.GuardarEscena();
        using var tarjetas = new TarjetasFalsas(c);
        var s = new Servidor(c, tarjetas, carpeta, "1.1.0 de prueba", "PC de prueba");
        s.Configurar(puerto, "");
        s.Encender(true);
        var tcp = new TcpListener(IPAddress.Any, puerto + 1);
        tcp.Start();
        Console.WriteLine($"Listo en el puerto {puerto}");
        while (true)
        {
            using var x = await tcp.AcceptTcpClientAsync();
            using var lee = new StreamReader(x.GetStream(), Encoding.UTF8);
            string[] o = (await lee.ReadLineAsync() ?? "").Split(' ', 2);
            string r = "hecho", v = o.Length > 1 ? o[1] : "";
            try
            {
                switch (o[0])
                {
                    case "pin": r = s.Agregar(); break;      // como pulsar «Agregar tablet»
                    case "permiso": foreach (var t in s.Ajustes.Tablets) s.Permitir(t.Id, v == "ver"); break;
                    case "apagar": s.Encender(false); break;
                    case "encender": s.Encender(true); break;
                    case "olvidar": foreach (var t in s.Ajustes.Tablets) s.Olvidar(t.Id); break;
                    case "conectadas": r = string.Join(",", s.Conectadas.Select(k => k.Nombre)); break;
                    case "ordenes": lock (falso.Ordenes) r = string.Join(" ", falso.Ordenes); break;
                    case "automatico": r = $"{c.Monitor.Estado().Automatico}"; break;
                    case "nombre": c.GuardarCue("c1", c.BuscarCue("q2")! with { Nombre = v }); break;       // alguien edita en el computador
                    case "cue": r = System.Text.Json.JsonSerializer.Serialize(c.BuscarCue(v)); break;
                    case "reproducir": tarjetas.Reproducir(Tc.Parse(v), 30); break;
                    case "cortar": tarjetas.Cortar(); break;
                    default: r = "no entiendo"; break;
                }
            }
            catch (Exception e) { r = "falló: " + e.Message; }
            await x.GetStream().WriteAsync(Encoding.UTF8.GetBytes(r + "\n"));
        }
    }
}
