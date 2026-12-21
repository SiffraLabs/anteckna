using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Anteckna.Prov
{
    [TestClass]
    internal sealed class TaldelareTests
    {
        /// <summary>Det Taldelare skickat vidare till talmotorn.</summary>
        sealed class Motorn
        {
            public List<Yttrande> Borjade { get; } = [];
            public int Ramar { get; private set; }
            public int Slutade { get; private set; }

            public Taldelare Delare(string kanal = "mik") =>
                new(kanal, Borjade.Add, b => { Assert.HasCount(Taldelare.Ram * 2, b); Ramar++; }, () => Slutade++);
        }

        /// <summary>Ljud i sekunder: tystnad (0) eller en ton med styrkan (0–1).</summary>
        static short[] Ljud(params (double Sekunder, double Styrka)[] bitar)
        {
            var ut = new List<short>();
            foreach (var (sekunder, styrka) in bitar)
                for (int i = 0; i < (int)Math.Round(sekunder * Taldelare.Hz); i++)
                    ut.Add((short)(i % 2 == 0 ? styrka * 32767 : -styrka * 32767));
            return ut.ToArray();
        }

        [TestMethod]
        public void TystnadGerIngetYttrande()
        {
            var m = new Motorn();
            var d = m.Delare();
            d.Skriv(Ljud((3, 0)));
            Assert.IsEmpty(m.Borjade);
            Assert.IsFalse(d.HarTal);
            Assert.AreEqual(0f, d.Niva);
        }

        [TestMethod]
        public void TalMedTystnadRuntBlirEttYttrandeMed300MsFore()
        {
            var m = new Motorn();
            var d = m.Delare("ljud");
            d.Skriv(Ljud((1, 0), (2, 0.3), (2, 0)));
            var y = m.Borjade.Single();
            Assert.AreEqual("ljud", y.Kanal);
            Assert.AreEqual(0.76, y.Start, 1e-9, "tre ramar över gränsen, och 15 ramar (300 ms) före skickas med");
            Assert.AreEqual(3.0, y.Slut, 1e-9, "slutet är där tystnaden började");
            Assert.AreEqual(1, m.Slutade);
            Assert.AreEqual(15 + (190 - 53), m.Ramar, "ramarna före och varje ram tills 800 ms tystnad hörts");
            Assert.IsTrue(d.HarTal);
            Assert.IsFalse(d.ITal);
        }

        [TestMethod]
        public void NivanFoljerLjudet()
        {
            var d = new Motorn().Delare();
            d.Skriv(Ljud((0.5, 0.3)));
            Assert.IsGreaterThan(0.9f, d.Niva);
            d.Skriv(Ljud((0.5, 0)));
            Assert.AreEqual(0f, d.Niva);
        }

        [TestMethod]
        public void LangtTalDelasVidForstaPausenEfter30Sekunder()
        {
            var m = new Motorn();
            var d = m.Delare();
            d.Skriv(Ljud((20, 0.3), (0.2, 0), (12, 0.3), (0.2, 0), (8, 0.3)));
            d.Stoppa();
            Assert.HasCount(2, m.Borjade);
            Assert.AreEqual(32.2, m.Borjade[0].Slut, 1e-9, "pausen vid 20 s delar inte, pausen vid 32 s gör det");
            Assert.IsGreaterThan(32.2, m.Borjade[1].Start);
            Assert.AreEqual(2, m.Slutade);
        }

        [TestMethod]
        public void TalUtanPausDelasEfter45Sekunder()
        {
            var m = new Motorn();
            var d = m.Delare();
            d.Skriv(Ljud((50, 0.3)));
            d.Stoppa();
            Assert.HasCount(2, m.Borjade);
            Assert.AreEqual(0, m.Borjade[0].Start, 1e-9);
            Assert.AreEqual(45.08, m.Borjade[0].Slut, 1e-9);
            Assert.AreEqual(50, m.Borjade[1].Slut, 1e-9);
        }

        [TestMethod]
        public void StoppAvslutarYttrandetSomPagar()
        {
            var m = new Motorn();
            var d = m.Delare();
            d.Skriv(Ljud((1, 0), (1, 0.3)));
            Assert.IsTrue(d.ITal);
            d.Stoppa();
            Assert.IsFalse(d.ITal);
            Assert.AreEqual(2.0, m.Borjade.Single().Slut, 1e-9);
            d.Stoppa();
            Assert.AreEqual(1, m.Slutade);
        }

        [TestMethod]
        public void LjudetKanKommaIBitarAvVilkenStorlekSomHelst()
        {
            var ljud = Ljud((1, 0), (2, 0.3), (1, 0), (1, 0.2), (2, 0));
            var hela = new Motorn();
            hela.Delare().Skriv(ljud);
            var bitar = new Motorn();
            var d = bitar.Delare();
            for (int i = 0; i < ljud.Length; i += 77) d.Skriv(ljud.AsSpan(i, Math.Min(77, ljud.Length - i)));
            CollectionAssert.AreEqual(hela.Borjade.Select(y => (y.Start, y.Slut)).ToArray(), bitar.Borjade.Select(y => (y.Start, y.Slut)).ToArray());
            Assert.HasCount(2, hela.Borjade);
            Assert.AreEqual(hela.Ramar, bitar.Ramar);
        }
    }
}
