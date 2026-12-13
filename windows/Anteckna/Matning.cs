using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Anteckna
{
    /// <summary>
    /// Mätning av panelen under en inspelning, bara i provläget och bara när ANTECKNA_MAT pekar på en mapp.
    /// Skriver talmotorns svar (motor.jsonl), det programmet skickar till panelen (panel-in.jsonl) och det panelen själv
    /// mäter i sin vy (panel-mat.jsonl, från webb/matning.js). Med ANTECKNA_FILM sparas panelen bild för bild, för filmen.
    /// Används aldrig på riktiga samtal: utan variablerna görs ingenting.
    /// </summary>
    internal static class Matning
    {
        public static readonly string? Mapp = Environment.GetEnvironmentVariable("ANTECKNA_MAT") is { Length: > 0 } m ? m : null;
        public static readonly string? Film = Environment.GetEnvironmentVariable("ANTECKNA_FILM") is { Length: > 0 } f ? f : null;
        static readonly Stopwatch Klocka = Stopwatch.StartNew();
        static readonly object Las = new();

        public static double Ms => Klocka.Elapsed.TotalMilliseconds;

        public static void Skriv(string fil, object rad)
        {
            if (Mapp == null) return;
            try
            {
                string json = JsonSerializer.Serialize(rad, new JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                });
                lock (Las)
                {
                    Directory.CreateDirectory(Mapp);
                    File.AppendAllText(Path.Combine(Mapp, fil), json + "\n", new UTF8Encoding(false));
                }
            }
            catch (Exception) { }
        }

        /// <summary>Panelen bild för bild så tätt som WebView2 hinner, med tiden i filnamnet, tills den stängs.</summary>
        public static async Task Filma(Webbfonster f)
        {
            if (Film == null) return;
            Directory.CreateDirectory(Film);
            int n = 0;
            var sw = Stopwatch.StartNew();
            while (!f.IsDisposed && f.Visible)
            {
                try { await f.Bild(Path.Combine(Film, $"{(long)sw.Elapsed.TotalMilliseconds:D8}.png")); n++; }
                catch (Exception) { break; }
            }
            Logg.Skriv($"Filmen: {n} bilder på {sw.Elapsed.TotalSeconds:0.0} s");
        }
    }
}
