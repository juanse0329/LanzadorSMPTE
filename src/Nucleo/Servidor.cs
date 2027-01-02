using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LanzadorSmpte.Nucleo;

/// <summary>Lo que el servidor necesita de las tarjetas de audio. En el programa lo cumple ServicioAudio; en las pruebas, uno de mentira.</summary>
public interface ITarjetas
{
    Conexion[] Entradas { get; }
    Conexion[] Salidas { get; }
    string EstadoEntrada { get; }
    string EstadoSalida { get; }
    long Huecos { get; }
    void Buscar();
    void ReiniciarHuecos();
    void UsarEntrada(Conexion x);
    /// <summary>Nula = el simulador suena solo dentro de la app.</summary>
    void UsarSalida(Conexion? x);
    /// <summary>La persona ya aceptó dejar de oír la tarjeta mientras suena.</summary>
    void Reproducir(Tc desde, double fps);
    void Cortar();
}

/// <summary>Una tablet que ya entró con el PIN. La clave solo la conocen ella y este computador.</summary>
public sealed record Tablet(string Id, string Nombre, string Clave, DateTime Vista)
{
    /// <summary>Puede mirar, pero no lanzar, editar ni bloquear.</summary>
    public bool SoloVer { get; init; }
}

public sealed record AjustesServidor
{
    public bool Encendido { get; init; }
    public int Puerto { get; init; } = Servidor.PuertoNormal;
    /// <summary>Hasta la 1.1, el nombre de la única red. Se lee para pasarlo a Redes.</summary>
    public string Red { get; init; } = "";
    /// <summary>Nombres de las redes por las que atiende, por ejemplo «Wi-Fi». Ninguna = todas.</summary>
    public List<string> Redes { get; init; } = [];
    /// <summary>Cómo se llama en las tablets. Vacío = el nombre del computador.</summary>
    public string Nombre { get; init; } = "";
    public string Id { get; init; } = Cue.Nuevo();
    public List<Tablet> Tablets { get; init; } = [];
}

/// <summary>Una red de este computador. Adaptador es su nombre en Windows; Nombre, el que se muestra y se guarda.</summary>
public sealed record RedLocal(string Nombre, string Ip, string Adaptador);

/// <summary>
/// Deja ver y manejar CueLine desde la red local. Solo muestra y pide: el SMPTE, los cues y Arena siguen en Control.
/// Nunca habla primero: contesta a quien pregunta, para no ensuciar la red de SoundGrid. Sin tablets conectadas no hace nada.
/// El idioma que hablan está en docs/PROTOCOLO.md.
/// </summary>
public sealed partial class Servidor : IDisposable
{
    public const int Protocolo = 1, PuertoNormal = 47810, MaximoTablets = 4;
    public const string Pregunta = "CUELINE?";
    private const int MaximoSinEntrar = 8, LineaSinEntrar = 4096, LineaMaxima = 4 << 20;

    /// <summary>Más vieja que esto, una orden que mueve el show ya no se hace.</summary>
    public const double TardeMs = 1500;

    internal static readonly JsonSerializerOptions Forma = new(JsonSerializerDefaults.Web)
        { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() } };

    private readonly Control _c;
    private readonly ITarjetas _t;
    private readonly string _version, _ruta;
    private readonly object _llave = new();
    private readonly List<Cliente> _clientes = [];
    private AjustesServidor _a = new();
    private CancellationTokenSource? _corte;
    private int _fallidos;
    private long _esperar;

    /// <summary>Cuánto puede callar una tablet antes de darla por perdida. Las pruebas lo acortan.</summary>
    public int SilencioMs { get; init; } = 8000;
    private readonly string _maquina;
    public string Equipo => Ajustes.Nombre is { Length: > 0 } n ? n : _maquina;
    public AjustesServidor Ajustes { get { lock (_llave) return _a; } }
    /// <summary>Está atendiendo: el puerto quedó abierto.</summary>
    public bool Abierto { get; private set; }
    public string Estado { get; private set; } = "Apagado";
    /// <summary>Cuánto dura abierto el paso para una tablet nueva.</summary>
    public const int PinMs = 120000;
    private string _pin = "";
    private long _pinHasta;
    /// <summary>Lo escribe la persona en una tablet nueva. Vacío si no se está agregando ninguna: solo existe después de Agregar.</summary>
    public string Pin { get { lock (_llave) return Environment.TickCount64 < _pinHasta ? _pin : ""; } }
    public int PinSegundos { get { lock (_llave) return (int)Math.Max(0, (_pinHasta - Environment.TickCount64 + 999) / 1000); } }
    public (string Id, string Nombre, string Ip)[] Conectadas
    {
        get { lock (_llave) return [.. _clientes.Where(x => x.Dentro).Select(x => (x.Id, x.Nombre, x.Ip))]; }
    }

    public Servidor(Control c, ITarjetas t, string carpeta, string version, string? equipo = null)
    {
        (_c, _t, _version, _ruta, _maquina) = (c, t, version, Path.Combine(carpeta, "servidor.json"), equipo ?? Environment.MachineName);
        try { if (File.Exists(_ruta)) _a = Validos(JsonSerializer.Deserialize<AjustesServidor>(File.ReadAllText(_ruta), Forma)); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        { _c.Anotar(Nivel.Aviso, "No se pudieron leer los ajustes del servidor. Las tablets deben entrar otra vez con el PIN."); }
        if (_a.Encendido) Abrir();
    }

    private static AjustesServidor Validos(AjustesServidor? a) => a is null ? new() : a with
    {
        Red = "", Redes = a.Redes is { Count: > 0 } varias ? [.. varias.Where(r => !string.IsNullOrEmpty(r)).Distinct()] : string.IsNullOrEmpty(a.Red) ? [] : [a.Red], Nombre = a.Nombre ?? "", Id = string.IsNullOrEmpty(a.Id) ? Cue.Nuevo() : a.Id, Puerto = a.Puerto is > 0 and < 65536 ? a.Puerto : PuertoNormal,
        Tablets = [.. (a.Tablets ?? []).Where(t => t is { Id.Length: > 0, Nombre: not null, Clave.Length: 64 })]
    };

    private static string NuevoPin() => RandomNumberGenerator.GetInt32(1_000_000).ToString("000000");

    // ---------- lo que pide la persona en el computador ----------
    public void Encender(bool si)
    {
        lock (_llave)
        {
            if (si == _corte is not null) return;
            Guardar(_a with { Encendido = si });
            if (si) Abrir(); else Cerrar("Apagado");
        }
        _c.Anotar(Nivel.Info, si ? "Servidor para tablets encendido" : "Servidor para tablets apagado");
    }

    /// <summary>Deja entrar una tablet nueva por dos minutos y devuelve el PIN.</summary>
    public string Agregar(int ms = PinMs) { lock (_llave) { (_pin, _pinHasta) = (NuevoPin(), Environment.TickCount64 + ms); return _pin; } }
    public void DejarDeAgregar() { lock (_llave) _pinHasta = 0; }

    public void Nombrar(string nombre)
    {
        nombre = new string([.. nombre.Where(k => !char.IsControl(k)).Take(40)]).Trim();
        lock (_llave) if (nombre != Equipo) Guardar(_a with { Nombre = nombre == _maquina ? "" : nombre });
    }

    /// <summary>Lo aplica enseguida, también si está conectada.</summary>
    public void Permitir(string tablet, bool soloVer)
    {
        lock (_llave) Guardar(_a with { Tablets = [.. _a.Tablets.Select(t => t.Id == tablet ? t with { SoloVer = soloVer } : t)] });
    }
    private bool SoloVe(string tablet) { lock (_llave) return _a.Tablets.Find(t => t.Id == tablet)?.SoloVer ?? true; }

    /// <summary>redes: por cuáles atiende. Ninguna = todas.</summary>
    public void Configurar(int puerto, params string[] redes)
    {
        List<string> nuevas = [.. redes.Where(r => r != "").Distinct()];
        if (puerto is < 1024 or > 65535) throw new FormatException("Puerto: escribe un número entre 1024 y 65535.");
        lock (_llave)
        {
            if (puerto == _a.Puerto && nuevas.SequenceEqual(_a.Redes)) return;
            Guardar(_a with { Puerto = puerto, Redes = nuevas });
            if (_corte is null) return;
            Cerrar("Cambiando de red…");
            Abrir();
        }
    }

    /// <summary>Esa tablet deja de poder entrar hasta que escriba otra vez un PIN.</summary>
    public void Olvidar(string tablet)
    {
        Cliente[] suyos;
        lock (_llave)
        {
            Guardar(_a with { Tablets = [.. _a.Tablets.Where(t => t.Id != tablet)] });
            suyos = [.. _clientes.Where(x => x.Id == tablet)];
        }
        foreach (var x in suyos) x.Cortar();
    }

    /// <summary>La red que crea el anclaje USB de una tablet. Windows le cambia el nombre según el puerto, así que se reconoce por el tipo.</summary>
    public const string PorUsb = "Tablet por USB";

    public static bool EsAnclajeUsb(string descripcion) =>
        new[] { "Remote NDIS", "RNDIS", "UsbNcm", "USB NCM", "Internet Sharing Device" }.Any(x => descripcion.Contains(x, StringComparison.OrdinalIgnoreCase));

    /// <summary>Las redes conectadas de este computador.</summary>
    public static RedLocal[] Redes()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(u => new RedLocal(EsAnclajeUsb(n.Description) ? PorUsb : n.Name, u.Address.ToString(), n.Name)))];
        }
        catch (NetworkInformationException) { return []; }
    }

    /// <summary>De dónde salen las redes. Las pruebas ponen unas inventadas.</summary>
    public Func<RedLocal[]> VerRedes { get; init; } = Redes;
    /// <summary>Cada cuánto se mira si una red elegida apareció, se fue o cambió de dirección. El anclaje USB cambia casi siempre.</summary>
    public int MirarRedMs { get; init; } = 2000;

    private string? Direccion(string red) => VerRedes().FirstOrDefault(r => r.Nombre == red || r.Adaptador == red)?.Ip;

    private void Guardar(AjustesServidor a)
    {
        _a = a;
        try
        {
            File.WriteAllText(_ruta + ".nuevo", JsonSerializer.Serialize(a, new JsonSerializerOptions(Forma) { WriteIndented = true }));
            File.Move(_ruta + ".nuevo", _ruta, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _c.Anotar(Nivel.Error, $"No se pudieron guardar los ajustes del servidor: {e.Message}"); }
    }

    // ---------- la red ----------
    private void Abrir()
    {
        _corte = new();
        var (c, puerto) = (_corte.Token, _a.Puerto);
        Estado = "Abriendo…";
        // cada red se atiende aparte: si una no está, las demás siguen
        string[] redes = _a.Redes.Count == 0 ? [""] : [.. _a.Redes];
        _frentes.Clear();
        foreach (string red in redes) { _frentes[red] = new(false, false, "Abriendo…"); _ = Task.Run(() => Atender(puerto, red, redes.Length > 1, c)); }
        _ = Task.Run(() => Publicar(c));
    }

    private void Cerrar(string estado)
    {
        _corte?.Cancel();
        _corte = null;
        foreach (var x in _clientes.ToArray()) x.Cortar();
        _frentes.Clear();
        (Abierto, Estado, _reloj, _secciones) = (false, estado, null, []);
    }

    /// <summary>Cómo va una de las redes. Falta: la red no está conectada, que con un cable es normal.</summary>
    private sealed record Frente(bool Abierto, bool Falta, string Estado);
    private readonly Dictionary<string, Frente> _frentes = [];

    private void Contar(string red, Frente f, CancellationToken c)
    {
        lock (_llave)
        {
            if (c.IsCancellationRequested) return;
            _frentes[red] = f;
            var abiertos = _frentes.Values.Where(x => x.Abierto).ToArray();
            // con alguna abierta, una red desconectada no es un problema; otra falla sí se cuenta
            var peor = _frentes.Values.FirstOrDefault(x => !x.Abierto && !x.Falta) ?? _frentes.Values.FirstOrDefault(x => !x.Abierto);
            (Abierto, Estado) = (abiertos.Length > 0, peor is null || abiertos.Length > 0 && (peor.Falta || peor.Estado == "Abriendo…") ? abiertos.MaxBy(x => x.Estado.Length)!.Estado : peor.Estado);
        }
    }

    private async Task Atender(int puerto, string red, bool hayOtras, CancellationToken c)
    {
        bool avisado = false;
        while (!c.IsCancellationRequested)
        {
            TcpListener? tcp = null;
            Socket? udp = null;
            bool falta = false;
            using var vuelta = CancellationTokenSource.CreateLinkedTokenSource(c);
            try
            {
                string? suya = red == "" ? null : Direccion(red);
                if (red != "" && suya is null) { falta = true; throw new IOException($"la red «{red}» no está conectada"); }
                var ip = suya is null ? IPAddress.Any : IPAddress.Parse(suya);
                tcp = new TcpListener(ip, puerto) { ExclusiveAddressUse = true };
                tcp.Start(MaximoSinEntrar);
                try
                {
                    udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ExclusiveAddressUse = true };
                    // fuera de Windows, un puerto abierto en una sola dirección no oye las preguntas a toda la red
                    udp.Bind(new IPEndPoint(OperatingSystem.IsWindows() || hayOtras ? ip : IPAddress.Any, puerto));
                    var boca = udp;
                    _ = Task.Run(() => Contestar(boca, puerto, vuelta.Token), c);
                }
                catch (SocketException) { udp?.Dispose(); udp = null; }
                Contar(red, new(true, false, udp is null ? $"Atendiendo en el puerto {puerto}. Las tablets no lo encuentran solas: escribe la IP a mano" : $"Atendiendo en el puerto {puerto}"), c);
                avisado = false;
                if (suya is not null) _ = Task.Run(() => Vigilar(red, suya, vuelta), c);
                while (true)
                {
                    var s = await tcp.AcceptSocketAsync(vuelta.Token);
                    lock (_llave)
                    {
                        if (c.IsCancellationRequested || _clientes.Count(x => !x.Dentro) >= MaximoSinEntrar) { s.Dispose(); continue; }
                        var x = new Cliente(this, s);
                        _clientes.Add(x);
                        _ = Task.Run(() => x.Vivir(c));
                    }
                }
            }
            catch (OperationCanceledException) { if (c.IsCancellationRequested) return; continue; }       // la red cambió: se abre otra vez donde esté
            catch (Exception e) when (e is SocketException or IOException or FormatException)
            {
                if (c.IsCancellationRequested) return;
                string porque = e is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse or SocketError.AccessDenied } ? $"otro programa usa el puerto {puerto}" : e.Message;
                Contar(red, new(false, falta, $"No está atendiendo: {porque}. Se sigue intentando"), c);
                if (!avisado) _c.Anotar(falta && hayOtras ? Nivel.Info : Nivel.Error, falta && hayOtras ? $"Servidor para tablets: {porque}. Atiende por las otras" : $"El servidor para tablets no está atendiendo: {porque}");
                avisado = true;
            }
            finally { tcp?.Dispose(); udp?.Dispose(); try { vuelta.Cancel(); } catch (ObjectDisposedException) { } }
            try { await Task.Delay(falta ? MirarRedMs : 5000, c); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Un puerto abierto en una dirección que ya no existe no avisa: se quedaría sordo al volver a conectar el cable.</summary>
    private async Task Vigilar(string red, string ip, CancellationTokenSource vuelta)
    {
        try
        {
            var c = vuelta.Token;
            while (true) { await Task.Delay(MirarRedMs, c); if (Direccion(red) != ip) { vuelta.Cancel(); return; } }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { }
    }

    /// <summary>Una tablet pregunta a toda la red quién es CueLine. Se le contesta solo a ella.</summary>
    private async Task Contestar(Socket udp, int puerto, CancellationToken c)
    {
        var trozo = new byte[256];
        byte[] Yo() => JsonSerializer.SerializeToUtf8Bytes(new { app = "CueLine", protocolo = Protocolo, id = Ajustes.Id, equipo = Equipo, puerto, version = _version }, Forma);
        while (!c.IsCancellationRequested)
        {
            try
            {
                var r = await udp.ReceiveFromAsync(trozo, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), c);
                if (trozo.AsSpan(0, r.ReceivedBytes).StartsWith(Encoding.ASCII.GetBytes(Pregunta))) await udp.SendToAsync(Yo(), SocketFlags.None, r.RemoteEndPoint, c);
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { try { await Task.Delay(50, c); } catch (OperationCanceledException) { return; } }     // una tablet que ya se fue
        }
    }

    // ---------- entrar ----------
    private static string Prueba(string clave, string reto) => Convert.ToHexString(HMACSHA256.HashData(Convert.FromHexString(clave), Encoding.ASCII.GetBytes(reto)));
    private static bool Igual(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    /// <summary>Decide si alguien entra. Devuelve la respuesta para la tablet.</summary>
    private object Entrar(Cliente x, JsonElement m)
    {
        string T(string n) => m.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        object No(string motivo, string texto) => new { tipo = "no", motivo, texto };
        if (!m.TryGetProperty("protocolo", out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out int suyo) || suyo != Protocolo)
            return No("version", "La tablet y el computador tienen versiones distintas de CueLine. Actualiza las dos.");
        string id = T("tablet"), nombre = new([.. T("nombre").Where(k => !char.IsControl(k)).Take(40)]);
        if (id.Length is < 8 or > 64) return No("datos", "Falta el identificador de la tablet.");
        if (nombre.Trim() == "") nombre = "Tablet";
        Cliente[] viejos;
        string? clave = null;
        lock (_llave)
        {
            if (_corte is null) return No("apagado", "El servidor se apagó.");
            var ya = _a.Tablets.Find(t => t.Id == id);
            if (_clientes.Count(k => k.Dentro && k.Id != id) >= MaximoTablets) return No("lleno", $"Ya hay {MaximoTablets} tablets conectadas.");
            if (T("tipo") == "entrar")
            {
                if (ya is null || !Igual(T("prueba").ToUpperInvariant(), Prueba(ya.Clave, x.Reto))) return No("clave", "Escribe el PIN que muestra el computador.");
            }
            else
            {
                if (Environment.TickCount64 < _esperar) return No("espera", "Hubo varios PIN equivocados. Espera 30 segundos y usa el PIN nuevo.");
                if (Pin is not { Length: > 0 } vale) return No("cerrado", "En el computador, abre la pestaña App y pulsa «Agregar tablet». Ahí aparece el PIN.");
                if (!Igual(T("pin"), vale))
                {
                    if (++_fallidos < 5) return No("pin", "Ese no es el PIN.");
                    // adivinar no sirve: cambia cada cinco intentos y hay que esperar
                    (_fallidos, _esperar, _pin) = (0, Environment.TickCount64 + 30000, NuevoPin());
                    _c.Anotar(Nivel.Aviso, $"Cinco PIN equivocados desde {x.Ip}. El PIN cambió");
                    return No("espera", "Hubo varios PIN equivocados. Espera 30 segundos y usa el PIN nuevo.");
                }
                (_fallidos, _pinHasta, clave) = (0, 0, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
            }
            Guardar(_a with { Tablets = [.. _a.Tablets.Where(t => t.Id != id), new(id, nombre, clave ?? ya!.Clave, DateTime.Now) { SoloVer = ya?.SoloVer ?? false }] });
            // la misma tablet que vuelve reemplaza a su conexión anterior, que quizá sigue colgada
            viejos = [.. _clientes.Where(k => k != x && k.Id == id)];
            (x.Id, x.Nombre, x.Dentro) = (id, nombre, true);
        }
        foreach (var v in viejos) v.Cortar();
        _c.Anotar(Nivel.Info, $"Tablet «{nombre}» conectada desde {x.Ip}");
        return new { tipo = "adentro", id = Ajustes.Id, equipo = Equipo, version = _version, clave };
    }

    private void Salio(Cliente x)
    {
        bool estaba, sigue;
        lock (_llave) { estaba = _clientes.Remove(x) && x.Dentro; sigue = _clientes.Exists(k => k.Dentro && k.Id == x.Id); }
        if (estaba && !sigue) _c.Anotar(Nivel.Aviso, $"Tablet «{x.Nombre}» desconectada. El show sigue en el computador");
    }

    public void Dispose() { lock (_llave) Cerrar("Apagado"); }

    /// <summary>Una conexión. Lee de a un renglón y manda lo que cambió.</summary>
    private sealed class Cliente(Servidor s, Socket socket)
    {
        private readonly NetworkStream _red = new(socket, true);
        private readonly SemaphoreSlim _turno = new(1, 1);
        private readonly CancellationTokenSource _fin = new();
        private readonly Dictionary<string, long> _vistas = [];
        private int _notas;
        public string Id = "", Nombre = "";
        public volatile bool Dentro;
        public readonly string Reto = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        public readonly string Ip = (socket.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";

        public void Cortar() { try { _fin.Cancel(); } catch (ObjectDisposedException) { } }

        public async Task Vivir(CancellationToken c)
        {
            using var todo = CancellationTokenSource.CreateLinkedTokenSource(c, _fin.Token);
            Task? envia = null;
            try
            {
                socket.NoDelay = true;
                await Mandar(new { tipo = "hola", app = "CueLine", protocolo = Protocolo, id = s.Ajustes.Id, equipo = s.Equipo, version = s._version, reto = Reto }, todo.Token);
                var trozo = new byte[8192];
                using var resto = new MemoryStream();
                int intentos = 0;
                using var plazo = CancellationTokenSource.CreateLinkedTokenSource(todo.Token);
                plazo.CancelAfter(60000);       // para escribir el PIN
                while (true)
                {
                    if (Dentro) plazo.CancelAfter(s.SilencioMs);
                    int n = await _red.ReadAsync(trozo, plazo.Token);
                    if (n == 0) return;
                    for (int i = 0; i < n;)
                    {
                        int fin = Array.IndexOf(trozo, (byte)'\n', i, n - i), hasta = fin < 0 ? n : fin;
                        if (resto.Length + hasta - i > (Dentro ? LineaMaxima : LineaSinEntrar)) return;
                        resto.Write(trozo, i, hasta - i);
                        i = hasta + 1;
                        if (fin < 0) break;
                        using var doc = JsonDocument.Parse(resto.GetBuffer().AsMemory(0, (int)resto.Length));
                        resto.SetLength(0);
                        var m = doc.RootElement;
                        string tipo = m.ValueKind == JsonValueKind.Object && m.TryGetProperty("tipo", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "";
                        if (Dentro)
                        {
                            if (tipo != "latido") await s.Ordenar(tipo, m.Clone(), this, todo.Token);
                            continue;
                        }
                        if (tipo is not ("entrar" or "vincular") || ++intentos > 6) return;
                        await Mandar(s.Entrar(this, m), todo.Token);
                        if (Dentro) envia = Task.Run(() => Contar(todo.Token), CancellationToken.None);
                    }
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException or JsonException) { }
            catch (Exception e) { s._c.Anotar(Nivel.Error, $"Error con la tablet «{Nombre}»: {e.Message}"); }
            finally
            {
                Cortar();
                if (envia is not null) try { await envia; } catch (Exception) { }
                _red.Dispose();
                s.Salio(this);
            }
        }

        public Task Mandar(object o, CancellationToken c) => Mandar(Renglon(o), c);

        private async Task Mandar(ReadOnlyMemory<byte> datos, CancellationToken c)
        {
            // si la tablet no recibe en 4 segundos, se suelta: nada se acumula
            using var plazo = CancellationTokenSource.CreateLinkedTokenSource(c);
            plazo.CancelAfter(4000);
            try
            {
                await _turno.WaitAsync(plazo.Token);
                try { await _red.WriteAsync(datos, plazo.Token); }
                finally { _turno.Release(); }
            }
            catch { Cortar(); throw; }
        }

        /// <summary>Manda lo que esta tablet todavía no sabe. Si va lenta, se salta horas del reloj en vez de atrasarse.</summary>
        private async Task Contar(CancellationToken c)
        {
            try
            {
                byte[]? reloj = null;
                bool? solo = null;
                while (true)
                {
                    if (s.SoloVe(Id) is var ahora && ahora != solo) { await Mandar(new { tipo = "permiso", soloVer = ahora }, c); solo = ahora; }
                    foreach (var x in s.Secciones())
                        if (_vistas.GetValueOrDefault(x.Tipo) != x.Version) { await Mandar(x.Datos, c); _vistas[x.Tipo] = x.Version; }
                    var (version, notas) = s._c.NotasDesde(_notas);
                    if (notas.Length > 0) await Mandar(new { tipo = "notas", notas = notas.Select((q, i) => new { numero = version - i, hora = $"{q.Hora:HH:mm:ss}", nivel = q.Nivel, texto = q.Texto }) }, c);
                    _notas = version;
                    if (s._reloj is { } r && !ReferenceEquals(r, reloj)) await Mandar(reloj = r, c);
                    await Task.Delay(25, c);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
            catch (Exception e) { s._c.Anotar(Nivel.Error, $"Error con la tablet «{Nombre}»: {e.Message}"); }
            finally { Cortar(); }
        }
    }

    private static byte[] Renglon(object o)
    {
        using var m = new MemoryStream();
        JsonSerializer.Serialize(m, o, Forma);      // el JSON nunca lleva saltos de renglón por dentro
        m.WriteByte((byte)'\n');
        return m.ToArray();
    }
}
