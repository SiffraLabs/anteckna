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
        static readonly string Mapp = Data.Prov ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Anteckna");
        static readonly string Fil = Path.Combine(Mapp, "config.json");
        /// <summary>Mappen med inställningarna och din ordlista (%APPDATA%\Anteckna, i provläget provmappen).</summary>
        public static string Katalog => Mapp;

        /// <summary>Namnet på den som talar i mikrofonen.</summary>
        [JsonPropertyName("namn")] public string Namn { get; set; } =
            Environment.UserName.Length > 0 ? char.ToUpper(Environment.UserName[0]) + Environment.UserName[1..] : "Du";

        /// <summary>Dikteras talmotor. Anteckna startar en egen på en egen port.</summary>
        [JsonPropertyName("motor")] public string Motor { get; set; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Diktera", "server", "diktera-server.exe");

        /// <summary>0: en ledig port väljs varje gång (standard).</summary>
        [JsonPropertyName("port")] public int Port { get; set; } = 0;
        [JsonPropertyName("tradar")] public int Tradar { get; set; } = 4;

        /// <summary>Mikrofonen som valts i menyn (Windows id). Tomt: den väljs själv.</summary>
        [JsonPropertyName("mik")] public string Mik { get; set; } = "";

        /// <summary>Versionen man sa Senare till, och när: rutan frågar om den igen tidigast ett dygn senare.</summary>
        [JsonPropertyName("senare_version")] public string SenareVersion { get; set; } = "";
        [JsonPropertyName("senare_tid")] public DateTime SenareTid { get; set; }

        public static Installningar Las()
        {
            try
            {
                if (File.Exists(Fil)) return JsonSerializer.Deserialize<Installningar>(File.ReadAllText(Fil)) ?? new();
            }
            catch (Exception e) { Logg.Skriv("config.json gick inte att läsa: " + e.Message); }
            var ny = new Installningar();
            ny.Spara();
            return ny;
        }

        public void Spara()
        {
            try
            {
                Directory.CreateDirectory(Mapp);
                File.WriteAllText(Fil + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                }), new UTF8Encoding(false));
                File.Move(Fil + ".tmp", Fil, true);
            }
            catch (Exception e) { Logg.Skriv("config.json gick inte att spara: " + e.Message); }
        }

        /// <summary>Talmotorn finns (Diktera är installerad)?</summary>
        [JsonIgnore] public bool MotornFinns => File.Exists(Motor);
    }

    /// <summary>Starta med Windows: Anteckna i HKCU\...\Run, som Diktera. Pekar på den fil som kör nu.</summary>
    internal static class Autostart
    {
        const string Nyckel = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string Rad => "\"" + (Environment.ProcessPath ?? "") + "\"";

        public static bool Pa
        {
            get
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Nyckel);
                return k?.GetValue("Anteckna") is string v && v.Length > 0;
            }
            set
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Nyckel);
                if (value) k.SetValue("Anteckna", Rad); else k.DeleteValue("Anteckna", false);
                Logg.Skriv("Starta med Windows: " + (value ? "på" : "av"));
            }
        }

        /// <summary>Efter en uppdatering eller en flytt: raden pekar på den fil som kör.</summary>
        public static void Rata()
        {
            try { if (Pa) Pa = true; } catch (Exception) { }
        }
    }

    /// <summary>
    /// Var Anteckna har sina filer: %LOCALAPPDATA%\Anteckna (samtalen, loggen, röstmodellen, WebView2) och
    /// %APPDATA%\Anteckna (inställningarna). Med ANTECKNA_SAMTAL (provläget) hamnar allt bredvid den mappen i stället, så
    /// att ett prov aldrig rör de riktiga samtalen eller inställningarna och kan köra bredvid en Anteckna som redan är igång.
    /// </summary>
    internal static class Data
    {
        public static readonly string? Prov = Environment.GetEnvironmentVariable("ANTECKNA_SAMTAL") is { Length: > 0 } s
            ? Path.GetDirectoryName(Path.GetFullPath(s).TrimEnd('\\', '/')) : null;
        public static readonly string Mapp = Prov ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Anteckna");

        /// <summary>Spärren som gör att bara en Anteckna kör (en egen per provmapp).</summary>
        public static string Sparr => Prov == null ? "SiffraLabs.Anteckna"
            : "SiffraLabs.Anteckna." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Prov.ToLowerInvariant())))[..16];
    }

    internal static class Logg
    {
        public static readonly string Fil = Path.Combine(Data.Mapp, "anteckna.log");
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
