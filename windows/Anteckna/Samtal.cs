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
        /// <summary>Hur många som talade, när du sagt det i fönstret (0: inte sagt). Talarna skiljs då åt i ljudet.</summary>
        [JsonPropertyName("personer")] public int Personer { get; set; }
        [JsonPropertyName("version")] public string Version { get; set; } = Uppdatering.Version;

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

        /// <summary>Samtalet ur samtal.json, för att ändra i det (namn, talare). null om det inte går att läsa.</summary>
        public static Samtal? Oppna(string id)
        {
            if (MappFor(id) is not { } mapp) return null;
            try { return JsonSerializer.Deserialize<Samtal>(File.ReadAllText(Path.Combine(mapp, "samtal.json"))); }
            catch (Exception) { return null; }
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
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
            if (text.Length == 0 || Oppna(id) is not { } s || s.Pagar) return null;
            var y = s.Yttranden.FirstOrDefault(o => o.Kanal == kanal && Math.Abs(o.Start - start) < 0.01);
            if (y == null) return null;
            string fore = y.Text;
            if (fore == text) return fore;
            y.Text = text.Length > 20000 ? text[..20000] : text;
            s.Spara();
            return fore;
        }

        /// <summary>Samtalets mapp (ljudet och utskriften) flyttas till Papperskorgen, så att det går att
        /// ångra där.</summary>
        public static bool Radera(string id)
        {
            if (MappFor(id) is not { } mapp || !Directory.Exists(mapp) || Oppna(id) is { Pagar: true }) return false;
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(mapp,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            return !Directory.Exists(mapp);
        }

        /// <summary>Hela samtalet som text, för urklipp: rubriken, tiden och varje yttrande med vem som sa det.</summary>
        public static string? SomText(string id)
        {
            if (Oppna(id) is not { } s) return null;
            var namn = s.TalareLista.ToDictionary(t => t.Id, t => t.Namn);
            var sv = new System.Globalization.CultureInfo("sv-SE");
            var b = new StringBuilder();
            b.Append(s.Titel).Append('\n');
            b.Append(s.Start.ToString("dddd d MMMM yyyy, 'kl' HH.mm", sv)).Append(", ").Append(Math.Max(1, (int)Math.Round(s.LangdS / 60))).Append(" min\n");
            var talare = s.Yttranden.Select(y => y.Talare ?? y.Kanal).Distinct().Select(k => namn.GetValueOrDefault(k, k)).ToList();
            if (talare.Count > 0) b.Append("Talare: ").Append(string.Join(", ", talare)).Append('\n');
            b.Append('\n');
            foreach (var y in s.Yttranden)
            {
                int t = (int)Math.Max(0, y.Start);
                b.Append('[').Append((t / 60).ToString("00")).Append(':').Append((t % 60).ToString("00")).Append("] ")
                 .Append(namn.GetValueOrDefault(y.Talare ?? y.Kanal, y.Talare ?? y.Kanal)).Append(": ").Append(y.Text.Trim()).Append('\n');
            }
            return b.ToString().Replace("\n", Environment.NewLine);
        }

        /// <summary>samtal.json som den ligger, för fönstret. Fönstret räknar resten själv.</summary>
        public static JsonObject? Las(string id, bool hela)
        {
            if (MappFor(id) is not { } mapp) return null;
            try
            {
                var s = JsonNode.Parse(File.ReadAllText(Path.Combine(mapp, "samtal.json")))!.AsObject();
                if (!hela) s.Remove("yttranden");
                return s;
            }
            catch (Exception) { return null; }
        }
    }
}
