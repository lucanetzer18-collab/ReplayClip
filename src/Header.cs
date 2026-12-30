using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ReplayClip
{
    /// <summary>
    /// Kopfzeile: Logo (dreht sich beim Starten, pulsiert bei Aufnahme), Titel + Version, Status mit Puffer-Füllstand,
    /// Live-Pegel der Tonspuren und ein schimmernder Akzent-Streifen.
    /// </summary>
    public sealed class HeaderBar : Panel, IFxControl
    {
        public enum RecState { Off, Starting, Recording, Saving }

        RecState state = RecState.Off;
        public string Title = "ReplayClip";
        public string Version = "";
        public string StatusLine = "Bereit";
        public string SubLine = "";
        readonly Tween fill, recFade;
        readonly List<string> meterNames = new List<string>();
        readonly List<float> meterLevels = new List<float>();
        readonly List<float> meterPeaks = new List<float>();
        readonly List<float> meterTargets = new List<float>();
        readonly List<double> peakHold = new List<double>();
        // Bereiche aus dem letzten Zeichnen – ruhige Bilder zeichnen nur diese neu (spart viel Zeit)
        Rectangle meterArea, statusArea, logoArea, lineArea;
        Bitmap bgCache; int bgKey;
        bool geomKnown;
        bool loop;
        double savePulse = -10;
        public int StatusLeft, MetersLeft, MetersWidth;
        /// <summary>Ab hier liegen die Knöpfe – Status und Pegel zeichnen nie darüber hinaus.</summary>
        public int RightLimit = int.MaxValue;

        public HeaderBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Panel;
            fill = new Tween(this, 0, 6) { Changed = () => { if (statusArea.Width > 0) Invalidate(statusArea); else Invalidate(); } };
            recFade = new Tween(this, 0, 8);
            Height = Theme.S(76);
        }

        public RecState State
        {
            get { return state; }
            set
            {
                if (state == value) return;
                state = value;
                recFade.To(value == RecState.Recording || value == RecState.Saving ? 1 : 0);
                if (value == RecState.Saving) savePulse = Anim.Now;
                StartLoop();
                Invalidate();
            }
        }

        public float BufferFill { set { fill.To(Math.Max(0, Math.Min(1, value))); } }

        public void Flash() { savePulse = Anim.Now; StartLoop(); }

        /// <summary>Neue Pegel (0..1 linear) je Spur.</summary>
        public void SetLevels(List<KeyValuePair<string, float>> levels)
        {
            // Alles still und unverändert? Dann nichts tun (sonst lief die Zeichenschleife ständig an, obwohl nichts passiert)
            bool same = levels.Count == meterNames.Count;
            for (int i = 0; same && i < levels.Count; i++)
                if (levels[i].Key != meterNames[i] || levels[i].Value > 0.000001f || meterLevels[i] > 0 || meterPeaks[i] > 0) same = false;
            if (same) return;
            bool namesChanged = levels.Count != meterNames.Count;
            for (int i = 0; !namesChanged && i < levels.Count; i++) if (levels[i].Key != meterNames[i]) namesChanged = true;
            meterNames.Clear();
            while (meterLevels.Count < levels.Count) { meterLevels.Add(0); meterPeaks.Add(0); meterTargets.Add(0); peakHold.Add(0); }
            while (meterLevels.Count > levels.Count)
            {
                int k = meterLevels.Count - 1;
                meterLevels.RemoveAt(k); meterPeaks.RemoveAt(k); meterTargets.RemoveAt(k); peakHold.RemoveAt(k);
            }
            for (int i = 0; i < levels.Count; i++)
            {
                meterNames.Add(levels[i].Key);
                meterTargets[i] = ToBar(levels[i].Value);
            }
            if (namesChanged) Invalidate();
            StartLoop();
        }

        static float ToBar(float level)
        {
            if (level <= 0.000001f) return 0f;
            double db = 20 * Math.Log10(level);
            return (float)Math.Max(0, Math.Min(1, (db + 54) / 54));
        }

        /// <summary>Animationen wieder anwerfen (Fenster ist wieder sichtbar).</summary>
        public void Wake() { StartLoop(); }

        void StartLoop()
        {
            if (loop || !IsHandleCreated) return;
            loop = true;
            double lastPaint = 0;
            Anim.Run(() =>
            {
                if (IsDisposed) { loop = false; return false; }
                float dt = Anim.Dt;
                bool any = false;
                // VU-artige Ballistik: schnell hoch (~50 ms), langsam runter (~350 ms) – ruhig statt zappelig.
                // Spitzenmarke bleibt 0,9 s stehen und sinkt dann sanft.
                double tnow = Anim.Now;
                float up = 1f - (float)Math.Exp(-dt / 0.05), down = 1f - (float)Math.Exp(-dt / 0.35);
                bool moving = false;
                for (int i = 0; i < meterLevels.Count; i++)
                {
                    float cur = meterLevels[i], tgt = meterTargets[i];
                    float nv = cur + (tgt - cur) * (tgt > cur ? up : down);
                    if (nv < 0.002f && tgt <= 0) nv = 0;
                    if (Math.Abs(nv - cur) > 0.0008f) moving = true;
                    meterLevels[i] = nv;
                    if (nv >= meterPeaks[i]) { meterPeaks[i] = nv; peakHold[i] = tnow; }
                    else if (tnow - peakHold[i] > 0.9) { float np = Math.Max(nv, meterPeaks[i] - dt * 0.45f); if (np != meterPeaks[i]) moving = true; meterPeaks[i] = np; }
                    if (meterLevels[i] > 0 || meterPeaks[i] > 0 || tgt > 0) any = true;
                }
                // Fenster versteckt oder minimiert: nichts zeichnen, Schleife ruht (spart CPU) – Wake() startet neu
                var f = FindForm();
                if (f == null || !f.Visible || f.WindowState == FormWindowState.Minimized) { loop = false; return false; }
                bool live = state != RecState.Off || any || Anim.Now - savePulse < 1.2 || recFade.Value > 0.01f;
                // Ruhige Zustände (Puffer läuft, Pegel) max. ~60 Bilder/s (auch bei 144-Hz-Monitor) – spart Zeit für flüssige Bibliothek.
                // Nur der kurze Speicher-Effekt läuft mit voller Bildrate.
                double now = Anim.Now;
                bool fast = now - savePulse < 1.2 || state == RecState.Starting || state == RecState.Saving;
                // Nur Blinken/Puls (Pegel still): 30 Bilder/s reichen – lässt der Bibliothek mehr Luft zum flüssigen Scrollen.
                double minGap = !Anim.Enabled ? 0.2 : fast ? 0 : moving ? 1 / 60.0 : 1 / 30.0;
                if (now - lastPaint >= minGap - 0.002)
                {
                    lastPaint = now;
                    float rf = recFade.Value;
                    bool full = fast || (rf > 0.01f && rf < 0.99f) || !geomKnown;
                    if (full) Invalidate();
                    else
                    {
                        // nur was sich bewegt: Pegel, Status-Punkt (blinkt bei Aufnahme), Logo-Puls, Schimmer-Linie
                        if (moving || any) Invalidate(meterArea);
                        if (state == RecState.Recording) { Invalidate(statusArea); Invalidate(logoArea); }
                        if (rf > 0.01f && Anim.Enabled) Invalidate(lineArea);
                    }
                }
                if (!live) { loop = false; if (geomKnown) { Invalidate(meterArea); Invalidate(statusArea); Invalidate(logoArea); } else Invalidate(); }
                return live;
            });
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); geomKnown = false; }

        protected override void Dispose(bool disposing)
        {
            if (disposing && bgCache != null) { bgCache.Dispose(); bgCache = null; }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int W = Width, H = Height;
            double now = Anim.Now;
            float rec = recFade.Value;
            if (W <= 0 || H <= 0) return;

            // Hintergrund (Verlauf + Akzent-Glow, bei Aufnahme rötlich) – als Bild zwischengespeichert, nur bei
            // Größen-/Farbwechsel neu berechnet. Der Glow-Verlauf war vorher bei jedem Bild der teuerste Teil.
            int key = W * 397 ^ H * 31 ^ Theme.Accent.ToArgb() ^ Theme.Rec.ToArgb() * 7 ^ Theme.Panel.ToArgb() * 13 ^ (int)(rec * 20) * 977;
            if (bgCache == null || bgKey != key || bgCache.Width != W || bgCache.Height != H)
            {
                if (bgCache != null) bgCache.Dispose();
                bgCache = new Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                bgKey = key;
                using (var bg = Graphics.FromImage(bgCache))
                {
                    bg.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var b = new LinearGradientBrush(new Rectangle(0, 0, W, H + 1), Gfx.Light(Theme.Panel, 0.03f), Gfx.Lerp(Theme.Panel, Theme.Bg, 0.5f), 90f))
                        bg.FillRectangle(b, 0, 0, W, H);
                    using (var path = new GraphicsPath())
                    {
                        path.AddEllipse(-Theme.S(120), -Theme.S(160), Theme.S(420), Theme.S(300));
                        using (var pb = new PathGradientBrush(path))
                        {
                            pb.CenterColor = Gfx.Alpha(Gfx.Lerp(Theme.Accent, Theme.Rec, (float)Math.Round(rec * 20) / 20f * 0.6f), 38);
                            pb.SurroundColors = new[] { Color.FromArgb(0, 0, 0, 0) };
                            bg.FillPath(pb, path);
                        }
                    }
                }
            }
            var clip = e.ClipRectangle;
            bool fullPaint = clip.X <= 0 && clip.Y <= 0 && clip.Right >= W && clip.Bottom >= H;
            if (fullPaint) { meterArea = statusArea = Rectangle.Empty; }
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(bgCache, clip, clip, GraphicsUnit.Pixel);
            g.CompositingMode = CompositingMode.SourceOver;

            // Logo
            int lx = Theme.S(20), ly = H / 2 - Theme.S(18), ls = Theme.S(36);
            var lr = new RectangleF(lx, ly, ls, ls);
            logoArea = Rectangle.Inflate(Rectangle.Round(lr), Theme.S(8), Theme.S(8));
            float spin = state == RecState.Starting ? (float)((now * 360) % 360) : 0;
            using (var p = new Pen(Theme.Panel2, Theme.S(4))) g.DrawEllipse(p, lr.X + 2, lr.Y + 2, lr.Width - 4, lr.Height - 4);
            using (var gb = Gfx.Gradient(lr, Theme.Accent, Theme.Secondary, 45))
            using (var p = new Pen(gb, Theme.S(3.5f)))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                g.DrawArc(p, lr.X + 2, lr.Y + 2, lr.Width - 4, lr.Height - 4, -60 + spin, state == RecState.Starting ? 120 : 300);
            }
            float pulse = rec > 0.01f ? 0.5f + 0.5f * (float)Math.Sin(now * 4.2) : 0;
            float dot = Theme.S(10) + pulse * Theme.S(2) * rec;
            var dc = Gfx.Lerp(Theme.TextDim, Theme.Rec, rec);
            if (rec > 0.01f)
                using (var b = new SolidBrush(Gfx.Alpha(Theme.Rec, (int)(70 * pulse * rec)))) g.FillEllipse(b, lr.X + ls / 2f - dot, lr.Y + ls / 2f - dot, dot * 2, dot * 2);
            using (var b = new SolidBrush(dc)) g.FillEllipse(b, lr.X + ls / 2f - dot / 2, lr.Y + ls / 2f - dot / 2, dot, dot);

            // Titel + Version
            var tf = Theme.Semi(15f);
            var ts = Gfx.Measure(Title, tf);
            int tx = lx + ls + Theme.S(14);
            TextRenderer.DrawText(g, Title, tf, new Point(tx, H / 2 - ts.Height / 2 - Theme.S(1)), Theme.Text, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            // Versions-Chip: genau auf Höhe des Titels, Pille mit Farbverlauf-Rand
            var vf = Theme.Semi(8f);
            var vs = Gfx.Measure(Version, vf);
            float vh = Theme.S(22);
            var vr = new RectangleF(tx + ts.Width + Theme.S(12), H / 2f - vh / 2f, vs.Width + Theme.S(18), vh);
            using (var b = Gfx.Gradient(vr, Gfx.Alpha(Theme.Accent, 46), Gfx.Alpha(Theme.Secondary, 46), 0)) Gfx.FillRound(g, b, vr, vh / 2);
            using (var b = Gfx.Gradient(vr, Gfx.Alpha(Theme.Accent, 200), Gfx.Alpha(Theme.Secondary, 200), 0))
            using (var p = new Pen(b, 1.2f * Theme.Dpi))
            using (var path = Gfx.Round(new RectangleF(vr.X + 0.5f, vr.Y + 0.5f, vr.Width - 1, vr.Height - 1), vh / 2 - 0.5f))
                g.DrawPath(p, path);
            TextRenderer.DrawText(g, Version, vf, Rectangle.Round(vr), Color.FromArgb(235, 236, 245), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

            // Status
            int sx = Math.Max((int)vr.Right + Theme.S(36), StatusLeft);
            int sw = Math.Min(Theme.S(250), RightLimit - sx - Theme.S(20));
            if (sw < Theme.S(60)) sw = 0;
            var stf = Theme.Semi(8f);
            Color stc = state == RecState.Recording ? Theme.Rec : state == RecState.Saving ? Theme.Warning : state == RecState.Starting ? Theme.Secondary : Theme.TextDim;
            if (state == RecState.Recording)
            {
                float bl = 0.55f + 0.45f * (float)Math.Abs(Math.Sin(now * 2.2));
                stc = Gfx.Alpha(stc, (int)(255 * bl));
            }
            if (sw > 0) {
            using (var b = new SolidBrush(stc)) g.FillEllipse(b, sx, H / 2f - Theme.S(19), Theme.S(8), Theme.S(8));
            TextRenderer.DrawText(g, StatusLine.ToUpperInvariant(), stf, new Rectangle(sx + Theme.S(14), H / 2 - Theme.S(25), sw, Theme.S(20)),
                state == RecState.Off ? Theme.TextDim : Gfx.Lerp(stc, Theme.Text, 0.15f), Gfx.Left);
            TextRenderer.DrawText(g, SubLine, Theme.F(8.5f), new Rectangle(sx, H / 2 - Theme.S(5), Math.Min(sw + Theme.S(60), RightLimit - sx - Theme.S(12)), Theme.S(18)), Theme.TextDim, Gfx.Left | TextFormatFlags.EndEllipsis);
            var bar = new RectangleF(sx, H / 2f + Theme.S(16), sw, Theme.S(4));
            statusArea = Rectangle.FromLTRB(sx - Theme.S(2), H / 2 - Theme.S(22), sx + sw + Theme.S(2), (int)bar.Bottom + Theme.S(3));
            Gfx.FillRound(g, Theme.Panel2, bar, bar.Height / 2);
            if (fill.Value > 0.002f)
            {
                var fr = new RectangleF(bar.X, bar.Y, Math.Max(bar.Height, bar.Width * fill.Value), bar.Height);
                using (var b = Gfx.Gradient(bar, Theme.Accent, Theme.Secondary, 0)) Gfx.FillRound(g, b, fr, bar.Height / 2);
            }
            double sp = now - savePulse;
            if (sp < 1.0)
            {
                float t = (float)(sp / 1.0);
                using (var b = new SolidBrush(Gfx.Alpha(Theme.Warning, (int)(200 * (1 - t))))) g.FillRectangle(b, bar.X, bar.Y - Theme.S(1), bar.Width, bar.Height + Theme.S(2));
            }
            }

            // Live-Pegel
            int mx = MetersLeft > 0 ? MetersLeft : sx + sw + Theme.S(70);
            int mw = MetersWidth > 0 ? MetersWidth : Theme.S(170);
            if (meterNames.Count > 0 && mw > Theme.S(60) && mx + mw <= RightLimit - Theme.S(8))
            {
                int rows = Math.Min(4, meterNames.Count);
                int rh = Theme.S(12);
                int top = H / 2 - rows * rh / 2;
                meterArea = new Rectangle(mx + Theme.S(60), top - Theme.S(2), mw - Theme.S(58), rows * rh + Theme.S(4));
                var mf = Theme.Medium(7f);
                for (int i = 0; i < rows; i++)
                {
                    int y = top + i * rh;
                    var c = Theme.Palette(i);
                    TextRenderer.DrawText(g, meterNames[i], mf, new Rectangle(mx, y - Theme.S(1), Theme.S(58), rh), Theme.TextDim, Gfx.Left);
                    var tr = new RectangleF(mx + Theme.S(62), y + Theme.S(3), mw - Theme.S(62), Theme.S(5));
                    Gfx.FillRound(g, Theme.Bg, tr, tr.Height / 2);
                    float v = meterLevels[i];
                    if (v > 0.003f)
                    {
                        var f = new RectangleF(tr.X, tr.Y, Math.Max(tr.Height, tr.Width * v), tr.Height);
                        using (var b = new LinearGradientBrush(new RectangleF(tr.X - 1, tr.Y, tr.Width + 2, tr.Height), c, Theme.Danger, 0f))
                        {
                            b.InterpolationColors = new ColorBlend { Colors = new[] { c, c, Theme.Warning, Theme.Danger }, Positions = new[] { 0f, 0.7f, 0.88f, 1f } };
                            Gfx.FillRound(g, b, f, tr.Height / 2);
                        }
                    }
                    float pk = meterPeaks[i];
                    if (pk > 0.01f) using (var b = new SolidBrush(Gfx.Light(c, 0.4f))) g.FillRectangle(b, tr.X + tr.Width * pk - Theme.S(1), tr.Y - Theme.S(1), Theme.S(2), tr.Height + Theme.S(2));
                }
            }

            // Akzent-Linie unten mit Schimmer
            var line = new RectangleF(0, H - Theme.S(2), W, Theme.S(2));
            lineArea = new Rectangle(0, H - Theme.S(3), W, Theme.S(3));
            if (fullPaint) geomKnown = true;
            using (var b = Gfx.Gradient(line, Gfx.Alpha(Theme.Accent, 200), Gfx.Alpha(Theme.Secondary, 200), 0)) g.FillRectangle(b, line);
            if (rec > 0.01f && Anim.Enabled)
            {
                float ph = (float)((now * 0.35) % 1.0);
                float sx2 = -Theme.S(300) + ph * (W + Theme.S(600));
                using (var b = new LinearGradientBrush(new RectangleF(sx2 - 1, 0, Theme.S(300) + 2, 1), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 0f))
                {
                    b.InterpolationColors = new ColorBlend
                    {
                        Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb((int)(220 * rec), 255, 255, 255), Color.FromArgb(0, 255, 255, 255) },
                        Positions = new[] { 0f, 0.5f, 1f }
                    };
                    g.FillRectangle(b, sx2, H - Theme.S(2), Theme.S(300), Theme.S(2));
                }
            }
        }
    }
}
