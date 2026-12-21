using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Anteckna
{
    /// <summary>%APPDATA%\Anteckna\config.json. Ändras i Inställningar och i menyn; skrivs med standardvärdena första
    /// gången. Inget behöver ställas in: mikrofonen väljs själv och talmotorn hittas i Dikteras installation.</summary>
    internal sealed class Installningar
    {
        public static readonly string Standardfil = Path.Combine(Data.Installningsmapp, "config.json");

        static readonly JsonSerializerOptions Ut = new()
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>Filen inställningarna lästes ur och sparas i.</summary>
        [JsonIgnore] public string Fil { get; private set; } = Standardfil;

        /// <summary>Namnet på den som talar i mikrofonen.</summary>
        [JsonPropertyName("namn")] public string Namn { get; set; } =
            Environment.UserName.Length > 0 ? char.ToUpperInvariant(Environment.UserName[0]) + Environment.UserName[1..] : "Du";

        /// <summary>Dikteras talmotor. Anteckna startar en egen på en egen port.</summary>
        [JsonPropertyName("motor")] public string Motor { get; set; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Diktera", "server", "diktera-server.exe");

        /// <summary>0: en ledig port väljs varje gång (standard).</summary>
        [JsonPropertyName("port")] public int Port { get; set; }
        [JsonPropertyName("tradar")] public int Tradar { get; set; } = 4;

        /// <summary>Mikrofonen som valts i menyn (Windows id). Tomt: den väljs själv.</summary>
        [JsonPropertyName("mik")] public string Mik { get; set; } = "";

        /// <summary>Versionen man sa Senare till, och när: rutan frågar om den igen tidigast ett dygn senare.</summary>
        [JsonPropertyName("senare_version")] public string SenareVersion { get; set; } = "";
        [JsonPropertyName("senare_tid")] public DateTime SenareTid { get; set; }

        /// <summary>Talmotorn finns (Diktera är installerad)?</summary>
        [JsonIgnore] public bool MotornFinns => File.Exists(Motor);

        public static Installningar Las() => Las(Standardfil);

        /// <summary>Inställningarna i filen. Saknas den, eller går den inte att läsa, blir det standardvärdena, och de
        /// sparas så att filen finns att ändra i.</summary>
        public static Installningar Las(string fil)
        {
            if (File.Exists(fil))
            {
                try
                {
                    if (JsonSerializer.Deserialize<Installningar>(File.ReadAllText(fil)) is { } i) { i.Fil = fil; return i; }
                }
                catch (JsonException e) { Logg.Skriv("config.json gick inte att läsa: " + e.Message); }
                catch (IOException e) { Logg.Skriv("config.json gick inte att läsa: " + e.Message); }
                catch (UnauthorizedAccessException e) { Logg.Skriv("config.json gick inte att läsa: " + e.Message); }
            }
            var ny = new Installningar { Fil = fil };
            ny.Spara();
            return ny;
        }

        /// <summary>Sparar i filen (först i en .tmp bredvid, så att filen aldrig blir halv). Går det inte loggas det.</summary>
        public void Spara()
        {
            try
            {
                if (Path.GetDirectoryName(Fil) is { Length: > 0 } mapp) Directory.CreateDirectory(mapp);
                File.WriteAllText(Fil + ".tmp", JsonSerializer.Serialize(this, Ut), new UTF8Encoding(false));
                File.Move(Fil + ".tmp", Fil, true);
            }
            catch (IOException e) { Logg.Skriv("config.json gick inte att spara: " + e.Message); }
            catch (UnauthorizedAccessException e) { Logg.Skriv("config.json gick inte att spara: " + e.Message); }
        }
    }
}
