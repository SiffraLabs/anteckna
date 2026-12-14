using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Anteckna
{
    /// <summary>
    /// Dikteras talmotor (diktera-server.exe, Pianissimo-sv på processorn), startad av Anteckna på en egen port så att
    /// Diktera och Anteckna inte delar inspelning. Motorn läses ur Dikteras installation och startas först när du
    /// startar en anteckning; den stängs när Anteckna avslutas.
    /// </summary>
    internal sealed class Motorn : IDisposable
    {
        readonly Installningar inst;
        Process? process;
        public bool Redo { get; private set; }
        int port;

        /// <summary>En ledig port som ingen annan lyssnar på. En fast port kan krocka med Dikteras egen motor (som
        /// Diktera själv kör), och då skulle Anteckna skicka sitt ljud till Dikteras motor.</summary>
        static int LedigPort()
        {
            var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            l.Start();
            int p = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        public Motorn(Installningar inst) { this.inst = inst; }

        public string? Fel { get; private set; }

        public void Starta()
        {
            if (process is { HasExited: false }) return;
            // Provläget kan köra en annan talmotor än den installerade (till exempel Dikteras nästa version), med ANTECKNA_MOTOR och ANTECKNA_MOTOR_ARGS. Utan variablerna används Dikteras installation.
            string exe = Environment.GetEnvironmentVariable("ANTECKNA_MOTOR") is { Length: > 0 } m ? m : inst.Motor;
            string fore = Environment.GetEnvironmentVariable("ANTECKNA_MOTOR_ARGS") is { Length: > 0 } a ? a + " " : "";
            if (!File.Exists(exe)) { Fel = "Hittar inte Dikteras talmotor. Installera Diktera först."; Logg.Skriv(Fel + " " + exe); return; }
            try
            {
                port = inst.Port > 0 ? inst.Port : LedigPort();
                process = Process.Start(new ProcessStartInfo(exe, $"{fore}--port {port} --threads {inst.Tradar}")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(exe)!,
                });
                if (process != null) Jobb.Knyt(process);
                Logg.Skriv($"Talmotorn startad, pid {process?.Id}, port {port}");
            }
            catch (Exception e) { Fel = "Talmotorn gick inte att starta."; Logg.Skriv(Fel + " " + e.Message); }
        }

        public Klient NyKlient(string kanal) => new(this, port, kanal);

        internal void ArRedo() => Redo = true;

        public void Dispose()
        {
            try { if (process is { HasExited: false }) process.Kill(true); } catch (Exception) { }
        }

        /// <summary>
        /// En anslutning per kanal. Ljudet skickas som i Diktera: start, ljud i 16 kHz mono PCM16, stopp; motorn svarar med
        /// commit (fast text), partial (gissning) och done. Det som skickas köas, så att inget tappas medan motorn laddar.
        /// </summary>
        internal sealed class Klient : IDisposable
        {
            readonly Motorn motorn;
            readonly int port;
            readonly string kanal;
            readonly Channel<object> ko = Channel.CreateUnbounded<object>();
            readonly CancellationTokenSource stopp = new();
            readonly Queue<Yttrande> oppna = new();
            readonly object las = new();
            readonly Task arbete;

            public event Action<Yttrande>? Klar;
            /// <summary>Medan någon pratar: yttrandet med det talmotorn bekräftat (Text) och dess senaste gissning på det
            /// som följer, eller null när talmotorn just bekräftat fler ord (panelen visar dem olika).</summary>
            public event Action<Yttrande, string?>? Gissning;

            public Klient(Motorn motorn, int port, string kanal)
            {
                this.motorn = motorn; this.port = port; this.kanal = kanal;
                arbete = Task.Run(Kor);
            }

            public void Borja(Yttrande y)
            {
                lock (las) oppna.Enqueue(y);
                ko.Writer.TryWrite("{\"type\":\"start\"}");
            }

            public void Ljud(byte[] pcm) => ko.Writer.TryWrite(pcm);
            public void Sluta()
            {
                // Mätningen: när stoppet lämnade Anteckna, så att motorns sista svar kan mätas mot det.
                Matning.Skriv("motor.jsonl", new { t = Matning.Ms, kanal, typ = "stopp", text = "" });
                ko.Writer.TryWrite("{\"type\":\"stop\"}");
            }

            /// <summary>Väntar tills motorn svarat på allt som skickats, högst en stund.</summary>
            public bool VantaKlar(TimeSpan max)
            {
                var sw = Stopwatch.StartNew();
                while (sw.Elapsed < max)
                {
                    lock (las) if (oppna.Count == 0) return true;
                    Thread.Sleep(100);
                }
                return false;
            }

            async Task Kor()
            {
                var ct = stopp.Token;
                ClientWebSocket? ws = null;
                var start = Stopwatch.StartNew();
                while (!ct.IsCancellationRequested)
                {
                    ws = new ClientWebSocket();
                    try { await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), ct); break; }
                    catch (Exception) when (!ct.IsCancellationRequested)
                    {
                        ws.Dispose(); ws = null;
                        if (start.Elapsed > TimeSpan.FromMinutes(5)) { Logg.Skriv($"{kanal}: talmotorn svarar inte"); return; }
                        await Task.Delay(700, ct).ContinueWith(_ => { });
                    }
                }
                if (ws == null) return;
                Logg.Skriv($"{kanal}: ansluten till talmotorn efter {start.Elapsed.TotalSeconds:0.0} s");
                var las_ = Task.Run(() => Las(ws, ct));
                try
                {
                    await foreach (var m in ko.Reader.ReadAllAsync(ct))
                    {
                        if (m is string s) await ws.SendAsync(Encoding.UTF8.GetBytes(s), WebSocketMessageType.Text, true, ct);
                        else if (m is byte[] b) await ws.SendAsync(b, WebSocketMessageType.Binary, true, ct);
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException) { Logg.Skriv($"{kanal}: {e.Message}"); }
            }

            async Task Las(ClientWebSocket ws, CancellationToken ct)
            {
                var buf = new byte[64 * 1024];
                var sb = new StringBuilder();
                try
                {
                    while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                    {
                        var r = await ws.ReceiveAsync(buf, ct);
                        if (r.MessageType == WebSocketMessageType.Close) break;
                        sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                        if (!r.EndOfMessage) continue;
                        Hantera(sb.ToString());
                        sb.Clear();
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException) { Logg.Skriv($"{kanal} läsning: {e.Message}"); }
            }

            void Hantera(string json)
            {
                using var d = JsonDocument.Parse(json);
                string typ = d.RootElement.GetProperty("type").GetString() ?? "";
                string text = d.RootElement.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
                Yttrande? y;
                lock (las) oppna.TryPeek(out y);
                Matning.Skriv("motor.jsonl", new { t = Matning.Ms, kanal, typ, text });
                switch (typ)
                {
                    case "ready": motorn.ArRedo(); break;
                    case "commit":
                        // Ordlistan rättar hela yttrandet varje gång, så att också ord som kommer i två bitar (en TM) rättas
                        if (y != null) { y.Hort = Snygga(y.Hort + " " + text); y.Text = Ordlista.Tillampa(y.Hort); Gissning?.Invoke(y, null); }
                        break;
                    case "partial":
                        if (y != null) Gissning?.Invoke(y, Ordlista.Tillampa(Snygga(text)));
                        break;
                    case "done":
                        lock (las) if (oppna.Count > 0) oppna.Dequeue();
                        if (y != null) Klar?.Invoke(y);
                        break;
                }
            }

            /// <summary>Motorns bitar har egna mellanslag; ett mellanslag mellan orden och inget före skiljetecken.</summary>
            static string Snygga(string t) =>
                System.Text.RegularExpressions.Regex.Replace(
                    System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " "), @" ([.,?!:;])", "$1").Trim();

            public void Dispose()
            {
                ko.Writer.TryComplete();
                stopp.Cancel();
            }
        }
    }

    /// <summary>Talmotorn hör till Anteckna: stängs Anteckna på något sätt, också om den kraschar, stängs motorn
    /// (ett Windows-jobb med KILL_ON_JOB_CLOSE).</summary>
    internal static class Jobb
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr a, string? namn);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool SetInformationJobObject(IntPtr job, int klass, ref Info info, int storlek);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct Info
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        static IntPtr jobb;

        public static void Knyt(Process p)
        {
            try
            {
                if (jobb == IntPtr.Zero)
                {
                    jobb = CreateJobObject(IntPtr.Zero, null);
                    var info = new Info { LimitFlags = 0x2000 };   // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                    SetInformationJobObject(jobb, 9, ref info, System.Runtime.InteropServices.Marshal.SizeOf<Info>());
                }
                AssignProcessToJobObject(jobb, p.Handle);
            }
            catch (Exception e) { Logg.Skriv("Jobbet: " + e.Message); }
        }
    }
}
