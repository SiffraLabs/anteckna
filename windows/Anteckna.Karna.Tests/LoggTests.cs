using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Anteckna.Prov
{
    [TestClass]
    internal sealed class LoggTests
    {
        [TestMethod]
        public void RadenFarTidOchHamnarSist()
        {
            using var p = new Provmapp();
            Logg.Skriv("ett");
            Logg.Skriv("två");
            var rader = File.ReadAllLines(Logg.Fil);
            Assert.HasCount(2, rader);
            StringAssert.Matches(rader[1], new System.Text.RegularExpressions.Regex(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} två$"));
        }

        [TestMethod]
        public void RaderSomInteGickAttSkrivaRaknasOchSagsSenare()
        {
            using var p = new Provmapp();
            string upptagen = Path.Combine(p.Mapp, "en-mapp");
            Directory.CreateDirectory(upptagen);
            string fil = Logg.Fil;
            Logg.Fil = upptagen;
            Logg.Skriv("ett");
            Logg.Skriv("två");
            Assert.AreEqual(2, Logg.Tappade);
            Logg.Fil = fil;
            Logg.Skriv("tre");
            Assert.AreEqual(0, Logg.Tappade);
            var rader = File.ReadAllLines(fil);
            StringAssert.EndsWith(rader[0], "(2 rader gick inte att skriva)", StringComparison.Ordinal);
            StringAssert.EndsWith(rader[1], " tre", StringComparison.Ordinal);
        }
    }
}
