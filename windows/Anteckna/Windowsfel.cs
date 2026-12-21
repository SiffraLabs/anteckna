using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Anteckna
{
    /// <summary>Svaren från Windows när ett anrop inte gick: felet loggas, så att det syns i anteckna.log varför till
    /// exempel ett fönster saknar rundade hörn. Anteckna fortsätter som förut.</summary>
    internal static class Windowsfel
    {
        /// <summary>Det senaste felet från ett anrop med SetLastError, som text.</summary>
        public static string Text()
        {
            int kod = Marshal.GetLastPInvokeError();
            return kod == 0 ? "Windows sa nej utan att ange något fel"
                : $"{new Win32Exception(kod).Message} ({kod.ToString(CultureInfo.InvariantCulture)})";
        }

        /// <summary>Loggar när anropet inte lyckades (ett HRESULT under noll).</summary>
        public static void Hresult(int hr, string vad)
        {
            if (hr < 0) Logg.Skriv($"{vad} gick inte: 0x{hr.ToString("X8", CultureInfo.InvariantCulture)}");
        }

        /// <summary>Loggar när anropet svarade nej, med felet från Windows.</summary>
        public static void Ok(bool ok, string vad)
        {
            if (!ok) Logg.Skriv($"{vad} gick inte: {Text()}");
        }
    }
}
