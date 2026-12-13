using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace Anteckna
{
    /// <summary>
    /// En ljudkälla under samtalet: mikrofonen eller datorns ljud (det Teams och Meet spelar upp, via WASAPI loopback).
    /// Ljudet görs om till 16 kHz mono, sparas som WAV i samtalets mapp och delas i yttranden med en enkel
    /// energigräns som följer bruset. Varje yttrande strömmas till talmotorn medan det pågår.
    /// Källan kan också vara en WAV-fil som spelas i realtid (provläget, --prov), så att kedjan går att prova utan ljud i rummet.
    /// </summary>
    internal sealed class Kanal : IDisposable
    {
        const int Hz = 16000;
        const int Ram = 320;                 // 20 ms
        const int ForRamar = 15;             // 300 ms före talet skickas med
        const int SlutRamar = 40;            // 800 ms tystnad avslutar ett yttrande
        const int LangstRamar = 30 * 50;     // 30 s, sedan delas det vid nästa paus
        const int HardRamar = 45 * 50;

        public readonly string Namn;
        readonly Stopwatch klocka;
        readonly Motorn.Klient klient;
        readonly WaveFileWriter wav;
        readonly IWaveIn? kalla;
        readonly WdlResampler? rs;
        readonly int inHz, inKanaler;
        readonly bool flyt;
        readonly int inBytes;
        readonly object las = new();
        readonly System.Threading.Timer? fyll;
        readonly System.Threading.Thread? provtrad;
        volatile bool slut;

        long skrivna;                        // sampel i 16 kHz sedan start
        long ramNr;                          // 20 ms-ramar sedan start
        double senastData;
        readonly short[] ram = new short[Ram];
        int iRam;
        readonly short[][] forRoll = new short[ForRamar][];
        int forPos, forAntal;
        float brus = -55f;
        bool iTal;
        int over, under, talRamar;
        Yttrande? nu;

        public float Niva { get; private set; }      // 0..1, för staplarna
        public bool HarTal { get; private set; }
        public string? Fel { get; private set; }
        public string Enhet { get; private set; } = "";

        public Kanal(string namn, string mapp, Stopwatch klocka, Motorn.Klient klient, string? provfil = null, string mikId = "")
        {
            Namn = namn; this.klocka = klocka; this.klient = klient;
            for (int i = 0; i < ForRamar; i++) forRoll[i] = new short[Ram];
            wav = new WaveFileWriter(Path.Combine(mapp, namn + ".wav"), new WaveFormat(Hz, 16, 1));
            if (provfil != null)
            {
                provtrad = new System.Threading.Thread(() => SpelaFil(provfil)) { IsBackground = true, Name = "prov-" + namn };
                provtrad.Start();
                Enhet = Path.GetFileName(provfil);
                return;
            }
            try
            {
                var en = new MMDeviceEnumerator();
                if (namn == "ljud")
                {
                    var d = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    Enhet = d.FriendlyName;
                    kalla = new WasapiLoopbackCapture(d);
                }
                else
                {
                    var d = Mikrofoner.Valj(en, mikId);
                    Enhet = d.FriendlyName;
                    kalla = new WasapiCapture(d, true, 50);
                }
                var f = kalla.WaveFormat;
                inHz = f.SampleRate; inKanaler = f.Channels;
                flyt = f.Encoding == WaveFormatEncoding.IeeeFloat ||
                       (f is WaveFormatExtensible x && x.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));
                inBytes = f.BitsPerSample / 8;
                rs = new WdlResampler();
                rs.SetMode(true, 2, false);
                rs.SetFilterParms();
                rs.SetFeedMode(true);
                rs.SetRates(inHz, Hz);
                kalla.DataAvailable += (_, e) => Data(e.Buffer, e.BytesRecorded);
                kalla.RecordingStopped += (_, e) => { if (e.Exception != null) { Fel = e.Exception.Message; Logg.Skriv($"{namn}: {Fel}"); } };
                kalla.StartRecording();
                Logg.Skriv($"{namn}: {Enhet}, {inHz} Hz, {inKanaler} kanaler, {f.BitsPerSample} bit{(flyt ? " flyt" : "")}");
                // Datorns ljud ger inga paket när inget spelas: fyll med tystnad så att tiderna stämmer.
                fyll = new System.Threading.Timer(_ => FyllTyst(), null, 200, 100);
            }
            catch (Exception e)
            {
                Fel = e.Message;
                Logg.Skriv($"{namn} gick inte att öppna: {e.Message}");
            }
        }

        void SpelaFil(string fil)
        {
            using var r = new WaveFileReader(fil);
            var sp = r.ToSampleProvider();
            var mono = r.WaveFormat.Channels == 2 ? new NAudio.Wave.SampleProviders.StereoToMonoSampleProvider(sp) : sp;
            var s16 = new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(mono, Hz);
            var buf = new float[Hz / 10];
            long gjort = 0;
            while (!slut)
            {
                int n = s16.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                var pcm = new short[n];
                for (int i = 0; i < n; i++) pcm[i] = Klipp(buf[i]);
                lock (las) Skriv(pcm, n);
                gjort += n;
                double vanta = gjort / (double)Hz - klocka.Elapsed.TotalSeconds;
                if (vanta > 0) System.Threading.Thread.Sleep((int)(vanta * 1000));
            }
            Logg.Skriv($"{Namn}: provfilen slut efter {gjort / (double)Hz:0.0} s");
        }

        static short Klipp(float v) => (short)Math.Clamp((int)(v * 32767f), short.MinValue, short.MaxValue);

        void Data(byte[] b, int n)
        {
            if (slut || n == 0) return;
            int ramar = n / (inBytes * inKanaler);
            var mono = new float[ramar];
            for (int i = 0; i < ramar; i++)
            {
                float sum = 0;
                for (int k = 0; k < inKanaler; k++)
                {
                    int o = (i * inKanaler + k) * inBytes;
                    sum += flyt ? BitConverter.ToSingle(b, o)
                         : inBytes == 2 ? BitConverter.ToInt16(b, o) / 32768f
                         : inBytes == 3 ? ((b[o] << 8 | b[o + 1] << 16 | b[o + 2] << 24) >> 8) / 8388608f
                         : BitConverter.ToInt32(b, o) / 2147483648f;
                }
                mono[i] = sum / inKanaler;
            }
            lock (las)
            {
                int behov = rs!.ResamplePrepare(ramar, 1, out float[] inb, out int inOff);
                Array.Copy(mono, 0, inb, inOff, Math.Min(ramar, behov));
                var ut = new float[ramar * Hz / inHz + 32];
                int fick = rs.ResampleOut(ut, 0, ramar, ut.Length, 1);
                var pcm = new short[fick];
                for (int i = 0; i < fick; i++) pcm[i] = Klipp(ut[i]);
                Skriv(pcm, fick);
                senastData = klocka.Elapsed.TotalSeconds;
            }
        }

        void FyllTyst()
        {
            if (slut) return;
            lock (las)
            {
                double t = klocka.Elapsed.TotalSeconds;
                long borde = (long)(t * Hz);
                if (t - senastData < 0.25 || borde - skrivna < Hz / 5) return;
                long fyllAntal = borde - skrivna - Hz / 20;
                if (fyllAntal <= 0) return;
                Skriv(new short[fyllAntal], (int)fyllAntal);
            }
        }

        /// <summary>Under låset: sparar, delar i 20 ms-ramar och följer talet.</summary>
        void Skriv(short[] pcm, int n)
        {
            var bytes = new byte[n * 2];
            Buffer.BlockCopy(pcm, 0, bytes, 0, n * 2);
            wav.Write(bytes, 0, bytes.Length);
            for (int i = 0; i < n; i++)
            {
                ram[iRam++] = pcm[i];
                if (iRam == Ram) { Ramen(); iRam = 0; }
            }
            skrivna += n;
        }

        void Ramen()
        {
            ramNr++;
            double sum = 0;
            for (int i = 0; i < Ram; i++) sum += (double)ram[i] * ram[i];
            float db = (float)(20 * Math.Log10(Math.Sqrt(sum / Ram) / 32768.0 + 1e-9));
            Niva = Math.Clamp((db + 60f) / 50f, 0f, 1f);
            float grans = Math.Max(brus + 10f, -48f);
            if (!iTal)
            {
                brus = db < brus ? brus * 0.8f + db * 0.2f : brus * 0.995f + db * 0.005f;
                over = db > grans ? over + 1 : 0;
                Array.Copy(ram, forRoll[forPos], Ram);
                forPos = (forPos + 1) % ForRamar;
                forAntal = Math.Min(forAntal + 1, ForRamar);
                if (over >= 3) Borja();
                return;
            }
            Skicka(ram);
            talRamar++;
            under = db < grans - 3 ? under + 1 : 0;
            bool lang = talRamar > LangstRamar && under >= 8;
            if (under >= SlutRamar || lang || talRamar > HardRamar) Avsluta();
        }

        void Borja()
        {
            iTal = true; HarTal = true; under = 0; talRamar = 0;
            double t = (ramNr - forAntal) * Ram / (double)Hz;
            nu = new Yttrande { Kanal = Namn, Start = Math.Max(0, t) };
            klient.Borja(nu);
            for (int i = 0; i < forAntal; i++) Skicka(forRoll[(forPos - forAntal + i + ForRamar) % ForRamar]);
            forAntal = 0; over = 0;
        }

        void Skicka(short[] r)
        {
            var b = new byte[Ram * 2];
            Buffer.BlockCopy(r, 0, b, 0, b.Length);
            klient.Ljud(b);
        }

        void Avsluta()
        {
            if (nu != null) nu.Slut = (ramNr - under) * Ram / (double)Hz;
            klient.Sluta();
            iTal = false; nu = null; under = 0; over = 0;
        }

        public double Sekunder => skrivna / (double)Hz;

        /// <summary>Stoppar inspelningen och avslutar ett pågående yttrande.</summary>
        public void Stoppa()
        {
            slut = true;
            try { kalla?.StopRecording(); } catch (Exception) { }
            fyll?.Dispose();
            lock (las)
            {
                if (iTal) Avsluta();
                wav.Flush();
            }
        }

        public void Dispose()
        {
            if (!slut) Stoppa();
            lock (las) wav.Dispose();
            (kalla as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    /// Mikrofonerna. Väljs själv (standard, inget att ställa in): den Windows använder för samtal, som Teams och Meet
    /// också tar, annars den som är standard. Den man valt i menyn används om den finns kvar; annars väljs den själv.
    /// </summary>
    internal static class Mikrofoner
    {
        public static List<(string Id, string Namn)> Alla()
        {
            var l = new List<(string, string)>();
            try
            {
                using var en = new MMDeviceEnumerator();
                foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)) l.Add((d.ID, d.FriendlyName));
            }
            catch (Exception e) { Logg.Skriv("Mikrofonerna: " + e.Message); }
            return l;
        }

        /// <summary>Namnet på den som väljs själv just nu, eller null om ingen finns.</summary>
        public static string? Sjalv()
        {
            try { using var en = new MMDeviceEnumerator(); return Valj(en, "").FriendlyName; }
            catch (Exception) { return null; }
        }

        public static MMDevice Valj(MMDeviceEnumerator en, string id)
        {
            if (id.Length > 0)
            {
                try
                {
                    var d = en.GetDevice(id);
                    if (d.State == DeviceState.Active) return d;
                }
                catch (Exception) { }
                Logg.Skriv("Den valda mikrofonen finns inte, väljs själv");
            }
            foreach (var roll in new[] { Role.Communications, Role.Console, Role.Multimedia })
            {
                try { return en.GetDefaultAudioEndpoint(DataFlow.Capture, roll); }
                catch (Exception) { }
            }
            throw new InvalidOperationException("Ingen mikrofon hittades");
        }
    }
}
