using System;
using System.IO;
using System.Security;

namespace Anteckna
{
    /// <summary>Starta med Windows: Anteckna i HKCU\...\Run, som Diktera. Pekar på den fil som kör nu.</summary>
    internal static class Autostart
    {
        const string Nyckel = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string Rad => "\"" + (Environment.ProcessPath ?? "") + "\"";

        public static bool Pa
        {
            get
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Nyckel);
                return k?.GetValue("Anteckna") is string v && v.Length > 0;
            }
            set
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Nyckel);
                if (value) k.SetValue("Anteckna", Rad); else k.DeleteValue("Anteckna", false);
                Logg.Skriv("Starta med Windows: " + (value ? "på" : "av"));
            }
        }

        /// <summary>Är Starta med Windows på? Går registret inte att läsa loggas det och svaret blir nej.</summary>
        public static bool Lage()
        {
            try { return Pa; }
            catch (SecurityException e) { Logg.Skriv("Starta med Windows gick inte att läsa: " + e.Message); }
            catch (UnauthorizedAccessException e) { Logg.Skriv("Starta med Windows gick inte att läsa: " + e.Message); }
            catch (IOException e) { Logg.Skriv("Starta med Windows gick inte att läsa: " + e.Message); }
            return false;
        }

        /// <summary>Slår på eller av. Går det inte loggas det, och Lage() säger hur det blev.</summary>
        public static void Satt(bool pa)
        {
            try { Pa = pa; }
            catch (SecurityException e) { Logg.Skriv("Starta med Windows gick inte att ändra: " + e.Message); }
            catch (UnauthorizedAccessException e) { Logg.Skriv("Starta med Windows gick inte att ändra: " + e.Message); }
            catch (IOException e) { Logg.Skriv("Starta med Windows gick inte att ändra: " + e.Message); }
        }

        /// <summary>Efter en uppdatering eller en flytt: raden pekar på den fil som kör.</summary>
        public static void Rata()
        {
            if (Lage()) Satt(true);
        }
    }
}
