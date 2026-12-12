using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Anteckna
{
    /// <summary>
    /// Anteckna vid klockan. Startar och stoppar en anteckning när du trycker Ctrl+Alt+A eller väljer det vid ikonen,
    /// aldrig av sig självt. Under samtalet syns panelen till höger; efteråt öppnas fönstret med samtalet.
    /// </summary>
    internal sealed class Varden : ApplicationContext
    {
        readonly Installningar inst = Installningar.Las();
        readonly Motorn motorn;
        readonly NotifyIcon ikon;
        readonly ToolStripMenuItem startStopp;
        readonly Snabbtangent tangent;
        readonly Control ui = new();
        readonly string[]? prov;
        readonly string? bildmapp = Environment.GetEnvironmentVariable("ANTECKNA_BILD");

        Fonstret? fonstret;
        Panelen? panelen;
        Samtal? samtal;
        Stopwatch? klocka;
        Kanal? mik, ljud;
        Motorn.Klient? kMik, kLjud;
        System.Windows.Forms.Timer? takt;
        bool stoppar;
        string? visat;

        public Varden(string[]? prov, string? visa)
        {
            this.prov = prov;
            ui.CreateControl();
            motorn = new Motorn(inst);

            startStopp = new ToolStripMenuItem("Starta anteckning", null, (_, _) => Vaxla()) { ShortcutKeyDisplayString = "Ctrl+Alt+A" };
            var meny = new ContextMenuStrip { ShowImageMargin = false };
            meny.Items.Add(startStopp);
            meny.Items.Add("Öppna Anteckna", null, (_, _) => Visa(null));
            meny.Items.Add(new ToolStripSeparator());
            meny.Items.Add("Avsluta Anteckna", null, (_, _) => Avsluta());

            ikon = new NotifyIcon { Icon = Ikoner.Redo, Text = "Anteckna · Redo · Ctrl+Alt+A startar", ContextMenuStrip = meny, Visible = true };
            ikon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Visa(null); };

            tangent = new Snabbtangent();
            tangent.Tryckt += Vaxla;
            if (!tangent.Registrera())
                ikon.ShowBalloonTip(6000, "Ctrl+Alt+A är upptaget", "Ett annat program använder Ctrl+Alt+A. Starta från ikonen vid klockan.", ToolTipIcon.Info);

            var vakt = new FileSystemWatcher();
            try
            {
                Directory.CreateDirectory(Samtal.Rot);
                vakt.Path = Samtal.Rot;
                vakt.IncludeSubdirectories = true;
                vakt.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite;
                vakt.Changed += (_, e) => Andrat(e.FullPath);
                vakt.Created += (_, e) => Andrat(e.FullPath);
                vakt.Deleted += (_, e) => Andrat(e.FullPath);
                vakt.Renamed += (_, e) => Andrat(e.FullPath);
                vakt.EnableRaisingEvents = true;
            }
            catch (Exception e) { Logg.Skriv("Vakten: " + e.Message); }

            Logg.Skriv($"Anteckna 0.1.0 startad{(prov != null ? " i provläget" : "")}");
            if (prov != null) ui.BeginInvoke(Starta);
            else if (visa != null) ui.BeginInvoke(async () => { Visa(visa); if (bildmapp != null) await BilderOchSlut(); });
        }

        void Vaxla()
        {
            if (stoppar) return;
            if (samtal == null) Starta(); else Stoppa();
        }

        double provLangd;

        void Starta()
        {
            if (samtal != null) return;
            if (prov != null)
                provLangd = prov.Max(f => { try { using var r = new NAudio.Wave.WaveFileReader(f); return r.TotalTime.TotalSeconds; } catch (Exception) { return 0; } });
            samtal = Samtal.Nytt(inst.Namn);
            klocka = Stopwatch.StartNew();
            motorn.Starta();
            kMik = motorn.NyKlient("mik");
            kLjud = motorn.NyKlient("ljud");
            foreach (var k in new[] { kMik, kLjud })
            {
                k.Gissning += (kanal, text) => panelen?.Skicka(new { typ = "gissning", kanal, text });
                k.Klar += y =>
                {
                    if (string.IsNullOrWhiteSpace(y.Text) || samtal == null) return;
                    samtal.Lagg(y);
                    try { samtal.Spara(); } catch (Exception e) { Logg.Skriv("Spara: " + e.Message); }
                    panelen?.Skicka(new { typ = "rad", y.Kanal, y.Start, y.Text, namn = Namn(y.Kanal) });
                };
            }
            mik = new Kanal("mik", samtal.Mapp, klocka, kMik, prov?.ElementAtOrDefault(0));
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

            takt = new System.Windows.Forms.Timer { Interval = 120 };
            takt.Tick += (_, _) => Takt();
            takt.Start();

            ikon.Icon = Ikoner.Antecknar;
            ikon.Text = "Anteckna · Antecknar · Ctrl+Alt+A stoppar";
            startStopp.Text = "Stoppa anteckning";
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
            startStopp.Text = "Starta anteckning";
            Logg.Skriv($"Anteckning stoppad: {s.Id}, {s.LangdS:0} s, {s.Yttranden.Count} yttranden, källa {s.Kalla}");
            Visa(s.Id);
            if (prov != null && bildmapp != null) await BilderOchSlut();
        }

        /// <summary>Bilder av fönstret med sammanfattningen och med utskriften, sedan avslutas Anteckna (provläget).</summary>
        async Task BilderOchSlut()
        {
            string b = Environment.GetEnvironmentVariable("ANTECKNA_BREDD") is { Length: > 0 } x ? "-" + x : "";
            await Task.Delay(2500);
            await Bild(fonstret!, "fonster" + b);
            fonstret!.Skicka(new { typ = "flik", flik = "utskrift" });
            await Task.Delay(800);
            await Bild(fonstret!, "fonster-utskrift" + b);
            Avsluta();
        }

        static async Task Bild(Webbfonster f, string namn)
        {
            try { await f.Bild(Path.Combine(Environment.GetEnvironmentVariable("ANTECKNA_BILD")!, namn + ".png")); }
            catch (Exception e) { Logg.Skriv("Bild: " + e.Message); }
        }

        void Visa(string? id)
        {
            if (fonstret == null || fonstret.IsDisposed)
            {
                fonstret = new Fonstret();
                fonstret.Valj += v => { visat = v; SkickaSamtal(); };
                fonstret.GorNu += GorNu;
            }
            visat = id ?? visat ?? Samtal.Alla().FirstOrDefault();
            SkickaLista();
            SkickaSamtal();
            if (!fonstret.Visible) fonstret.Show();
            if (fonstret.WindowState == FormWindowState.Minimized) fonstret.WindowState = FormWindowState.Normal;
            fonstret.Activate();
        }

        void SkickaLista()
        {
            var lista = Samtal.Alla().Take(200).Select(i => Samtal.Las(i, false)).Where(s => s != null).ToList();
            fonstret?.Skicka(new { typ = "lista", lista, gorNu = inst.Anteckningar.Length > 0 });
        }

        void SkickaSamtal()
        {
            if (visat == null) { fonstret?.Skicka(new { typ = "samtal", samtal = (object?)null }); return; }
            fonstret?.Skicka(new { typ = "samtal", samtal = Samtal.Las(visat, true) });
        }

        DateTime senastAndrat;

        void Andrat(string fil)
        {
            string namn = Path.GetFileName(fil);
            if (namn.EndsWith(".wav") || namn.EndsWith(".tmp")) return;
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

        /// <summary>Gör anteckningarna nu med den lokala modellen (kommandot anteckningar i config.json).</summary>
        void GorNu(string id)
        {
            if (inst.Anteckningar.Length == 0 || Samtal.MappFor(id) is not { } mapp) return;
            string kommando = inst.Anteckningar.Trim();
            int mellan = kommando.IndexOf(' ');
            string exe = mellan < 0 ? kommando : kommando[..mellan];
            string arg = (mellan < 0 ? "" : kommando[(mellan + 1)..]) + " \"" + mapp + "\"";
            try
            {
                File.WriteAllText(Path.Combine(mapp, "arbetar"), DateTime.Now.ToString("o"));
                Process.Start(new ProcessStartInfo(exe, arg) { UseShellExecute = false, CreateNoWindow = true });
                Logg.Skriv($"Anteckningar begärda för {id}");
            }
            catch (Exception e)
            {
                try { File.Delete(Path.Combine(mapp, "arbetar")); } catch (Exception) { }
                Logg.Skriv("Gör nu: " + e.Message);
            }
            SkickaSamtal();
        }

        void Avsluta()
        {
            if (samtal != null && !stoppar) { Stoppa(); }
            tangent.Dispose();
            ikon.Visible = false;
            motorn.Dispose();
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { ikon.Dispose(); motorn.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>Ctrl+Alt+A i hela Windows (RegisterHotKey). Tangenten startar och stoppar, inget annat.</summary>
    internal sealed class Snabbtangent : NativeWindow, IDisposable
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        public event Action? Tryckt;

        public Snabbtangent() { CreateHandle(new CreateParams()); }

        public bool Registrera() => RegisterHotKey(Handle, 1, 0x0001 | 0x0002 | 0x4000, (uint)Keys.A);   // Alt, Ctrl, utan upprepning

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312) Tryckt?.Invoke();   // WM_HOTKEY
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            UnregisterHotKey(Handle, 1);
            DestroyHandle();
        }
    }
}
