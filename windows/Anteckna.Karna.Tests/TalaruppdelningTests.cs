using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Anteckna.Prov
{
    [TestClass]
    internal sealed class TalaruppdelningTests
    {
        const int Hz = 16000;

        static Yttrande Y(string kanal, double start, double slut) => new() { Kanal = kanal, Start = start, Slut = slut, Text = "x" };

        /// <summary>Två röster i mikrofonen: röst 0 starkt de första tio sekunderna, röst 1 svagare sedan.</summary>
        static readonly List<Rostdel> TvaIMikrofonen = [new(0, 4, 0), new(4.5f, 9.5f, 0), new(10, 16, 1), new(16.5f, 24, 1)];

        [TestMethod]
        public async Task SamtalIMikrofonenMedTvaOlikaRosterFarTvaTalare()
        {
            using var p = new Provmapp();
            var s = Provmapp.Avslutat(Y("mik", 0.5, 9.5), Y("mik", 11, 15), Y("mik", 16.5, 23.5));
            var motor = new Rostmotor(TvaIMikrofonen, olika: true);
            int personer = await Talaruppdelning.DelaSjalv(s.Id, motor, (_, _) => { }, CancellationToken.None);
            Assert.AreEqual(2, personer);
            var l = Samtal.Oppna(s.Id);
            Assert.AreEqual(2, l?.Personer);
            Assert.AreEqual("mik, andra1, andra1", string.Join(", ", l?.Yttranden.Select(y => y.Talare) ?? []));
            Assert.AreEqual("Andra", l?.TalareLista.Single(t => t.Id == "andra1").Namn);
            Assert.AreEqual(1, motor.Forberedd);
        }

        [TestMethod]
        public async Task SamtalIMikrofonenMedEnRostDeladITvaBlirEnTalare()
        {
            using var p = new Provmapp();
            var s = Provmapp.Avslutat(Y("mik", 0.5, 9.5), Y("mik", 11, 15), Y("mik", 16.5, 23.5));
            int personer = await Talaruppdelning.DelaSjalv(s.Id, new Rostmotor(TvaIMikrofonen, olika: false), (_, _) => { }, CancellationToken.None);
            Assert.AreEqual(1, personer);
            var l = Samtal.Oppna(s.Id);
            Assert.AreEqual(1, l?.Personer);
            Assert.IsTrue(l?.Yttranden.All(y => y.Talare == null));
        }

        [TestMethod]
        public async Task ValjerDuSjalvUnderTidenGallerDitt()
        {
            using var p = new Provmapp();
            var s = Provmapp.Avslutat(Y("mik", 0.5, 9.5), Y("mik", 11, 15), Y("mik", 16.5, 23.5));
            var motor = new Rostmotor(TvaIMikrofonen, olika: true)
            {
                UnderTiden = () =>
                {
                    var o = Samtal.Oppna(s.Id);
                    o?.Personer = 3;
                    o?.Spara();
                },
            };
            Assert.AreEqual(0, await Talaruppdelning.DelaSjalv(s.Id, motor, (_, _) => { }, CancellationToken.None));
            Assert.AreEqual(3, Samtal.Oppna(s.Id)?.Personer);
        }

        [TestMethod]
        public void SamtalSomInteDelasAvSigSjalva()
        {
            using var p = new Provmapp();
            Assert.IsTrue(Talaruppdelning.KanDelaSjalv(Provmapp.Avslutat(Y("mik", 0, 10), Y("mik", 11, 21))));
            Assert.IsFalse(Talaruppdelning.KanDelaSjalv(new Samtal { Yttranden = [Y("mik", 0, 10), Y("ljud", 11, 21)] }), "datorns ljud skiljer redan");
            Assert.IsFalse(Talaruppdelning.KanDelaSjalv(new Samtal { Yttranden = [Y("mik", 0, 9), Y("mik", 11, 21)] }), "under 20 sekunders tal");
            Assert.IsFalse(Talaruppdelning.KanDelaSjalv(new Samtal { Yttranden = [Y("mik", 0, 30)] }), "ett enda yttrande");
            Assert.IsFalse(Talaruppdelning.KanDelaSjalv(new Samtal { Personer = 2, Yttranden = [Y("mik", 0, 10), Y("mik", 11, 21)] }), "talarna valda");
            Assert.IsFalse(Talaruppdelning.KanDelaSjalv(new Samtal { Pagar = true, Yttranden = [Y("mik", 0, 10), Y("mik", 11, 21)] }), "pågår");
        }

        [TestMethod]
        public async Task TrePersonerMedDatornsLjudDelarDatornsLjudITva()
        {
            using var p = new Provmapp();
            var s = Provmapp.Avslutat(Y("mik", 0, 2), Y("ljud", 3, 5), Y("ljud", 12, 14));
            var motor = new Rostmotor([new(2.5f, 6, 7), new(11, 15, 4)], olika: true);
            await Talaruppdelning.Dela(s.Id, 3, motor, (_, _) => { }, CancellationToken.None);
            var l = Samtal.Oppna(s.Id);
            Assert.AreEqual(3, l?.Personer);
            CollectionAssert.AreEqual(new[] { null, "ljud", "andra2" }, l?.Yttranden.Select(y => y.Talare).ToArray());
            Assert.AreEqual("Andra 2", l?.TalareLista.Single(t => t.Id == "andra2").Namn);
            Assert.AreEqual(2, motor.Antal.Single());
        }

        [TestMethod]
        public async Task EnPersonTarBortUppdelningen()
        {
            using var p = new Provmapp();
            var s = Provmapp.Avslutat(Y("mik", 0, 2), Y("mik", 3, 5));
            s.Yttranden.ForEach(y => y.Talare = "andra1");
            s.Spara();
            var motor = new Rostmotor([], olika: true);
            await Talaruppdelning.Dela(s.Id, 1, motor, (_, _) => { }, CancellationToken.None);
            var l = Samtal.Oppna(s.Id);
            Assert.AreEqual(1, l?.Personer);
            Assert.IsTrue(l?.Yttranden.All(y => y.Talare == null));
            Assert.AreEqual(0, motor.Forberedd);
        }

        [TestMethod]
        public async Task PagandeSamtalDelasInte()
        {
            using var p = new Provmapp();
            var s = Samtal.Nytt("Sami");
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
                Talaruppdelning.Dela(s.Id, 2, new Rostmotor([], olika: true), (_, _) => { }, CancellationToken.None));
        }

        [TestMethod]
        [DataRow(false, 1, null, 0)]
        [DataRow(false, 3, "mik", 3)]
        [DataRow(true, 2, null, 0)]
        [DataRow(true, 4, "ljud", 3)]
        public void KanalenSomDelas(bool ljudHarTal, int personer, string? kanal, int antal)
        {
            var s = new Samtal { Yttranden = ljudHarTal ? [Y("mik", 0, 1), Y("ljud", 2, 3)] : [Y("mik", 0, 1)] };
            var delas = Talaruppdelning.Delas(s, personer);
            if (kanal == null) Assert.IsEmpty(delas);
            else Assert.AreEqual((kanal, antal), delas.Single());
        }

        [TestMethod]
        public void YttrandeIEnPausFarDenNarmasteRosten()
        {
            var s = new Samtal { Yttranden = [Y("mik", 5.1, 5.8)] };
            var nya = new Dictionary<Yttrande, string>();
            var ljud = Signal(10, (0, 5, 0.5f), (6, 10, 0.1f));
            Talaruppdelning.Tilldela(s, "mik", ljud, Hz, [new(0, 5, 0), new(6, 10, 1)], nya, []);
            Assert.AreEqual("mik", nya[s.Yttranden[0]]);
        }

        [TestMethod]
        public void RostSomKnappsHorsGerIngenKvot()
        {
            Assert.IsNull(Talaruppdelning.Avtrycksdelar([new(0, 30, 0), new(30, 34, 1)]), "under 5 s");
            Assert.IsNull(Talaruppdelning.Avtrycksdelar([new(0, 80, 0), new(80, 86, 1)]), "under 8 %");
            Assert.IsNull(Talaruppdelning.Avtrycksdelar([new(0, 10, 0), new(10, 20, 0), new(20, 30, 1)]), "en del i en röst");
            Assert.IsNull(Talaruppdelning.Avtrycksdelar([new(0, 10, 0)]), "en röst");
            var valda = Talaruppdelning.Avtrycksdelar(TvaIMikrofonen);
            Assert.IsNotNull(valda);
            Assert.AreEqual(new Rostdel(4.5f, 9.5f, 0), valda[0][0]);
        }

        [TestMethod]
        public void KvotenSkiljerTvaPersonerFranEn()
        {
            List<float[]> a = [Talaruppdelning.Norm([1, 0.1f]), Talaruppdelning.Norm([1, 0.15f])];
            List<float[]> b = [Talaruppdelning.Norm([0.1f, 1]), Talaruppdelning.Norm([0.15f, 1])];
            Assert.IsLessThan(Talaruppdelning.TvaRoster, Talaruppdelning.Kvot(a, b) ?? 1);
            Assert.IsGreaterThan(Talaruppdelning.TvaRoster, Talaruppdelning.Kvot(a, a) ?? 0);
            Assert.IsNull(Talaruppdelning.Kvot(a, [b[0]]));
            CollectionAssert.AreEqual(new float[] { 0, 0 }, Talaruppdelning.Norm([0, 0]));
        }

        /// <summary>Ljud med en jämn ton per bit: (från s, till s, styrka).</summary>
        static float[] Signal(int sekunder, params (int Fran, int Till, float Styrka)[] bitar)
        {
            var ljud = new float[sekunder * Hz];
            foreach (var (fran, till, styrka) in bitar)
                for (int i = fran * Hz; i < till * Hz; i++) ljud[i] = i % 2 == 0 ? styrka : -styrka;
            return ljud;
        }

        /// <summary>En påhittad röstmotor: delarna står i provet, avtrycken är lika eller olika per röst.</summary>
        sealed class Rostmotor(List<Rostdel> delar, bool olika) : IRostmotor
        {
            public int Forberedd { get; private set; }
            public List<int> Antal { get; } = [];
            public Action? UnderTiden { get; init; }

            public Task Forbered(Action<double> framsteg, CancellationToken ct)
            {
                Forberedd++;
                return Task.CompletedTask;
            }

            public (float[] Ljud, int Hz) LasWav(string fil) => (Signal(25, (0, 10, 0.5f), (10, 25, 0.1f)), Hz);

            public List<Rostdel> Dela(float[] ljud, int antal, Action<double> framsteg)
            {
                Antal.Add(antal);
                framsteg(1);
                UnderTiden?.Invoke();
                return delar;
            }

            public List<float[]> Avtryck(float[] ljud, int hz, IReadOnlyList<Rostdel> valda) =>
                valda.Select(d => olika && d.Rost == 1 ? new[] { 0.1f, 1 } : new[] { 1, 0.1f }).ToList();
        }
    }
}
