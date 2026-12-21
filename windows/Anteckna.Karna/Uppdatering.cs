using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Anteckna
{
    /// <summary>
    /// Ny version från GitHub, som i Diktera: Anteckna ser efter själv 20 s efter start, var fjärde timme och när datorn
    /// vaknat. Ett klick på Uppdatera frågar GitHub igen efter den senaste releasen, hämtar programfilen ur den
    /// (Anteckna-x.y.z-Windows-x64.exe) bredvid den som kör, och jämför storleken och kontrollsumman (sha256 som GitHub
    /// räknat fram). Anteckna är en enda fil, så ingen installation behövs: den som kör byter namn till
    /// Anteckna.exe.gammal (Windows låter ett program som kör byta namn), den nya tar dess plats och startas med
    /// --uppdaterad, och den gamla stänger sig. Den nya tar bort den gamla filen. Samtalen och inställningarna ligger i
    /// %LOCALAPPDATA%\Anteckna och %APPDATA%\Anteckna och rörs inte.
    /// ANTECKNA_UPPDATERING_URL pekar på en annan adress än GitHubs (för prov med en egen release).
    /// </summary>
    internal static class Uppdatering
    {
        public static readonly Uri Adress = new("https://api.github.com/repos/SiffraLabs/anteckna/releases/latest");
        public const string Sidan = "https://github.com/SiffraLabs/anteckna/releases/latest";

        public sealed record Release(Version Version, string Sida, Uri? FilUrl, long Storlek, string? Sha256, string? Nytt = null);

        /// <summary>Vad Anteckna gör när en nyare version hittats.</summary>
        public enum Fraga { Visa, VantaTillSamtaletSlutat, Inte }

        static string? EgenAdress => Environment.GetEnvironmentVariable("ANTECKNA_UPPDATERING_URL") is { Length: > 0 } a ? a : null;

        public static Uri KallAdress => EgenAdress is { } a ? new Uri(a) : Adress;

        public static string Version => Data.Version;

        public static async Task<Release?> Hamta(CancellationToken ct)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            return await Hamta(http, KallAdress, ct).ConfigureAwait(false);
        }

        public static async Task<Release?> Hamta(HttpClient http, Uri adress, CancellationToken ct)
        {
            using var fraga = new HttpRequestMessage(HttpMethod.Get, adress);
            fraga.Headers.UserAgent.ParseAdd("Anteckna/" + Version);
            fraga.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var svar = await http.SendAsync(fraga, ct).ConfigureAwait(false);
            svar.EnsureSuccessStatusCode();
            return Tolka(await svar.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }

        /// <summary>Läser GitHubs svar om senaste releasen. Programfilen heter Anteckna-&lt;version&gt;-Windows-x64.exe.
        /// null när taggen inte är en version.</summary>
        public static Release? Tolka(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var rot = doc.RootElement;
            string tagg = Strang(rot, "tag_name") ?? "";
            if (!System.Version.TryParse(tagg.TrimStart('v', 'V'), out var v)) return null;
            string sida = Strang(rot, "html_url") ?? "";
            Uri? url = null;
            string? sha = null;
            long storlek = 0;
            if (rot.TryGetProperty("assets", out var filer) && filer.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in filer.EnumerateArray())
                {
                    string namn = Strang(f, "name") ?? "";
                    if (!namn.StartsWith("Anteckna-", StringComparison.OrdinalIgnoreCase) || !namn.EndsWith("-Windows-x64.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    url = Uri.TryCreate(Strang(f, "browser_download_url"), UriKind.Absolute, out var u) ? u : null;
                    storlek = f.TryGetProperty("size", out var s) && s.TryGetInt64(out long sl) ? sl : 0;
                    string dig = Strang(f, "digest") ?? "";
                    if (dig.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = dig[7..].ToUpperInvariant();
                    break;
                }
            }
            return new Release(v, sida, url, storlek, sha, ForstaMeningen(Strang(rot, "body")));
        }

        static string? Strang(JsonElement e, string namn) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(namn, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        /// <summary>Releasens första stycke som inte är en rubrik eller en lista: meningen om vad versionen gör.</summary>
        static string? ForstaMeningen(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            foreach (string rad in text.Replace("\r", "", StringComparison.Ordinal).Split('\n'))
            {
                string r = rad.Trim();
                if (r.Length == 0 || r.StartsWith('#') || r.StartsWith('*') || r.StartsWith('-') || r.StartsWith("<!--", StringComparison.Ordinal)
                    || r.Contains("://", StringComparison.Ordinal)) continue;
                return r.Length > 220 ? r[..217] + "…" : r;
            }
            return null;
        }

        public static bool ArNyare(Release? r) => r != null && System.Version.TryParse(Version, out var nu) && r.Version > nu;

        /// <summary>Den som GitHub säger är senaste vid klicket, om den har en programfil och inte är äldre än den som visades.</summary>
        public static Release Senaste(Release sparad, Release? farsk) =>
            farsk != null && farsk.FilUrl != null && farsk.Version >= sparad.Version ? farsk : sparad;

        /// <summary>En nyare version finns: rutan visas när du själv sökt. Annars inte om du sagt Senare till samma version
        /// det senaste dygnet eller om rutan redan visar den, och pågår ett samtal väntar den tills det är slut.</summary>
        public static Fraga Beslut(bool manuell, string ny, string senareVersion, DateTime senareTid, DateTime nu, string? visar, bool antecknar)
        {
            if (manuell) return Fraga.Visa;
            if (senareVersion == ny && nu - senareTid < TimeSpan.FromDays(1)) return Fraga.Inte;
            if (visar == ny) return Fraga.Inte;
            return antecknar ? Fraga.VantaTillSamtaletSlutat : Fraga.Visa;
        }

        static string Exe => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Anteckna.exe");

        /// <summary>Går det att byta programfilen där den ligger (mappen går att skriva i)?</summary>
        public static bool KanByta
        {
            get
            {
                if (Path.GetDirectoryName(Exe) is not { Length: > 0 } mapp) return false;
                string prov = Path.Combine(mapp, ".anteckna-prov");
                try
                {
                    File.WriteAllText(prov, "");
                    File.Delete(prov);
                    return true;
                }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        /// <summary>Hämtar programfilen till Anteckna.exe.ny bredvid den som kör och kontrollerar den. framsteg får 0–1.</summary>
        public static async Task<string> HamtaFil(Release r, Action<double> framsteg, CancellationToken ct)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            string fil = Exe + ".ny";
            await HamtaFil(http, r, fil, framsteg, ct).ConfigureAwait(false);
            return fil;
        }

        /// <summary>Hämtar programfilen till fil och kontrollerar storleken och kontrollsumman mot GitHubs. Stämmer de
        /// inte tas filen bort och det blir ett InvalidDataException; programmet byts aldrig mot en fil som inte stämmer.</summary>
        public static async Task HamtaFil(HttpClient http, Release r, string fil, Action<double> framsteg, CancellationToken ct)
        {
            if (r.FilUrl == null) throw new InvalidOperationException("Releasen har ingen programfil");
            if (r.FilUrl.Scheme != Uri.UriSchemeHttps && EgenAdress == null)
                throw new InvalidOperationException("Programfilen ska hämtas över https");
            using var fraga = new HttpRequestMessage(HttpMethod.Get, r.FilUrl);
            fraga.Headers.UserAgent.ParseAdd("Anteckna/" + Version);
            using var svar = await http.SendAsync(fraga, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            svar.EnsureSuccessStatusCode();
            long total = svar.Content.Headers.ContentLength ?? r.Storlek;
            long har = 0;
            string summa;
            var ut = File.Create(fil);
            await using (ut.ConfigureAwait(false))
            {
                var inn = await svar.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using (inn.ConfigureAwait(false))
                {
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buf = new byte[1 << 16];
                    int n;
                    while ((n = await inn.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                    {
                        await ut.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                        sha.AppendData(buf, 0, n);
                        har += n;
                        if (total > 0) framsteg(Math.Min(1, (double)har / total));
                    }
                    summa = Convert.ToHexString(sha.GetHashAndReset());
                }
            }
            if (Fel(har, r.Storlek, summa, r.Sha256) is { } fel)
            {
                TaBort(fil);
                throw new InvalidDataException(fel);
            }
            Logg.Skriv($"Uppdatering: hämtade {r.Version.ToString(3)}, {har} byte, sha256 stämmer med GitHub");
        }

        /// <summary>Varför den hämtade filen inte får användas, eller null när storleken och kontrollsumman stämmer.</summary>
        public static string? Fel(long har, long storlek, string summa, string? sha256) =>
            storlek > 0 && har != storlek ? $"Fel storlek: {har} av {storlek} byte"
            : sha256 == null ? "GitHub gav ingen kontrollsumma"
            : !string.Equals(summa, sha256, StringComparison.OrdinalIgnoreCase) ? "Kontrollsumman stämmer inte" : null;

        static void TaBort(string fil)
        {
            try { File.Delete(fil); }
            catch (IOException e) { Logg.Skriv($"Uppdatering: {Path.GetFileName(fil)} gick inte att ta bort: {e.Message}"); }
            catch (UnauthorizedAccessException e) { Logg.Skriv($"Uppdatering: {Path.GetFileName(fil)} gick inte att ta bort: {e.Message}"); }
        }

        /// <summary>Byter programfilen mot den hämtade och startar den nya. Den som anropar avslutar sedan Anteckna.</summary>
        public static void Byt(string ny)
        {
            string exe = Exe, gammal = exe + ".gammal";
            if (File.Exists(gammal)) File.Delete(gammal);
            File.Move(exe, gammal);
            try { File.Move(ny, exe); }
            catch (IOException) { File.Move(gammal, exe); throw; }
            catch (UnauthorizedAccessException) { File.Move(gammal, exe); throw; }
            using var p = Process.Start(new ProcessStartInfo(exe, "--uppdaterad") { UseShellExecute = false });
        }

        /// <summary>Efter en uppdatering: den gamla filen tas bort när den gamla processen släppt den (högst tio sekunder).</summary>
        public static void StadaGammal()
        {
            string gammal = Exe + ".gammal", ny = Exe + ".ny";
            for (int i = 0; ; i++)
            {
                try
                {
                    if (File.Exists(gammal)) File.Delete(gammal);
                    if (File.Exists(ny)) File.Delete(ny);
                    return;
                }
                catch (IOException e) when (i >= 19) { Logg.Skriv("Uppdatering: den gamla filen gick inte att ta bort: " + e.Message); return; }
                catch (UnauthorizedAccessException e) when (i >= 19) { Logg.Skriv("Uppdatering: den gamla filen gick inte att ta bort: " + e.Message); return; }
                catch (IOException) { Thread.Sleep(500); }
                catch (UnauthorizedAccessException) { Thread.Sleep(500); }
            }
        }
    }
}
