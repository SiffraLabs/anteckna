using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Anteckna
{
    /// <summary>Det någon sa, från en kanal: mikrofonen (mik) eller datorns ljud (ljud). Tiderna i sekunder från start.</summary>
    internal sealed class Yttrande
    {
        [JsonPropertyName("kanal")] public string Kanal { get; set; } = "mik";
        [JsonPropertyName("start")] public double Start { get; set; }
        [JsonPropertyName("slut")] public double Slut { get; set; }
        [JsonPropertyName("text")] public string Text { get; set; } = "";
        /// <summary>Det talmotorn hörde, före ordlistan (bara medan samtalet pågår).</summary>
        [JsonIgnore] public string Hort { get; set; } = "";
        /// <summary>Vem som sa det, när talarna skilts åt (ett id ur samtalets talare); annars kanalen.</summary>
        [JsonPropertyName("talare"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Talare { get; set; }
    }

    internal sealed class Talare
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("namn")] public string Namn { get; set; } = "";
    }

    /// <summary>
    /// Ett samtal på disken: en mapp under %LOCALAPPDATA%\Anteckna\samtal med mik.wav, ljud.wav och samtal.json.
    /// Mappen ligger utanför Dokument, så att den aldrig synkas till OneDrive: inget lämnar datorn.
    /// </summary>
    internal sealed partial class Samtal
    {
        /// <summary>Mappen med alla samtal. ANTECKNA_SAMTAL pekar på en annan (provläget); proven sätter en egen.</summary>
        public static string Rot { get; set; } = Environment.GetEnvironmentVariable("ANTECKNA_SAMTAL") is { Length: > 0 } r ? r : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Anteckna", "samtal");

        static readonly JsonSerializerOptions Ut = new()
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        static readonly CultureInfo Svenska = new("sv-SE");

        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("titel")] public string Titel { get; set; } = "";
        [JsonPropertyName("start")] public DateTime Start { get; set; }
        [JsonPropertyName("langd_s")] public double LangdS { get; set; }
        [JsonPropertyName("kalla")] public string Kalla { get; set; } = "Mikrofonen";
        [JsonPropertyName("pagar")] public bool Pagar { get; set; }
        [JsonPropertyName("talare")] public List<Talare> TalareLista { get; set; } = new();
        [JsonPropertyName("yttranden")] public List<Yttrande> Yttranden { get; set; } = new();
        /// <summary>Hur många som talade, när du sagt det i fönstret (0: inte sagt). Talarna skiljs då åt i ljudet.</summary>
        [JsonPropertyName("personer")] public int Personer { get; set; }
        [JsonPropertyName("version")] public string Version { get; set; } = Data.Version;

        [JsonIgnore] public string Mapp => Path.Combine(Rot, Id);

        readonly object las = new();

        [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}-\d{6}$")]
        private static partial Regex IdMonster();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Blanktecken();

        public static Samtal Nytt(string namn)
        {
            var nu = DateTime.Now;
            string id = nu.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture);
            var s = new Samtal
            {
                Id = id,
                Titel = "Samtal kl " + nu.ToString("HH.mm", CultureInfo.InvariantCulture),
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
            new(t.ToUpperInvariant().Split([' ', ',', '.', '?', '!', ':', ';'], StringSplitOptions.RemoveEmptyEntries));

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
        public static string? MappFor(string? id) => id != null && IdMonster().IsMatch(id) ? Path.Combine(Rot, id) : null;

        /// <summary>samtal.json som text, eller null när samtalet inte finns eller inte går att läsa (det loggas).</summary>
        static string? Text(string id)
        {
            if (MappFor(id) is not { } mapp) return null;
            string fil = Path.Combine(mapp, "samtal.json");
            try { return File.ReadAllText(fil); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (IOException e) { Logg.Skriv($"{id}: samtal.json gick inte att läsa: {e.Message}"); }
            catch (UnauthorizedAccessException e) { Logg.Skriv($"{id}: samtal.json gick inte att läsa: {e.Message}"); }
            return null;
        }

        /// <summary>Samtalet ur samtal.json, för att ändra i det (namn, talare). null om det inte går att läsa.</summary>
        public static Samtal? Oppna(string id)
        {
            if (Text(id) is not { } json) return null;
            try { return JsonSerializer.Deserialize<Samtal>(json); }
            catch (JsonException e) { Logg.Skriv($"{id}: samtal.json är trasig: {e.Message}"); return null; }
        }

        /// <summary>Nytt namn på samtalet (tomt: det ändras inte).</summary>
        public static bool BytNamn(string id, string titel)
        {
            titel = titel.Trim();
            if (titel.Length == 0 || Oppna(id) is not { } s || s.Pagar) return false;
            s.Titel = titel.Length > 120 ? titel[..120] : titel;
            s.Spara();
            return true;
        }

        /// <summary>Nytt namn på en talare i samtalet.</summary>
        public static bool BytTalarnamn(string id, string talare, string namn)
        {
            namn = namn.Trim();
            if (namn.Length == 0 || Oppna(id) is not { } s || s.Pagar) return false;
            var t = s.TalareLista.FirstOrDefault(t => t.Id == talare);
            if (t == null) s.TalareLista.Add(t = new Talare { Id = talare });
            t.Namn = namn.Length > 60 ? namn[..60] : namn;
            s.Spara();
            return true;
        }

        /// <summary>En rättad rad: yttrandet i kanalen som började vid start får den nya texten. Svarar med texten som
        /// stod där, eller null om raden inte finns (eller samtalet pågår).</summary>
        public static string? Ratta(string id, string kanal, double start, string text)
        {
            text = Blanktecken().Replace(text, " ").Trim();
            if (text.Length == 0 || Oppna(id) is not { } s || s.Pagar) return null;
            var y = s.Yttranden.FirstOrDefault(o => o.Kanal == kanal && Math.Abs(o.Start - start) < 0.01);
            if (y == null) return null;
            string fore = y.Text;
            if (fore == text) return fore;
            y.Text = text.Length > 20000 ? text[..20000] : text;
            s.Spara();
            return fore;
        }

        /// <summary>Hela samtalet som text, för urklipp: rubriken, tiden och varje yttrande med vem som sa det.</summary>
        public static string? SomText(string id)
        {
            if (Oppna(id) is not { } s) return null;
            var namn = s.TalareLista.ToDictionary(t => t.Id, t => t.Namn);
            var b = new StringBuilder();
            b.Append(s.Titel).Append('\n');
            b.Append(s.Start.ToString("dddd d MMMM yyyy, 'kl' HH.mm", Svenska)).Append(", ")
             .Append(Math.Max(1, (int)Math.Round(s.LangdS / 60)).ToString(CultureInfo.InvariantCulture)).Append(" min\n");
            var talare = s.Yttranden.Select(y => y.Talare ?? y.Kanal).Distinct().Select(k => namn.GetValueOrDefault(k, k)).ToList();
            if (talare.Count > 0) b.Append("Talare: ").Append(string.Join(", ", talare)).Append('\n');
            b.Append('\n');
            foreach (var y in s.Yttranden)
            {
                b.Append('[').Append(Tid(y.Start)).Append("] ")
                 .Append(namn.GetValueOrDefault(y.Talare ?? y.Kanal, y.Talare ?? y.Kanal)).Append(": ").Append(y.Text.Trim()).Append('\n');
            }
            return b.ToString().Replace("\n", Environment.NewLine, StringComparison.Ordinal);
        }

        /// <summary>Sekunder som mm:ss, för utskriften och menyn.</summary>
        public static string Tid(double sekunder)
        {
            int t = (int)Math.Max(0, sekunder);
            return (t / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (t % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>samtal.json som den ligger, för fönstret. Fönstret räknar resten själv.</summary>
        public static JsonObject? Las(string id, bool hela)
        {
            if (Text(id) is not { } json) return null;
            try
            {
                if (JsonNode.Parse(json) is not JsonObject s) return null;
                if (!hela) s.Remove("yttranden");
                return s;
            }
            catch (JsonException e) { Logg.Skriv($"{id}: samtal.json är trasig: {e.Message}"); return null; }
        }
    }
}
