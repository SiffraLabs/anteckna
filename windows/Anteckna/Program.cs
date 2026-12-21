using System;
using System.Threading;
using System.Windows.Forms;

namespace Anteckna
{
    internal static class Program
    {
        /// <summary>
        /// Anteckna.exe               ligger vid klockan och väntar på Ctrl+Alt+A
        /// Anteckna.exe --visa id     öppnar fönstret med ett samtal
        /// Anteckna.exe --prov mik.wav ljud.wav
        ///                            provläget: spelar två WAV-filer i realtid i stället för mikrofonen och datorns ljud,
        ///                            stoppar när de är slut. Med ANTECKNA_BILD=mapp sparas bilder av panelen och fönstret.
        /// Anteckna.exe --bilder mapp menyn, rutan om ny version och inställningarna som bilder, sedan avslutas den
        /// Anteckna.exe --uppdaterad  startad av den gamla versionen efter en uppdatering: väntar på att den stängt sig
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            bool uppdaterad = Array.IndexOf(args, "--uppdaterad") >= 0;
            using var en = new Mutex(true, Data.Sparr, out bool forst);
            if (!forst)
            {
                // Den gamla versionen stänger sig strax efter att den startat den nya
                if (!uppdaterad) return;
                try { if (!en.WaitOne(TimeSpan.FromSeconds(20))) return; }
                catch (AbandonedMutexException) { Logg.Skriv("Den gamla versionen stängdes utan att släppa spärren; den nya tar över"); }
            }
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            int p = Array.IndexOf(args, "--prov");
            string[]? prov = p >= 0 && args.Length > p + 2 ? new[] { args[p + 1], args[p + 2] } : null;
            int v = Array.IndexOf(args, "--visa");
            string? visa = v >= 0 && args.Length > v + 1 ? args[v + 1] : null;
            int b = Array.IndexOf(args, "--bilder");
            string? bilder = b >= 0 && args.Length > b + 1 ? args[b + 1] : null;
            Application.ThreadException += (_, e) => Logg.Skriv("Fel: " + e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Logg.Skriv("Fel: " + e.ExceptionObject);
            using var varden = new Varden(prov, visa, uppdaterad, bilder);
            Application.Run(varden);
        }
    }
}
