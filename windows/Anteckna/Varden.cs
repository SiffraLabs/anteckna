using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Anteckna
{
    /// <summary>
    /// Anteckna vid klockan. Startar och stoppar en anteckning när du trycker Ctrl+Alt+A eller väljer det i menyn,
    /// aldrig av sig självt. Under samtalet syns panelen till höger; efteråt öppnas fönstret med samtalet. Högerklick på
    /// ikonen ger menyn (som Dikteras), och Anteckna ser själv efter en ny version på GitHub.
    /// </summary>
    internal sealed class Varden : ApplicationContext
    {
        static readonly TimeSpan KollaVar = TimeSpan.FromHours(4);

        readonly Installningar inst = Installningar.Las();
        readonly Motorn motorn;
        readonly NotifyIcon ikon;
        readonly Menyn menyn;
        readonly Notis notis = new();
        readonly Snabbtangent tangent;
        readonly Control ui = new();
        readonly string[]? prov;
        readonly string? bildmapp = Environment.GetEnvironmentVariable("ANTECKNA_BILD");
        readonly CancellationTokenSource cts = new();
        readonly SemaphoreSlim kollaNu = new(0);
        readonly FileSystemWatcher vakt = new();

        Fonstret? fonstret;
        Installningsfonster? installningar;
        Panelen? panelen;
        Samtal? samtal;
        Stopwatch? klocka;
        Kanal? mik, ljud;
        Motorklient? kMik, kLjud;
        System.Windows.Forms.Timer? takt;
        bool stoppar;
        string? visat;

        Uppdatering.Release? release;
        double? uppdaterar;       // 0–1 medan den nya versionen hämtas
        int soker;
        bool rutanVantar;         // en ny version hittades under ett samtal: rutan visas när det är slut

        /// <summary>Talaruppdelningar som pågår: samtalets id, vad som görs och hur långt det kommit.</summary>
        readonly Dictionary<string, (string Text, double P)> delas = new();
        MikProv? mikprov;

        /// <summary>WinForms stänger Varden när programmet avslutas, och Program.Main gör det igen.</summary>
        bool stangd;

        public Varden(string[]? prov, string? visa, bool uppdaterad, string? bilder)
        {
            this.prov = prov;
            ui.CreateControl();
            motorn = new Motorn(inst);
            Ordlista.Skapa();

            menyn = new Menyn(MenyData());
            menyn.Klickad += MenyVal;
            notis.Hamta += Uppdatera;
            notis.Senare += () =>
            {
                if (release == null) return;
                inst.SenareVersion = release.Version.ToString(3);
                inst.SenareTid = DateTime.UtcNow;
                inst.Spara();
            };

            ikon = new NotifyIcon { Icon = Ikoner.Redo, Text = "Anteckna · Redo · Ctrl+Alt+A startar", Visible = true };
            ikon.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Right) VaxlaMenyn(Cursor.Position);
                else if (e.Button == MouseButtons.Left) Visa(null);
            };

            tangent = new Snabbtangent();
            tangent.Tryckt += Vaxla;
            if (!tangent.Registrera() && Data.Prov == null)
                ikon.ShowBalloonTip(6000, "Ctrl+Alt+A är upptaget", "Ett annat program använder Ctrl+Alt+A. Starta från menyn vid klockan.", ToolTipIcon.Info);

            try
            {
                Directory.CreateDirectory(Samtal.Rot);
                vakt.Path = Samtal.Rot;
                vakt.IncludeSubdirectories = true;
                vakt.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite;
                vakt.Changed += (_, e) => Andrat(e.FullPath);
                vakt.Created += (_, e) => Andrat(e.FullPath);
                vakt.Deleted += (_, e) => Andrat(e.FullPath);
                vakt.Renamed += (_, e) => Andrat(e.FullPath);
                vakt.EnableRaisingEvents = true;
            }
            catch (Exception e) when (e is ArgumentException or IOException or PlatformNotSupportedException) { Logg.Skriv("Vakten: " + e.Message); }

            SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == PowerModes.Resume) KollaSnart(); };
            Autostart.Rata();

            Logg.Skriv($"Anteckna {Uppdatering.Version} startad{(prov != null ? " i provläget" : "")}");
            if (uppdaterad)
            {
                Logg.Skriv("Uppdaterad till " + Uppdatering.Version);
                ui.BeginInvoke(() => notis.VisaKlar(Uppdatering.Version));
                Task.Run(Uppdatering.StadaGammal);
            }
            if (bilder != null) ui.BeginInvoke(async () => await Bilder(bilder));
            else if (prov != null) ui.BeginInvoke(Starta);
            else if (visa != null) ui.BeginInvoke(async () => { Visa(visa); if (bildmapp != null) await BilderOchSlut(); });
            if (prov == null && bilder == null) _ = Task.Run(KollaVersion);
        }

        // ---------- Menyn ----------

        MenyData MenyData()
        {
            string lage; Color prick;
            if (samtal != null) { lage = "Antecknar · " + Samtal.Tid(klocka?.Elapsed.TotalSeconds ?? 0); prick = Utseende.PrickSpelar; }
            else if (!inst.MotornFinns) { lage = "Diktera saknas"; prick = Utseende.PrickLaddar; }
            else { lage = "Redo"; prick = Utseende.PrickRedo; }
            var mikar = Mikrofoner.Alla();
            string vald = inst.Mik.Length > 0 && mikar.Any(m => m.Id == inst.Mik) ? inst.Mik : "";
            return new MenyData(lage, prick, samtal != null, mikar, vald, release != null && Uppdatering.ArNyare(release) ? release.Version.ToString(3) : null);
        }

        void VaxlaMenyn(Point vid)
        {
            if (menyn.Oppen) { menyn.Stang(); return; }
            // Klicket på ikonen som stängde menyn ska inte öppna den igen
            if (DateTime.UtcNow - menyn.StangdesSenast < TimeSpan.FromMilliseconds(250)) return;
            menyn.Oppna(MenyData(), vid);
        }

        void MenyVal(string id)
        {
            if (id.StartsWith("mik:", StringComparison.Ordinal)) { ValjMik(id[4..]); return; }
            switch (id)
            {
                case "start": Vaxla(); break;
                case "visa": Visa(null); break;
                case "inst": VisaInstallningar(); break;
                case "upp": Uppdatera(); break;
                case "sok": SokNu(); break;
                case "avsluta": Avsluta(); break;
            }
        }

        void ValjMik(string id)
        {
            inst.Mik = id;
            inst.Spara();
            Logg.Skriv(id.Length == 0 ? "Mikrofonen väljs själv" : "Mikrofonen vald i menyn");
            if (mikprov != null) { mikprov.Dispose(); mikprov = new MikProv(inst.Mik, NivaTillInstallningar); }
            SkickaInstallningar();
        }

        // ---------- Inställningarna ----------

        void VisaInstallningar()
        {
            if (installningar == null || installningar.IsDisposed)
            {
                installningar = new Installningsfonster();
                installningar.Meddelande += Installning;
                installningar.FormClosed += (_, _) => { mikprov?.Dispose(); mikprov = null; };
                SkickaInstallningar();
            }
            if (!installningar.Visible) installningar.Show();
            if (installningar.WindowState == FormWindowState.Minimized) installningar.WindowState = FormWindowState.Normal;
            installningar.Activate();
        }

        void SkickaInstallningar()
        {
            if (installningar == null || installningar.IsDisposed) return;
            bool autostart = Autostart.Lage();
            string? ny = release != null && Uppdatering.ArNyare(release) ? release.Version.ToString(3) : null;
            installningar.Skicka(new
            {
                typ = "lage",
                namn = inst.Namn,
                autostart,
                mikar = Mikrofoner.Alla().Select(m => new { id = m.Id, namn = m.Namn }),
                mik = inst.Mik,
                sjalv = Mikrofoner.Sjalv(),
                version = Uppdatering.Version,
                ny,
                nytt = ny != null ? release?.Nytt : null,
                uppdaterar,
                motor = inst.MotornFinns,
                antecknar = samtal != null,
            });
        }

        void NivaTillInstallningar(float v) => installningar?.Skicka(new { typ = "niva", v });

        void Installning(JsonElement m)
        {
            switch (m.GetProperty("typ").GetString())
            {
                case "namn":
                    string namn = (m.GetProperty("namn").GetString() ?? "").Trim();
                    if (namn.Length > 0 && namn.Length <= 60) { inst.Namn = namn; inst.Spara(); }
                    SkickaInstallningar();
                    break;
                case "autostart":
                    if (m.TryGetProperty("pa", out var pa) && pa.ValueKind is JsonValueKind.True or JsonValueKind.False) Autostart.Satt(pa.GetBoolean());
                    SkickaInstallningar();
                    break;
                case "mik": ValjMik(m.GetProperty("id").GetString() ?? ""); break;
                case "prova-mik":
                    mikprov?.Dispose(); mikprov = null;
                    if (m.GetProperty("pa").GetBoolean() && samtal == null) mikprov = new MikProv(inst.Mik, NivaTillInstallningar);
                    break;
                case "sok": SokNu(); break;
                case "uppdatera": Uppdatera(); break;
                case "github": Oppna("https://github.com/SiffraLabs/anteckna"); break;
                case "diktera": Oppna("https://github.com/SiffraLabs/diktera/releases/latest"); break;
                case "logg": Oppna(Path.GetDirectoryName(Logg.Fil) ?? Data.Mapp); break;
                case "avsluta": Avsluta(); break;
            }
        }

        static void Oppna(string vad)
        {
            try { Process.Start(new ProcessStartInfo(vad) { UseShellExecute = true }); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Logg.Skriv("Öppna: " + e.Message); }
        }

        // ---------- Anteckningen ----------

        void Vaxla()
        {
            if (stoppar) return;
            if (samtal == null) Starta(); else Stoppa();
        }

        double provLangd;

        void Starta()
        {
            if (samtal != null) return;
            mikprov?.Dispose(); mikprov = null;
            if (prov != null)
                provLangd = prov.Max(f => { try { using var r = new NAudio.Wave.WaveFileReader(f); return r.TotalTime.TotalSeconds; } catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { Logg.Skriv("Provfilen: " + e.Message); return 0; } });
            samtal = Samtal.Nytt(inst.Namn);
            klocka = Stopwatch.StartNew();
            motorn.Starta();
            kMik = motorn.NyKlient("mik");
            kLjud = motorn.NyKlient("ljud");
            foreach (var k in new[] { kMik, kLjud })
            {
                k.Gissning += (y, prel) => panelen?.Skicka(new { typ = "gissning", kanal = y.Kanal, start = y.Start, sak = y.Text, prel });
                k.Klar += y =>
                {
                    if (string.IsNullOrWhiteSpace(y.Text) || samtal == null) return;
                    samtal.Lagg(y);
                    try { samtal.Spara(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Logg.Skriv("Spara: " + e.Message); }
                    panelen?.Skicka(new { typ = "rad", y.Kanal, y.Start, y.Text, namn = Namn(y.Kanal) });
                };
            }
            mik = new Kanal("mik", samtal.Mapp, klocka, kMik, prov?.ElementAtOrDefault(0), inst.Mik);
            ljud = new Kanal("ljud", samtal.Mapp, klocka, kLjud, prov?.ElementAtOrDefault(1));

            panelen = new Panelen();
            panelen.Stoppa += () => ui.BeginInvoke(Stoppa);
            panelen.Show();
            panelen.Skicka(new
            {
                typ = "start",
                namn = inst.Namn,
                mik = mik.Fel == null ? mik.Enhet : null,
                ljud = ljud.Fel == null ? ljud.Enhet : null,
                motor = motorn.Fel,
            });

            takt?.Dispose();
            takt = new System.Windows.Forms.Timer { Interval = 120 };
            takt.Tick += (_, _) => Takt();
            takt.Start();

            ikon.Icon = Ikoner.Antecknar;
            ikon.Text = "Anteckna · Antecknar · Ctrl+Alt+A stoppar";
            SkickaInstallningar();
            Logg.Skriv($"Anteckning startad: {samtal.Id}");
        }

        string Namn(string kanal) => kanal == "mik" ? inst.Namn : "Andra";

        string Kalla() =>
            ljud?.HarTal == true
                ? (Process.GetProcessesByName("ms-teams").Length > 0 || Process.GetProcessesByName("Teams").Length > 0 ? "Teams" : "Datorns ljud")
                : "Mikrofonen";

        int sedanKalla;
        string kalla = "Mikrofonen";

        void Takt()
        {
            if (samtal == null || klocka == null) return;
            if (--sedanKalla <= 0) { kalla = Kalla(); sedanKalla = 25; }
            int talare = (mik?.HarTal == true ? 1 : 0) + (ljud?.HarTal == true ? 1 : 0);
            panelen?.Skicka(new
            {
                typ = "takt",
                tid = klocka.Elapsed.TotalSeconds,
                mik = mik?.Niva ?? 0,
                ljud = ljud?.Niva ?? 0,
                talare,
                kalla,
                motor = motorn.Redo,
            });
            if (prov != null && !stoppar && klocka.Elapsed.TotalSeconds > provLangd + 2.5) Stoppa();
        }

        async void Stoppa()
        {
            if (samtal == null || stoppar) return;
            stoppar = true;
            panelen?.Skicka(new { typ = "stoppar" });
            var s = samtal;
            if (bildmapp != null && panelen != null) await Bild(panelen, "panel");
            mik?.Stoppa();
            ljud?.Stoppa();
            takt?.Stop();
            s.Kalla = kalla = Kalla();
            await Task.Run(() =>
            {
                kMik?.VantaKlar(TimeSpan.FromSeconds(30));
                kLjud?.VantaKlar(TimeSpan.FromSeconds(30));
            });
            s.LangdS = Math.Max(mik?.Sekunder ?? 0, ljud?.Sekunder ?? 0);
            s.Pagar = false;
            s.Spara();
            mik?.Dispose(); ljud?.Dispose(); kMik?.Dispose(); kLjud?.Dispose();
            mik = ljud = null; kMik = kLjud = null;
            panelen?.Close(); panelen?.Dispose(); panelen = null;
            samtal = null; stoppar = false;
            ikon.Icon = Ikoner.Redo;
            ikon.Text = "Anteckna · Redo · Ctrl+Alt+A startar";
            Logg.Skriv($"Anteckning stoppad: {s.Id}, {s.LangdS:0} s, {s.Yttranden.Count} yttranden, källa {s.Kalla}");
            Visa(s.Id);
            DelaSjalv(s.Id);
            SkickaInstallningar();
            if (rutanVantar && release != null && uppdaterar == null) { rutanVantar = false; notis.Visa(release.Version.ToString(3), release.Nytt); }
            if (prov != null && bildmapp != null) await BilderOchSlut();
        }

        // ---------- Fönstret med samtalen ----------

        void Visa(string? id)
        {
            if (fonstret == null || fonstret.IsDisposed)
            {
                fonstret = new Fonstret();
                fonstret.Meddelande += IFonstret;
            }
            visat = id ?? visat ?? Samtal.Alla().FirstOrDefault();
            SkickaLista();
            SkickaSamtal();
            if (!fonstret.Visible) fonstret.Show();
            if (fonstret.WindowState == FormWindowState.Minimized) fonstret.WindowState = FormWindowState.Normal;
            fonstret.Activate();
        }

        void IFonstret(JsonElement m)
        {
            string id = m.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
            string Str(string namn) => m.TryGetProperty(namn, out var v) ? v.GetString() ?? "" : "";
            switch (m.GetProperty("typ").GetString())
            {
                case "valj": visat = id; SkickaSamtal(); break;
                case "kopiera": Kopiera(id); break;
                case "byt-namn":
                    if (Samtal.BytNamn(id, Str("titel"))) Logg.Skriv($"Nytt namn på {id}");
                    SkickaLista(); SkickaSamtal();
                    break;
                case "talarnamn":
                    Samtal.BytTalarnamn(id, Str("talare"), Str("namn"));
                    SkickaSamtal();
                    break;
                case "radera":
                    try
                    {
                        if (Papperskorgen.Radera(id))
                        {
                            Logg.Skriv($"Raderat: {id} (i Papperskorgen)");
                            if (visat == id) visat = Samtal.Alla().FirstOrDefault();
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or System.Security.SecurityException) { Logg.Skriv("Radera: " + e.Message); }
                    SkickaLista(); SkickaSamtal();
                    break;
                case "ratta":
                    Ratta(id, Str("kanal"), m.TryGetProperty("start", out var st) && st.TryGetDouble(out double sd) ? sd : -1, Str("text"));
                    break;
                case "personer":
                    if (m.TryGetProperty("antal", out var a) && a.TryGetInt32(out int antal)) Dela(id, antal);
                    break;
            }
        }

        /// <summary>Du har rättat en rad: den sparas, och orden du bytte läggs i din ordlista, så att de blir rätt i
        /// nästa samtal. Fönstret får veta vad listan lärde sig.</summary>
        void Ratta(string id, string kanal, double start, string text)
        {
            string? fore = Samtal.Ratta(id, kanal, start, text);
            if (fore == null) { fonstret?.Skicka(new { typ = "fel", text = "Raden gick inte att spara. Försök igen." }); SkickaSamtal(); return; }
            List<Ordlista.Andring> lart = new();
            try { lart = Ordlista.Lar(fore, text); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Logg.Skriv("Ordlistan: " + e.Message); }
            Logg.Skriv($"Rättad rad i {id}, {lart.Count} ändringar i ordlistan");
            SkickaSamtal();
            if (lart.Count > 0) fonstret?.Skicka(new { typ = "lart", ord = lart.Select(a => new { hort = a.Hort, ratt = a.Ratt, bort = a.Borttagen }) });
        }

        void Kopiera(string id)
        {
            if (Samtal.SomText(id) is not { } text) return;
            try
            {
                Clipboard.SetText(text);
                fonstret?.Skicka(new { typ = "kopierat", id });
                Logg.Skriv($"Samtalet kopierat: {id}, {text.Length} tecken");
            }
            catch (ExternalException e)
            {
                Logg.Skriv("Urklipp: " + e.Message);
                fonstret?.Skicka(new { typ = "fel", text = "Urklipp gick inte att nå. Försök igen." });
            }
        }

        void Dela(string id, int antal) =>
            Dela(id, (lage, ct) => Talaruppdelning.Dela(id, antal, Sherpamotor.Den, lage, ct));

        /// <summary>Hela samtalet hördes i mikrofonen: talarna skiljs åt av sig själva när det är slut (två om rösterna
        /// är olika, annars en), så att utskriften har båda utan att du behöver välja.</summary>
        void DelaSjalv(string id) =>
            Dela(id, (lage, ct) => Talaruppdelning.DelaSjalv(id, Sherpamotor.Den, lage, ct));

        void Dela(string id, Func<Action<string, double>, CancellationToken, Task> gor)
        {
            if (delas.ContainsKey(id) || Samtal.MappFor(id) == null) return;
            delas[id] = ("Skiljer rösterna åt", 0);
            SkickaSamtal();
            double senast = -1;
            Task.Run(async () =>
            {
                string? fel = null;
                try
                {
                    await gor((text, p) =>
                    {
                        if (Math.Abs(p - senast) < 0.02 && p < 1) return;
                        senast = p;
                        ui.BeginInvoke(() => { delas[id] = (text, p); fonstret?.Skicka(new { typ = "delning", id, text, p }); });
                    }, cts.Token);
                }
                catch (Exception e) when (Undantag.GarAttHantera(e))
                {
                    fel = e is HttpRequestException or TaskCanceledException
                        ? "Röstmodellen gick inte att hämta. Kontrollera att datorn är ansluten till internet och försök igen."
                        : "Talarna gick inte att skilja åt: " + e.Message;
                    Logg.Skriv("Talaruppdelningen: " + e.Message);
                }
                ui.BeginInvoke(() =>
                {
                    delas.Remove(id);
                    if (fel != null) fonstret?.Skicka(new { typ = "fel", text = fel });
                    SkickaSamtal();
                });
            });
        }

        void SkickaLista()
        {
            var lista = Samtal.Alla().Take(200).Select(i => Samtal.Las(i, false)).Where(s => s != null).ToList();
            fonstret?.Skicka(new { typ = "lista", lista });
        }

        void SkickaSamtal()
        {
            if (visat == null || Samtal.MappFor(visat) is not { } mapp || !Directory.Exists(mapp)) { fonstret?.Skicka(new { typ = "samtal", samtal = (object?)null }); return; }
            var s = Samtal.Las(visat, true);
            object? delning = delas.TryGetValue(visat, out var d) ? new { text = d.Text, p = d.P } : null;
            fonstret?.Skicka(new { typ = "samtal", samtal = s, delning });
        }

        DateTime senastAndrat;

        void Andrat(string fil)
        {
            string namn = Path.GetFileName(fil);
            if (namn.EndsWith(".wav", StringComparison.Ordinal) || namn.EndsWith(".tmp", StringComparison.Ordinal)) return;
            if (DateTime.Now - senastAndrat < TimeSpan.FromMilliseconds(400)) { ui.BeginInvoke(VantaOchVisa); return; }
            senastAndrat = DateTime.Now;
            ui.BeginInvoke(VantaOchVisa);
        }

        bool vantar;

        async void VantaOchVisa()
        {
            if (vantar) return;
            vantar = true;
            await Task.Delay(500);
            vantar = false;
            if (fonstret is { Visible: true }) { SkickaLista(); SkickaSamtal(); }
        }

        // ---------- Ny version ----------

        async Task KollaVersion()
        {
            try { await Task.Delay(TimeSpan.FromSeconds(Environment.GetEnvironmentVariable("ANTECKNA_UPPDATERING_URL") != null ? 3 : 20), cts.Token); }
            catch (OperationCanceledException) { return; }
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var r = await Uppdatering.Hamta(cts.Token);
                    if (Uppdatering.ArNyare(r) && r is { } ny) ui.BeginInvoke(() => NyVersionFunnen(ny, manuell: false));
                    else Logg.Skriv("Ingen ny version");
                }
                catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException) { Logg.Skriv("Kunde inte se efter ny version: " + e.Message); }
                try { await kollaNu.WaitAsync(KollaVar, cts.Token); } catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            }
        }

        void KollaSnart() { if (kollaNu.CurrentCount == 0) kollaNu.Release(); }

        /// <summary>En nyare version finns: menyn och inställningarna får raden Uppdatera, och rutan visas med vad
        /// versionen gör. Efter Senare frågar den om samma version tidigast nästa dag, utom när man själv sökt. Pågår
        /// ett samtal väntar rutan tills det är slut.</summary>
        void NyVersionFunnen(Uppdatering.Release r, bool manuell)
        {
            string ny = r.Version.ToString(3);
            release = r;
            Logg.Skriv($"Ny version finns: {ny}" + (r.FilUrl != null ? "" : ", utan programfil"));
            SkickaInstallningar();
            if (uppdaterar != null) return;
            switch (Uppdatering.Beslut(manuell, ny, inst.SenareVersion, inst.SenareTid, DateTime.UtcNow, notis.Visar, samtal != null))
            {
                case Uppdatering.Fraga.Visa: notis.Visa(ny, r.Nytt); break;
                case Uppdatering.Fraga.VantaTillSamtaletSlutat: rutanVantar = true; break;
                case Uppdatering.Fraga.Inte: break;
            }
        }

        /// <summary>Sök efter ny version: kortet säger Söker, sedan frågan eller att den senaste redan finns.</summary>
        void SokNu()
        {
            if (uppdaterar != null) { notis.Framsteg(uppdaterar.Value); return; }
            if (Interlocked.Exchange(ref soker, 1) == 1) return;
            notis.VisaLage(Notis.Lage.Soker, Uppdatering.Version);
            var ur = Stopwatch.StartNew();
            Task.Run(async () =>
            {
                Uppdatering.Release? r = null;
                string? fel = null;
                try { r = await Uppdatering.Hamta(cts.Token); } catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException) { fel = e.Message; }
                if (ur.ElapsedMilliseconds < 600) await Task.Delay(600 - (int)ur.ElapsedMilliseconds);
                if (fel != null) Logg.Skriv("Kunde inte se efter ny version (menyn): " + fel);
                ui.BeginInvoke(() =>
                {
                    Interlocked.Exchange(ref soker, 0);
                    if (fel != null || r == null) notis.VisaLage(Notis.Lage.Fel, Uppdatering.Version);
                    else if (Uppdatering.ArNyare(r)) NyVersionFunnen(r, manuell: true);
                    else notis.VisaLage(Notis.Lage.Senaste, Uppdatering.Version);
                });
            });
        }

        /// <summary>Uppdatera: hämtar programfilen, kontrollerar den, byter och startar om. Går det inte (mappen går inte
        /// att skriva i, ingen fil, nätet) öppnas releasens sida.</summary>
        void Uppdatera()
        {
            var r = release;
            if (uppdaterar != null) return;
            if (samtal != null) { ikon.ShowBalloonTip(4000, "Anteckna antecknar", "Uppdatera när samtalet är slut.", ToolTipIcon.Info); return; }
            if (r == null || r.FilUrl == null || !Uppdatering.KanByta)
            {
                Logg.Skriv("Uppdatering: öppnar sidan i stället" + (r?.FilUrl == null ? " (ingen programfil)" : " (mappen går inte att skriva i)"));
                Oppna(r?.Sida is { Length: > 0 } sida ? sida : Uppdatering.Sidan);
                return;
            }
            uppdaterar = 0;
            notis.Framsteg(0, r.Version.ToString(3), r.Nytt);
            SkickaInstallningar();
            Task.Run(async () =>
            {
                try
                {
                    Uppdatering.Release? farsk = null;
                    try { farsk = await Uppdatering.Hamta(cts.Token); }
                    catch (HttpRequestException e) { Logg.Skriv("Uppdatering: GitHub svarade inte igen, hämtar den som visades: " + e.Message); }
                    catch (TaskCanceledException e) { Logg.Skriv("Uppdatering: GitHub svarade inte igen, hämtar den som visades: " + e.Message); }
                    catch (JsonException e) { Logg.Skriv("Uppdatering: GitHubs svar gick inte att läsa, hämtar den som visades: " + e.Message); }
                    r = Uppdatering.Senaste(r, farsk);
                    double senast = -1;
                    string fil = await Uppdatering.HamtaFil(r, p =>
                    {
                        if (p - senast < 0.01 && p < 1) return;
                        senast = p;
                        ui.BeginInvoke(() => { uppdaterar = p; notis.Framsteg(p); SkickaInstallningar(); });
                    }, cts.Token);
                    ui.BeginInvoke(() => { uppdaterar = 1; notis.Framsteg(1); SkickaInstallningar(); });
                    await Task.Delay(700);
                    ui.BeginInvoke(() =>
                    {
                        try
                        {
                            // Den nya startar och väntar på att den här släppt sin spärr (Program.Main)
                            Uppdatering.Byt(fil);
                            Logg.Skriv("Uppdatering: bytt, Anteckna startar om");
                            Avsluta();
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
                        {
                            Logg.Skriv("Uppdatering: bytet gick inte: " + e.Message);
                            uppdaterar = null; notis.Stang(); SkickaInstallningar();
                            Oppna(r.Sida.Length > 0 ? r.Sida : Uppdatering.Sidan);
                        }
                    });
                }
                catch (Exception e) when (Undantag.GarAttHantera(e))
                {
                    Logg.Skriv("Uppdatering: gick inte: " + e.Message);
                    ui.BeginInvoke(() => { uppdaterar = null; notis.Stang(); SkickaInstallningar(); Oppna(r.Sida.Length > 0 ? r.Sida : Uppdatering.Sidan); });
                }
            });
        }

        // ---------- Bilder (provet och README:n) ----------

        /// <summary>Bild av fönstret med samtalet, sedan avslutas Anteckna (provläget).</summary>
        async Task BilderOchSlut()
        {
            string b = Environment.GetEnvironmentVariable("ANTECKNA_BREDD") is { Length: > 0 } x ? "-" + x : "";
            await Task.Delay(2500);
            // Provläget väntar in talaruppdelningen, så att bilden visar talarna
            for (int i = 0; i < 1200 && delas.Count > 0; i++) await Task.Delay(500);
            if (delas.Count == 0) await Task.Delay(1200);
            if (fonstret != null) await Bild(fonstret, "fonster" + b);
            Avsluta();
        }

        /// <summary>Anteckna.exe --bilder mapp: menyn, rutan om ny version och inställningarnas sidor som bilder.</summary>
        async Task Bilder(string mapp)
        {
            Directory.CreateDirectory(mapp);
            const string Nytt = "Talarna skiljs åt när du säger hur många ni var, och samtalet kopieras med en knapp.";
            release = new Uppdatering.Release(new Version(9, 0, 0), Uppdatering.Sidan, null, 0, null, Nytt);
            var yta = (Screen.PrimaryScreen?.WorkingArea ?? SystemInformation.WorkingArea);
            menyn.Oppna(MenyData(), new Point(yta.Right - 60, yta.Bottom));
            await Task.Delay(500);
            using (var bild = menyn.Skiss(2, null)) bild.Save(Path.Combine(mapp, "menyn.png"), ImageFormat.Png);
            using (var bild = menyn.Skiss(2, "inst")) bild.Save(Path.Combine(mapp, "menyn-over.png"), ImageFormat.Png);
            menyn.Stang();
            notis.Visa("9.0.0", Nytt);
            await Task.Delay(800);
            using (var bild = notis.RitaBild(2, out _, out _)) bild.Save(Path.Combine(mapp, "notis.png"), ImageFormat.Png);
            notis.Stang();
            VisaInstallningar();
            await Task.Delay(2500);
            foreach (var sida in new[] { "allmant", "mikrofon", "om" })
            {
                if (installningar is not { } fonster) break;
                fonster.Skicka(new { typ = "sida", sida });
                await Task.Delay(900);
                await Bild(fonster, "installningar-" + sida, mapp);
            }
            Avsluta();
        }

        static async Task Bild(Webbfonster f, string namn, string? mapp = null)
        {
            if ((mapp ?? Environment.GetEnvironmentVariable("ANTECKNA_BILD")) is not { Length: > 0 } dit) return;
            try { await f.Bild(Path.Combine(dit, namn + ".png")); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or InvalidOperationException) { Logg.Skriv("Bild: " + e.Message); }
        }

        void Avsluta()
        {
            if (samtal != null && !stoppar) { Stoppa(); }
            cts.Cancel();
            mikprov?.Dispose();
            tangent.Dispose();
            ikon.Visible = false;
            motorn.Dispose();
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !stangd)
            {
                stangd = true;
                cts.Cancel();
                takt?.Dispose();
                vakt.Dispose();
                mikprov?.Dispose();
                tangent.Dispose();
                mik?.Dispose();
                ljud?.Dispose();
                kMik?.Dispose();
                kLjud?.Dispose();
                fonstret?.Dispose();
                installningar?.Dispose();
                panelen?.Dispose();
                menyn.Dispose();
                notis.Dispose();
                ui.Dispose();
                ikon.Dispose();
                motorn.Dispose();
                kollaNu.Dispose();
                cts.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>Mikrofonprovet i Inställningar: nivån i den mikrofon som används, tio gånger i sekunden.</summary>
    internal sealed class MikProv : IDisposable
    {
        readonly NAudio.CoreAudioApi.WasapiCapture? kalla;
        float topp;
        readonly System.Threading.Timer skickare;

        public MikProv(string id, Action<float> niva)
        {
            try
            {
                using var en = new NAudio.CoreAudioApi.MMDeviceEnumerator();
                kalla = new NAudio.CoreAudioApi.WasapiCapture(Mikrofoner.Valj(en, id), true, 50);
                var f = kalla.WaveFormat;
                bool flyt = f.Encoding == NAudio.Wave.WaveFormatEncoding.IeeeFloat || (f.Encoding == NAudio.Wave.WaveFormatEncoding.Extensible && f.BitsPerSample == 32);
                int bytes = f.BitsPerSample / 8;
                kalla.DataAvailable += (_, e) =>
                {
                    float m = 0;
                    for (int i = 0; i + bytes <= e.BytesRecorded; i += bytes)
                    {
                        float v = flyt ? BitConverter.ToSingle(e.Buffer, i) : bytes == 2 ? BitConverter.ToInt16(e.Buffer, i) / 32768f : 0;
                        m = Math.Max(m, Math.Abs(v));
                    }
                    topp = Math.Max(topp, m);
                };
                kalla.StartRecording();
            }
            catch (Exception e) when (Undantag.GarAttHantera(e)) { Logg.Skriv("Mikrofonprovet: " + e.Message); }
            skickare = new System.Threading.Timer(_ =>
            {
                // Nivån i dB, -60 till 0, som 0–1 (ett vanligt tal hamnar ungefär mitt i)
                float db = topp > 0 ? 20 * MathF.Log10(topp) : -60;
                topp = 0;
                niva(Math.Clamp((db + 60) / 60, 0, 1));
            }, null, 100, 100);
        }

        public void Dispose()
        {
            skickare.Dispose();
            try { kalla?.StopRecording(); }
            catch (COMException e) { Logg.Skriv("Mikrofonprovet gick inte att stoppa: " + e.Message); }
            catch (InvalidOperationException e) { Logg.Skriv("Mikrofonprovet gick inte att stoppa: " + e.Message); }
            kalla?.Dispose();
        }
    }

    /// <summary>Ctrl+Alt+A i hela Windows (RegisterHotKey). Tangenten startar och stoppar, inget annat.</summary>
    internal sealed class Snabbtangent : NativeWindow, IDisposable
    {
        [DllImport("user32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool UnregisterHotKey(IntPtr h, int id);

        bool registrerad;
        public event Action? Tryckt;

        public Snabbtangent() { CreateHandle(new CreateParams()); }

        /// <summary>Ctrl+Alt+A utan upprepning. Nej när ett annat program redan har tangenten (det loggas).</summary>
        public bool Registrera()
        {
            registrerad = RegisterHotKey(Handle, 1, 0x0001 | 0x0002 | 0x4000, (uint)Keys.A);
            Windowsfel.Ok(registrerad, "Ctrl+Alt+A");
            return registrerad;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312) Tryckt?.Invoke();   // WM_HOTKEY
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (registrerad) Windowsfel.Ok(UnregisterHotKey(Handle, 1), "Släppa Ctrl+Alt+A");
            registrerad = false;
            DestroyHandle();
        }
    }
}
