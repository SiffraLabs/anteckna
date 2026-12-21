using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace Anteckna
{
    /// <summary>
    /// Ordlistan: det talmotorn hör fel och det som ska stå i stället. Två delar:
    ///
    /// - Grundlistan (grundlista.json, inbyggd i programmet): allmänna ord som alla får, till exempel Lovable och
    ///   kravspec. Inga namn.
    /// - Din lista (%APPDATA%\Anteckna\ordlista.json): börjar tom och växer när du rättar en rad i fönstret. Den ligger
    ///   bara i din dator och går att fylla på utifrån (samma form som Dikteras ordlista: {"hört": "rätt"}). Nycklar som
    ///   börjar med _ är förklaringar i filen och hoppas över.
    ///
    /// Ett hört ord med bara små bokstäver ersätts oavsett stor eller liten bokstav; ett med stor bokstav (Lund) bara när
    /// det står exakt så, så att vanliga ord (lund) får vara. Står det hörda ordet först i en mening får det rätta stor
    /// bokstav. Din lista går före grundlistan, och nya rader läggs överst. Filen läses om när den ändras.
    /// </summary>
    internal static class Ordlista
    {
        static readonly object las = new();
        static string fil = Path.Combine(Data.Installningsmapp, "ordlista.json");
        static bool laddad;
        static DateTime lastTid = DateTime.MinValue;
        static List<(string Hort, string Ratt)> grund = new(), egen = new();
        static List<(Regex Monster, string Ratt)> regler = new();

        /// <summary>Din lista på disken. Proven sätter en egen fil; då läses listan om från den.</summary>
        public static string Fil
        {
            get { lock (las) return fil; }
            set { lock (las) { fil = value; laddad = false; } }
        }

        /// <summary>Vanliga småord som aldrig lärs in: att rätta "det" till "de" i en rad är grammatik, inte ett hörfel.</summary>
        static readonly HashSet<string> Smaord = new(StringComparer.OrdinalIgnoreCase)
        {
            "och", "i", "att", "det", "som", "en", "på", "är", "av", "för", "med", "till", "den", "har", "de", "inte", "om",
            "ett", "han", "men", "var", "jag", "sig", "från", "vi", "så", "kan", "man", "när", "år", "säger", "hon", "under",
            "också", "efter", "eller", "nu", "sin", "där", "vid", "mot", "ska", "skulle", "kommer", "ut", "får", "finns",
            "vara", "hade", "alla", "andra", "mycket", "än", "här", "då", "sedan", "över", "bara", "in", "blir", "upp",
            "även", "vad", "få", "två", "vill", "ha", "många", "hur", "mer", "går", "sverige", "kronor", "detta", "nya",
            "procent", "skall", "hans", "utan", "sina", "något", "svenska", "allt", "första", "fick", "måste", "mellan",
            "blev", "bli", "dag", "någon", "några", "sitt", "stora", "varit", "dem", "vår", "era", "er", "du",
            "dig", "mig", "oss", "honom", "henne", "dom", "ja", "nej", "nä", "jo", "eh", "öh", "mm", "liksom", "typ",
            "ju", "väl", "nog", "lite", "va", "vart", "dit", "hit", "denna", "dessa", "min", "mitt", "mina", "din",
            "ditt", "dina", "deras", "vem", "vilken", "vilket", "vilka", "varför", "hej", "okej", "bra",
        };

        /// <summary>Läser om båda listorna om din fil ändrats sedan sist.</summary>
        static void Ladda()
        {
            lock (las)
            {
                DateTime tid = File.Exists(fil) ? File.GetLastWriteTimeUtc(fil) : DateTime.MinValue;
                if (laddad && tid == lastTid) return;
                lastTid = tid;
                laddad = true;
                if (grund.Count == 0) grund = LasJson(Grundtext());
                egen = File.Exists(fil) ? LasJson(LasFil()) : new();
                regler = Bygg(grund, egen);
            }
        }

        /// <summary>Din fil, med några försök om den är låst en stund (någon annan skriver i den).</summary>
        static string LasFil()
        {
            for (int i = 0; ; i++)
            {
                try { return File.ReadAllText(fil, Encoding.UTF8); }
                catch (IOException) when (i < 5) { Thread.Sleep(40); }
                catch (IOException e) { Logg.Skriv("ordlista.json gick inte att läsa: " + e.Message); return "{}"; }
                catch (UnauthorizedAccessException e) { Logg.Skriv("ordlista.json gick inte att läsa: " + e.Message); return "{}"; }
            }
        }

        static string Grundtext()
        {
            using var s = typeof(Ordlista).Assembly.GetManifestResourceStream("grundlista.json");
            if (s == null) return "{}";
            using var r = new StreamReader(s, Encoding.UTF8);
            return r.ReadToEnd();
        }

        internal static List<(string, string)> LasJson(string json)
        {
            var ut = new List<(string, string)>();
            try
            {
                using var d = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (d.RootElement.ValueKind != JsonValueKind.Object) return ut;
                foreach (var p in d.RootElement.EnumerateObject())
                {
                    if (p.Name.StartsWith('_') || p.Value.ValueKind != JsonValueKind.String) continue;
                    string h = p.Name.Trim(), r = (p.Value.GetString() ?? "").Trim();
                    if (h.Length > 0 && r.Length > 0) ut.Add((h, r));
                }
            }
            catch (JsonException e) { Logg.Skriv("Ordlistan gick inte att läsa: " + e.Message); }
            return ut;
        }

        /// <summary>Reglerna, längsta hörda först. Din lista skriver över grundlistan där samma ord finns i båda.</summary>
        static List<(Regex, string)> Bygg(List<(string Hort, string Ratt)> g, List<(string Hort, string Ratt)> e)
        {
            var alla = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (h, r) in g) alla[h] = r;
            foreach (var (h, r) in e) alla[h] = r;
            return alla.OrderByDescending(kv => kv.Key.Length).Select(kv =>
            {
                bool exakt = kv.Key.Any(char.IsUpper);
                string m = @"(?<![\p{L}\p{N}])" + Regex.Escape(kv.Key).Replace(@"\ ", @"\s+", StringComparison.Ordinal) + @"(?![\p{L}\p{N}])";
                return (new Regex(m, exakt ? RegexOptions.CultureInvariant : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), kv.Value);
            }).ToList();
        }

        /// <summary>Texten med ordlistans rättelser.</summary>
        public static string Tillampa(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            Ladda();
            List<(Regex Monster, string Ratt)> r;
            lock (las) r = regler;
            foreach (var (monster, ratt) in r)
                text = monster.Replace(text, m => StorForst(m, text, ratt));
            return text;
        }

        /// <summary>Det rätta ordet får stor bokstav när det hörda stod först i en mening med stor bokstav.</summary>
        static string StorForst(Match m, string text, string ratt)
        {
            if (!char.IsUpper(m.Value[0]) || char.IsUpper(ratt[0]) || !ForstIMening(text, m.Index)) return ratt;
            return char.ToUpperInvariant(ratt[0]) + ratt[1..];
        }

        static bool ForstIMening(string text, int i)
        {
            for (int j = i - 1; j >= 0; j--)
            {
                if (char.IsWhiteSpace(text[j])) continue;
                return text[j] is '.' or '?' or '!' or ':';
            }
            return true;
        }

        public sealed record Andring(string Hort, string Ratt, bool Borttagen);

        /// <summary>
        /// En rad har rättats: de ord som byttes mot andra läggs i din lista (högst tre ord åt gången). Rättar du
        /// tillbaka ett ord som listan ändrat tas den raden bort i stället. Småord, ord som bara fått liten bokstav och
        /// tillägg (Anna till Anna Berg) lärs inte. Första ordet i en mening har stor bokstav för att det står först, så
        /// där lärs ordet med liten bokstav. Svarar med det som ändrats i listan.
        /// </summary>
        public static List<Andring> Lar(string fore, string efter)
        {
            var ut = new List<Andring>();
            var a = Ord(fore);
            var b = Ord(efter);
            foreach (var (fr, ti, forstIMening) in Byten(a, b))
            {
                string hort = string.Join(' ', fr), ratt = string.Join(' ', ti);
                if (hort.Length == 0 || ratt.Length == 0 || hort == ratt) continue;
                if (fr.Count > 3 || ti.Count > 3) continue;
                if (fr.Count == 1 && Smaord.Contains(hort)) continue;
                if (!hort.Any(char.IsLetter)) continue;
                if (string.Equals(hort, ratt, StringComparison.OrdinalIgnoreCase) && !(hort.All(c => !char.IsUpper(c)) && ratt.Any(char.IsUpper))) continue;
                if (ti.Count > fr.Count && Regex.IsMatch(ratt, @"(?<![\p{L}\p{N}])" + Regex.Escape(hort) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase)) continue;
                if (forstIMening && char.IsUpper(hort[0]) && hort.Skip(1).All(c => !char.IsUpper(c))) hort = char.ToLowerInvariant(hort[0]) + hort[1..];
                ut.Add(Satt(hort, ratt));
            }
            return ut;
        }

        /// <summary>Lägger till eller ändrar en rad i din lista, överst som i Dikteras ordlista. Står det rätta som hört
        /// i listan med det hörda som rätt (du rättar tillbaka det listan ändrade) tas den raden bort.</summary>
        public static Andring Satt(string hort, string ratt)
        {
            lock (las)
            {
                Ladda();
                var lista = new List<(string Hort, string Ratt)>(egen);
                int bak = lista.FindIndex(o => string.Equals(o.Hort, ratt, StringComparison.OrdinalIgnoreCase) && string.Equals(o.Ratt, hort, StringComparison.OrdinalIgnoreCase));
                Andring svar;
                if (bak >= 0) { svar = new Andring(lista[bak].Hort, lista[bak].Ratt, true); lista.RemoveAt(bak); }
                else
                {
                    lista.RemoveAll(o => o.Hort == hort);
                    lista.Insert(0, (hort, ratt));
                    svar = new Andring(hort, ratt, false);
                }
                Spara(lista);
                egen = lista;
                regler = Bygg(grund, egen);
                lastTid = File.GetLastWriteTimeUtc(fil);
                Logg.Skriv(svar.Borttagen ? "Ordlistan: en rad borttagen" : $"Ordlistan: en rad till, {lista.Count} i din lista");
                return svar;
            }
        }

        static void Spara(List<(string Hort, string Ratt)> lista)
        {
            if (Path.GetDirectoryName(fil) is { Length: > 0 } mapp) Directory.CreateDirectory(mapp);
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                w.WriteStartObject();
                foreach (var (h, r) in lista) w.WriteString(h, r);
                w.WriteEndObject();
            }
            File.WriteAllBytes(fil + ".tmp", ms.ToArray());
            File.Move(fil + ".tmp", fil, true);
        }

        /// <summary>Din lista finns från första start, tom, så att den går att hitta och fylla på.</summary>
        public static void Skapa()
        {
            lock (las)
            {
                try { if (!File.Exists(fil)) Spara(new()); }
                catch (IOException e) { Logg.Skriv("ordlista.json gick inte att skapa: " + e.Message); }
                catch (UnauthorizedAccessException e) { Logg.Skriv("ordlista.json gick inte att skapa: " + e.Message); }
            }
        }

        public static int Antal { get { Ladda(); lock (las) return egen.Count; } }

        /// <summary>Orden utan skiljetecken runt omkring, och om ordet står först i en mening.</summary>
        static List<(string Ord, bool Forst)> Ord(string t)
        {
            var ut = new List<(string, bool)>();
            bool forst = true;
            foreach (string del in t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                string o = del.Trim('.', ',', '?', '!', ':', ';', '"', '\'', '(', ')', '…', '–', '-');
                if (o.Length > 0) ut.Add((o, forst));
                forst = del.Length > 0 && del[^1] is '.' or '?' or '!' or ':' || (o.Length == 0 && forst);
            }
            return ut;
        }

        /// <summary>De ställen där ord byttes mot andra (längsta gemensamma följden av ord, utan hänsyn till stor
        /// bokstav). Bara byten med ord på båda sidor; ord som bara lagts till eller tagits bort räknas inte.</summary>
        static IEnumerable<(List<string> Fran, List<string> Till, bool Forst)> Byten(List<(string Ord, bool Forst)> a, List<(string Ord, bool Forst)> b)
        {
            int n = a.Count, m = b.Count;
            var l = new int[n + 1][];
            for (int i = 0; i <= n; i++) l[i] = new int[m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                    l[i][j] = string.Equals(a[i].Ord, b[j].Ord, StringComparison.Ordinal) ? l[i + 1][j + 1] + 1 : Math.Max(l[i + 1][j], l[i][j + 1]);
            int x = 0, y = 0;
            var fr = new List<string>(); var ti = new List<string>(); bool forst = false;
            while (x < n || y < m)
            {
                if (x < n && y < m && string.Equals(a[x].Ord, b[y].Ord, StringComparison.Ordinal))
                {
                    if (fr.Count > 0 && ti.Count > 0) yield return (fr, ti, forst);
                    fr = new(); ti = new();
                    x++; y++;
                }
                else if (y < m && (x == n || l[x][y + 1] >= l[x + 1][y])) ti.Add(b[y++].Ord);
                else { if (fr.Count == 0) forst = a[x].Forst; fr.Add(a[x++].Ord); }
            }
            if (fr.Count > 0 && ti.Count > 0) yield return (fr, ti, forst);
        }
    }
}
