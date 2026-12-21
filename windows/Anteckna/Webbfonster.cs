using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Anteckna
{
    /// <summary>Ett fönster som visar en sida ur webb\ (panelen eller fönstret) i WebView2. Sidan och programmet pratar med
    /// JSON-meddelanden. Inget hämtas från nätet: sidorna ligger inbakade i Anteckna.exe och visas under
    /// https://anteckna.lokal/.</summary>
    internal class Webbfonster : Form
    {
        protected readonly WebView2 webb = new() { Dock = DockStyle.Fill };
        readonly string sida;
        bool klar;
        /// <summary>Panelen under en mätning: det som skickas skrivs i panel-in.jsonl.</summary>
        protected bool matas;
        readonly System.Collections.Generic.List<string> vantande = new();

        public event Action<JsonElement>? Meddelande;

        protected Webbfonster(string sida, Color bakgrund)
        {
            this.sida = sida;
            BackColor = bakgrund;
            webb.DefaultBackgroundColor = bakgrund;
            Controls.Add(webb);
            Icon = Ikoner.Redo;
            _ = Starta();
        }

        static CoreWebView2Environment? miljo;

        async Task Starta()
        {
            try
            {
                var m = miljo ??= await CoreWebView2Environment.CreateAsync(null, Path.Combine(Data.Mapp, "WebView2"));
                await webb.EnsureCoreWebView2Async(m);
                var c = webb.CoreWebView2;
                c.Settings.AreDefaultContextMenusEnabled = false;
                c.Settings.IsZoomControlEnabled = false;
                c.Settings.IsStatusBarEnabled = false;
                c.Settings.AreDevToolsEnabled = Environment.GetEnvironmentVariable("ANTECKNA_DEVTOOLS") == "1";
                c.AddWebResourceRequestedFilter("https://anteckna.lokal/*", CoreWebView2WebResourceContext.All);
                c.WebResourceRequested += (_, e) => e.Response = Svar(m, e.Request.Uri);
                c.WebMessageReceived += (_, e) =>
                {
                    using var d = JsonDocument.Parse(e.WebMessageAsJson);
                    if (d.RootElement.TryGetProperty("typ", out var t) && t.GetString() == "klar")
                    {
                        klar = true;
                        foreach (var v in vantande) c.PostWebMessageAsJson(v);
                        vantande.Clear();
                        Laddad();
                        return;
                    }
                    Meddelande?.Invoke(d.RootElement.Clone());
                };
                c.NewWindowRequested += (_, e) => e.Handled = true;
                // Bara programmets egna sidor: allt annat stoppas, så att inget i en utskrift kan öppna en webbsida här.
                if (matas && Matning.Mapp != null && Resurser.Text("webb/matning.js") is { } mat)
                    await c.AddScriptToExecuteOnDocumentCreatedAsync(mat);
                c.NavigationStarting += (_, e) =>
                {
                    if (!e.Uri.StartsWith("https://anteckna.lokal/", StringComparison.Ordinal)) e.Cancel = true;
                };
                c.Navigate("https://anteckna.lokal/" + sida);
            }
            catch (Exception e) when (Undantag.GarAttHantera(e))
            {
                Logg.Skriv("WebView2: " + e.Message);
                Controls.Add(new Label { Text = "Anteckna behöver Microsoft Edge WebView2, som finns i Windows 10 och 11.", Dock = DockStyle.Fill, ForeColor = Color.White });
            }
        }

        protected virtual void Laddad() { }

        protected override void Dispose(bool disposing)
        {
            if (disposing) webb.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>En fil ur webb\ inbakad i programmet, eller 404.</summary>
        static CoreWebView2WebResourceResponse Svar(CoreWebView2Environment m, string uri)
        {
            string sokvag = Uri.TryCreate(uri, UriKind.Absolute, out var u) ? Uri.UnescapeDataString(u.AbsolutePath).TrimStart('/') : "";
            var s = sokvag.Contains("..", StringComparison.Ordinal) ? null : Resurser.Oppna("webb/" + sokvag);
            if (s == null) return m.CreateWebResourceResponse(null, 404, "Finns inte", "");
            string typ = Path.GetExtension(sokvag).ToUpperInvariant() switch
            {
                ".HTML" => "text/html; charset=utf-8",
                ".CSS" => "text/css; charset=utf-8",
                ".JS" => "text/javascript; charset=utf-8",
                ".PNG" => "image/png",
                ".SVG" => "image/svg+xml",
                ".TTF" => "font/ttf",
                _ => "application/octet-stream",
            };
            return m.CreateWebResourceResponse(s, 200, "OK", "Content-Type: " + typ + "\r\nCache-Control: no-store");
        }

        /// <summary>En bild av sidan som den ser ut nu (för provet och README:n).</summary>
        public async Task Bild(string fil)
        {
            if (webb.CoreWebView2 == null) return;
            if (Path.GetDirectoryName(fil) is { Length: > 0 } mappen) Directory.CreateDirectory(mappen);
            using var ut = File.Create(fil);
            await webb.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ut);
        }

        public void Skicka(object meddelande)
        {
            string json = JsonSerializer.Serialize(meddelande);
            if (InvokeRequired) { BeginInvoke(() => Skicka(json)); return; }
            Skicka(json);
        }

        void Skicka(string json)
        {
            if (matas) Matning.Skriv("panel-in.jsonl", new { t = Matning.Ms, m = JsonSerializer.Deserialize<JsonElement>(json) });
            if (!klar || webb.CoreWebView2 == null) { vantande.Add(json); return; }
            webb.CoreWebView2.PostWebMessageAsJson(json);
        }

        [DllImport("dwmapi.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

        const int DwmwaUseImmersiveDarkMode = 20, DwmwaWindowCornerPreference = 33, DwmwcpRound = 2;

        /// <summary>Windows 11: rundade hörn och mörk eller ljus ram. Windows 10 har inga rundade hörn och svarar nej,
        /// vilket loggas.</summary>
        protected void Hornen(bool mork)
        {
            int rund = DwmwcpRound, morkt = mork ? 1 : 0;
            Windowsfel.Hresult(DwmSetWindowAttribute(Handle, DwmwaWindowCornerPreference, ref rund, sizeof(int)), "Rundade hörn");
            Windowsfel.Hresult(DwmSetWindowAttribute(Handle, DwmwaUseImmersiveDarkMode, ref morkt, sizeof(int)), "Mörk ram");
        }

        [DllImport("user32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        const int WmNclbuttondown = 0xA1, HtCaption = 2;

        /// <summary>Flyttar fönstret med musen, när sidan säger att man tagit tag i dess topp: Windows får tro att
        /// titelraden greps.</summary>
        protected void Dra()
        {
            Windowsfel.Ok(ReleaseCapture(), "Släppa musen");
            SendMessage(Handle, WmNclbuttondown, HtCaption, IntPtr.Zero);
        }
    }

    internal static class Ikoner
    {
        public static readonly Icon Redo = Las("anteckna.ico");
        public static readonly Icon Antecknar = Las("antecknar.ico");

        static Icon Las(string namn)
        {
            using var s = typeof(Ikoner).Assembly.GetManifestResourceStream(namn)
                ?? throw new InvalidOperationException("Ikonen " + namn + " saknas i programmet");
            return new Icon(s);
        }
    }
}
