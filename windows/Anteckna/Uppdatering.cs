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
        public const string Adress = "https://api.github.com/repos/SiffraLabs/anteckna/releases/latest";
        public const string Sidan = "https://github.com/SiffraLabs/anteckna/releases/latest";

        public sealed record Release(Version Version, string Sida, string? FilUrl, long Storlek, string? Sha256, string? Nytt = null);

        public static string KallAdress => Environment.GetEnvironmentVariable("ANTECKNA_UPPDATERING_URL") ?? Adress;

        public static string Version =>
            typeof(Uppdatering).Assembly.GetName().Version is { } v ? v.ToString(3) : "0.0.0";

        public static async Task<Release?> Hamta(CancellationToken ct)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Anteckna/" + Version);
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return Tolka(await http.GetStringAsync(KallAdress, ct));
        }

        /// <summary>Läser GitHubs svar om senaste releasen. Programfilen heter Anteckna-&lt;version&gt;-Windows-x64.exe.</summary>
        public static Release? Tolka(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var rot = doc.RootElement;
            string tagg = rot.TryGetProperty("tag_name", out var tg) ? tg.GetString() ?? "" : "";
            if (!System.Version.TryParse(tagg.TrimStart('v', 'V'), out var v)) return null;
            string sida = rot.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "";
            string? url = null, sha = null;
            long storlek = 0;
            if (rot.TryGetProperty("assets", out var filer) && filer.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in filer.EnumerateArray())
                {
                    string namn = f.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (!namn.StartsWith("Anteckna-", StringComparison.OrdinalIgnoreCase) || !namn.EndsWith("-Windows-x64.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    url = f.TryGetProperty("browser_download_url", out var b) ? b.GetString() : null;
                    storlek = f.TryGetProperty("size", out var s) && s.TryGetInt64(out long sl) ? sl : 0;
                    string dig = f.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
                    if (dig.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = dig.Substring(7).ToLowerInvariant();
                    break;
                }
            }
            string? nytt = rot.TryGetProperty("body", out var bd) && bd.ValueKind == JsonValueKind.String ? ForstaMeningen(bd.GetString()) : null;
            return new Release(v, sida, url, storlek, sha, nytt);
        }

        /// <summary>Releasens första stycke som inte är en rubrik eller en lista: meningen om vad versionen gör.</summary>
        static string? ForstaMeningen(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            foreach (string rad in text.Replace("\r", "").Split('\n'))
            {
                string r = rad.Trim();
                if (r.Length == 0 || r.StartsWith('#') || r.StartsWith('*') || r.StartsWith('-') || r.StartsWith("<!--") || r.Contains("://")) continue;
                return r.Length > 220 ? r[..217] + "…" : r;
            }
            return null;
        }

        public static bool ArNyare(Release? r) => r != null && System.Version.TryParse(Version, out var nu) && r.Version > nu;

        /// <summary>Den som GitHub säger är senaste vid klicket, om den har en programfil och inte är äldre än den som visades.</summary>
        public static Release Senaste(Release sparad, Release? farsk) =>
            farsk != null && farsk.FilUrl != null && farsk.Version >= sparad.Version ? farsk : sparad;

        static string Exe => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Anteckna.exe");

        /// <summary>Går det att byta programfilen där den ligger (mappen går att skriva i)?</summary>
        public static bool KanByta
        {
            get
            {
                try
                {
                    string prov = Path.Combine(Path.GetDirectoryName(Exe)!, ".anteckna-prov");
                    File.WriteAllText(prov, "");
                    File.Delete(prov);
                    return true;
                }
                catch (Exception) { return false; }
            }
        }

        /// <summary>Hämtar programfilen till Anteckna.exe.ny bredvid den som kör och kontrollerar den. framsteg får 0–1.</summary>
        public static async Task<string> HamtaFil(Release r, Action<double> framsteg, CancellationToken ct)
        {
            if (r.FilUrl == null) throw new InvalidOperationException("Releasen har ingen programfil");
            if (!r.FilUrl.StartsWith("https://", StringComparison.Ordinal) && Environment.GetEnvironmentVariable("ANTECKNA_UPPDATERING_URL") == null)
                throw new InvalidOperationException("Programfilen ska hämtas över https");
            string fil = Exe + ".ny";
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Anteckna/" + Version);
            using var svar = await http.GetAsync(r.FilUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            svar.EnsureSuccessStatusCode();
            long total = svar.Content.Headers.ContentLength ?? r.Storlek;
            using (var ut = File.Create(fil))
            using (var inn = await svar.Content.ReadAsStreamAsync(ct))
            using (var sha = SHA256.Create())
            {
                var buf = new byte[1 << 16];
                long har = 0;
                int n;
                while ((n = await inn.ReadAsync(buf, ct)) > 0)
                {
                    await ut.WriteAsync(buf.AsMemory(0, n), ct);
                    sha.TransformBlock(buf, 0, n, null, 0);
                    har += n;
                    if (total > 0) framsteg(Math.Min(1, (double)har / total));
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                string summa = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
                string? fel = r.Storlek > 0 && har != r.Storlek ? $"Fel storlek: {har} av {r.Storlek} byte"
                    : r.Sha256 == null ? "GitHub gav ingen kontrollsumma"
                    : summa != r.Sha256 ? "Kontrollsumman stämmer inte" : null;
                if (fel != null)
                {
                    ut.Close();
                    try { File.Delete(fil); } catch (Exception) { }
                    throw new InvalidDataException(fel);
                }
                Logg.Skriv($"Uppdatering: hämtade {r.Version.ToString(3)}, {har} byte, sha256 stämmer med GitHub");
            }
            return fil;
        }

        /// <summary>Byter programfilen mot den hämtade och startar den nya. Den som anropar avslutar sedan Anteckna.</summary>
        public static void Byt(string ny)
        {
            string exe = Exe, gammal = exe + ".gammal";
            if (File.Exists(gammal)) File.Delete(gammal);
            File.Move(exe, gammal);
            try { File.Move(ny, exe); }
            catch (Exception) { File.Move(gammal, exe); throw; }
            Process.Start(new ProcessStartInfo(exe, "--uppdaterad") { UseShellExecute = false });
        }

        /// <summary>Efter en uppdatering: den gamla filen tas bort när den gamla processen släppt den.</summary>
        public static void StadaGammal()
        {
            string gammal = Exe + ".gammal", ny = Exe + ".ny";
            for (int i = 0; i < 20; i++)
            {
                try
                {
                    if (File.Exists(gammal)) File.Delete(gammal);
                    if (File.Exists(ny)) File.Delete(ny);
                    return;
                }
                catch (Exception) { Thread.Sleep(500); }
            }
        }
    }
}
