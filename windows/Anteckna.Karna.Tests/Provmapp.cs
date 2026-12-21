using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DiscoverInternals]
[assembly: DoNotParallelize]

namespace Anteckna.Prov
{
    /// <summary>En tom mapp per prov för samtalen, ordlistan och loggen, som tas bort efteråt. Inget prov rör de riktiga
    /// samtalen eller inställningarna.</summary>
    internal sealed class Provmapp : IDisposable
    {
        public Provmapp()
        {
            Mapp = Directory.CreateTempSubdirectory("anteckna-prov-").FullName;
            Samtal.Rot = Path.Combine(Mapp, "samtal");
            Ordlista.Fil = Path.Combine(Mapp, "ordlista.json");
            Logg.Fil = Path.Combine(Mapp, "anteckna.log");
        }

        public string Mapp { get; }

        /// <summary>Det som loggats under provet.</summary>
        public string Loggen => File.Exists(Path.Combine(Mapp, "anteckna.log")) ? File.ReadAllText(Path.Combine(Mapp, "anteckna.log")) : "";

        /// <summary>Ett avslutat samtal på disken med yttrandena, som i en mapp efter en inspelning.</summary>
        public static Samtal Avslutat(params Yttrande[] yttranden)
        {
            var s = Samtal.Nytt("Sami");
            s.Pagar = false;
            s.LangdS = 125;
            s.Yttranden.AddRange(yttranden);
            s.Spara();
            return s;
        }

        public void Dispose() => Directory.Delete(Mapp, true);
    }
}
