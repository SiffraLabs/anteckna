using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Anteckna
{
    /// <summary>Det någon sa, från en kanal: mikrofonen (mik) eller datorns ljud (ljud). Tiderna i sekunder från start.</summary>
    internal sealed class Yttrande
    {
        [JsonPropertyName("kanal")] public string Kanal { get; set; } = "mik";
        [JsonPropertyName("start")] public double Start { get; set; }
        [JsonPropertyName("slut")] public double Slut { get; set; }
        [JsonPropertyName("text")] public string Text { get; set; } = "";
    }

    internal sealed class Talare
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("namn")] public string Namn { get; set; } = "";
    }

    /// <summary>
    /// Ett samtal på disken: en mapp under %LOCALAPPDATA%\Anteckna\samtal med mik.wav, ljud.wav och samtal.json.
    /// anteckningar.json skrivs av efterbearbetningen (anteckningar/efter.py) och läses av fönstret.
    /// Mappen ligger utanför Dokument, så att den aldrig synkas till OneDrive: inget lämnar datorn.
    /// </summary>
    internal sealed class Samtal
    {
        public static readonly string Rot = Environment.GetEnvironmentVariable("ANTECKNA_SAMTAL") is { Length: > 0 } r ? r : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Anteckna", "samtal");

        static readonly JsonSerializerOptions Ut = new()
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("titel")] public string Titel { get; set; } = "";
        [JsonPropertyName("start")] public DateTime Start { get; set; }
        [JsonPropertyName("langd_s")] public double LangdS { get; set; }
        [JsonPropertyName("kalla")] public string Kalla { get; set; } = "Mikrofonen";
        [JsonPropertyName("pagar")] public bool Pagar { get; set; }
        [JsonPropertyName("talare")] public List<Talare> TalareLista { get; set; } = new();
        [JsonPropertyName("yttranden")] public List<Yttrande> Yttranden { get; set; } = new();
        [JsonPropertyName("version")] public string Version { get; set; } = "0.1.0";

        [JsonIgnore] public string Mapp => Path.Combine(Rot, Id);

        readonly object las = new();

        public static Samtal Nytt(string namn)
        {
            var nu = DateTime.Now;
            string id = nu.ToString("yyyy-MM-dd-HHmmss");
            var s = new Samtal
            {
                Id = id,
                Titel = "Samtal kl " + nu.ToString("HH.mm"),
                Start = nu,
                Pagar = true,
                TalareLista = { new Talare { Id = "mik", Namn = namn }, new Talare { Id = "ljud", Namn = "Andra" } },
            };
            Directory.CreateDirectory(s.Mapp);
            s.Spara();
            return s;
        }

        /// <summary>Lägger till ett yttrande. Hörs datorns ljud i mikrofonen (högtalare i stället för headset) blir
        /// samma mening två gånger, en gång per kanal; då stryks mikrofonens, eftersom datorns ljud är den rena källan.</summary>
        public void Lagg(Yttrande y)
        {
            lock (las)
            {
                if (y.Kanal == "mik" && Yttranden.Any(o => o.Kanal == "ljud" && Eko(o, y))) return;
                if (y.Kanal == "ljud") Yttranden.RemoveAll(o => o.Kanal == "mik" && Eko(y, o));
                Yttranden.Add(y);
                Yttranden.Sort((a, b) => a.Start.CompareTo(b.Start));
            }
        }

        static bool Eko(Yttrande ljud, Yttrande mik)
        {
            if (mik.Slut < ljud.Start - 1 || mik.Start > ljud.Slut + 1) return false;
            var a = Ord(ljud.Text);
            var b = Ord(mik.Text);
            if (b.Count == 0) return true;
            return b.Count(a.Contains) >= Math.Max(1, b.Count * 0.6);
        }

        static HashSet<string> Ord(string t) =>
            new(t.ToLowerInvariant().Split(new[] { ' ', ',', '.', '?', '!', ':', ';' }, StringSplitOptions.RemoveEmptyEntries));

        public void Spara()
        {
            string json;
            lock (las) json = JsonSerializer.Serialize(this, Ut);
            string fil = Path.Combine(Mapp, "samtal.json");
            File.WriteAllText(fil + ".tmp", json, new UTF8Encoding(false));
            File.Move(fil + ".tmp", fil, true);
        }

        public static IEnumerable<string> Alla()
        {
            if (!Directory.Exists(Rot)) yield break;
            foreach (var d in Directory.GetDirectories(Rot).OrderByDescending(d => d, StringComparer.Ordinal))
                if (File.Exists(Path.Combine(d, "samtal.json"))) yield return Path.GetFileName(d);
        }

        /// <summary>Ett samtals id är tiden det startade (yyyy-MM-dd-HHmmss). Id:t kommer från fönstret, så det prövas
        /// innan det blir en sökväg: inget annat än en mapp direkt under Rot kan läsas eller skrivas.</summary>
        public static string? MappFor(string? id) =>
            id != null && System.Text.RegularExpressions.Regex.IsMatch(id, @"^\d{4}-\d{2}-\d{2}-\d{6}$") ? Path.Combine(Rot, id) : null;

        /// <summary>samtal.json och anteckningar.json som de ligger, för fönstret. Fönstret räknar resten själv.</summary>
        public static JsonObject? Las(string id, bool hela)
        {
            if (MappFor(id) is not { } mapp) return null;
            try
            {
                var s = JsonNode.Parse(File.ReadAllText(Path.Combine(mapp, "samtal.json")))!.AsObject();
                string a = Path.Combine(mapp, "anteckningar.json");
                if (File.Exists(a))
                {
                    try { s["anteckningar"] = JsonNode.Parse(File.ReadAllText(a)); } catch (Exception) { }
                }
                s["arbetar"] = File.Exists(Path.Combine(mapp, "arbetar"));
                if (!hela) s.Remove("yttranden");
                return s;
            }
            catch (Exception) { return null; }
        }
    }
}
