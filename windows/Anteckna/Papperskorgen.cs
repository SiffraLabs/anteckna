using System.IO;

namespace Anteckna
{
    /// <summary>Raderade samtal läggs i Windows Papperskorg, så att det går att ångra där.</summary>
    internal static class Papperskorgen
    {
        /// <summary>Samtalets mapp (ljudet och utskriften) flyttas till Papperskorgen. Nej när samtalet inte finns eller
        /// pågår.</summary>
        public static bool Radera(string id)
        {
            if (Samtal.MappFor(id) is not { } mapp || !Directory.Exists(mapp) || Samtal.Oppna(id) is { Pagar: true }) return false;
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(mapp,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            return !Directory.Exists(mapp);
        }
    }
}
