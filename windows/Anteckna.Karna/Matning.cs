using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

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
        static readonly JsonSerializerOptions Ut = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        public static double Ms => Klocka.Elapsed.TotalMilliseconds;

        public static void Skriv(string fil, object rad)
        {
            if (Mapp == null) return;
            string json = JsonSerializer.Serialize(rad, Ut);
            lock (Las)
            {
                try
                {
                    Directory.CreateDirectory(Mapp);
                    File.AppendAllText(Path.Combine(Mapp, fil), json + "\n", new UTF8Encoding(false));
                }
                catch (IOException e) { Logg.Skriv($"Mätningen: {fil} gick inte att skriva: {e.Message}"); }
                catch (UnauthorizedAccessException e) { Logg.Skriv($"Mätningen: {fil} gick inte att skriva: {e.Message}"); }
            }
        }
    }
}
