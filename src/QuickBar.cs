using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ReplayClip
{
    /// <summary>Was die Seitenleiste vom Hauptprogramm braucht.</summary>
    public interface IQuickHost
    {
        Settings QSettings { get; }
        Recorder Recorder { get; }
        void QSaveClip();
        void QToggleRecording();
        void QScreenshot();
        void QToggleRewind();
        void QOpenMain();
        void QOpenSettings();
        void QOpenClip(string path);
        List<string> QRoots();
        bool QRewindPaused { get; }
        bool QStarting { get; }
    }

    /// <summary>
    /// Schnell-Leiste am linken Bildschirmrand (wie das frühere NVIDIA-Overlay): Status, Clip speichern, Aufnahme,
    /// Screenshot und die neuesten Clips – ohne dass das große Hauptfenster geladen werden muss. Öffnet per Tastenkürzel
    /// (Standard Alt+Z), Klick aufs Tray-Symbol oder erneuten Programmstart; schließt bei Klick daneben oder Esc.
    /// </summary>
    public sealed class QuickBar : Form
    {
        readonly IQuickHost host;
        readonly ThumbCache thumbs;
        readonly System.Windows.Forms.Timer tick;
        readonly ActionTile tSave, tRec, tShot;
        readonly FxButton bRewind, bLib, bSettings;
        readonly ClipRows list;
        Rectangle screen;
        bool closing, menuOpen;
        double animT0;

        public static int BarWidth { get { return Theme.S(400); } }

        public QuickBar(IQuickHost host)
        {
            this.host = host;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Bg;
            KeyPreview = true;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.F(9.5f);
            Text = "ReplayClip";
            thumbs = new ThumbCache(this);
            Theme.NoTransitions(this);

            int pad = Theme.S(18), gap = Theme.S(10), w = BarWidth;
            int tw = (w - pad * 2 - gap * 2) / 3, th = Theme.S(104);
            int ty = Theme.S(168);
            tSave = new ActionTile("save", "Clip speichern", Theme.Accent) { Bounds = new Rectangle(pad, ty, tw, th) };
            tRec = new ActionTile("record", "Aufnahme", Theme.Rec) { Bounds = new Rectangle(pad + tw + gap, ty, tw, th) };
            tShot = new ActionTile("camera", "Screenshot", Theme.Secondary) { Bounds = new Rectangle(pad + (tw + gap) * 2, ty, tw, th) };
            tSave.Click += (s, e) => host.QSaveClip();
            tRec.Click += (s, e) => { host.QToggleRecording(); UpdateState(); };
            tShot.Click += (s, e) => { HideNow(); var t = new System.Windows.Forms.Timer { Interval = 220 }; t.Tick += (s2, e2) => { t.Dispose(); host.QScreenshot(); }; t.Start(); };

            int by = ty + th + gap, bw = (w - pad * 2 - gap * 2) / 3, bh = Theme.S(38);
            bRewind = Ui.Button("pause", "Rewind", (s, e) => { host.QToggleRewind(); UpdateState(); });
            bLib = Ui.Button("library", "Bibliothek", (s, e) => { HideNow(); host.QOpenMain(); });
            bSettings = Ui.Button("settings", "Optionen", (s, e) => { HideNow(); host.QOpenSettings(); });
            foreach (var b in new[] { bRewind, bLib, bSettings }) { b.AutoSize = false; b.Radius = 12; }
            bRewind.Bounds = new Rectangle(pad, by, bw, bh);
            bLib.Bounds = new Rectangle(pad + bw + gap, by, bw, bh);
            bSettings.Bounds = new Rectangle(pad + (bw + gap) * 2, by, bw, bh);

            list = new ClipRows(thumbs) { Location = new Point(0, by + bh + Theme.S(52)), Width = w - Theme.S(3) };
            list.Open += p => { HideNow(); host.QOpenClip(p); };
            list.Folder += p => { HideNow(); Shell.SelectInExplorer(p); };
            list.MenuOpened += open => menuOpen = open;
            thumbs.Loaded += p => list.Invalidate();

            var close = Ui.IconButton("close", "Schließen (Esc)", (s, e) => SlideOut());
            close.Location = new Point(w - pad - Theme.S(34), Theme.S(18));
            Controls.AddRange(new Control[] { tSave, tRec, tShot, bRewind, bLib, bSettings, list, close });

            tick = new System.Windows.Forms.Timer { Interval = 500 };
            tick.Tick += (s, e) => { UpdateState(); Invalidate(new Rectangle(0, Theme.S(70), Width, Theme.S(92))); };
        }

        protected override bool ShowWithoutActivation { get { return false; } }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x00000080; /* TOOLWINDOW: nicht in Alt+Tab */ return cp; }
        }

        public bool IsOpen { get { return (Visible || sliding) && !closing; } }

        SlideLayer layer;
        Bitmap snap;

        /// <summary>Am linken Rand des Bildschirms mit der Maus aufschieben (wie das NVIDIA-Overlay).</summary>
        public void SlideIn()
        {
            if (IsOpen && !sliding) { Activate(); return; }
            StopSlide();
            screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            int w = BarWidth;
            closing = false;
            SetBounds(screen.Left, screen.Top, w, screen.Height);
            list.Height = Height - list.Top - Theme.S(12);
            UpdateState();
            RefreshClips();
            tick.Start();
            SoundFx.Ui("open");
            if (!Anim.Enabled) { ShowReal(); return; }
            // Das Fenster selbst bewegt sich nie: Eine Ebene an der Endposition zeigt einen Schnappschuss,
            // der von links hereingeschoben wird. So ragt nichts auf einen Nachbarmonitor und nichts ruckelt.
            EnsureHandles(this);   // alle Steuerelemente anlegen, damit der Schnappschuss vollständig ist
            if (!PrepareLayer(1.0, 0)) { ShowReal(); return; }
            animT0 = Anim.Now; sliding = true;
            Anim.Run(() =>
            {
                if (IsDisposed || closing || !sliding) return false;
                double p = Math.Min(1, (Anim.Now - animT0) / 0.22 * Anim.Factor);
                double e = 1 - Math.Pow(1 - p, 3);
                if (p < 1) { layer.Present(1 - e, Math.Min(1, p * 1.8)); return true; }
                if (!Visible) { layer.Present(0, 1); ShowReal(); return true; }   // echtes Fenster zeichnen lassen …
                sliding = false;
                layer.End();                                                      // … und erst ein Bild später die Ebene weg
                return false;
            });
        }

        bool sliding;

        static void EnsureHandles(Control c)
        {
            var h = c.Handle;
            foreach (Control x in c.Controls) EnsureHandles(x);
        }

        void ShowReal()
        {
            if (!Visible) Show();
            Update();
            Activate();
        }

        void Snapshot()
        {
            if (snap != null && (snap.Width != Width || snap.Height != Height)) { snap.Dispose(); snap = null; }
            if (snap == null) snap = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);   // ohne Alpha: GDI-Text würde sonst Löcher reißen
            try { DrawToBitmap(snap, new Rectangle(0, 0, Width, Height)); }
            catch { using (var g = Graphics.FromImage(snap)) g.Clear(Theme.Bg); }
        }

        /// <summary>Ebene mit Schnappschuss vorbereiten. false = geht nicht (dann ohne Animation).</summary>
        bool PrepareLayer(double offset, double alpha)
        {
            try
            {
                Snapshot();
                if (layer == null || layer.IsDisposed) layer = new SlideLayer();
                layer.Begin(snap, Bounds);
                layer.Present(offset, alpha);
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("Seitenleiste: Animation nicht möglich – " + ex.Message);
                try { if (layer != null) layer.End(); } catch { }
                return false;
            }
        }

        void StopSlide()
        {
            sliding = false;
            if (layer != null && !layer.IsDisposed) layer.End();
        }

        public void SlideOut()
        {
            if (closing) return;
            if (!Visible) { if (sliding) HideNow(); return; }
            closing = true;
            tick.Stop();
            SoundFx.Ui("close");
            if (!Anim.Enabled) { Finish(); return; }
            bool ok = PrepareLayer(0, 1);
            Finish();
            if (!ok) return;
            animT0 = Anim.Now; sliding = true;
            Anim.Run(() =>
            {
                if (IsDisposed || !closing || !sliding) return false;
                double p = Math.Min(1, (Anim.Now - animT0) / 0.17 * Anim.Factor);
                layer.Present(p * p, 1 - p);
                if (p < 1) return true;
                sliding = false;
                layer.End();
                return false;
            });
        }

        /// <summary>Sofort weg (z.B. vor einem Screenshot oder wenn das Hauptfenster aufgeht).</summary>
        public void HideNow()
        {
            closing = true;
            tick.Stop();
            StopSlide();
            Finish();
        }

        void Finish()
        {
            Hide();
            thumbs.Clear();   // Speicher gleich wieder frei
            list.SetItems(new List<ClipRows.Row>());
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (!menuOpen) SlideOut();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { SlideOut(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                tick.Dispose(); thumbs.Clear();
                if (layer != null) layer.Dispose();
                if (snap != null) snap.Dispose();
            }
            base.Dispose(disposing);
        }

        // ---------------------------------------------------------------- Status

        string status = "", sub = "";
        Color dot = Theme.TextDim;
        float fill;

        void UpdateState()
        {
            var s = host.QSettings; var r = host.Recorder;
            string hkSave = HotkeyBox.Format(s.SaveHotkeyMods, s.SaveHotkeyKey);
            tSave.Hint = hkSave;
            tShot.Hint = HotkeyBox.Format(s.ShotHotkeyMods, s.ShotHotkeyKey);
            tSave.Enabled = r.IsActive && !r.IsRecordingFile;
            if (r.IsRecordingFile)
            {
                var el = DateTime.Now - r.RecordStarted;
                tRec.Title = "Stoppen";
                tRec.Hint = (el.TotalHours >= 1 ? ((int)el.TotalHours) + ":" + el.Minutes.ToString("00") : el.Minutes.ToString()) + ":" + el.Seconds.ToString("00");
                tRec.Active = true;
                status = "Aufnahme läuft"; dot = Theme.Rec; fill = 0;
                sub = "Dauer-Aufnahme · " + tRec.Hint;
            }
            else
            {
                tRec.Title = "Aufnahme"; tRec.Active = false;
                tRec.Hint = HotkeyBox.Format(s.ToggleHotkeyMods, s.ToggleHotkeyKey);
                if (r.IsActive)
                {
                    double filled = Math.Min(s.BufferMinutes * 60, (DateTime.Now - r.ActiveSince).TotalSeconds);
                    fill = (float)(filled / Math.Max(1, s.BufferMinutes * 60));
                    status = r.IsSaving ? "Speichert Clip …" : "Rewind läuft";
                    dot = r.IsSaving ? Theme.Secondary : Theme.Accent;
                    sub = string.Format("Puffer {0}:{1:00} / {2}:00", (int)filled / 60, (int)filled % 60, s.BufferMinutes)
                        + (r.InRam ? "  ·  RAM " + Ram(r.RamBytes) : "");
                }
                else
                {
                    fill = 0;
                    status = host.QStarting ? "Startet …" : host.QRewindPaused ? "Rewind pausiert" : "Rewind aus";
                    dot = host.QStarting ? Theme.Warning : Theme.TextDim;
                    sub = host.QStarting ? "FFmpeg wird gestartet" : "Clip speichern geht erst, wenn Rewind läuft";
                }
            }
            bRewind.Text = host.QRewindPaused ? "Fortsetzen" : "Pausieren";
            bRewind.IconName = host.QRewindPaused ? "play" : "pause";
        }

        static string Ram(long b) { return b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0") + " GB" : (b >> 20) + " MB"; }

        /// <summary>Hintergrund-Verlauf der Leiste. Knöpfe und Liste zeichnen damit ihre Ecken passend – sonst sieht man eckige Kästen.</summary>
        public void PaintBackdrop(Graphics g, int top, Rectangle area)
        {
            using (var b = new LinearGradientBrush(new Rectangle(0, -top, Math.Max(1, Width), Height + 1), Gfx.Light(Theme.Panel, 0.02f), Theme.Bg, 90f)) g.FillRectangle(b, area);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int W = Width, pad = Theme.S(18);
            PaintBackdrop(g, 0, ClientRectangle);
            using (var b = Gfx.Gradient(new RectangleF(W - Theme.S(3), 0, Theme.S(3), Height), Theme.Accent, Theme.Secondary, 90)) g.FillRectangle(b, W - Theme.S(3), 0, Theme.S(3), Height);
            // Kopf: Logo + Name
            var lr = new RectangleF(pad, Theme.S(20), Theme.S(30), Theme.S(30));
            using (var p = new Pen(Theme.Panel2, Theme.S(4))) g.DrawEllipse(p, lr);
            using (var gb = Gfx.Gradient(lr, Theme.Accent, Theme.Secondary, 45))
            using (var p = new Pen(gb, Theme.S(4))) { p.StartCap = p.EndCap = LineCap.Round; g.DrawArc(p, lr, -90, 300); }
            float d = Theme.S(10);
            using (var b = new SolidBrush(Theme.Rec)) g.FillEllipse(b, lr.X + lr.Width / 2 - d / 2, lr.Y + lr.Height / 2 - d / 2, d, d);
            TextRenderer.DrawText(g, "ReplayClip", Theme.Semi(14f), new Rectangle(pad + Theme.S(42), Theme.S(18), Theme.S(200), Theme.S(34)), Theme.Text, Gfx.Left);
            // Status-Karte
            var card = new Rectangle(pad, Theme.S(70), W - pad * 2, Theme.S(84));
            using (var p = Gfx.Round((RectangleF)card, Theme.S(12))) using (var b = new SolidBrush(Theme.Panel2)) g.FillPath(b, p);
            float dd = Theme.S(10);
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, card.X + Theme.S(16), card.Y + Theme.S(19), dd, dd);
            TextRenderer.DrawText(g, status, Theme.Semi(11.5f), new Rectangle(card.X + Theme.S(34), card.Y + Theme.S(10), card.Width - Theme.S(44), Theme.S(28)), Theme.Text, Gfx.Left);
            TextRenderer.DrawText(g, sub, Theme.F(9f), new Rectangle(card.X + Theme.S(16), card.Y + Theme.S(38), card.Width - Theme.S(28), Theme.S(22)), Theme.TextDim, Gfx.Left);
            var bar = new RectangleF(card.X + Theme.S(16), card.Bottom - Theme.S(16), card.Width - Theme.S(32), Theme.S(4));
            using (var p = Gfx.Round(bar, bar.Height / 2)) using (var b = new SolidBrush(Theme.Hover)) g.FillPath(b, p);
            if (fill > 0.01f)
            {
                var fr = new RectangleF(bar.X, bar.Y, bar.Width * fill, bar.Height);
                using (var p = Gfx.Round(fr, bar.Height / 2)) using (var b = Gfx.Gradient(fr, Theme.Accent, Theme.Secondary, 0)) g.FillPath(b, p);
            }
            // Überschrift der Clip-Liste
            TextRenderer.DrawText(g, "NEUESTE CLIPS", Theme.Semi(8.5f), new Rectangle(pad, list.Top - Theme.S(30), W, Theme.S(22)), Theme.TextDim, Gfx.Left);
        }

        // ---------------------------------------------------------------- Neueste Clips

        int scanId;

        void RefreshClips()
        {
            int id = ++scanId;
            var roots = host.QRoots();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var found = new List<FileInfo>();
                foreach (var root in roots)
                {
                    try
                    {
                        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                        foreach (var f in Library.Files(root, new[] { "*.mp4", "*.png", "*.jpg" }))
                        {
                            string n = Path.GetFileName(f);
                            if (n.StartsWith(".") || n.StartsWith("~") || n.Contains(".tmp")) continue;
                            found.Add(new FileInfo(f));
                        }
                    }
                    catch { }
                }
                found.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
                var rows = new List<ClipRows.Row>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var fi in found)
                {
                    if (rows.Count >= 8) break;
                    if (!seen.Add(fi.FullName)) continue;
                    var m = Library.Find(fi.FullName);
                    string game = m != null && m.App.Length > 0 ? m.App : Path.GetFileName(Path.GetDirectoryName(fi.FullName));
                    rows.Add(new ClipRows.Row
                    {
                        Path = fi.FullName, Title = game, When = fi.LastWriteTime, Size = fi.Length,
                        Duration = m != null ? m.Duration : 0, Fav = m != null && m.Favorite, Image = Library.IsImage(fi.FullName)
                    });
                }
                try { BeginInvoke(new Action(() => { if (id == scanId && Visible) list.SetItems(rows); })); } catch { }
            });
        }

        /// <summary>Nach einem neuen Clip die Liste auffrischen (wenn offen).</summary>
        public void ClipAdded() { if (IsOpen) RefreshClips(); }
    }

    /// <summary>Große Aktions-Kachel der Seitenleiste.</summary>
    public sealed class ActionTile : Control
    {
        readonly string icon;
        readonly Color color;
        string title, hint = "";
        bool active;
        readonly Tween hover, press;

        public ActionTile(string icon, string title, Color color)
        {
            this.icon = icon; this.title = title; this.color = color;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            hover = new Tween(this, 0, 14);
            press = new Tween(this, 0, 22);
        }

        public string Title { get { return title; } set { if (title == value) return; title = value; Invalidate(); } }
        public string Hint { get { return hint; } set { if (hint == value) return; hint = value ?? ""; Invalidate(); } }
        public bool Active { get { return active; } set { if (active == value) return; active = value; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover.To(1); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover.To(0); press.To(0); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (Enabled && e.Button == MouseButtons.Left) { press.To(1); SoundFx.Ui("click"); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); press.To(0); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bar = Parent as QuickBar;
            if (bar != null) bar.PaintBackdrop(g, Top, ClientRectangle);
            float h = hover.Value, p = press.Value;
            float inset = p * Theme.S(2);
            var r = new RectangleF(inset, inset, Width - 1 - inset * 2, Height - 1 - inset * 2);
            Color c = Enabled ? color : Theme.TextDim;
            Color bg = active ? Gfx.Lerp(Theme.Panel2, c, 0.35f) : Gfx.Lerp(Theme.Panel2, c, 0.06f + h * 0.12f);
            using (var path = Gfx.Round(r, Theme.S(14)))
            {
                using (var b = new SolidBrush(bg)) g.FillPath(b, path);
                using (var pen = new Pen(Gfx.Alpha(c, (int)(50 + h * 120)), 1f)) g.DrawPath(pen, path);
            }
            var ir = new Rectangle(0, Theme.S(12), Width, Theme.S(34));
            Gfx.Icon(g, icon, 18f, ir, Enabled ? (active ? Theme.Text : c) : Theme.TextDim);
            TextRenderer.DrawText(g, title, Theme.Semi(10f), new Rectangle(0, Theme.S(50), Width, Theme.S(22)), Enabled ? Theme.Text : Theme.TextDim, Gfx.Center);
            TextRenderer.DrawText(g, hint, Theme.F(8.5f), new Rectangle(0, Theme.S(72), Width, Theme.S(20)), Theme.TextDim, Gfx.Center);
        }
    }

    /// <summary>Liste der neuesten Clips mit Vorschaubild (selbst gezeichnet, leicht).</summary>
    public sealed class ClipRows : Control
    {
        public sealed class Row { public string Path, Title; public DateTime When; public long Size; public double Duration; public bool Fav, Image; }
        readonly ThumbCache thumbs;
        List<Row> rows = new List<Row>();
        int hot = -1;
        public event Action<string> Open, Folder;
        public event Action<bool> MenuOpened;

        public ClipRows(ThumbCache thumbs)
        {
            this.thumbs = thumbs;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Cursor = Cursors.Hand;
        }

        public void SetItems(List<Row> r) { rows = r; hot = -1; Invalidate(); }

        int RowH { get { return Theme.S(80); } }

        int HitRow(Point p) { int i = p.Y / RowH; return i >= 0 && i < rows.Count ? i : -1; }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = HitRow(e.Location); if (h != hot) { hot = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = -1; Invalidate(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int i = HitRow(e.Location);
            if (i < 0) return;
            string path = rows[i].Path;
            if (e.Button == MouseButtons.Left) { SoundFx.Ui("click"); var h = Open; if (h != null) h(path); }
            else if (e.Button == MouseButtons.Right)
            {
                var m = new ContextMenuStrip();
                Theme.Menu(m);
                m.Items.Add("Öffnen / Schneiden", null, (s, a) => { var h = Open; if (h != null) h(path); });
                m.Items.Add("Abspielen", null, (s, a) => { try { System.Diagnostics.Process.Start(path); } catch { } });
                m.Items.Add("Im Explorer anzeigen", null, (s, a) => { var h = Folder; if (h != null) h(path); });
                m.Closed += (s, a) => { var mo = MenuOpened; if (mo != null) mo(false); BeginInvoke(new Action(m.Dispose)); };
                var o = MenuOpened; if (o != null) o(true);
                m.Show(this, e.Location);
            }
        }

        static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            if (d.TotalMinutes < 1) return "gerade eben";
            if (d.TotalHours < 1) return "vor " + (int)d.TotalMinutes + " Min";
            if (d.TotalDays < 1) return "vor " + (int)d.TotalHours + " Std";
            if (d.TotalDays < 2) return "gestern";
            return t.ToString("dd.MM.yyyy");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var bar = Parent as QuickBar;
            if (bar != null) bar.PaintBackdrop(g, Top, ClientRectangle); else g.Clear(Theme.Bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            int pad = Theme.S(18), rh = RowH;
            if (rows.Count == 0)
            {
                TextRenderer.DrawText(g, "Noch keine Clips – " + "speichere einen mit „Clip speichern“.", Theme.F(9.5f), new Rectangle(pad, 0, Width - pad * 2, Theme.S(40)), Theme.TextDim, Gfx.Left);
                return;
            }
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                var row = new Rectangle(Theme.S(8), i * rh, Width - Theme.S(16), rh - Theme.S(6));
                if (!row.IntersectsWith(e.ClipRectangle)) continue;
                if (i == hot) using (var p = Gfx.Round((RectangleF)row, Theme.S(10))) using (var b = new SolidBrush(Theme.Hover)) g.FillPath(b, p);
                var tr = new Rectangle(row.X + Theme.S(10), row.Y + Theme.S(8), Theme.S(112), Theme.S(63));
                var bmp = thumbs.Get(r.Path);
                using (var p = Gfx.Round((RectangleF)tr, Theme.S(6)))
                {
                    if (bmp != null)
                    {
                        var st = g.Save(); g.SetClip(p);
                        float sc = Math.Max(tr.Width / (float)bmp.Width, tr.Height / (float)bmp.Height);
                        float w = bmp.Width * sc, h = bmp.Height * sc;
                        g.DrawImage(bmp, tr.X + (tr.Width - w) / 2, tr.Y + (tr.Height - h) / 2, w, h);
                        g.Restore(st);
                    }
                    else using (var b = new SolidBrush(Theme.Panel2)) g.FillPath(b, p);
                }
                if (r.Duration > 0)
                {
                    string dur = ClipBrowser.Dur(r.Duration);
                    var ds = Gfx.Measure(dur, Theme.Semi(8f));
                    var dr = new Rectangle(tr.Right - ds.Width - Theme.S(10), tr.Bottom - ds.Height - Theme.S(8), ds.Width + Theme.S(8), ds.Height + Theme.S(4));
                    using (var p = Gfx.Round((RectangleF)dr, Theme.S(4))) using (var b = new SolidBrush(Color.FromArgb(190, 0, 0, 0))) g.FillPath(b, p);
                    TextRenderer.DrawText(g, dur, Theme.Semi(8f), dr, Color.White, Gfx.Center);
                }
                int tx = tr.Right + Theme.S(14);
                TextRenderer.DrawText(g, (r.Fav ? "★ " : "") + r.Title, Theme.Semi(10.5f), new Rectangle(tx, row.Y + Theme.S(14), row.Right - tx - Theme.S(8), Theme.S(24)), r.Fav ? Theme.Star : Theme.Text, Gfx.Left);
                TextRenderer.DrawText(g, Ago(r.When) + "  ·  " + (r.Image ? "Screenshot" : ClipBrowser.FmtSize(r.Size)), Theme.F(9f), new Rectangle(tx, row.Y + Theme.S(40), row.Right - tx - Theme.S(8), Theme.S(22)), Theme.TextDim, Gfx.Left);
            }
        }
    }

    /// <summary>
    /// Durchklickbare Ebene (per-Pixel-Alpha) für die Ein-/Ausblende der Seitenleiste. Bleibt fest an der Endposition;
    /// geschoben wird nur der Bildausschnitt (pptSrc) – günstig, flüssig und immer im eigenen Monitor.
    /// </summary>
    sealed class SlideLayer : Form
    {
        IntPtr memDc, hBmp, oldBmp;
        Rectangle bounds;
        int w;

        public SlideLayer()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Theme.NoTransitions(this);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00080000 /* LAYERED */ | 0x00000080 /* TOOLWINDOW */ | 0x00000020 /* TRANSPARENT */ | 0x08000000 /* NOACTIVATE */ | 0x00000008 /* TOPMOST */;
                return cp;
            }
        }

        /// <summary>Bild vorbereiten: links der Schnappschuss, rechts gleich breit durchsichtig.</summary>
        public void Begin(Bitmap snap, Rectangle where)
        {
            Release();
            bounds = where; w = where.Width;
            using (var b = new Bitmap(w * 2, where.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(b))
                {
                    g.Clear(Color.Transparent);
                    g.DrawImageUnscaled(snap, 0, 0);
                }
                hBmp = b.GetHbitmap(Color.FromArgb(0));
            }
            IntPtr screenDc = GetDC(IntPtr.Zero);
            memDc = CreateCompatibleDC(screenDc);
            ReleaseDC(IntPtr.Zero, screenDc);
            oldBmp = SelectObject(memDc, hBmp);
            var h = Handle;
            SetWindowPos(Handle, (IntPtr)(-1), where.X, where.Y, where.Width, where.Height, 0x0010 /* NOACTIVATE */ | 0x0040 /* SHOWWINDOW */);
        }

        /// <summary>offset 0 = ganz drin, 1 = ganz links draußen; alpha 0…1.</summary>
        public void Present(double offset, double alpha)
        {
            if (memDc == IntPtr.Zero || IsDisposed) return;
            var dst = new POINT { X = bounds.X, Y = bounds.Y };
            var size = new SIZE { cx = bounds.Width, cy = bounds.Height };
            var src = new POINT { X = (int)Math.Round(Math.Max(0, Math.Min(1, offset)) * w), Y = 0 };
            var bf = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = (byte)Math.Max(0, Math.Min(255, alpha * 255)), AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, memDc, ref src, 0, ref bf, 2 /* ULW_ALPHA */);
        }

        public void End()
        {
            if (IsDisposed) return;
            if (IsHandleCreated) ShowWindow(Handle, 0);
            Release();
        }

        void Release()
        {
            try
            {
                if (memDc != IntPtr.Zero) { SelectObject(memDc, oldBmp); DeleteDC(memDc); }
                if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
            }
            catch { }
            memDc = IntPtr.Zero; hBmp = IntPtr.Zero;
        }

        protected override void Dispose(bool disposing) { Release(); base.Dispose(disposing); }

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    }
}
