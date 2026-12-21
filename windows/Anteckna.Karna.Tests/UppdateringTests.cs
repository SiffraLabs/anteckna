using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Anteckna.Prov
{
    [TestClass]
    internal sealed class UppdateringTests
    {
        const string Github = """
            {
              "tag_name": "v0.3.0",
              "html_url": "https://github.com/SiffraLabs/anteckna/releases/tag/v0.3.0",
              "body": "## Nytt\n\n<!-- anteckning -->\n* en lista\nhttps://example.com\nAnteckna sparar nu varje rad direkt.\n\nMer text.",
              "assets": [
                { "name": "SHA256SUMS.txt", "browser_download_url": "https://example.com/sums", "size": 90, "digest": "sha256:00" },
                { "name": "Anteckna-0.3.0-Windows-x64.exe", "browser_download_url": "https://github.com/SiffraLabs/anteckna/releases/download/v0.3.0/Anteckna-0.3.0-Windows-x64.exe",
                  "size": 1234, "digest": "sha256:ABCDEF" }
              ]
            }
            """;

        [TestMethod]
        public void GithubsSvarLases()
        {
            var r = Uppdatering.Tolka(Github);
            Assert.IsNotNull(r);
            Assert.AreEqual(new Version(0, 3, 0), r.Version);
            Assert.AreEqual("https://github.com/SiffraLabs/anteckna/releases/download/v0.3.0/Anteckna-0.3.0-Windows-x64.exe", r.FilUrl?.ToString());
            Assert.AreEqual(1234, r.Storlek);
            Assert.AreEqual("ABCDEF", r.Sha256);
            Assert.AreEqual("Anteckna sparar nu varje rad direkt.", r.Nytt);
        }

        [TestMethod]
        [DataRow("{\"tag_name\": \"senaste\"}")]
        [DataRow("{}")]
        [DataRow("{\"tag_name\": 3}")]
        public void TaggSomInteArEnVersionGerNull(string json) => Assert.IsNull(Uppdatering.Tolka(json));

        [TestMethod]
        public void ReleaseUtanProgramfilOchUtanText()
        {
            var r = Uppdatering.Tolka("{\"tag_name\": \"V1.2.3\", \"assets\": [{\"name\": \"annat.zip\"}], \"body\": null}");
            Assert.IsNotNull(r);
            Assert.IsNull(r.FilUrl);
            Assert.IsNull(r.Sha256);
            Assert.IsNull(r.Nytt);
        }

        [TestMethod]
        public void LangTextKortas()
        {
            var r = Uppdatering.Tolka("{\"tag_name\": \"v1.0.0\", \"body\": \"" + new string('x', 300) + "\"}");
            Assert.AreEqual(218, r?.Nytt?.Length);
            StringAssert.EndsWith(r?.Nytt, "…", StringComparison.Ordinal);
        }

        [TestMethod]
        public void NyareJamforsMedProgrammetsVersion()
        {
            var nu = Version.Parse(Uppdatering.Version);
            Assert.IsTrue(Uppdatering.ArNyare(Release(new Version(nu.Major + 1, 0, 0))));
            Assert.IsFalse(Uppdatering.ArNyare(Release(nu)));
            Assert.IsFalse(Uppdatering.ArNyare(null));
        }

        [TestMethod]
        public void VidKlicketGallerDenSenasteMedProgramfil()
        {
            var visad = Release(new Version(0, 3, 0));
            var farsk = Release(new Version(0, 3, 1));
            Assert.AreSame(farsk, Uppdatering.Senaste(visad, farsk));
            Assert.AreSame(visad, Uppdatering.Senaste(visad, null));
            Assert.AreSame(visad, Uppdatering.Senaste(visad, Release(new Version(0, 2, 0))));
            Assert.AreSame(visad, Uppdatering.Senaste(visad, farsk with { FilUrl = null }));
        }

        [TestMethod]
        public void RutanOmNyVersion()
        {
            var nu = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
            Assert.AreEqual(Uppdatering.Fraga.Visa, Uppdatering.Beslut(false, "0.3.0", "", default, nu, null, false));
            Assert.AreEqual(Uppdatering.Fraga.Inte, Uppdatering.Beslut(false, "0.3.0", "0.3.0", nu.AddHours(-23), nu, null, false));
            Assert.AreEqual(Uppdatering.Fraga.Visa, Uppdatering.Beslut(false, "0.3.0", "0.3.0", nu.AddHours(-25), nu, null, false));
            Assert.AreEqual(Uppdatering.Fraga.Visa, Uppdatering.Beslut(false, "0.3.1", "0.3.0", nu.AddHours(-1), nu, null, false));
            Assert.AreEqual(Uppdatering.Fraga.Inte, Uppdatering.Beslut(false, "0.3.0", "", default, nu, "0.3.0", false));
            Assert.AreEqual(Uppdatering.Fraga.VantaTillSamtaletSlutat, Uppdatering.Beslut(false, "0.3.0", "", default, nu, null, true));
            Assert.AreEqual(Uppdatering.Fraga.Visa, Uppdatering.Beslut(true, "0.3.0", "0.3.0", nu, nu, "0.3.0", true));
        }

        [TestMethod]
        public async Task ProgramfilSomStammerSparas()
        {
            using var p = new Provmapp();
            byte[] fil = Encoding.UTF8.GetBytes("ny version");
            string mal = Path.Combine(p.Mapp, "Anteckna.exe.ny");
            using var svarar = new Svarar(fil);
            using var http = new HttpClient(svarar, false);
            double senast = 0;
            await Uppdatering.HamtaFil(http, Release(new Version(9, 0, 0), fil), mal, x => senast = x, CancellationToken.None);
            CollectionAssert.AreEqual(fil, await File.ReadAllBytesAsync(mal));
            Assert.AreEqual(1.0, senast);
            StringAssert.Contains(p.Loggen, "sha256 stämmer med GitHub", StringComparison.Ordinal);
        }

        [TestMethod]
        public async Task ProgramfilMedFelKontrollsummaTasBort()
        {
            using var p = new Provmapp();
            byte[] fil = Encoding.UTF8.GetBytes("ny version");
            string mal = Path.Combine(p.Mapp, "Anteckna.exe.ny");
            using var svarar = new Svarar(Encoding.UTF8.GetBytes("annan fil!"));
            using var http = new HttpClient(svarar, false);
            var fel = await Assert.ThrowsExactlyAsync<InvalidDataException>(() =>
                Uppdatering.HamtaFil(http, Release(new Version(9, 0, 0), fil), mal, _ => { }, CancellationToken.None));
            Assert.AreEqual("Kontrollsumman stämmer inte", fel.Message);
            Assert.IsFalse(File.Exists(mal));
        }

        [TestMethod]
        public async Task ProgramfilUtanKontrollsummaAnvandsInte()
        {
            using var p = new Provmapp();
            byte[] fil = Encoding.UTF8.GetBytes("ny version");
            string mal = Path.Combine(p.Mapp, "Anteckna.exe.ny");
            using var svarar = new Svarar(fil);
            using var http = new HttpClient(svarar, false);
            var fel = await Assert.ThrowsExactlyAsync<InvalidDataException>(() =>
                Uppdatering.HamtaFil(http, Release(new Version(9, 0, 0), fil) with { Sha256 = null }, mal, _ => { }, CancellationToken.None));
            Assert.AreEqual("GitHub gav ingen kontrollsumma", fel.Message);
            Assert.IsFalse(File.Exists(mal));
        }

        [TestMethod]
        public async Task ProgramfilHamtasBaraOverHttps()
        {
            using var p = new Provmapp();
            using var svarar = new Svarar([]);
            using var http = new HttpClient(svarar, false);
            var r = Release(new Version(9, 0, 0)) with { FilUrl = new Uri("http://example.com/Anteckna-9.0.0-Windows-x64.exe") };
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
                Uppdatering.HamtaFil(http, r, Path.Combine(p.Mapp, "x"), _ => { }, CancellationToken.None));
        }

        [TestMethod]
        [DataRow(10L, 10L, "AB", "ab", null)]
        [DataRow(9L, 10L, "AB", "AB", "Fel storlek: 9 av 10 byte")]
        [DataRow(9L, 0L, "AB", "AB", null)]
        [DataRow(10L, 10L, "AB", null, "GitHub gav ingen kontrollsumma")]
        [DataRow(10L, 10L, "AB", "AC", "Kontrollsumman stämmer inte")]
        public void KontrollenAvDenHamtadeFilen(long har, long storlek, string summa, string? sha, string? fel) =>
            Assert.AreEqual(fel, Uppdatering.Fel(har, storlek, summa, sha));

        [TestMethod]
        public async Task SenasteReleasenFragasMedVersionIAnropet()
        {
            using var svarar = new Svarar(Encoding.UTF8.GetBytes(Github));
            using var http = new HttpClient(svarar);
            var r = await Uppdatering.Hamta(http, Uppdatering.Adress, CancellationToken.None);
            Assert.AreEqual(new Version(0, 3, 0), r?.Version);
            StringAssert.StartsWith(svarar.Agent, "Anteckna/", StringComparison.Ordinal);
        }

        static Uppdatering.Release Release(Version v, byte[]? fil = null) =>
            new(v, "https://github.com/SiffraLabs/anteckna/releases/latest", new Uri($"https://github.com/SiffraLabs/anteckna/releases/download/v{v}/Anteckna-{v}-Windows-x64.exe"),
                fil?.Length ?? 0, fil == null ? "00" : Convert.ToHexString(SHA256.HashData(fil)));

        /// <summary>Svarar på varje anrop med samma innehåll, som GitHub.</summary>
        sealed class Svarar(byte[] innehall) : HttpMessageHandler
        {
            public string Agent { get; private set; } = "";

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Agent = request.Headers.UserAgent.ToString();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(innehall) });
            }
        }
    }
}
