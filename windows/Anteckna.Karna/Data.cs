using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Anteckna
{
    /// <summary>
    /// Var Anteckna har sina filer: %LOCALAPPDATA%\Anteckna (samtalen, loggen, röstmodellen, WebView2) och
    /// %APPDATA%\Anteckna (inställningarna och ordlistan). Med ANTECKNA_SAMTAL (provläget) hamnar allt bredvid den mappen
    /// i stället, så att ett prov aldrig rör de riktiga samtalen eller inställningarna och kan köra bredvid en Anteckna som
    /// redan är igång.
    /// </summary>
    internal static class Data
    {
        public static readonly string? Prov = Environment.GetEnvironmentVariable("ANTECKNA_SAMTAL") is { Length: > 0 } s
            ? Path.GetDirectoryName(Path.GetFullPath(s).TrimEnd('\\', '/')) : null;

        public static readonly string Mapp = Prov ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Anteckna");

        /// <summary>Mappen med inställningarna och din ordlista (%APPDATA%\Anteckna, i provläget provmappen).</summary>
        public static readonly string Installningsmapp = Prov ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Anteckna");

        /// <summary>Spärren som gör att bara en Anteckna kör (en egen per provmapp).</summary>
        public static string Sparr => Prov == null ? "SiffraLabs.Anteckna"
            : "SiffraLabs.Anteckna." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Prov.ToUpperInvariant())))[..16];

        /// <summary>Programmets version (x.y.z), ur Anteckna.exe: den som taggen gav och som jämförs med GitHubs senaste.</summary>
        public static string Version =>
            (Assembly.GetEntryAssembly() ?? typeof(Data).Assembly).GetName().Version is { } v ? v.ToString(3) : "0.0.0";
    }

    /// <summary>
    /// anteckna.log i Data.Mapp. Går en rad inte att skriva (disken full, filen låst) räknas den, och nästa rad som går
    /// att skriva säger hur många som tappades.
    /// </summary>
    internal static class Logg
    {
        static readonly object Las = new();
        static int tappade;

        public static string Fil { get; set; } = Path.Combine(Data.Mapp, "anteckna.log");

        /// <summary>Rader som inte gick att skriva sedan den senaste som gick.</summary>
        public static int Tappade { get { lock (Las) return tappade; } }

        public static void Skriv(string rad)
        {
            lock (Las)
            {
                string tid = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                string text = (tappade > 0 ? $"{tid} ({tappade} rader gick inte att skriva){Environment.NewLine}" : "") + $"{tid} {rad}{Environment.NewLine}";
                try
                {
                    if (Path.GetDirectoryName(Fil) is { Length: > 0 } mapp) Directory.CreateDirectory(mapp);
                    File.AppendAllText(Fil, text);
                    tappade = 0;
                }
                catch (IOException) { tappade++; }
                catch (UnauthorizedAccessException) { tappade++; }
            }
        }
    }
}
