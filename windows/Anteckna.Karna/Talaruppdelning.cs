using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Anteckna
{
    /// <summary>En bit av ljudet där en röst talar, i sekunder från start.</summary>
    internal readonly record struct Rostdel(float Start, float Slut, int Rost)
    {
        public float Langd => Slut - Start;
    }

    /// <summary>Det som skiljer rösterna åt i ljudet (sherpa-onnx i appen). Proven använder en egen.</summary>
    internal interface IRostmotor
    {
        /// <summary>Ser till att röstmodellerna finns och stämmer; framsteg får 0–1 medan de hämtas.</summary>
        Task Forbered(Action<double> framsteg, CancellationToken ct);

        /// <summary>Kanalens WAV-fil som mono, och dess samplingstakt.</summary>
        (float[] Ljud, int Hz) LasWav(string fil);

        /// <summary>Ljudet delat i exakt antal röster, i tidsordning.</summary>
        List<Rostdel> Dela(float[] ljud, int antal, Action<double> framsteg);

        /// <summary>Ett röstavtryck per del.</summary>
        List<float[]> Avtryck(float[] ljud, int hz, IReadOnlyList<Rostdel> delar);
    }

    /// <summary>
    /// Skiljer talarna åt när du sagt hur många ni var. Behövs när flera hörs i samma kanal: högtalartelefonen, där alla i
    /// rummet hörs i mikrofonen, eller ett möte där flera hörs i datorns ljud. Kanalen delas i exakt så många röster, och
    /// varje yttrande får den röst som talade mest under det. I mikrofonen är den starkaste rösten du. Inget lämnar
    /// datorn.
    /// </summary>
    internal static class Talaruppdelning
    {
        /// <summary>Under den här kvoten är det två personer: hur lika delarna i de två rösterna är sinsemellan, delat med
        /// hur lika delarna inom den minst enhetliga rösten är (3D-Speakers avtryck, cosinus). Uppmätt på riktiga samtal
        /// i headset och högtalartelefon (december 2026): två personer 0,14, 0,30 och 0,50; en person delad i två 0,85–1,63.</summary>
        public const float TvaRoster = 0.7f;

        /// <summary>Den mindre rösten måste ha minst så stor del av talet. Två personer i de riktiga samtalen: 31–50 %; en
        /// person delad i två: ofta 4–5 %, när delningen bara skilt ut några andetag eller skratt.</summary>
        public const double MinstaAndel = 0.08;

        /// <summary>
        /// Delar samtalet i personer talare och skriver vem som sa vad i samtal.json. Med datorns ljud i samtalet är du
        /// ensam i mikrofonen och de andra delas i datorns ljud; annars delas mikrofonen. Med en person tas uppdelningen
        /// bort. lage får en text och 0–1 medan det pågår.
        /// </summary>
        public static async Task Dela(string id, int personer, IRostmotor motor, Action<string, double> lage, CancellationToken ct)
        {
            var s = Samtal.Oppna(id) ?? throw new InvalidOperationException("samtalet går inte att läsa");
            if (s.Pagar) throw new InvalidOperationException("samtalet pågår");
            personer = Math.Clamp(personer, 1, 8);
            var klocka = Stopwatch.StartNew();
            var nya = new Dictionary<Yttrande, string>();
            var namn = new List<Talare>();
            var delas = Delas(s, personer);
            if (delas.Count > 0)
            {
                await motor.Forbered(p => lage("Hämtar röstmodellen", p), ct).ConfigureAwait(false);
                foreach (var (kanal, antal) in delas)
                {
                    lage("Skiljer rösterna åt", 0);
                    var (ljud, hz) = motor.LasWav(Path.Combine(s.Mapp, kanal + ".wav"));
                    var delar = await Task.Run(() => motor.Dela(ljud, antal, p => lage("Skiljer rösterna åt", p)), ct).ConfigureAwait(false);
                    Tilldela(s, kanal, ljud, hz, delar, nya, namn);
                }
            }
            var f = Samtal.Oppna(id) ?? throw new InvalidOperationException("samtalet går inte att läsa");
            f.Personer = personer;
            Skriv(f, s, nya, namn);
            Logg.Skriv($"Talaruppdelningen: {id}, {personer} personer, {nya.Values.Distinct().Count()} röster på {klocka.Elapsed.TotalSeconds:0.0} s");
        }

        /// <summary>Kanalerna som delas, och i hur många röster: datorns ljud i de andra när det har tal (du är ensam i
        /// mikrofonen), annars mikrofonen i alla. Inget när det bara blir en röst per kanal.</summary>
        public static List<(string Kanal, int Antal)> Delas(Samtal s, int personer)
        {
            var delas = new List<(string Kanal, int Antal)>();
            if (s.Yttranden.Any(y => y.Kanal == "ljud")) { if (personer - 1 >= 2) delas.Add(("ljud", personer - 1)); }
            else if (personer >= 2) delas.Add(("mik", personer));
            return delas;
        }

        /// <summary>Samtalet delas av sig självt: allt hördes i mikrofonen, talarna har inte valts, och det finns minst två
        /// yttranden och 20 sekunders tal.</summary>
        public static bool KanDelaSjalv(Samtal s) =>
            !s.Pagar && s.Personer == 0 && !s.Yttranden.Any(y => y.Kanal == "ljud" || y.Talare != null)
            && s.Yttranden.Count >= 2 && s.Yttranden.Sum(y => y.Slut - y.Start) >= 20;

        /// <summary>
        /// Efter ett samtal där allt hördes i mikrofonen (headset eller telefon där båda rösterna kommer i samma ljud) delas
        /// det av sig självt: mikrofonen delas i två röster, och är de olika nog blir det två talare. Är det bara du blir
        /// det en. Gör inget om talarna redan valts (också om du hinner välja under tiden) eller om datorns ljud har tal
        /// (då skiljer kanalerna redan på er). Svarar med hur många det blev, eller 0 när inget gjordes.
        /// </summary>
        public static async Task<int> DelaSjalv(string id, IRostmotor motor, Action<string, double> lage, CancellationToken ct)
        {
            var s = Samtal.Oppna(id);
            if (s == null || !KanDelaSjalv(s)) return 0;
            var klocka = Stopwatch.StartNew();
            await motor.Forbered(p => lage("Hämtar röstmodellen", p), ct).ConfigureAwait(false);
            lage("Skiljer rösterna åt", 0);
            var (ljud, hz) = motor.LasWav(Path.Combine(s.Mapp, "mik.wav"));
            var delar = await Task.Run(() => motor.Dela(ljud, 2, p => lage("Skiljer rösterna åt", p * 0.97)), ct).ConfigureAwait(false);
            float? lik = await Task.Run(() => Kvot(motor, ljud, hz, delar), ct).ConfigureAwait(false);
            bool tva = lik is { } l && l < TvaRoster;
            var nya = new Dictionary<Yttrande, string>();
            var namn = new List<Talare>();
            if (tva) Tilldela(s, "mik", ljud, hz, delar, nya, namn);
            var f = Samtal.Oppna(id) ?? throw new InvalidOperationException("samtalet går inte att läsa");
            if (f.Personer > 0) return 0;
            f.Personer = tva ? 2 : 1;
            Skriv(f, s, nya, namn);
            string kvot = lik is { } v ? v.ToString("0.00", CultureInfo.InvariantCulture) : "-";
            Logg.Skriv($"Talaruppdelningen av sig själv: {id}, kvot {kvot}, {f.Personer} personer, {nya.Values.Distinct().Count()} röster på {klocka.Elapsed.TotalSeconds:0.0} s");
            return f.Personer;
        }

        /// <summary>Talarna skrivs i en färsk läsning av filen, så att inget annat som ändrats under tiden (namnet) skrivs
        /// över: varje yttrande får sin röst (eller ingen), och de nya talarna läggs till.</summary>
        static void Skriv(Samtal farsk, Samtal fore, Dictionary<Yttrande, string> nya, List<Talare> namn)
        {
            foreach (var y in farsk.Yttranden)
            {
                var gammal = fore.Yttranden.FirstOrDefault(o => o.Kanal == y.Kanal && Math.Abs(o.Start - y.Start) < 0.01);
                y.Talare = gammal != null && nya.TryGetValue(gammal, out var t) ? t : null;
            }
            foreach (var t in namn)
                if (!farsk.TalareLista.Any(o => o.Id == t.Id)) farsk.TalareLista.Add(t);
            farsk.Spara();
        }

        static float? Kvot(IRostmotor motor, float[] ljud, int hz, List<Rostdel> delar)
        {
            if (Avtrycksdelar(delar) is not { } valda) return null;
            return Kvot(motor.Avtryck(ljud, hz, valda[0]).Select(Norm).ToList(), motor.Avtryck(ljud, hz, valda[1]).Select(Norm).ToList());
        }

        /// <summary>Delarna att ta avtryck av, för de två rösterna: de längsta, högst 12 per röst, minst 1,5 s. null när en
        /// av rösterna knappt hörs (under 5 s, under 8 % av talet eller färre än två delar): då är det en person.</summary>
        public static List<List<Rostdel>>? Avtrycksdelar(List<Rostdel> delar)
        {
            var roster = delar.GroupBy(d => d.Rost).ToList();
            double alla = delar.Sum(d => (double)d.Langd);
            if (roster.Count < 2 || roster.Any(g => g.Sum(d => d.Langd) < 5 || g.Sum(d => (double)d.Langd) < MinstaAndel * alla)) return null;
            var valda = roster.Take(2).Select(g => g.Where(d => d.Langd >= 1.5f).OrderByDescending(d => d.Langd).Take(12).ToList()).ToList();
            return valda.All(v => v.Count >= 2) ? valda : null;
        }

        /// <summary>Hur lika de två rösterna är: medelvärdet av cosinus mellan rösternas avtryck delat med medelvärdet inom
        /// den röst vars avtryck är minst lika varandra. Är det en person delad i två är avtrycken lika oavsett röst (kvot
        /// runt 1 eller mer). Avtrycken ska vara normerade.</summary>
        public static float? Kvot(List<float[]> a, List<float[]> b)
        {
            if (a.Count < 2 || b.Count < 2) return null;
            double mellan = a.SelectMany(x => b.Select(y => (double)Dot(x, y))).Average();
            float minst = Math.Min(Inom(a), Inom(b));
            return minst > 0 ? (float)(mellan / minst) : null;
        }

        static float Dot(float[] x, float[] y)
        {
            float s = 0;
            for (int k = 0; k < Math.Min(x.Length, y.Length); k++) s += x[k] * y[k];
            return s;
        }

        static float Inom(List<float[]> l)
        {
            double s = 0;
            int n = 0;
            for (int i = 0; i < l.Count; i++)
                for (int j = i + 1; j < l.Count; j++) { s += Dot(l[i], l[j]); n++; }
            return (float)(s / n);
        }

        public static float[] Norm(float[] v)
        {
            double n = Math.Sqrt(v.Sum(x => (double)x * x));
            return n > 0 ? v.Select(x => (float)(x / n)).ToArray() : v;
        }

        /// <summary>Varje yttrande i kanalen får rösten som talade mest under det, eller den närmaste när ingen röst hörs
        /// under det (en kort mening i en paus). I mikrofonen är den starkaste rösten du (mik); i datorns ljud är den som
        /// hörs först ljud. De andra heter Andra, Andra 2 … i den ordning de först hörs.</summary>
        public static void Tilldela(Samtal s, string kanal, float[] ljud, int hz, List<Rostdel> delar, Dictionary<Yttrande, string> nya, List<Talare> namn)
        {
            if (delar.Count == 0) return;
            var styrka = new Dictionary<int, (double Summa, long N)>();
            foreach (var (a, b, r) in delar)
            {
                int i0 = Math.Clamp((int)(a * hz), 0, ljud.Length), i1 = Math.Clamp((int)(b * hz), 0, ljud.Length);
                double sum = 0;
                for (int i = i0; i < i1; i++) sum += ljud[i] * ljud[i];
                var e = styrka.GetValueOrDefault(r);
                styrka[r] = (e.Summa + sum, e.N + (i1 - i0));
            }
            var ordning = delar.Select(d => d.Rost).Distinct().ToList();
            var idFor = new Dictionary<int, string>();
            int forsta = 0;
            if (kanal == "mik")
            {
                int du = styrka.OrderByDescending(kv => kv.Value.Summa / Math.Max(1, kv.Value.N)).First().Key;
                idFor[du] = "mik";
                ordning.Remove(du);
            }
            else { idFor[ordning[0]] = "ljud"; ordning.RemoveAt(0); forsta = 1; }
            int nr = forsta + 1;
            foreach (int r in ordning)
            {
                string id = "andra" + nr.ToString(CultureInfo.InvariantCulture);
                idFor[r] = id;
                namn.Add(new Talare { Id = id, Namn = nr == 1 ? "Andra" : "Andra " + nr.ToString(CultureInfo.InvariantCulture) });
                nr++;
            }
            foreach (var y in s.Yttranden.Where(y => y.Kanal == kanal))
            {
                var tid = new Dictionary<int, double>();
                foreach (var (a, b, r) in delar)
                {
                    double over = Math.Min(b, y.Slut) - Math.Max(a, y.Start);
                    if (over > 0) tid[r] = tid.GetValueOrDefault(r) + over;
                }
                if (tid.Count == 0)
                {
                    var n = delar.OrderBy(d => Math.Min(Math.Abs(d.Start - y.Start), Math.Abs(d.Slut - y.Slut))).First();
                    tid[n.Rost] = 1;
                }
                nya[y] = idFor.GetValueOrDefault(tid.OrderByDescending(kv => kv.Value).First().Key, kanal);
            }
        }
    }

    /// <summary>En röstmodell: var den ligger, var den hämtas och dess SHA-256 och storlek.</summary>
    internal sealed record Rostmodell(string Fil, Uri Url, string Sha256, long Storlek);

    /// <summary>
    /// Röstmodellerna (sherpa-onnx: pyannote segmentation 3.0, MIT, och 3D-Speaker ERes2Net, Apache 2.0), cirka 46 MB.
    /// De hämtas första gången till %LOCALAPPDATA%\Anteckna\modeller och kontrolleras mot sin SHA-256 innan de används;
    /// stämmer en inte tas den bort.
    /// </summary>
    internal static class Rostmodeller
    {
        static readonly string Mapp = Environment.GetEnvironmentVariable("ANTECKNA_TALARMODELLER") is { Length: > 0 } m ? m :
            Path.Combine(Data.Mapp, "modeller");

        public static readonly Rostmodell Segmentering = new(Path.Combine(Mapp, "pyannote-segmentation-3-0.onnx"),
            new Uri("https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0/resolve/main/model.onnx"),
            "220ad67ca923bef2fa91f2390c786097bf305bceb5e261d4af67b38e938e1079", 5992913);

        public static readonly Rostmodell Roster = new(Path.Combine(Mapp, "3dspeaker-eres2net-base-16k.onnx"),
            new Uri("https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/3dspeaker_speech_eres2net_base_sv_zh-cn_3dspeaker_16k.onnx"),
            "f1ee61be04000b50392a63442e5dd9feaea7e81dddd494d3647cf1c3d88a1498", 39593762);

        /// <summary>Hämtar de modeller som saknas eller inte stämmer, med en ny anslutning.</summary>
        public static async Task SakerStall(Action<double> framsteg, CancellationToken ct)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            await SakerStall(http, [Segmentering, Roster], framsteg, ct).ConfigureAwait(false);
        }

        /// <summary>Hämtar det som saknas eller inte stämmer. framsteg får 0–1 över alla filerna. En hämtad fil som inte
        /// stämmer med sin SHA-256 tas bort och ger ett InvalidDataException.</summary>
        public static async Task SakerStall(HttpClient http, IReadOnlyList<Rostmodell> modeller, Action<double> framsteg, CancellationToken ct)
        {
            if (modeller.All(m => File.Exists(m.Fil) && Stammer(m.Fil, m.Sha256))) return;
            long total = modeller.Sum(m => m.Storlek), klart = 0;
            foreach (var m in modeller)
            {
                if (Path.GetDirectoryName(m.Fil) is { Length: > 0 } mapp) Directory.CreateDirectory(mapp);
                if (File.Exists(m.Fil) && Stammer(m.Fil, m.Sha256)) { klart += m.Storlek; framsteg((double)klart / total); continue; }
                string tmp = m.Fil + ".hamtas";
                using (var fraga = new HttpRequestMessage(HttpMethod.Get, m.Url))
                {
                    fraga.Headers.UserAgent.ParseAdd("Anteckna/" + Data.Version);
                    using var svar = await http.SendAsync(fraga, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                    svar.EnsureSuccessStatusCode();
                    var ut = File.Create(tmp);
                    await using (ut.ConfigureAwait(false))
                    {
                        var inn = await svar.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                        await using (inn.ConfigureAwait(false))
                        {
                            var buf = new byte[1 << 16];
                            int n;
                            long har = 0;
                            while ((n = await inn.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                            {
                                await ut.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                                har += n;
                                framsteg(Math.Min(1, (double)(klart + har) / total));
                            }
                        }
                    }
                }
                if (!Stammer(tmp, m.Sha256))
                {
                    File.Delete(tmp);
                    throw new InvalidDataException("röstmodellens kontrollsumma stämmer inte");
                }
                File.Move(tmp, m.Fil, true);
                klart += m.Storlek;
                Logg.Skriv($"Talaruppdelningen: hämtade {Path.GetFileName(m.Fil)}, sha256 stämmer");
            }
        }

        public static bool Stammer(string fil, string sha)
        {
            using var s = File.OpenRead(fil);
            return Convert.ToHexString(SHA256.HashData(s)).Equals(sha, StringComparison.OrdinalIgnoreCase);
        }
    }
}
