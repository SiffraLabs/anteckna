using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using SherpaOnnx;

namespace Anteckna
{
    /// <summary>
    /// Rösterna skiljs åt med sherpa-onnx i processorn (pyannote segmentation 3.0 och 3D-Speaker ERes2Net, Rostmodeller).
    /// Det som avgör vem som sa vad ligger i Talaruppdelning; här läses ljudet och körs modellerna.
    /// </summary>
    internal sealed class Sherpamotor : IRostmotor
    {
        public static readonly Sherpamotor Den = new();

        static readonly object las = new();
        static bool laddad;

        static int Tradar => Math.Max(1, Environment.ProcessorCount / 2);

        public Task Forbered(Action<double> framsteg, CancellationToken ct) => Rostmodeller.SakerStall(framsteg, ct);

        public (float[] Ljud, int Hz) LasWav(string fil)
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

        public List<Rostdel> Dela(float[] ljud, int antal, Action<double> framsteg)
        {
            LaddaOnnx();
            var c = new OfflineSpeakerDiarizationConfig();
            c.Segmentation.Pyannote.Model = Rostmodeller.Segmentering.Fil;
            c.Segmentation.NumThreads = Tradar;
            c.Embedding.Model = Rostmodeller.Roster.Fil;
            c.Embedding.NumThreads = Tradar;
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
            return delar.Select(d => new Rostdel(d.Start, d.End, d.Speaker)).OrderBy(d => d.Start).ToList();
        }

        public List<float[]> Avtryck(float[] ljud, int hz, IReadOnlyList<Rostdel> delar)
        {
            LaddaOnnx();
            var c = new SpeakerEmbeddingExtractorConfig { Model = Rostmodeller.Roster.Fil, NumThreads = Tradar };
            using var ex = new SpeakerEmbeddingExtractor(c);
            var ut = new List<float[]>();
            foreach (var d in delar)
            {
                int i0 = Math.Clamp((int)(d.Start * hz), 0, ljud.Length), i1 = Math.Clamp((int)(d.Slut * hz), 0, ljud.Length);
                using var st = ex.CreateStream();
                st.AcceptWaveform(hz, ljud[i0..i1]);
                st.InputFinished();
                ut.Add(ex.Compute(st));
            }
            return ut;
        }

        /// <summary>
        /// Windows 11 har en egen, äldre onnxruntime.dll i System32. Laddas den i stället för den som följer med
        /// Anteckna stannar programmet (talaruppdelningen kräver en nyare). Den som följer med laddas därför först, med
        /// hela sökvägen, så att sherpa-onnx får den.
        /// </summary>
        static void LaddaOnnx()
        {
            lock (las)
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
        }
    }
}
