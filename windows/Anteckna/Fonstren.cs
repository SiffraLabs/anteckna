using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Anteckna
{
    /// <summary>
    /// Panelen till höger under samtalet mörk, ovanpå allt, tar inte fokus från samtalet.
    /// Den visar tiden, talarna, källan, utskriften medan den växer och knappen Stoppa.
    /// </summary>
    internal sealed class Panelen : Webbfonster
    {
        public event Action? Stoppa;

        public Panelen() : base("panel.html", Color.FromArgb(6, 26, 70))
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Text = "Anteckna";
            var yta = (Screen.PrimaryScreen?.WorkingArea ?? SystemInformation.WorkingArea);
            float k = DeviceDpi / 96f;
            int b = (int)(320 * k), h = Math.Min((int)(600 * k), yta.Height - (int)(48 * k));
            Bounds = new Rectangle(yta.Right - b - (int)(16 * k), yta.Top + (yta.Height - h) / 2, b, h);
            matas = Matning.Mapp != null;
            Meddelande += m =>
            {
                switch (m.GetProperty("typ").GetString())
                {
                    case "mat": Matning.Skriv("panel-mat.jsonl", m); break;
                    case "stoppa": Stoppa?.Invoke(); break;
                    case "dra": Dra(); break;
                }
            };
        }

        protected override void Laddad() { if (Matning.Film is { } mapp) BeginInvoke(async () => { await Task.Delay(300); await Filma(mapp); }); }

        /// <summary>Panelen bild för bild så tätt som WebView2 hinner, med tiden i filnamnet, tills den stängs (provläget
        /// med ANTECKNA_FILM).</summary>
        async Task Filma(string mapp)
        {
            Directory.CreateDirectory(mapp);
            int n = 0;
            var sw = Stopwatch.StartNew();
            try
            {
                while (!IsDisposed && Visible)
                {
                    await Bild(Path.Combine(mapp, $"{(long)sw.Elapsed.TotalMilliseconds:D8}.png"));
                    n++;
                }
            }
            catch (IOException e) { Logg.Skriv("Filmen: " + e.Message); }
            catch (InvalidOperationException e) { Logg.Skriv("Filmen: " + e.Message); }
            catch (System.Runtime.InteropServices.ExternalException e) { Logg.Skriv("Filmen: " + e.Message); }
            Logg.Skriv($"Filmen: {n} bilder på {sw.Elapsed.TotalSeconds:0.0} s");
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x80;   // WS_EX_NOACTIVATE, WS_EX_TOOLWINDOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Hornen(true); }
    }

    /// <summary>
    /// Fönstret med samtalen: tidigare samtal till vänster, talarnas tidslinje överst och utskriften under, med knappen
    /// som kopierar hela samtalet. Sidan får samtalens filer som de ligger och ritar dem; det den vill göra (välja, kopiera,
    /// byta namn, radera, säga hur många som talade) kommer som meddelanden till Varden.
    /// </summary>
    internal sealed class Fonstret : Webbfonster
    {
        public Fonstret() : base("fonster.html", Color.White)
        {
            Text = "Anteckna";
            float k = DeviceDpi / 96f;
            var yta = (Screen.PrimaryScreen?.WorkingArea ?? SystemInformation.WorkingArea);
            Size = new Size(Math.Min((int)(1240 * k), yta.Width - 40), Math.Min((int)(860 * k), yta.Height - 40));
            // Bilderna till provet och README:n: en bestämd bredd på sidan, i punkter som på skärmen (ANTECKNA_BREDD).
            if (int.TryParse(Environment.GetEnvironmentVariable("ANTECKNA_BREDD"), out int bredd))
                ClientSize = new Size((int)(bredd * k), Math.Min((int)(1000 * k), yta.Height - 60));
            MinimumSize = new Size((int)(360 * k), (int)(480 * k));
            StartPosition = FormStartPosition.CenterScreen;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Hornen(false); }

        /// <summary>Stänger inte programmet: fönstret göms, och Anteckna ligger kvar vid klockan.</summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }
    }

    /// <summary>
    /// Inställningarna i ett eget fönster, som Dikteras: sidomenyn till vänster med märket överst, sidan till höger,
    /// 680 × 460 utan titelrad men med Windows skugga och rundade hörn. Man flyttar det genom att ta tag i en tom yta.
    /// </summary>
    internal sealed class Installningsfonster : Webbfonster
    {
        const int WM_NCCALCSIZE = 0x0083;

        public Installningsfonster() : base("installningar.html", Color.White)
        {
            Text = "Anteckna – inställningar";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.Manual;
            var skarm = Screen.FromPoint(Cursor.Position);
            float s = Skarmar.Skala(skarm);
            var yta = skarm.WorkingArea;
            int w = (int)Math.Round(680 * s), h = (int)Math.Round(460 * s);
            Bounds = new Rectangle(yta.Left + (yta.Width - w) / 2, yta.Top + (yta.Height - h) / 2, w, h);
            Meddelande += m =>
            {
                switch (m.GetProperty("typ").GetString())
                {
                    case "dra": Dra(); break;
                    case "stang": Close(); break;
                }
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Hornen(false);
            var m = new MARGINS { b = 1 };
            Windowsfel.Hresult(DwmExtendFrameIntoClientArea(Handle, ref m), "Fönstrets skugga");
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct MARGINS { public int l, r, t, b; }
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
        static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS m);

        protected override void WndProc(ref Message m)
        {
            // Hela fönstret blir sidans yta: ingen titelrad, men Windows skugga och rundade hörn finns kvar
            if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero) { m.Result = IntPtr.Zero; return; }
            base.WndProc(ref m);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            float s = DeviceDpi / 96f;
            Bounds = new Rectangle(e.SuggestedRectangle.Location, new Size((int)Math.Round(680 * s), (int)Math.Round(460 * s)));
        }
    }
}
