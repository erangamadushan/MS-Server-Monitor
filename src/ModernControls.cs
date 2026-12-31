using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MSServerMonitor
{
    public static class Theme
    {
        public static readonly Color Canvas = Color.FromArgb(11, 13, 17);       // #0B0D11
        public static readonly Color Sidebar = Color.FromArgb(13, 16, 21);      // #0D1015
        public static readonly Color Card = Color.FromArgb(19, 22, 28);         // #13161C
        public static readonly Color CardAlt = Color.FromArgb(24, 28, 36);      // #181C24
        public static readonly Color Border = Color.FromArgb(35, 40, 50);       // #232832
        public static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);
        public static readonly Color TextMuted = Color.FromArgb(136, 146, 164);
        public static readonly Color TextDim = Color.FromArgb(94, 104, 120);
        public static readonly Color Accent = Color.FromArgb(249, 115, 22);     // #F97316
        public static readonly Color AccentSoft = Color.FromArgb(46, 26, 16);
        public static readonly Color Green = Color.FromArgb(16, 185, 129);      // #10B981
        public static readonly Color GreenBg = Color.FromArgb(12, 42, 33);
        public static readonly Color Amber = Color.FromArgb(245, 158, 11);      // #F59E0B
        public static readonly Color AmberBg = Color.FromArgb(46, 31, 12);
        public static readonly Color Red = Color.FromArgb(239, 68, 68);         // #EF4444
        public static readonly Color RedBg = Color.FromArgb(52, 18, 22);
        public static readonly Color Cyan = Color.FromArgb(6, 182, 212);        // #06B6D4
        public static readonly Color Violet = Color.FromArgb(139, 92, 246);     // #8B5CF6

        public static GraphicsPath RoundedPath(Rectangle r, int radius)
        {
            GraphicsPath gp = new GraphicsPath();
            int d = radius * 2;
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }
    }

    public class RoundedCard : Panel
    {
        public int CornerRadius { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }

        public RoundedCard()
        {
            CornerRadius = 10;
            FillColor = Theme.Card;
            BorderColor = Theme.Border;
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.BackColor = Color.Transparent;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (this.Parent != null)
            {
                using (SolidBrush br = new SolidBrush(this.Parent.BackColor))
                    e.Graphics.FillRectangle(br, this.ClientRectangle);
            }
            else
            {
                e.Graphics.Clear(Theme.Canvas);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, this.Width - 1, this.Height - 1);
            if (r.Width <= 4 || r.Height <= 4) return;
            using (GraphicsPath gp = Theme.RoundedPath(r, CornerRadius))
            using (SolidBrush fill = new SolidBrush(FillColor))
            using (Pen pen = new Pen(BorderColor, 1f))
            {
                e.Graphics.FillPath(fill, gp);
                e.Graphics.DrawPath(pen, gp);
            }
            base.OnPaint(e);
        }
    }

    public class KpiCard : RoundedCard
    {
        public string TitleText { get; set; }
        public string ValueText { get; set; }
        public string UnitText { get; set; }
        public string FooterLeft { get; set; }
        public string BadgeText { get; set; }
        public Color BadgeColor { get; set; }
        public Color BadgeBg { get; set; }
        public string Glyph { get; set; }

        public KpiCard()
        {
            TitleText = "Metric";
            ValueText = "0";
            UnitText = "";
            FooterLeft = "";
            BadgeText = "";
            BadgeColor = Theme.Green;
            BadgeBg = Theme.GreenBg;
            Glyph = "■";
            this.Height = 128;
            this.Margin = new Padding(0, 0, 12, 0);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            // Icon box
            Rectangle iconBox = new Rectangle(16, 14, 24, 24);
            using (GraphicsPath gp = Theme.RoundedPath(iconBox, 6))
            using (SolidBrush br = new SolidBrush(Theme.CardAlt))
            using (Pen p = new Pen(Theme.Border, 1f))
            {
                g.FillPath(br, gp);
                g.DrawPath(p, gp);
            }
            using (Font gf = new Font("Segoe UI", 9.5f))
            using (SolidBrush gbr = new SolidBrush(Theme.TextMuted))
            {
                StringFormat sf = new StringFormat();
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(Glyph, gf, gbr, iconBox, sf);
            }

            // Title
            using (Font tf = new Font("Segoe UI", 9.2f))
            using (SolidBrush tbr = new SolidBrush(Theme.TextMuted))
            {
                g.DrawString(TitleText, tf, tbr, 48, 17);
            }

            // Value + Unit
            using (Font vf = new Font("Segoe UI Semibold", 22f))
            using (SolidBrush vbr = new SolidBrush(Theme.TextPrimary))
            {
                SizeF sz = g.MeasureString(ValueText, vf);
                g.DrawString(ValueText, vf, vbr, 15, 44);
                if (!string.IsNullOrEmpty(UnitText))
                {
                    using (Font uf = new Font("Segoe UI", 9.5f))
                    using (SolidBrush ubr = new SolidBrush(Theme.TextMuted))
                    {
                        g.DrawString(UnitText, uf, ubr, 16 + sz.Width - 2, 58);
                    }
                }
            }

            // Divider
            int divY = this.Height - 36;
            using (Pen dp = new Pen(Theme.Border, 1f))
            {
                g.DrawLine(dp, 16, divY, this.Width - 16, divY);
            }

            // Footer Left
            using (Font ff = new Font("Segoe UI", 8.5f))
            using (SolidBrush fbr = new SolidBrush(Theme.TextMuted))
            {
                g.DrawString(FooterLeft, ff, fbr, 16, divY + 10);
            }

            // Footer Badge
            if (!string.IsNullOrEmpty(BadgeText))
            {
                using (Font bf = new Font("Segoe UI Semibold", 8.2f))
                {
                    SizeF bsz = g.MeasureString(BadgeText, bf);
                    int bw = (int)bsz.Width + 14;
                    int bh = 20;
                    Rectangle brRect = new Rectangle(this.Width - bw - 14, divY + 8, bw, bh);
                    using (GraphicsPath bgp = Theme.RoundedPath(brRect, 5))
                    using (SolidBrush bbg = new SolidBrush(BadgeBg))
                    using (SolidBrush bfg = new SolidBrush(BadgeColor))
                    {
                        g.FillPath(bbg, bgp);
                        StringFormat bsf = new StringFormat();
                        bsf.Alignment = StringAlignment.Center;
                        bsf.LineAlignment = StringAlignment.Center;
                        g.DrawString(BadgeText, bf, bfg, brRect, bsf);
                    }
                }
            }
        }
    }

    public class SegmentedMeterControl : Control
    {
        public string LabelText { get; set; }
        public double Percent { get; set; }
        public string ValueLabel { get; set; }
        public int Segments { get; set; }

        public SegmentedMeterControl()
        {
            LabelText = "CPU Load";
            Percent = 0;
            ValueLabel = "0%";
            Segments = 38;
            this.Height = 42;
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.BackColor = Theme.Card;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(this.Parent != null ? this.Parent.BackColor : Theme.Card);

            using (Font lf = new Font("Segoe UI", 8.8f))
            using (SolidBrush lbr = new SolidBrush(Theme.TextMuted))
            {
                g.DrawString(LabelText, lf, lbr, 0, 1);
            }

            Color valColor = Percent >= 85 ? Theme.Red : (Percent >= 70 ? Theme.Amber : Theme.Accent);
            using (Font vf = new Font("Segoe UI Semibold", 8.8f))
            using (SolidBrush vbr = new SolidBrush(valColor))
            {
                StringFormat sf = new StringFormat();
                sf.Alignment = StringAlignment.Far;
                g.DrawString(ValueLabel, vf, vbr, new RectangleF(0, 1, this.Width, 18), sf);
            }

            int top = 20;
            int barH = 16;
            int gap = 3;
            int count = Math.Max(10, Segments);
            float segW = Math.Max(2f, (this.Width - (count - 1) * gap) / (float)count);
            int activeCount = (int)Math.Round((Math.Max(0, Math.Min(100, Percent)) / 100.0) * count);

            using (SolidBrush onBr = new SolidBrush(valColor))
            using (SolidBrush offBr = new SolidBrush(Color.FromArgb(40, 46, 58)))
            {
                for (int i = 0; i < count; i++)
                {
                    float x = i * (segW + gap);
                    RectangleF sr = new RectangleF(x, top, segW, barH);
                    g.FillRectangle(i < activeCount ? onBr : offBr, sr);
                }
            }
        }
    }

    public class TelemetryChartControl : Control
    {
        private List<TelemetrySample> _samples = new List<TelemetrySample>();
        private int _hoverIndex = -1;

        public TelemetryChartControl()
        {
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.BackColor = Theme.Card;
            this.MouseMove += OnChartMouseMove;
            this.MouseLeave += delegate { _hoverIndex = -1; this.Invalidate(); };
        }

        public void SetSamples(List<TelemetrySample> samples)
        {
            _samples = samples != null ? new List<TelemetrySample>(samples) : new List<TelemetrySample>();
            this.Invalidate();
        }

        private void OnChartMouseMove(object sender, MouseEventArgs e)
        {
            if (_samples.Count == 0) return;
            int left = 46;
            int right = this.Width - 18;
            if (e.X < left || e.X > right)
            {
                if (_hoverIndex != -1) { _hoverIndex = -1; this.Invalidate(); }
                return;
            }
            if (_samples.Count == 1)
            {
                _hoverIndex = 0;
                this.Invalidate();
                return;
            }
            float ratio = (e.X - left) / (float)Math.Max(1, right - left);
            int idx = (int)Math.Round(ratio * (_samples.Count - 1));
            idx = Math.Max(0, Math.Min(_samples.Count - 1, idx));
            if (idx != _hoverIndex)
            {
                _hoverIndex = idx;
                this.Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Theme.Card);

            int left = 46;
            int top = 30;
            int right = this.Width - 18;
            int bottom = this.Height - 28;
            int plotW = Math.Max(40, right - left);
            int plotH = Math.Max(40, bottom - top);

            // Legend pills at top
            DrawLegendItem(g, left, 4, Theme.Accent, "CPU %");
            DrawLegendItem(g, left + 78, 4, Theme.Cyan, "Memory %");
            DrawLegendItem(g, left + 172, 4, Theme.Violet, "Disk %");
            DrawLegendItem(g, left + 250, 4, Theme.Green, "Latency (ms/2)");

            // Horizontal dashed gridlines (0, 25, 50, 75, 100)
            using (Pen gridPen = new Pen(Color.FromArgb(30, 36, 46), 1f))
            using (Font axFont = new Font("Segoe UI", 7.8f))
            using (SolidBrush axBr = new SolidBrush(Theme.TextDim))
            {
                gridPen.DashStyle = DashStyle.Dash;
                for (int pct = 0; pct <= 100; pct += 25)
                {
                    int y = bottom - (int)((pct / 100.0) * plotH);
                    g.DrawLine(gridPen, left, y, right, y);
                    g.DrawString(pct + "%", axFont, axBr, 4, y - 7);
                }
            }

            if (_samples.Count == 0)
            {
                using (Font ef = new Font("Segoe UI", 9.5f))
                using (SolidBrush eb = new SolidBrush(Theme.TextMuted))
                {
                    g.DrawString("Collecting live telemetry samples...", ef, eb, left + 20, top + plotH / 2 - 10);
                }
                return;
            }

            // Build point arrays
            int n = _samples.Count;
            PointF[] ptsCpu = new PointF[n];
            PointF[] ptsRam = new PointF[n];
            PointF[] ptsDisk = new PointF[n];
            PointF[] ptsLat = new PointF[n];

            for (int i = 0; i < n; i++)
            {
                float x = n == 1 ? left + plotW / 2f : left + (i / (float)(n - 1)) * plotW;
                TelemetrySample s = _samples[i];
                ptsCpu[i] = new PointF(x, YForPct(s.CpuPercent, top, plotH));
                ptsRam[i] = new PointF(x, YForPct(s.RamPercent, top, plotH));
                ptsDisk[i] = new PointF(x, YForPct(s.DiskPercent, top, plotH));
                double latScaled = Math.Min(100.0, s.LatencyMs / 2.0);
                ptsLat[i] = new PointF(x, YForPct(latScaled, top, plotH));
            }

            // X-axis time ticks
            using (Font tf = new Font("Segoe UI", 7.8f))
            using (SolidBrush tb = new SolidBrush(Theme.TextDim))
            {
                int labelCount = Math.Min(6, n);
                for (int k = 0; k < labelCount; k++)
                {
                    int idx = labelCount == 1 ? 0 : (int)Math.Round(k * (n - 1) / (double)(labelCount - 1));
                    string tstr = _samples[idx].Time.ToString("HH:mm:ss");
                    float x = ptsCpu[idx].X;
                    g.DrawString(tstr, tf, tb, Math.Max(left, Math.Min(right - 46, x - 20)), bottom + 6);
                }
            }

            // Draw subtle area under CPU
            if (n > 1)
            {
                GraphicsPath area = new GraphicsPath();
                area.AddLines(ptsCpu);
                area.AddLine(ptsCpu[n - 1].X, bottom, ptsCpu[0].X, bottom);
                area.CloseFigure();
                using (LinearGradientBrush ab = new LinearGradientBrush(
                    new Rectangle(left, top, plotW, plotH),
                    Color.FromArgb(48, 249, 115, 22),
                    Color.FromArgb(2, 249, 115, 22),
                    90f))
                {
                    g.FillPath(ab, area);
                }
                area.Dispose();
            }

            DrawSeries(g, ptsLat, Theme.Green, 1.5f);
            DrawSeries(g, ptsDisk, Theme.Violet, 1.5f);
            DrawSeries(g, ptsRam, Theme.Cyan, 1.7f);
            DrawSeries(g, ptsCpu, Theme.Accent, 2.1f);

            // Hover crosshair & tooltip
            if (_hoverIndex >= 0 && _hoverIndex < n)
            {
                TelemetrySample hs = _samples[_hoverIndex];
                float hx = ptsCpu[_hoverIndex].X;
                using (Pen cp = new Pen(Color.FromArgb(110, 148, 163, 184), 1f))
                {
                    cp.DashStyle = DashStyle.Dot;
                    g.DrawLine(cp, hx, top, hx, bottom);
                }

                DrawDot(g, ptsCpu[_hoverIndex], Theme.Accent);
                DrawDot(g, ptsRam[_hoverIndex], Theme.Cyan);
                DrawDot(g, ptsDisk[_hoverIndex], Theme.Violet);
                DrawDot(g, ptsLat[_hoverIndex], Theme.Green);

                int tipW = 195;
                int tipH = 104;
                int tx = (int)hx + 14;
                if (tx + tipW > right) tx = (int)hx - tipW - 14;
                int ty = top + 6;

                Rectangle tipRect = new Rectangle(tx, ty, tipW, tipH);
                using (GraphicsPath tgp = Theme.RoundedPath(tipRect, 8))
                using (SolidBrush tbg = new SolidBrush(Color.FromArgb(242, 22, 26, 34)))
                using (Pen tpen = new Pen(Color.FromArgb(55, 65, 81), 1f))
                {
                    g.FillPath(tbg, tgp);
                    g.DrawPath(tpen, tgp);
                }

                using (Font hdrF = new Font("Segoe UI Semibold", 8.2f))
                using (Font rowF = new Font("Segoe UI", 8.2f))
                using (SolidBrush hdrBr = new SolidBrush(Theme.TextPrimary))
                using (SolidBrush mutBr = new SolidBrush(Theme.TextMuted))
                {
                    g.DrawString(hs.Time.ToString("MMM dd, HH:mm:ss"), hdrF, hdrBr, tx + 10, ty + 8);
                    DrawTipRow(g, tx + 10, ty + 28, tipW - 20, Theme.Accent, "CPU Load", string.Format("{0:F0}%", hs.CpuPercent), rowF, mutBr, hdrBr);
                    DrawTipRow(g, tx + 10, ty + 46, tipW - 20, Theme.Cyan, "Memory", string.Format("{0:F0}%", hs.RamPercent), rowF, mutBr, hdrBr);
                    DrawTipRow(g, tx + 10, ty + 64, tipW - 20, Theme.Violet, "Disk Used", string.Format("{0:F0}%", hs.DiskPercent), rowF, mutBr, hdrBr);
                    DrawTipRow(g, tx + 10, ty + 82, tipW - 20, Theme.Green, "Net Ping", string.Format("{0:F0} ms", hs.LatencyMs), rowF, mutBr, hdrBr);
                }
            }
        }

        private float YForPct(double pct, int top, int plotH)
        {
            double clamped = Math.Max(0, Math.Min(100, pct));
            return top + (float)((1.0 - clamped / 100.0) * plotH);
        }

        private void DrawSeries(Graphics g, PointF[] pts, Color col, float width)
        {
            if (pts.Length == 1)
            {
                DrawDot(g, pts[0], col);
                return;
            }
            using (Pen p = new Pen(col, width))
            {
                p.LineJoin = LineJoin.Round;
                g.DrawLines(p, pts);
            }
        }

        private void DrawDot(Graphics g, PointF pt, Color col)
        {
            using (SolidBrush b = new SolidBrush(col))
            using (Pen ring = new Pen(Theme.Card, 1.5f))
            {
                g.FillEllipse(b, pt.X - 4, pt.Y - 4, 8, 8);
                g.DrawEllipse(ring, pt.X - 4, pt.Y - 4, 8, 8);
            }
        }

        private void DrawLegendItem(Graphics g, int x, int y, Color c, string text)
        {
            using (SolidBrush cb = new SolidBrush(c))
            using (Font f = new Font("Segoe UI", 8.2f))
            using (SolidBrush tb = new SolidBrush(Theme.TextMuted))
            {
                g.FillEllipse(cb, x, y + 4, 7, 7);
                g.DrawString(text, f, tb, x + 11, y);
            }
        }

        private void DrawTipRow(Graphics g, int x, int y, int w, Color dot, string name, string val, Font f, Brush mutBr, Brush valBr)
        {
            using (SolidBrush db = new SolidBrush(dot))
                g.FillEllipse(db, x, y + 4, 6, 6);
            g.DrawString(name, f, mutBr, x + 12, y);
            StringFormat sf = new StringFormat();
            sf.Alignment = StringAlignment.Far;
            g.DrawString(val, f, valBr, new RectangleF(x, y, w, 16), sf);
        }
    }

    public class NavButton : Control
    {
        public bool IsActive { get; set; }
        public string Glyph { get; set; }
        public int BadgeCount { get; set; }
        private bool _hover;

        public NavButton()
        {
            this.Height = 36;
            this.Cursor = Cursors.Hand;
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.MouseEnter += delegate { _hover = true; this.Invalidate(); };
            this.MouseLeave += delegate { _hover = false; this.Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Theme.Sidebar);

            Rectangle r = new Rectangle(8, 2, this.Width - 16, this.Height - 4);
            if (IsActive || _hover)
            {
                Color bg = IsActive ? Theme.CardAlt : Color.FromArgb(20, 24, 31);
                using (GraphicsPath gp = Theme.RoundedPath(r, 7))
                using (SolidBrush br = new SolidBrush(bg))
                {
                    g.FillPath(br, gp);
                    if (IsActive)
                    {
                        using (Pen p = new Pen(Theme.Border, 1f))
                            g.DrawPath(p, gp);
                    }
                }
            }

            Color fg = IsActive ? Theme.TextPrimary : Theme.TextMuted;
            Color iconCol = IsActive ? Theme.Accent : Theme.TextMuted;

            using (Font gf = new Font("Segoe UI", 9.5f))
            using (SolidBrush gbr = new SolidBrush(iconCol))
            {
                g.DrawString(Glyph ?? "•", gf, gbr, 18, 9);
            }

            using (Font tf = new Font(IsActive ? "Segoe UI Semibold" : "Segoe UI", 9.2f))
            using (SolidBrush tbr = new SolidBrush(fg))
            {
                g.DrawString(this.Text, tf, tbr, 40, 9);
            }

            if (BadgeCount > 0)
            {
                string btxt = BadgeCount.ToString();
                Rectangle brRect = new Rectangle(this.Width - 36, 9, 20, 18);
                using (GraphicsPath bgp = Theme.RoundedPath(brRect, 6))
                using (SolidBrush bbg = new SolidBrush(Theme.RedBg))
                using (SolidBrush bfg = new SolidBrush(Theme.Red))
                using (Font bf = new Font("Segoe UI Bold", 7.8f))
                {
                    g.FillPath(bbg, bgp);
                    StringFormat sf = new StringFormat();
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(btxt, bf, bfg, brRect, sf);
                }
            }
        }
    }
}
