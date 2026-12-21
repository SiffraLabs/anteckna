using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Anteckna.Prov
{
    [TestClass]
    internal sealed class SamtalTests
    {
        static Yttrande Y(string kanal, double start, double slut, string text) => new() { Kanal = kanal, Start = start, Slut = slut, Text = text };

        [TestMethod]
        public void EkoIMikrofonenStryksNarDatornsLjudKommerSenare()
        {
            using var p = new Provmapp();
            var s = Samtal.Nytt("Sami");
            s.Lagg(Y("mik", 10.2, 13, "Vi ses på torsdag klockan nio."));
            s.Lagg(Y("ljud", 10, 12.8, "vi ses på torsdag klockan nio"));
            Assert.HasCount(1, s.Yttranden);
            Assert.AreEqual("ljud", s.Yttranden[0].Kanal);
        }

        [TestMethod]
        public void EkoIMikrofonenLaggsInteTillNarDatornsLjudRedanFinns()
        {
            using var p = new Provmapp();
            var s = Samtal.Nytt("Sami");
            s.Lagg(Y("ljud", 10, 12.8, "Vi ses på torsdag klockan nio."));
            s.Lagg(Y("mik", 10.5, 13, "ses på torsdag klockan nio"));
            Assert.HasCount(1, s.Yttranden);
            Assert.AreEqual("ljud", s.Yttranden[0].Kanal);
        }

        [TestMethod]
        public void OlikaMeningarOchOlikaTiderBlirKvarIStartordning()
        {
            using var p = new Provmapp();
            var s = Samtal.Nytt("Sami");
            s.Lagg(Y("ljud", 20, 22, "Hur går det med offerten?"));
            s.Lagg(Y("mik", 10, 12, "Hur går det med offerten?"));
            s.Lagg(Y("mik", 21, 23, "Den är klar i morgon."));
            CollectionAssert.AreEqual(new[] { 10.0, 20, 21 }, s.Yttranden.Select(y => y.Start).ToArray());
        }

        [TestMethod]
        public void SparatSamtalLasesTillbakaOchLamnarIngenHalvFil()
        {
            using var p = new Provmapp();
            var s = Samtal.Nytt("Sami");
            s.Lagg(Y("mik", 1, 2, "Hej på dig, Åsa!"));
            s.Pagar = false;
            s.Spara();
            var l = Samtal.Oppna(s.Id);
            Assert.IsNotNull(l);
            Assert.AreEqual("Hej på dig, Åsa!", l.Yttranden.Single().Text);
            Assert.AreEqual("Sami", l.TalareLista.Single(t => t.Id == "mik").Namn);
            Assert.IsFalse(File.Exists(Path.Combine(s.Mapp, "samtal.json.tmp")));
            StringAssert.Contains(File.ReadAllText(Path.Combine(s.Mapp, "samtal.json")), "Åsa", StringComparison.Ordinal);
        }

        [TestMethod]
        [DataRow("../hemligt")]
        [DataRow("2026-12-21-120000/../../x")]
        [DataRow("C:\\Windows")]
        [DataRow("2026-12-21")]
        [DataRow("")]
        public void IdSomInteArEnTidBlirAldrigEnSokvag(string id)
        {
            using var p = new Provmapp();
            Assert.IsNull(Samtal.MappFor(id));
            Assert.IsNull(Samtal.Oppna(id));
            Assert.IsNull(Samtal.Las(id, true));
            Assert.IsFalse(Samtal.BytNamn(id, "x"));
        }

        [TestMethod]
        public void IdSomArEnTidBlirEnMappDirektUnderRoten()
        {
            using var p = new Provmapp();
            Assert.AreEqual(Path.Combine(Samtal.Rot, "2026-12-21-120000"), Samtal.MappFor("2026-12-21-120000"));
        }

        [TestMethod]
        public void TrasigSamtalsfilGerNullOchLoggas()
        {
            using var p = new Provmapp();
            string mapp = Path.Combine(Samtal.Rot, "2026-12-21-120000");
            Directory.CreateDirectory(mapp);
            File.WriteAllText(Path.Combine(mapp, "samtal.json"), "{ trasig");
            Assert.IsNull(Samtal.Oppna("2026-12-21-120000"));
            Assert.IsNull(Samtal.Las("2026-12-21-120000", true));
            StringAssert.Contains(p.Loggen, "samtal.json är trasig", StringComparison.Ordinal);
        }

        [TestMethod]
        public void NyttNamnKortasOchVantarTillsSamtaletSlutat()
        {
            using var p = new Provmapp();
            var s = Samtal.Nytt("Sami");
            Assert.IsFalse(Samtal.BytNamn(s.Id, "Medan det pågår"));
            s.Pagar = false;
            s.Spara();
            Assert.IsFalse(Samtal.BytNamn(s.Id, "   "));
            Assert.IsTrue(Samtal.BytNamn(s.Id, "  " + new string('a', 200) + "  "));
            Assert.AreEqual(120, Samtal.Oppna(s.Id)?.Titel.Length);
        }

        [TestMethod]
        public void TalarnamnByts()
        {
            using var p = new Provmapp();
            var s = Provmapp.Avslutat();
            Assert.IsTrue(Samtal.BytTalarnamn(s.Id, "ljud", " Kim "));
            Assert.IsTrue(Samtal.BytTalarnamn(s.Id, "andra2", "Robin"));
            var l = Samtal.Oppna(s.Id);
            Assert.AreEqual("Kim", l?.TalareLista.Single(t => t.Id == "ljud").Namn);
            Assert.AreEqual("Robin", l?.TalareLista.Single(t => t.Id == "andra2").Namn);
        }

        [TestMethod]
        public void RattadRadSparasOchSvararMedTextenSomStodDar()
        {
            using var p = new Provmapp();
            var s = Provmapp.Avslutat(Y("mik", 4.5, 6, "Vi bygger det i lable."));
            Assert.AreEqual("Vi bygger det i lable.", Samtal.Ratta(s.Id, "mik", 4.5, "  Vi bygger det\n i  Lovable. "));
            Assert.AreEqual("Vi bygger det i Lovable.", Samtal.Oppna(s.Id)?.Yttranden.Single().Text);
            Assert.IsNull(Samtal.Ratta(s.Id, "ljud", 4.5, "fel kanal"));
            Assert.IsNull(Samtal.Ratta(s.Id, "mik", 9, "ingen rad här"));
            Assert.IsNull(Samtal.Ratta(s.Id, "mik", 4.5, "   "));
        }

        [TestMethod]
        public void SomTextHarRubrikTiderOchTalarnasNamn()
        {
            using var p = new Provmapp();
            var s = Provmapp.Avslutat(Y("mik", 3, 5, "Hej!"), Y("ljud", 65.4, 70, " Hej, hur är läget? "));
            Samtal.BytTalarnamn(s.Id, "ljud", "Kim");
            string? text = Samtal.SomText(s.Id);
            Assert.IsNotNull(text);
            var rader = text.Split(Environment.NewLine);
            Assert.AreEqual(s.Titel, rader[0]);
            StringAssert.EndsWith(rader[1], ", 2 min", StringComparison.Ordinal);
            Assert.AreEqual("Talare: Sami, Kim", rader[2]);
            Assert.AreEqual("[00:03] Sami: Hej!", rader[4]);
            Assert.AreEqual("[01:05] Kim: Hej, hur är läget?", rader[5]);
        }

        [TestMethod]
        public void LasUtanYttrandenForListan()
        {
            using var p = new Provmapp();
            var s = Provmapp.Avslutat(Y("mik", 3, 5, "Hej!"));
            var kort = Samtal.Las(s.Id, false);
            var hel = Samtal.Las(s.Id, true);
            Assert.IsFalse(kort?.ContainsKey("yttranden") ?? true);
            Assert.IsTrue(hel?.ContainsKey("yttranden") ?? false);
        }

        [TestMethod]
        public void AllaSamtalNyastForstOchBaraMedSamtalsfil()
        {
            using var p = new Provmapp();
            foreach (string id in new[] { "2026-12-20-090000", "2026-12-21-080000", "2026-12-19-170000" })
            {
                Directory.CreateDirectory(Path.Combine(Samtal.Rot, id));
                File.WriteAllText(Path.Combine(Samtal.Rot, id, "samtal.json"), "{}");
            }
            Directory.CreateDirectory(Path.Combine(Samtal.Rot, "2026-12-22-080000"));
            Assert.AreEqual("2026-12-21-080000, 2026-12-20-090000, 2026-12-19-170000", string.Join(", ", Samtal.Alla()));
        }

        [TestMethod]
        [DataRow(0.0, "00:00")]
        [DataRow(-3.0, "00:00")]
        [DataRow(59.9, "00:59")]
        [DataRow(3725.0, "62:05")]
        public void TidSomMinuterOchSekunder(double sekunder, string tid) => Assert.AreEqual(tid, Samtal.Tid(sekunder));
    }
}
