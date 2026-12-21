using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Anteckna
{
    /// <summary>
    /// Det som ligger inbakat i Anteckna.exe: sidorna (webb/...), typsnitten och ikonerna. Namnen skrivs med snedstreck
    /// framåt oavsett var programmet byggdes.
    /// </summary>
    internal static class Resurser
    {
        static readonly Dictionary<string, string> Namn = Las();

        static Dictionary<string, string> Las()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string n in Assembly.GetExecutingAssembly().GetManifestResourceNames()) d[n.Replace('\\', '/')] = n;
            return d;
        }

        public static Stream? Oppna(string namn) =>
            Namn.TryGetValue(namn.Replace('\\', '/'), out var n) ? Assembly.GetExecutingAssembly().GetManifestResourceStream(n) : null;

        public static string? Text(string namn)
        {
            using var s = Oppna(namn);
            if (s == null) return null;
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }
    }

    internal static class Skarmar
    {
        [DllImport("shcore.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr MonitorFromPoint(Point pt, uint dwFlags);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private const uint MonitorDefaultToNearest = 2;
        private const int MdtEffectiveDpi = 0;

        /// <summary>Skärmens skalning (1,0 vid 100 %, 1,5 vid 150 % …). Svarar Windows inte blir den 1,0, och det loggas.</summary>
        public static float Skala(Screen skarm)
        {
            var mitt = new Point(skarm.Bounds.Left + skarm.Bounds.Width / 2, skarm.Bounds.Top + skarm.Bounds.Height / 2);
            IntPtr mon = MonitorFromPoint(mitt, MonitorDefaultToNearest);
            int hr = GetDpiForMonitor(mon, MdtEffectiveDpi, out uint dx, out _);
            if (hr == 0 && dx > 0) return dx / 96f;
            Windowsfel.Hresult(hr, "Skärmens skalning");
            return 1f;
        }

        /// <summary>Lägger fönstret överst. Windows kan säga nej (ett annat program har fokus och låser det), vilket loggas.</summary>
        public static void TillForgrunden(IntPtr hwnd)
        {
            if (!SetForegroundWindow(hwnd)) Logg.Skriv("Windows lät inte fönstret komma överst: ett annat program har fokus");
        }
    }
}
