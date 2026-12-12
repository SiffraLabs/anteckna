using System;
using System.Drawing;
using System.Text.Json;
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
            var yta = Screen.PrimaryScreen!.WorkingArea;
            float k = DeviceDpi / 96f;
            int b = (int)(320 * k), h = Math.Min((int)(600 * k), yta.Height - (int)(48 * k));
            Bounds = new Rectangle(yta.Right - b - (int)(16 * k), yta.Top + (yta.Height - h) / 2, b, h);
            Meddelande += m =>
            {
                switch (m.GetProperty("typ").GetString())
                {
                    case "stoppa": Stoppa?.Invoke(); break;
                    case "dra": Dra(); break;
                }
            };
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
    /// Fönstret efteråt: tidigare samtal till vänster, talarnas tidslinje överst och sammanfattningen
    /// under, med utskriften som flik. Sidan får samtalens filer som de ligger och ritar dem.
    /// </summary>
    internal sealed class Fonstret : Webbfonster
    {
        public event Action<string>? Valj;
        public event Action<string>? GorNu;

        public Fonstret() : base("fonster.html", Color.White)
        {
            Text = "Anteckna";
            float k = DeviceDpi / 96f;
            var yta = Screen.PrimaryScreen!.WorkingArea;
            Size = new Size(Math.Min((int)(1240 * k), yta.Width - 40), Math.Min((int)(860 * k), yta.Height - 40));
            // Bilderna till provet och README:n: en bestämd bredd på sidan, i punkter som på skärmen (ANTECKNA_BREDD).
            if (int.TryParse(Environment.GetEnvironmentVariable("ANTECKNA_BREDD"), out int bredd))
                ClientSize = new Size((int)(bredd * k), Math.Min((int)(1000 * k), yta.Height - 60));
            MinimumSize = new Size((int)(360 * k), (int)(480 * k));
            StartPosition = FormStartPosition.CenterScreen;
            Meddelande += m =>
            {
                string id = m.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
                switch (m.GetProperty("typ").GetString())
                {
                    case "valj": Valj?.Invoke(id); break;
                    case "gor-nu": GorNu?.Invoke(id); break;
                }
            };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Hornen(false); }

        /// <summary>Stänger inte programmet: fönstret göms, och Anteckna ligger kvar vid klockan.</summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }
    }
}
