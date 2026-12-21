using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Anteckna.Prov
{
    [TestClass]
    internal sealed class MotorklientTests
    {
        public TestContext TestContext { get; set; }


        [TestMethod]
        public void YttrandetVaxerMedMotornsSvarOchRattasAvOrdlistan()
        {
            using var p = new Provmapp();
            using var k = new Motorklient(0, "mik", () => { }, anslut: false);
            var gissningar = new List<(string Text, string? Gissning)>();
            var klara = new List<Yttrande>();
            k.Gissning += (y, g) => gissningar.Add((y.Text, g));
            k.Klar += klara.Add;
            var y = new Yttrande { Kanal = "mik", Start = 1.5 };
            k.Borja(y);
            k.Hantera("""{"type":"partial","text":"vi  bygger i lable"}""");
            k.Hantera("""{"type":"commit","text":"Vi bygger i"}""");
            k.Hantera("""{"type":"commit","text":" lable ."}""");
            Assert.AreEqual(1, k.Oppna);
            k.Hantera("""{"type":"done"}""");
            Assert.AreEqual(0, k.Oppna);
            Assert.AreSame(y, klara[0]);
            Assert.AreEqual("Vi bygger i lable.", y.Hort);
            Assert.AreEqual("Vi bygger i Lovable.", y.Text);
            CollectionAssert.AreEqual(new (string, string?)[] { ("", "vi bygger i Lovable"), ("Vi bygger i", null), ("Vi bygger i Lovable.", null) }, gissningar);
        }

        [TestMethod]
        public void SvarenGarTillYttrandenaIOrdning()
        {
            using var p = new Provmapp();
            using var k = new Motorklient(0, "ljud", () => { }, anslut: false);
            var klara = new List<string>();
            k.Klar += y => klara.Add(y.Text);
            k.Borja(new Yttrande { Kanal = "ljud", Start = 1 });
            k.Borja(new Yttrande { Kanal = "ljud", Start = 5 });
            k.Hantera("""{"type":"commit","text":"Först."}""");
            k.Hantera("""{"type":"done"}""");
            k.Hantera("""{"type":"commit","text":"Sedan."}""");
            k.Hantera("""{"type":"done"}""");
            k.Hantera("""{"type":"done"}""");
            Assert.AreEqual("Först. | Sedan.", string.Join(" | ", klara));
        }

        [TestMethod]
        public void SvarSomInteGarAttLasaHoppasOverOchResten()
        {
            using var p = new Provmapp();
            int redo = 0;
            using var k = new Motorklient(0, "mik", () => redo++, anslut: false);
            var y = new Yttrande();
            k.Borja(y);
            k.Hantera("{ inte json");
            k.Hantera("[1, 2]");
            k.Hantera("""{"text":"utan typ"}""");
            k.Hantera("""{"type":"okänd","text":"x"}""");
            k.Hantera("""{"type":"commit","text":5}""");
            k.Hantera("""{"type":"ready"}""");
            k.Hantera("""{"type":"commit","text":"Hej."}""");
            Assert.AreEqual(1, redo);
            Assert.AreEqual("Hej.", y.Text);
            StringAssert.Contains(p.Loggen, "talmotorns svar gick inte att läsa", StringComparison.Ordinal);
        }

        [TestMethod]
        [DataRow("  hej   där  ", "hej där")]
        [DataRow("hej , hur är det ?", "hej, hur är det?")]
        [DataRow("ett\ttvå\nTre .", "ett två Tre.")]
        public void MellanslagenSnyggasTill(string fran, string till) => Assert.AreEqual(till, Motorklient.Snygga(fran));

        [TestMethod]
        public void VantaKlarSvararNarAlltBesvaratsEllerTidenGatt()
        {
            using var p = new Provmapp();
            using var k = new Motorklient(0, "mik", () => { }, anslut: false);
            Assert.IsTrue(k.VantaKlar(TimeSpan.FromMilliseconds(50)));
            k.Borja(new Yttrande());
            Assert.IsFalse(k.VantaKlar(TimeSpan.FromMilliseconds(150)));
        }

        [TestMethod]
        [Timeout(30000, CooperativeCancellation = true)]
        public async Task LjudetKoasTillsMotornStartatOchSvarenKommerTillbaka()
        {
            using var p = new Provmapp();
            int port = LedigPort();
            var redo = new TaskCompletionSource();
            var klar = new TaskCompletionSource<Yttrande>();
            using var k = new Motorklient(port, "mik", () => redo.TrySetResult());
            k.Klar += y => klar.TrySetResult(y);
            var y = new Yttrande { Kanal = "mik" };
            k.Borja(y);
            k.Ljud(new byte[640]);
            k.Sluta();

            await Task.Delay(1000, TestContext.CancellationToken);
            using var lyssnare = new HttpListener();
            lyssnare.Prefixes.Add($"http://127.0.0.1:{port}/");
            lyssnare.Start();
            var ctx = await lyssnare.GetContextAsync().WaitAsync(TestContext.CancellationToken);
            using var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
            var fick = new List<string>();
            var buf = new byte[4096];
            while (fick.Count < 3)
            {
                var r = await ws.ReceiveAsync(buf, TestContext.CancellationToken);
                fick.Add(r.MessageType == WebSocketMessageType.Binary ? $"ljud {r.Count}" : Encoding.UTF8.GetString(buf, 0, r.Count));
            }
            Assert.AreEqual("""{"type":"start"} | ljud 640 | {"type":"stop"}""", string.Join(" | ", fick));
            foreach (string svar in new[] { """{"type":"ready"}""", """{"type":"commit","text":"Hej då."}""", """{"type":"done"}""" })
                await ws.SendAsync(Encoding.UTF8.GetBytes(svar), WebSocketMessageType.Text, true, TestContext.CancellationToken);
            await redo.Task.WaitAsync(TestContext.CancellationToken);
            Assert.AreSame(y, await klar.Task.WaitAsync(TestContext.CancellationToken));
            Assert.AreEqual("Hej då.", y.Text);
            StringAssert.Contains(p.Loggen, "mik: ansluten till talmotorn", StringComparison.Ordinal);
        }

        static int LedigPort()
        {
            using var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }
    }
}
