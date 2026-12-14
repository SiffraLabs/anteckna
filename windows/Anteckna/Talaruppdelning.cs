using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using SherpaOnnx;

namespace Anteckna
{
    /// <summary>
    /// Skiljer talarna åt när du sagt hur många ni var. Behövs när flera hörs i samma kanal: högtalartelefonen, där alla i
    /// rummet hörs i mikrofonen, eller ett möte där flera hörs i datorns ljud. Kanalen delas i exakt så många röster med
    /// sherpa-onnx i processorn (pyannote segmentation 3.0, MIT, och 3D-Speaker ERes2Net, Apache 2.0), och varje yttrande
    /// får den röst som talade mest under det. I mikrofonen är den starkaste rösten du. Inget lämnar datorn.
    ///
    /// Modellerna (cirka 46 MB) hämtas första gången till %LOCALAPPDATA%\Anteckna\modeller och kontrolleras mot sin
    /// SHA-256 innan de används; stämmer en inte tas den bort.
    /// </summary>
    internal static class Talaruppdelning
    {
        static readonly string Mapp = Environment.GetEnvironmentVariable("ANTECKNA_TALARMODELLER") is { Length: > 0 } m ? m :
            Path.Combine(Data.Mapp, "modeller");

        sealed record Modell(string Fil, string Url, string Sha256, long Storlek);

        static readonly Modell Segmentering = new(Path.Combine(Mapp, "pyannote-segmentation-3-0.onnx"),
            "https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0/resolve/main/model.onnx",
            "220ad67ca923bef2fa91f2390c786097bf305bceb5e261d4af67b38e938e1079", 5992913);
        static readonly Modell Roster = new(Path.Combine(Mapp, "3dspeaker-eres2net-base-16k.onnx"),
            "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/3dspeaker_speech_eres2net_base_sv_zh-cn_3dspeaker_16k.onnx",
            "f1ee61be04000b50392a63442e5dd9feaea7e81dddd494d3647cf1c3d88a1498", 39593762);

        public static bool ModellernaFinns => File.Exists(Segmentering.Fil) && File.Exists(Roster.Fil);

        /// <summary>Hämtar det som saknas. framsteg får 0–1 över båda filerna.</summary>
        static async Task Hamta(Action<double> framsteg, CancellationToken ct)
        {
            Directory.CreateDirectory(Mapp);
            long total = Segmentering.Storlek + Roster.Storlek, klart = 0;
            foreach (var m in new[] { Segmentering, Roster })
            {
                if (File.Exists(m.Fil) && Stammer(m.Fil, m.Sha256)) { klart += m.Storlek; framsteg((double)klart / total); continue; }
                string tmp = m.Fil + ".hamtas";
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("Anteckna/" + Uppdatering.Version);
                    using var svar = await http.GetAsync(m.Url, HttpCompletionOption.ResponseHeadersRead, ct);
                    svar.EnsureSuccessStatusCode();
                    using var ut = File.Create(tmp);
                    using var inn = await svar.Content.ReadAsStreamAsync(ct);
                    var buf = new byte[1 << 16];
                    int n;
                    long har = 0;
                    while ((n = await inn.ReadAsync(buf, ct)) > 0)
                    {
                        await ut.WriteAsync(buf.AsMemory(0, n), ct);
                        har += n;
                        framsteg(Math.Min(1, (double)(klart + har) / total));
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

        static bool Stammer(string fil, string sha)
        {
            using var s = File.OpenRead(fil);
            return Convert.ToHexString(SHA256.HashData(s)).Equals(sha, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Delar samtalet i personer talare och skriver vem som sa vad i samtal.json. Med datorns ljud i samtalet är du
        /// ensam i mikrofonen och de andra delas i datorns ljud; annars delas mikrofonen. Med en person tas uppdelningen
        /// bort. lage får en text och 0–1 medan det pågår.
        /// </summary>
        public static async Task Dela(string id, int personer, Action<string, double> lage, CancellationToken ct)
        {
            var s = Samtal.Oppna(id) ?? throw new InvalidOperationException("samtalet går inte att läsa");
            if (s.Pagar) throw new InvalidOperationException("samtalet pågår");
            personer = Math.Clamp(personer, 1, 8);
            bool ljudHarTal = s.Yttranden.Any(y => y.Kanal == "ljud");
            var delas = new List<(string Kanal, int Antal)>();
            if (ljudHarTal) { if (personer - 1 >= 2) delas.Add(("ljud", personer - 1)); }
            else if (personer >= 2) delas.Add(("mik", personer));

            var klocka = System.Diagnostics.Stopwatch.StartNew();
            var nya = new Dictionary<Yttrande, string>();
            var namn = new List<Talare>();
            if (delas.Count > 0)
            {
                if (!ModellernaFinns || !Stammer(Segmentering.Fil, Segmentering.Sha256) || !Stammer(Roster.Fil, Roster.Sha256))
                    await Hamta(p => lage("Hämtar röstmodellen", p), ct);
                foreach (var (kanal, antal) in delas)
                {
                    lage("Skiljer rösterna åt", 0);
                    var (ljud, hz) = LasWav(Path.Combine(s.Mapp, kanal + ".wav"));
                    var delar = await Task.Run(() => Kor(ljud, antal, p => lage("Skiljer rösterna åt", p)), ct);
                    Tilldela(s, kanal, antal, ljud, hz, delar, nya, namn);
                }
            }

            // Skrivs i en färsk läsning av filen, så att inget annat som ändrats under tiden (namnet) skrivs över
            var f = Samtal.Oppna(id) ?? throw new InvalidOperationException("samtalet går inte att läsa");
            f.Personer = personer;
            foreach (var y in f.Yttranden)
            {
                var gammal = s.Yttranden.FirstOrDefault(o => o.Kanal == y.Kanal && Math.Abs(o.Start - y.Start) < 0.01);
                y.Talare = gammal != null && nya.TryGetValue(gammal, out var t) ? t : null;
            }
            foreach (var t in namn)
                if (!f.TalareLista.Any(o => o.Id == t.Id)) f.TalareLista.Add(t);
            f.Spara();
            Logg.Skriv($"Talaruppdelningen: {id}, {personer} personer, {nya.Values.Distinct().Count()} röster på {klocka.Elapsed.TotalSeconds:0.0} s");
        }

        /// <summary>Under den här kvoten är det två personer: hur lika delarna i de två rösterna är sinsemellan, delat med
        /// hur lika delarna inom den minst enhetliga rösten är (3D-Speakers avtryck, cosinus). Uppmätt på riktiga samtal
        /// i headset och högtalartelefon (december 2026): två personer 0,14, 0,30 och 0,50; en person delad i två 0,85–1,63.</summary>
        const float TvaRoster = 0.7f;

        /// <summary>Den mindre rösten måste ha minst så stor del av talet. Två personer i de riktiga samtalen: 31–50 %; en
        /// person delad i två: ofta 4–5 %, när delningen bara skilt ut några andetag eller skratt.</summary>
        const double MinstaAndel = 0.08;

        /// <summary>
        /// Efter ett samtal där allt hördes i mikrofonen (headset eller telefon där båda rösterna kommer i samma ljud) delas
        /// det av sig självt: mikrofonen delas i två röster, och är de olika nog blir det två talare. Är det bara du blir
        /// det en. Gör inget om talarna redan valts eller om datorns ljud har tal (då skiljer kanalerna redan på er).
        /// Svarar med hur många det blev, eller 0 när inget gjordes.
        /// </summary>
        public static async Task<int> DelaSjalv(string id, Action<string, double> lage, CancellationToken ct)
        {
            var s = Samtal.Oppna(id);
            if (s == null || s.Pagar || s.Personer > 0 || s.Yttranden.Any(y => y.Kanal == "ljud" || y.Talare != null)) return 0;
            if (s.Yttranden.Count < 2 || s.Yttranden.Sum(y => y.Slut - y.Start) < 20) return 0;
            var klocka = System.Diagnostics.Stopwatch.StartNew();
            if (!ModellernaFinns || !Stammer(Segmentering.Fil, Segmentering.Sha256) || !Stammer(Roster.Fil, Roster.Sha256))
                await Hamta(p => lage("Hämtar röstmodellen", p), ct);
            lage("Skiljer rösterna åt", 0);
            var (ljud, hz) = LasWav(Path.Combine(s.Mapp, "mik.wav"));
            var delar = await Task.Run(() => Kor(ljud, 2, p => lage("Skiljer rösterna åt", p * 0.97)), ct);
            float? lik = await Task.Run(() => Kvot(ljud, hz, delar), ct);
            bool tva = lik is { } l && l < TvaRoster;
            var nya = new Dictionary<Yttrande, string>();
            var namn = new List<Talare>();
            if (tva) Tilldela(s, "mik", 2, ljud, hz, delar, nya, namn);
            var f = Samtal.Oppna(id) ?? throw new InvalidOperationException("samtalet går inte att läsa");
            if (f.Personer > 0) return 0;   // du hann välja själv under tiden
            f.Personer = tva ? 2 : 1;
            foreach (var y in f.Yttranden)
            {
                var gammal = s.Yttranden.FirstOrDefault(o => o.Kanal == y.Kanal && Math.Abs(o.Start - y.Start) < 0.01);
                y.Talare = gammal != null && nya.TryGetValue(gammal, out var t) ? t : null;
            }
            foreach (var t in namn)
                if (!f.TalareLista.Any(o => o.Id == t.Id)) f.TalareLista.Add(t);
            f.Spara();
            Logg.Skriv($"Talaruppdelningen av sig själv: {id}, kvot {(lik is { } v ? v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "-")}, " +
                $"{f.Personer} personer, {nya.Values.Distinct().Count()} röster på {klocka.Elapsed.TotalSeconds:0.0} s");
            return f.Personer;
        }

        /// <summary>Hur lika de två rösterna är: ett avtryck per del (de längsta, högst 12 per röst, minst 1,5 s), och
        /// medelvärdet av cosinus mellan rösternas delar delat med medelvärdet inom den röst vars delar är minst lika
        /// varandra. Är det en person delad i två är delarna lika oavsett röst (kvot runt 1 eller mer). null när en av
        /// rösterna knappt hörs (under 5 s, under 8 % av talet eller färre än två delar): då är det en person.</summary>
        static float? Kvot(float[] ljud, int hz, List<(float Start, float Slut, int Rost)> delar)
        {
            var roster = delar.GroupBy(d => d.Rost).ToList();
            double alla = delar.Sum(d => (double)(d.Slut - d.Start));
            if (roster.Count < 2 || roster.Any(g => g.Sum(d => d.Slut - d.Start) < 5 || g.Sum(d => (double)(d.Slut - d.Start)) < MinstaAndel * alla)) return null;
            LaddaOnnx();
            var c = new SpeakerEmbeddingExtractorConfig { Model = Roster.Fil, NumThreads = Math.Max(1, Environment.ProcessorCount / 2) };
            using var ex = new SpeakerEmbeddingExtractor(c);
            var avtryck = new List<List<float[]>>();
            foreach (var g in roster.Take(2))
            {
                var lista = new List<float[]>();
                foreach (var (a, b, _) in g.Where(d => d.Slut - d.Start >= 1.5f).OrderByDescending(d => d.Slut - d.Start).Take(12))
                {
                    int i0 = Math.Clamp((int)(a * hz), 0, ljud.Length), i1 = Math.Clamp((int)(b * hz), 0, ljud.Length);
                    using var st = ex.CreateStream();
                    st.AcceptWaveform(hz, ljud[i0..i1]);
                    st.InputFinished();
                    lista.Add(Norm(ex.Compute(st)));
                }
                if (lista.Count < 2) return null;
                avtryck.Add(lista);
            }
            static float Dot(float[] x, float[] y) { float s = 0; for (int k = 0; k < x.Length; k++) s += x[k] * y[k]; return s; }
            static float Inom(List<float[]> l)
            {
                double s = 0; int n = 0;
                for (int i = 0; i < l.Count; i++) for (int j = i + 1; j < l.Count; j++) { s += Dot(l[i], l[j]); n++; }
                return (float)(s / n);
            }
            double mellan = avtryck[0].SelectMany(x => avtryck[1].Select(y => (double)Dot(x, y))).Average();
            float minst = Math.Min(Inom(avtryck[0]), Inom(avtryck[1]));
            return minst > 0 ? (float)(mellan / minst) : null;
        }

        static float[] Norm(float[] v)
        {
            double n = Math.Sqrt(v.Sum(x => (double)x * x));
            return n > 0 ? v.Select(x => (float)(x / n)).ToArray() : v;
        }

        static (float[] Ljud, int Hz) LasWav(string fil)
        {
            using var r = new WaveFileReader(fil);
            var p = r.ToSampleProvider();
            if (p.WaveFormat.Channels > 1) p = new NAudio.Wave.SampleProviders.StereoToMonoSampleProvider(p);
            var ut = new List<float>((int)Math.Min(int.MaxValue, r.SampleCount));
            var buf = new float[16000];
            int n;
            while ((n = p.Read(buf, 0, buf.Length)) > 0) ut.AddRange(buf.AsSpan(0, n).ToArray());
            return (ut.ToArray(), p.WaveFormat.SampleRate);
        }

        static bool laddad;

        /// <summary>
        /// Windows 11 har en egen, äldre onnxruntime.dll i System32. Laddas den i stället för den som följer med
        /// Anteckna stannar programmet (talaruppdelningen kräver en nyare). Den som följer med laddas därför först, med
        /// hela sökvägen, så att sherpa-onnx får den.
        /// </summary>
        static void LaddaOnnx()
        {
            if (laddad) return;
            var mappar = ((AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Append(AppContext.BaseDirectory);
            foreach (string m in mappar)
            {
                string f = Path.Combine(m, "onnxruntime.dll");
                if (!File.Exists(f)) continue;
                System.Runtime.InteropServices.NativeLibrary.Load(f);
                laddad = true;
                return;
            }
            throw new InvalidOperationException("onnxruntime.dll saknas bredvid Anteckna");
        }

        static List<(float Start, float Slut, int Rost)> Kor(float[] ljud, int antal, Action<double> framsteg)
        {
            LaddaOnnx();
            var c = new OfflineSpeakerDiarizationConfig();
            c.Segmentation.Pyannote.Model = Segmentering.Fil;
            c.Segmentation.NumThreads = Math.Max(1, Environment.ProcessorCount / 2);
            c.Embedding.Model = Roster.Fil;
            c.Embedding.NumThreads = Math.Max(1, Environment.ProcessorCount / 2);
            c.Clustering.NumClusters = antal;
            c.MinDurationOn = 0.3f;
            c.MinDurationOff = 0.5f;
            using var sd = new OfflineSpeakerDiarization(c);
            if (ljud.Length < 16000) return new();
            var delar = sd.ProcessWithCallback(ljud, (klara, alla, _) =>
            {
                if (alla > 0) framsteg((double)klara / alla);
                return 0;
            }, IntPtr.Zero);
            return delar.Select(d => (d.Start, d.End, d.Speaker)).OrderBy(d => d.Start).ToList();
        }

        /// <summary>Varje yttrande i kanalen får rösten som talade mest under det. I mikrofonen är den starkaste rösten du
        /// (mik); de andra heter Andra, Andra 2 … i den ordning de först hörs.</summary>
        static void Tilldela(Samtal s, string kanal, int antal, float[] ljud, int hz,
            List<(float Start, float Slut, int Rost)> delar, Dictionary<Yttrande, string> nya, List<Talare> namn)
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
            var ordning = delar.Select(d => d.Rost).Distinct().ToList();   // i den ordning de först hörs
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
                string id = "andra" + nr;
                idFor[r] = id;
                namn.Add(new Talare { Id = id, Namn = nr == 1 ? "Andra" : "Andra " + nr });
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
                    // Ingen röst under yttrandet (en kort mening i en paus): den närmaste
                    var n = delar.OrderBy(d => Math.Min(Math.Abs(d.Start - y.Start), Math.Abs(d.Slut - y.Slut))).First();
                    tid[n.Rost] = 1;
                }
                nya[y] = idFor.GetValueOrDefault(tid.OrderByDescending(kv => kv.Value).First().Key, kanal);
            }
        }
    }
}
