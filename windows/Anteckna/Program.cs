using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Anteckna
{
    internal static class Program
    {
        /// <summary>
        /// Anteckna.exe             ligger vid klockan och väntar på Ctrl+Alt+A
        /// Anteckna.exe --visa id   öppnar fönstret med ett samtal
        /// Anteckna.exe --prov mik.wav ljud.wav
        ///                          provläget: spelar två WAV-filer i realtid i stället för mikrofonen och datorns ljud,
        ///                          stoppar när de är slut. Med ANTECKNA_BILD=mapp sparas bilder av panelen och fönstret.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            using var en = new Mutex(true, "SiffraLabs.Anteckna", out bool forst);
            if (!forst) return;
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            int p = Array.IndexOf(args, "--prov");
            string[]? prov = p >= 0 && args.Length > p + 2 ? new[] { args[p + 1], args[p + 2] } : null;
            int v = Array.IndexOf(args, "--visa");
            string? visa = v >= 0 && args.Length > v + 1 ? args[v + 1] : null;
            Application.ThreadException += (_, e) => Logg.Skriv("Fel: " + e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Logg.Skriv("Fel: " + e.ExceptionObject);
            Application.Run(new Varden(prov, visa));
        }
    }
}
