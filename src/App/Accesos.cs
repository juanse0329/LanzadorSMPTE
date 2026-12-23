using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;

namespace LanzadorSmpte;

/// <summary>
/// Pone el nombre y el ícono de CueLine en los accesos directos que ya existían. Windows recuerda el ícono
/// de un programa por su ruta; por eso se le da un archivo de ícono nuevo. Solo toca los que abren esta app.
/// </summary>
public static class Accesos
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class Enlace;

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder f, int n, IntPtr datos, uint op);
        void GetIDList(out IntPtr p);
        void SetIDList(IntPtr p);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetHotkey(out short k);
        void SetHotkey(short k);
        void GetShowCmd(out int c);
        void SetShowCmd(int c);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int n, out int i);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern void SHChangeNotify(int que, uint op, string? a, string? b);

    /// <summary>Trabaja aparte, para no demorar la apertura. Cuenta lo que cambió.</summary>
    public static void Corregir(Action<string> contar)
    {
        // instalada: ...\LanzadorSMPTE\current\LanzadorSMPTE.exe. En cualquier otra carpeta no hay nada que corregir
        string aqui = AppContext.BaseDirectory.TrimEnd('\\');
        if (!Path.GetFileName(aqui).Equals("current", StringComparison.OrdinalIgnoreCase)) return;
        string raiz = Path.GetDirectoryName(aqui)! + "\\", icono = Path.Combine(aqui, "cueline.ico");
        if (!File.Exists(icono)) return;
        var hilo = new Thread(() =>
        {
            int n = 0;
            string De(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
            string barra = Path.Combine(De(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            foreach (var (carpeta, renombrar) in new[] { (De(Environment.SpecialFolder.DesktopDirectory), true), (De(Environment.SpecialFolder.Programs), true), (barra, false) })
            {
                string[] archivos;
                try { archivos = Directory.GetFiles(carpeta, "*.lnk"); } catch (Exception) { continue; }
                foreach (string a in archivos)
                    try { if (Uno(a, raiz, icono, renombrar)) n++; }
                    catch (Exception x) when (x is COMException or IOException or UnauthorizedAccessException) { }
            }
            if (n == 0) return;
            SHChangeNotify(0x08000000, 0, null, null);       // que Windows vuelva a leer los íconos
            contar($"Accesos directos actualizados a CueLine: {n}");
        }) { IsBackground = true };
        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();
    }

    private static bool Uno(string archivo, string raiz, string icono, bool renombrar)
    {
        var l = (IShellLinkW)new Enlace();
        try
        {
            var f = (IPersistFile)l;
            f.Load(archivo, 2);
            var s = new StringBuilder(1024);
            l.GetPath(s, s.Capacity, 0, 0);
            if (!s.ToString().StartsWith(raiz, StringComparison.OrdinalIgnoreCase)) return false;
            bool cambio = false;
            l.GetIconLocation(s, s.Capacity, out _);
            if (!s.ToString().Equals(icono, StringComparison.OrdinalIgnoreCase))
            {
                l.SetIconLocation(icono, 0);
                f.Save(archivo, true);
                cambio = true;
            }
            string nuevo = Path.Combine(Path.GetDirectoryName(archivo)!, "CueLine.lnk");
            if (renombrar && Regex.IsMatch(Path.GetFileName(archivo), @"^Lanzador ?SMPTE", RegexOptions.IgnoreCase) && !File.Exists(nuevo))
            {
                File.Move(archivo, nuevo);
                SHChangeNotify(1, 5, archivo, nuevo);
                cambio = true;
            }
            else if (cambio) SHChangeNotify(0x2000, 5, archivo, null);
            return cambio;
        }
        finally { Marshal.FinalReleaseComObject(l); }
    }
}
