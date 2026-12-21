using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Anteckna
{
    /// <summary>
    /// En anslutning till talmotorn per kanal. Ljudet skickas som i Diktera: start, ljud i 16 kHz mono PCM16, stopp; motorn
    /// svarar med ready, commit (fast text), partial (gissning) och done. Det som skickas köas, så att inget tappas medan
    /// motorn laddar. Ett svar som inte går att läsa loggas och hoppas över; resten av samtalet fortsätter.
    /// </summary>
    internal sealed partial class Motorklient : IDisposable
    {
        static readonly TimeSpan GeUpp = TimeSpan.FromMinutes(5);

        readonly Uri adress;
        readonly string kanal;
        readonly Action redo;
        readonly Channel<object> ko = Channel.CreateUnbounded<object>();
        readonly CancellationTokenSource stopp = new();
        readonly Queue<Yttrande> oppna = new();
        readonly object las = new();

        public event Action<Yttrande>? Klar;

        /// <summary>Medan någon pratar: yttrandet med det talmotorn bekräftat (Text) och dess senaste gissning på det
        /// som följer, eller null när talmotorn just bekräftat fler ord (panelen visar dem olika).</summary>
        public event Action<Yttrande, string?>? Gissning;

        /// <summary>Ansluter till talmotorn på porten och försöker igen i fem minuter medan den startar. redo anropas när
        /// motorn sagt att den laddat klart.</summary>
        public Motorklient(int port, string kanal, Action redo) : this(port, kanal, redo, true) { }

        /// <summary>Utan anslutning: proven skickar motorns svar till Hantera själva.</summary>
        internal Motorklient(int port, string kanal, Action redo, bool anslut)
        {
            adress = new Uri($"ws://127.0.0.1:{port}");
            this.kanal = kanal;
            this.redo = redo;
            if (anslut) _ = Task.Run(Kor);
        }

        public void Borja(Yttrande y)
        {
            lock (las) oppna.Enqueue(y);
            ko.Writer.TryWrite("{\"type\":\"start\"}");
        }

        public void Ljud(byte[] pcm) => ko.Writer.TryWrite(pcm);

        /// <summary>Yttrandet är slut. Mätningen får veta när stoppet lämnade Anteckna, så att motorns sista svar kan mätas
        /// mot det.</summary>
        public void Sluta()
        {
            Matning.Skriv("motor.jsonl", new { t = Matning.Ms, kanal, typ = "stopp", text = "" });
            ko.Writer.TryWrite("{\"type\":\"stop\"}");
        }

        /// <summary>Yttranden som skickats men som motorn inte svarat färdigt på.</summary>
        public int Oppna { get { lock (las) return oppna.Count; } }

        /// <summary>Väntar tills motorn svarat på allt som skickats, högst en stund.</summary>
        public bool VantaKlar(TimeSpan max)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < max)
            {
                if (Oppna == 0) return true;
                Thread.Sleep(100);
            }
            return false;
        }

        async Task Kor()
        {
            var ct = stopp.Token;
            using var ws = await Anslut(ct).ConfigureAwait(false);
            if (ws == null) return;
            await Task.WhenAll(Skicka(ws, ct), Las(ws, ct)).ConfigureAwait(false);
        }

        /// <summary>Skickar det som köats tills kön stängs eller anslutningen bryts.</summary>
        async Task Skicka(ClientWebSocket ws, CancellationToken ct)
        {
            try
            {
                await foreach (var m in ko.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                {
                    if (m is string s) await ws.SendAsync(Encoding.UTF8.GetBytes(s), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                    else if (m is byte[] b) await ws.SendAsync(b, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { Logg.Skriv($"{kanal}: anslutningen stängd"); }
            catch (WebSocketException e) { Logg.Skriv($"{kanal}: {e.Message}"); }
        }

        async Task<ClientWebSocket?> Anslut(CancellationToken ct)
        {
            var start = Stopwatch.StartNew();
            while (!ct.IsCancellationRequested)
            {
                var ws = new ClientWebSocket();
                string? fel;
                try
                {
                    await ws.ConnectAsync(adress, ct).ConfigureAwait(false);
                    Logg.Skriv($"{kanal}: ansluten till talmotorn efter {start.Elapsed.TotalSeconds:0.0} s");
                    return ws;
                }
                catch (WebSocketException e) { fel = e.Message; }
                catch (HttpRequestException e) { fel = e.Message; }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { fel = null; }
                ws.Dispose();
                if (fel == null) break;
                if (start.Elapsed > GeUpp) { Logg.Skriv($"{kanal}: talmotorn svarar inte ({fel})"); break; }
                await Task.WhenAny(Task.Delay(700, ct)).ConfigureAwait(false);
            }
            return null;
        }

        async Task Las(ClientWebSocket ws, CancellationToken ct)
        {
            var buf = new byte[64 * 1024];
            using var meddelande = new MemoryStream();
            try
            {
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var r = await ws.ReceiveAsync(buf, ct).ConfigureAwait(false);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    await meddelande.WriteAsync(buf.AsMemory(0, r.Count), ct).ConfigureAwait(false);
                    if (!r.EndOfMessage) continue;
                    Hantera(Encoding.UTF8.GetString(meddelande.GetBuffer(), 0, (int)meddelande.Length));
                    meddelande.SetLength(0);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { Logg.Skriv($"{kanal}: läsningen stängd"); }
            catch (WebSocketException e) { Logg.Skriv($"{kanal} läsning: {e.Message}"); }
        }

        /// <summary>Ett svar från motorn. Ordlistan rättar hela yttrandet varje gång, så att också ord som kommer i två
        /// bitar (en TM) rättas.</summary>
        internal void Hantera(string json)
        {
            string typ, text;
            try
            {
                using var d = JsonDocument.Parse(json);
                var rot = d.RootElement;
                typ = rot.ValueKind == JsonValueKind.Object && rot.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
                text = rot.ValueKind == JsonValueKind.Object && rot.TryGetProperty("text", out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "";
            }
            catch (JsonException e)
            {
                Logg.Skriv($"{kanal}: talmotorns svar gick inte att läsa: {e.Message}");
                return;
            }
            Yttrande? y;
            lock (las) oppna.TryPeek(out y);
            Matning.Skriv("motor.jsonl", new { t = Matning.Ms, kanal, typ, text });
            switch (typ)
            {
                case "ready": redo(); break;
                case "commit":
                    if (y != null) { y.Hort = Snygga(y.Hort + " " + text); y.Text = Ordlista.Tillampa(y.Hort); Gissning?.Invoke(y, null); }
                    break;
                case "partial":
                    if (y != null) Gissning?.Invoke(y, Ordlista.Tillampa(Snygga(text)));
                    break;
                case "done":
                    lock (las) oppna.TryDequeue(out _);
                    if (y != null) Klar?.Invoke(y);
                    break;
            }
        }

        [GeneratedRegex(@"\s+")]
        private static partial Regex Blanktecken();

        [GeneratedRegex(@" ([.,?!:;])")]
        private static partial Regex ForeSkiljetecken();

        /// <summary>Motorns bitar har egna mellanslag; ett mellanslag mellan orden och inget före skiljetecken.</summary>
        internal static string Snygga(string t) => ForeSkiljetecken().Replace(Blanktecken().Replace(t, " "), "$1").Trim();

        public void Dispose()
        {
            ko.Writer.TryComplete();
            stopp.Cancel();
            stopp.Dispose();
        }
    }
}
