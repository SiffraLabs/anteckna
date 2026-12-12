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
    /// JSON-meddelanden. Inget hämtas från nätet: sidorna ligger bredvid programmet och visas under https://anteckna.lokal/.</summary>
    internal class Webbfonster : Form
    {
        protected readonly WebView2 webb = new() { Dock = DockStyle.Fill };
        readonly string sida;
        bool klar;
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
                miljo ??= await CoreWebView2Environment.CreateAsync(null, Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Anteckna", "WebView2"));
                await webb.EnsureCoreWebView2Async(miljo);
                var c = webb.CoreWebView2;
                c.Settings.AreDefaultContextMenusEnabled = false;
                c.Settings.IsZoomControlEnabled = false;
                c.Settings.IsStatusBarEnabled = false;
                c.Settings.AreDevToolsEnabled = Environment.GetEnvironmentVariable("ANTECKNA_DEVTOOLS") == "1";
                c.SetVirtualHostNameToFolderMapping("anteckna.lokal", Path.Combine(AppContext.BaseDirectory, "webb"),
                    CoreWebView2HostResourceAccessKind.DenyCors);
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
                c.NavigationStarting += (_, e) =>
                {
                    if (!e.Uri.StartsWith("https://anteckna.lokal/", StringComparison.Ordinal)) e.Cancel = true;
                };
                c.Navigate("https://anteckna.lokal/" + sida);
            }
            catch (Exception e)
            {
                Logg.Skriv("WebView2: " + e.Message);
                Controls.Add(new Label { Text = "Anteckna behöver Microsoft Edge WebView2, som finns i Windows 10 och 11.", Dock = DockStyle.Fill, ForeColor = Color.White });
            }
        }

        protected virtual void Laddad() { }

        /// <summary>En bild av sidan som den ser ut nu (för provet och README:n).</summary>
        public async Task Bild(string fil)
        {
            if (webb.CoreWebView2 == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(fil)!);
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
            if (!klar || webb.CoreWebView2 == null) { vantande.Add(json); return; }
            webb.CoreWebView2.PostWebMessageAsJson(json);
        }

        // Windows 11: rundade hörn och mörk eller ljus ram.
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

        protected void Hornen(bool mork)
        {
            int rund = 2, morkt = mork ? 1 : 0;
            DwmSetWindowAttribute(Handle, 33, ref rund, 4);     // DWMWA_WINDOW_CORNER_PREFERENCE = rund
            DwmSetWindowAttribute(Handle, 20, ref morkt, 4);    // DWMWA_USE_IMMERSIVE_DARK_MODE
        }

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        /// <summary>Flyttar fönstret med musen, när sidan säger att man tagit tag i dess topp.</summary>
        protected void Dra()
        {
            ReleaseCapture();
            SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);   // WM_NCLBUTTONDOWN, HTCAPTION
        }
    }

    internal static class Ikoner
    {
        public static readonly Icon Redo = Las("anteckna.ico");
        public static readonly Icon Antecknar = Las("antecknar.ico");

        static Icon Las(string namn)
        {
            using var s = typeof(Ikoner).Assembly.GetManifestResourceStream(namn)!;
            return new Icon(s);
        }
    }
}
