using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Anteckna.Prov
{
    [TestClass]
    internal sealed class OrdlistaTests
    {
        [TestMethod]
        public void GrundlistanRattarOavsettStorBokstav()
        {
            using var p = new Provmapp();
            Assert.AreEqual("Vi byggde den i Lovable och skrev en kravspec.", Ordlista.Tillampa("Vi byggde den i lable och skrev en KRAVSPEL."));
        }

        [TestMethod]
        public void HelaOrdOchIngaDelarAvOrd()
        {
            using var p = new Provmapp();
            Assert.AreEqual("Ett apiversion och ett API.", Ordlista.Tillampa("Ett apiversion och ett api."));
        }

        [TestMethod]
        public void HortOrdMedStorBokstavRattasBaraNarDetStarExaktSa()
        {
            using var p = new Provmapp();
            Ordlista.Satt("Lund", "Lunde");
            Assert.AreEqual("Vi ses i Lunde, vid en lund.", Ordlista.Tillampa("Vi ses i Lund, vid en lund."));
        }

        [TestMethod]
        public void FlerOrdMedValfriaMellanrum()
        {
            using var p = new Provmapp();
            Ordlista.Satt("anna berg", "Anna Berg");
            Assert.AreEqual("Hej Anna Berg!", Ordlista.Tillampa("Hej anna   berg!"));
        }

        [TestMethod]
        public void RattOrdFarStorBokstavForstIMening()
        {
            using var p = new Provmapp();
            Ordlista.Satt("synta", "synka");
            Assert.AreEqual("Bra. Synka den sen, och synka igen.", Ordlista.Tillampa("Bra. Synta den sen, och synta igen."));
        }

        [TestMethod]
        public void DinListaGarForeGrundlistan()
        {
            using var p = new Provmapp();
            Ordlista.Satt("lable", "Label");
            Assert.AreEqual("En Label.", Ordlista.Tillampa("En lable."));
        }

        [TestMethod]
        public void RattadRadLarListanDetUtbyttaOrdet()
        {
            using var p = new Provmapp();
            var lart = Ordlista.Lar("Vi pratade om Tråt i går.", "Vi pratade om Tråd i går.");
            Assert.AreEqual(new Ordlista.Andring("Tråt", "Tråd", false), lart.Single());
            Assert.AreEqual("Tråd", Ordlista.Tillampa("Tråt"));
            Assert.AreEqual(1, Ordlista.Antal);
            StringAssert.Contains(File.ReadAllText(Ordlista.Fil), "\"Tråt\": \"Tråd\"", StringComparison.Ordinal);
        }

        [TestMethod]
        public void ForstaOrdetIEnMeningLarsMedLitenBokstav()
        {
            using var p = new Provmapp();
            var lart = Ordlista.Lar("Kegel är bra.", "Kegla är bra.");
            Assert.AreEqual("kegel", lart.Single().Hort);
            Assert.AreEqual("Vi har Kegla.", Ordlista.Tillampa("Vi har kegel."));
        }

        [TestMethod]
        [DataRow("Det är bra.", "De är bra.")]
        [DataRow("Ring Anna.", "Ring Anna Berg.")]
        [DataRow("Ring anna.", "Ring Anna Berg.")]
        [DataRow("Vi ses i Lund.", "Vi ses i lund.")]
        [DataRow("Ett två tre fyra fem.", "Sex sju åtta nio tio.")]
        [DataRow("Klockan 9.", "Klockan 10.")]
        public void SmaordTillaggStorBokstavOchLangaBytenLarsInte(string fore, string efter)
        {
            using var p = new Provmapp();
            Assert.IsEmpty(Ordlista.Lar(fore, efter));
            Assert.AreEqual(0, Ordlista.Antal);
        }

        [TestMethod]
        public void LitenBokstavTillStorLarsSomNamn()
        {
            using var p = new Provmapp();
            var lart = Ordlista.Lar("Vi ringer kim.", "Vi ringer Kim.");
            Assert.AreEqual(new Ordlista.Andring("kim", "Kim", false), lart.Single());
        }

        [TestMethod]
        public void RattarManTillbakaTasRadenBort()
        {
            using var p = new Provmapp();
            Ordlista.Satt("tråt", "Tråd");
            var lart = Ordlista.Lar("Tråd", "tråt");
            Assert.IsTrue(lart.Single().Borttagen);
            Assert.AreEqual(0, Ordlista.Antal);
            Assert.AreEqual("tråt", Ordlista.Tillampa("tråt"));
        }

        [TestMethod]
        public void NyRadHamnarOverstOchErsatterSammaHorda()
        {
            using var p = new Provmapp();
            Ordlista.Satt("ett", "1");
            Ordlista.Satt("två", "2");
            Ordlista.Satt("ett", "Ett");
            var rader = Ordlista.LasJson(File.ReadAllText(Ordlista.Fil));
            CollectionAssert.AreEqual(new[] { ("ett", "Ett"), ("två", "2") }, rader.ToArray());
        }

        [TestMethod]
        public void FilenLasesOmNarDenAndrasUtifran()
        {
            using var p = new Provmapp();
            Assert.AreEqual("hejsan", Ordlista.Tillampa("hejsan"));
            File.WriteAllText(Ordlista.Fil, "{\"hejsan\": \"Hejsan\"}");
            File.SetLastWriteTimeUtc(Ordlista.Fil, DateTime.UtcNow.AddMinutes(1));
            Assert.AreEqual("Hejsan", Ordlista.Tillampa("hejsan"));
        }

        [TestMethod]
        public void FilensForklaringarTommaOchFelaktigaRaderHoppasOver()
        {
            var rader = Ordlista.LasJson("{ \"_om\": \"förklaring\", // en kommentar\n \"a\": \"b\", \"c\": 1, \" \": \"x\", \"d\": \"  \", \"e\": \" f \", }");
            CollectionAssert.AreEqual(new[] { ("a", "b"), ("e", "f") }, rader.ToArray());
        }

        [TestMethod]
        public void TrasigFilGerTomListaOchLoggas()
        {
            using var p = new Provmapp();
            Assert.IsEmpty(Ordlista.LasJson("{ \"a\": "));
            Assert.IsEmpty(Ordlista.LasJson("[\"a\"]"));
            StringAssert.Contains(p.Loggen, "Ordlistan gick inte att läsa", StringComparison.Ordinal);
        }

        [TestMethod]
        public void TomListaSkapasForstaGangen()
        {
            using var p = new Provmapp();
            Ordlista.Skapa();
            Assert.AreEqual("{}", File.ReadAllText(Ordlista.Fil).Trim());
            Ordlista.Satt("a", "b");
            Ordlista.Skapa();
            Assert.AreEqual(1, Ordlista.Antal);
        }
    }
}
