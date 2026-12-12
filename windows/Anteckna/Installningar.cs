using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Anteckna
{
    /// <summary>%APPDATA%\Anteckna\config.json. Skrivs med standardvärdena första gången, så att den går att ändra för hand.</summary>
    internal sealed class Installningar
    {
        static readonly string Mapp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Anteckna");
        static readonly string Fil = Path.Combine(Mapp, "config.json");

        /// <summary>Namnet på den som talar i mikrofonen.</summary>
        [JsonPropertyName("namn")] public string Namn { get; set; } =
            Environment.UserName.Length > 0 ? char.ToUpper(Environment.UserName[0]) + Environment.UserName[1..] : "Du";

        /// <summary>Dikteras talmotor. Anteckna startar en egen på en egen port.</summary>
        [JsonPropertyName("motor")] public string Motor { get; set; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Diktera", "server", "diktera-server.exe");

        /// <summary>0: en ledig port väljs varje gång (standard).</summary>
        [JsonPropertyName("port")] public int Port { get; set; } = 0;
        [JsonPropertyName("tradar")] public int Tradar { get; set; } = 4;

        /// <summary>Kommandot som gör anteckningarna med en lokal modell när du trycker på Gör dem nu, till exempel
        /// python C:\anteckna\anteckningar\efter.py. Samtalets mapp läggs sist. Tomt: knappen syns inte.</summary>
        [JsonPropertyName("anteckningar")] public string Anteckningar { get; set; } = "";

        public static Installningar Las()
        {
            try
            {
                if (File.Exists(Fil)) return JsonSerializer.Deserialize<Installningar>(File.ReadAllText(Fil)) ?? new();
            }
            catch (Exception e) { Logg.Skriv("config.json gick inte att läsa: " + e.Message); }
            var ny = new Installningar();
            try
            {
                Directory.CreateDirectory(Mapp);
                File.WriteAllText(Fil, JsonSerializer.Serialize(ny, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                }), new UTF8Encoding(false));
            }
            catch (Exception) { }
            return ny;
        }
    }

    internal static class Logg
    {
        static readonly string Fil = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Anteckna", "anteckna.log");
        static readonly object Las = new();

        public static void Skriv(string rad)
        {
            try
            {
                lock (Las)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Fil)!);
                    File.AppendAllText(Fil, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {rad}{Environment.NewLine}");
                }
            }
            catch (Exception) { }
        }
    }
}
