using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace Anteckna
{
    /// <summary>
    /// En ljudkälla under samtalet: mikrofonen eller datorns ljud (det Teams och Meet spelar upp, via WASAPI loopback).
    /// Ljudet görs om till 16 kHz mono, sparas som WAV i samtalets mapp och delas i yttranden (Taldelare). Varje
    /// yttrande strömmas till talmotorn medan det pågår.
    /// Källan kan också vara en WAV-fil som spelas i realtid (provläget, --prov), så att kedjan går att prova utan ljud i rummet.
    /// </summary>
    internal sealed class Kanal : IDisposable
    {
        const int Hz = Taldelare.Hz;

        public readonly string Namn;
        readonly Stopwatch klocka;
        readonly Taldelare delare;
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
        double senastData;

        /// <summary>0–1, för staplarna.</summary>
        public float Niva => delare.Niva;
        public bool HarTal => delare.HarTal;
        public string? Fel { get; private set; }
        public string Enhet { get; private set; } = "";

        public Kanal(string namn, string mapp, Stopwatch klocka, Motorklient klient, string? provfil = null, string mikId = "")
        {
            Namn = namn; this.klocka = klocka;
            delare = new Taldelare(namn, klient.Borja, klient.Ljud, klient.Sluta);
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
                using var en = new MMDeviceEnumerator();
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
            catch (Exception e) when (Undantag.GarAttHantera(e))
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
            if (rs is not { } omsamplare) return;
            lock (las)
            {
                int behov = omsamplare.ResamplePrepare(ramar, 1, out float[] inb, out int inOff);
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

        /// <summary>Under låset: sparar och låter Taldelare följa talet.</summary>
        void Skriv(short[] pcm, int n)
        {
            var bytes = new byte[n * 2];
            Buffer.BlockCopy(pcm, 0, bytes, 0, n * 2);
            wav.Write(bytes, 0, bytes.Length);
            delare.Skriv(pcm.AsSpan(0, n));
            skrivna += n;
        }

        public double Sekunder => skrivna / (double)Hz;

        /// <summary>Stoppar inspelningen och avslutar ett pågående yttrande.</summary>
        public void Stoppa()
        {
            slut = true;
            try { kalla?.StopRecording(); }
            catch (COMException e) { Logg.Skriv($"{Namn}: inspelningen gick inte att stoppa: {e.Message}"); }
            catch (InvalidOperationException e) { Logg.Skriv($"{Namn}: inspelningen gick inte att stoppa: {e.Message}"); }
            fyll?.Dispose();
            lock (las)
            {
                delare.Stoppa();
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
            catch (COMException e) { Logg.Skriv("Mikrofonerna: " + e.Message); }
            return l;
        }

        /// <summary>Namnet på den som väljs själv just nu, eller null om ingen finns.</summary>
        public static string? Sjalv()
        {
            try { using var en = new MMDeviceEnumerator(); return Valj(en, "").FriendlyName; }
            catch (COMException e) { Logg.Skriv("Mikrofonen som väljs själv: " + e.Message); return null; }
        }

        public static MMDevice Valj(MMDeviceEnumerator en, string id)
        {
            if (id.Length > 0)
            {
                try
                {
                    var d = en.GetDevice(id);
                    if (d.State == DeviceState.Active) return d;
                    Logg.Skriv("Den valda mikrofonen är inte inkopplad, väljs själv");
                }
                catch (COMException e) { Logg.Skriv($"Den valda mikrofonen finns inte ({e.Message}), väljs själv"); }
            }
            foreach (var roll in new[] { Role.Communications, Role.Console, Role.Multimedia })
            {
                try { return en.GetDefaultAudioEndpoint(DataFlow.Capture, roll); }
                catch (COMException e) { Logg.Skriv($"Ingen mikrofon för {roll}: {e.Message}"); }
            }
            throw new InvalidOperationException("Ingen mikrofon hittades");
        }
    }
}
