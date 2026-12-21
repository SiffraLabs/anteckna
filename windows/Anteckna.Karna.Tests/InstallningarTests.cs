using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Anteckna.Prov
{
    [TestClass]
    internal sealed class InstallningarTests
    {
        [TestMethod]
        public void ForstaGangenSkrivsStandardvardena()
        {
            using var p = new Provmapp();
            string fil = Path.Combine(p.Mapp, "inst", "config.json");
            var i = Installningar.Las(fil);
            Assert.AreEqual(fil, i.Fil);
            Assert.AreEqual(4, i.Tradar);
            Assert.AreEqual("", i.Mik);
            Assert.IsTrue(File.Exists(fil));
            Assert.IsFalse(File.Exists(fil + ".tmp"));
        }

        [TestMethod]
        public void AndringarSparasOchLasesTillbaka()
        {
            using var p = new Provmapp();
            string fil = Path.Combine(p.Mapp, "config.json");
            var i = Installningar.Las(fil);
            i.Namn = "Åsa";
            i.Mik = "{0.0.1.00000000}.{abc}";
            i.SenareVersion = "0.3.0";
            i.SenareTid = new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc);
            i.Spara();
            var l = Installningar.Las(fil);
            Assert.AreEqual("Åsa", l.Namn);
            Assert.AreEqual("{0.0.1.00000000}.{abc}", l.Mik);
            Assert.AreEqual("0.3.0", l.SenareVersion);
            Assert.AreEqual(i.SenareTid, l.SenareTid);
        }

        [TestMethod]
        public void OkandaFaltOchSaknadeFaltGarBra()
        {
            using var p = new Provmapp();
            string fil = Path.Combine(p.Mapp, "config.json");
            File.WriteAllText(fil, "{\"namn\": \"Kim\", \"framtida\": true}");
            var i = Installningar.Las(fil);
            Assert.AreEqual("Kim", i.Namn);
            Assert.AreEqual(4, i.Tradar);
        }

        [TestMethod]
        public void TrasigFilBlirStandardvardenOchLoggas()
        {
            using var p = new Provmapp();
            string fil = Path.Combine(p.Mapp, "config.json");
            File.WriteAllText(fil, "{ \"namn\": ");
            var i = Installningar.Las(fil);
            Assert.AreEqual(4, i.Tradar);
            StringAssert.Contains(p.Loggen, "config.json gick inte att läsa", StringComparison.Ordinal);
            Assert.AreEqual(4, Installningar.Las(fil).Tradar);
        }

        [TestMethod]
        public void GarFilenInteAttSparaLoggasDet()
        {
            using var p = new Provmapp();
            string mapp = Path.Combine(p.Mapp, "upptagen");
            Directory.CreateDirectory(Path.Combine(mapp, "config.json.tmp"));
            var i = Installningar.Las(Path.Combine(mapp, "config.json"));
            Assert.AreEqual(4, i.Tradar);
            StringAssert.Contains(p.Loggen, "config.json gick inte att spara", StringComparison.Ordinal);
        }
    }
}
