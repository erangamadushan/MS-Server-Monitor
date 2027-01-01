using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MSServerMonitor
{
    public static class Ui
    {
        private static float _scale = -1f;
        private static bool? _hasSemibold;
        private static int _winBuild = -1;

        public static float Scale
        {
            get
            {
                if (_scale <= 0f)
                {
                    try
                    {
                        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                            _scale = Math.Max(1.0f, Math.Min(2.5f, g.DpiX / 96f));
                    }
                    catch { _scale = 1.0f; }
                }
                return _scale;
            }
        }

        public static int WindowsBuild
        {
            get
            {
                if (_winBuild < 0)
                {
                    try
                    {
                        using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                        {
                            if (rk != null)
                            {
                                int b;
                                if (int.TryParse(Convert.ToString(rk.GetValue("CurrentBuildNumber", "0")), out b))
                                    _winBuild = b;
                            }
                        }
                    }
                    catch { }
                    if (_winBuild < 0) _winBuild = Environment.OSVersion.Version.Build;
                }
                return _winBuild;
            }
        }

        public static bool IsWindows11 { get { return WindowsBuild >= 22000; } }

        public static int S(int px) { return (int)Math.Round(px * Scale); }
        public static float Sf(float px) { return px * Scale; }
        public static Size Sz(int w, int h) { return new Size(S(w), S(h)); }
        public static Padding Pad(int l, int t, int r, int b) { return new Padding(S(l), S(t), S(r), S(b)); }

        private static bool HasSemibold
        {
            get
            {
                if (!_hasSemibold.HasValue)
                {
                    try
                    {
                        using (Font f = new Font("Segoe UI Semibold", 9f))
                            _hasSemibold = string.Equals(f.Name, "Segoe UI Semibold", StringComparison.OrdinalIgnoreCase);
                    }
                    catch { _hasSemibold = false; }
                }
                return _hasSemibold.Value;
            }
        }

        public static Font Reg(float pt) { return new Font("Segoe UI", pt, FontStyle.Regular); }
        public static Font Bold(float pt) { return new Font("Segoe UI", pt, FontStyle.Bold); }
        public static Font Semi(float pt)
        {
            return HasSemibold
                ? new Font("Segoe UI Semibold", pt, FontStyle.Regular)
                : new Font("Segoe UI", pt, FontStyle.Bold);
        }

        public static void FitWindowToScreen(Form f, int logicalW, int logicalH, int minLogicalW, int minLogicalH)
        {
            f.AutoScaleMode = AutoScaleMode.None;
            Screen scr = Screen.FromPoint(Cursor.Position);
            if (scr == null) scr = Screen.PrimaryScreen;
            Rectangle wa = scr.WorkingArea;

            int minW = Math.Min(S(minLogicalW), Math.Max(360, wa.Width - S(24)));
            int minH = Math.Min(S(minLogicalH), Math.Max(300, wa.Height - S(24)));
            int w = Math.Max(minW, Math.Min(S(logicalW), (int)(wa.Width * 0.94)));
            int h = Math.Max(minH, Math.Min(S(logicalH), (int)(wa.Height * 0.92)));

            f.MinimumSize = new Size(minW, minH);
            f.Size = new Size(w, h);
            f.Location = new Point(wa.Left + Math.Max(0, (wa.Width - w) / 2),
                                   wa.Top + Math.Max(0, (wa.Height - h) / 2));
        }

        public static void FitDialogToScreen(Form f, int logicalW, int logicalH)
        {
            f.AutoScaleMode = AutoScaleMode.None;
            Screen scr = Screen.FromPoint(Cursor.Position);
            if (scr == null) scr = Screen.PrimaryScreen;
            Rectangle wa = scr.WorkingArea;

            int w = Math.Min(S(logicalW), Math.Max(S(320), wa.Width - S(24)));
            int h = Math.Min(S(logicalH), Math.Max(S(240), wa.Height - S(24)));
            f.Size = new Size(w, h);
        }
    }

    public static class Theme
    {
        public static readonly Color Canvas = Color.FromArgb(10, 12, 16);       // Deep iOS Obsidian
        public static readonly Color Sidebar = Color.FromArgb(14, 17, 23);      // Elevated Sidebar
        public static readonly Color Card = Color.FromArgb(20, 24, 32);         // Curvy Card Surface
        public static readonly Color CardAlt = Color.FromArgb(27, 32, 43);      // Inner Pill / Control
        public static readonly Color Border = Color.FromArgb(38, 45, 58);       // Soft Rim
        public static readonly Color TextPrimary = Color.FromArgb(244, 247, 252);
        public static readonly Color TextMuted = Color.FromArgb(142, 153, 172);
        public static readonly Color TextDim = Color.FromArgb(96, 107, 126);
        public static readonly Color Accent = Color.FromArgb(249, 115, 22);     // #F97316
        public static readonly Color AccentSoft = Color.FromArgb(48, 27, 17);
        public static readonly Color Green = Color.FromArgb(34, 197, 94);       // iOS Emerald
        public static readonly Color GreenBg = Color.FromArgb(14, 46, 34);
        public static readonly Color Amber = Color.FromArgb(251, 191, 36);      // iOS Amber
        public static readonly Color AmberBg = Color.FromArgb(48, 34, 14);
        public static readonly Color Red = Color.FromArgb(248, 113, 113);       // iOS Rose
        public static readonly Color RedBg = Color.FromArgb(56, 20, 26);
        public static readonly Color Cyan = Color.FromArgb(56, 189, 248);       // iOS Sky
        public static readonly Color Violet = Color.FromArgb(167, 139, 250);    // iOS Indigo

        public static GraphicsPath RoundedPath(Rectangle r, int radius)
        {
            GraphicsPath gp = new GraphicsPath();
            if (radius <= 0)
            {
                gp.AddRectangle(r);
                return gp;
            }
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { gp.AddRectangle(r); return gp; }
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }
    }

    public static class WindowChromeHelper
    {
        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS
        {
            public int cxLeftWidth;
            public int cxRightWidth;
            public int cyTopHeight;
            public int cyBottomHeight;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NCCALCSIZE_PARAMS
        {
            public RECT rgrc0;
            public RECT rgrc1;
            public RECT rgrc2;
            public IntPtr lppos;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

        public static void DragMove(Form f)
        {
            ReleaseCapture();
            SendMessage(f.Handle, 0xA1, 0x2, 0);
        }

        public static void ApplyDwmChrome(Form f)
        {
            try
            {
                int dark = 1; // DWMWA_USE_IMMERSIVE_DARK_MODE
                DwmSetWindowAttribute(f.Handle, 20, ref dark, sizeof(int));
            }
            catch { }

            try
            {
                int pref = 2; // DWMWA_WINDOW_CORNER_PREFERENCE -> DWMWCP_ROUND on Windows 11
                DwmSetWindowAttribute(f.Handle, 33, ref pref, sizeof(int));
            }
            catch { }

            try
            {
                // DWMWA_BORDER_COLOR (BGR: 0x003A2D26 = RGB(38, 45, 58))
                int borderCol = (Theme.Border.B << 16) | (Theme.Border.G << 8) | Theme.Border.R;
                DwmSetWindowAttribute(f.Handle, 34, ref borderCol, sizeof(int));
            }
            catch { }

            try
            {
                MARGINS m = new MARGINS { cxLeftWidth = 1, cxRightWidth = 1, cyTopHeight = 1, cyBottomHeight = 1 };
                DwmExtendFrameIntoClientArea(f.Handle, ref m);
            }
            catch { }
        }

        public static void UpdateRoundedRegion(Form f, int logicalRadius)
        {
            if (Ui.IsWindows11 || f.WindowState == FormWindowState.Maximized)
            {
                if (f.Region != null)
                {
                    Region old = f.Region;
                    f.Region = null;
                    old.Dispose();
                }
                return;
            }
            if (f.Width <= 0 || f.Height <= 0) return;
            using (GraphicsPath gp = Theme.RoundedPath(new Rectangle(0, 0, f.Width, f.Height), Ui.S(logicalRadius)))
            {
                Region old = f.Region;
                f.Region = new Region(gp);
                if (old != null) old.Dispose();
            }
        }

        public static bool HandleNcCalcSize(Form f, ref Message m)
        {
            if (m.Msg != 0x0083) return false;
            if (m.WParam != IntPtr.Zero)
            {
                if (IsZoomed(f.Handle))
                {
                    NCCALCSIZE_PARAMS ncp = (NCCALCSIZE_PARAMS)Marshal.PtrToStructure(m.LParam, typeof(NCCALCSIZE_PARAMS));
                    IntPtr hMon = MonitorFromWindow(f.Handle, 2); // MONITOR_DEFAULTTONEAREST
                    MONITORINFO mi = new MONITORINFO();
                    mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                    if (hMon != IntPtr.Zero && GetMonitorInfo(hMon, ref mi))
                    {
                        ncp.rgrc0 = mi.rcWork;
                        Marshal.StructureToPtr(ncp, m.LParam, false);
                    }
                }
                m.Result = IntPtr.Zero;
                return true;
            }
            return false;
        }

        public static bool HandleResizeHitTest(Form f, ref Message m, int logicalGrip, int captionHeightPx)
        {
            if (m.Msg != 0x84) return false;
            int lp = m.LParam.ToInt32();
            int sx = (short)(lp & 0xFFFF);
            int sy = (short)((lp >> 16) & 0xFFFF);
            Point pt = f.PointToClient(new Point(sx, sy));

            if (f.WindowState != FormWindowState.Maximized)
            {
                int grip = Ui.S(logicalGrip);
                bool left = pt.X <= grip;
                bool right = pt.X >= f.Width - grip;
                bool top = pt.Y <= grip;
                bool bottom = pt.Y >= f.Height - grip;

                if (top && left) { m.Result = (IntPtr)13; return true; }
                if (top && right) { m.Result = (IntPtr)14; return true; }
                if (bottom && left) { m.Result = (IntPtr)16; return true; }
                if (bottom && right) { m.Result = (IntPtr)17; return true; }
                if (left) { m.Result = (IntPtr)10; return true; }
                if (right) { m.Result = (IntPtr)11; return true; }
                if (top) { m.Result = (IntPtr)12; return true; }
                if (bottom) { m.Result = (IntPtr)15; return true; }
            }

            if (captionHeightPx > 0 && pt.Y >= 0 && pt.Y <= captionHeightPx)
            {
                m.Result = (IntPtr)2; // HTCAPTION: native Windows drag, Aero Snap, dblclick max, system menu
                return true;
            }
            return false;
        }
    }

    public class CaptionPanel : Panel
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84)
            {
                m.Result = (IntPtr)(-1); // HTTRANSPARENT -> parent Form handles HTCAPTION / HTTOP
                return;
            }
            base.WndProc(ref m);
        }
    }

    public class CaptionFlowPanel : FlowLayoutPanel
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84)
            {
                m.Result = (IntPtr)(-1); // Empty bar around win buttons forwards to parent Form
                return;
            }
            base.WndProc(ref m);
        }
    }

    public class PillButton : Control
    {
        public Color FillColor { get; set; }
        public Color HoverColor { get; set; }
        public Color BorderColor { get; set; }
        public int CornerRadius { get; set; }
        private bool _hover;
        private bool _pressed;

        public PillButton()
        {
            FillColor = Theme.CardAlt;
            HoverColor = Color.FromArgb(38, 45, 60);
            BorderColor = Theme.Border;
            ForeColor = Theme.TextPrimary;
            CornerRadius = 12;
            Font = Ui.Semi(8.8f);
            Cursor = Cursors.Hand;
            Size = Ui.Sz(100, 32);
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            this.BackColor = Color.Transparent;

            this.MouseEnter += delegate { _hover = true; this.Invalidate(); };
            this.MouseLeave += delegate { _hover = false; _pressed = false; this.Invalidate(); };
            this.MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; this.Invalidate(); } };
            this.MouseUp += delegate { _pressed = false; this.Invalidate(); };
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
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Rectangle r = new Rectangle(0, 0, this.Width - 1, this.Height - 1);
            if (r.Width <= 2 || r.Height <= 2) return;

            Color bg = !this.Enabled ? Theme.Card : (_pressed ? ControlPaint.Dark(FillColor, 0.08f) : (_hover ? HoverColor : FillColor));
            Color fg = !this.Enabled ? Theme.TextDim : this.ForeColor;
            int rad = Math.Min(Ui.S(CornerRadius), r.Height / 2);

            using (GraphicsPath gp = Theme.RoundedPath(r, rad))
            using (SolidBrush br = new SolidBrush(bg))
            using (Pen pen = new Pen(BorderColor, 1f))
            {
                g.FillPath(br, gp);
                if (BorderColor != Color.Transparent) g.DrawPath(pen, gp);
            }

            using (SolidBrush tb = new SolidBrush(fg))
            {
                StringFormat sf = new StringFormat();
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(this.Text, this.Font, tb, r, sf);
            }
        }
    }

    public class RoundedCard : Panel
    {
        public int CornerRadius { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }

        public RoundedCard()
        {
            CornerRadius = 16;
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
            using (GraphicsPath gp = Theme.RoundedPath(r, Ui.S(CornerRadius)))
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
            CornerRadius = 16;
            this.Height = Ui.S(128);
            this.Margin = Ui.Pad(0, 0, 12, 0);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            int padX = Ui.S(14);
            int iconSz = Ui.S(26);
            Rectangle iconBox = new Rectangle(padX, Ui.S(13), iconSz, iconSz);
            using (GraphicsPath gp = Theme.RoundedPath(iconBox, Ui.S(8)))
            using (SolidBrush br = new SolidBrush(Theme.CardAlt))
            using (Pen p = new Pen(Theme.Border, 1f))
            {
                g.FillPath(br, gp);
                g.DrawPath(p, gp);
            }
            using (Font gf = Ui.Reg(9f))
            using (SolidBrush gbr = new SolidBrush(Theme.TextMuted))
            {
                StringFormat sf = new StringFormat();
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(Glyph, gf, gbr, iconBox, sf);
            }

            using (Font tf = Ui.Reg(9f))
            using (SolidBrush tbr = new SolidBrush(Theme.TextMuted))
            {
                StringFormat tsf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                RectangleF titleRect = new RectangleF(iconBox.Right + Ui.S(8), iconBox.Top, Math.Max(40, this.Width - iconBox.Right - padX - Ui.S(8)), iconBox.Height);
                g.DrawString(TitleText, tf, tbr, titleRect, tsf);
            }

            int divY = this.Height - Ui.S(36);
            float valY = iconBox.Bottom + Math.Max(Ui.S(4), (divY - iconBox.Bottom - Ui.S(34)) / 2f);
            using (Font vf = Ui.Semi(20f))
            using (SolidBrush vbr = new SolidBrush(Theme.TextPrimary))
            {
                SizeF sz = g.MeasureString(ValueText ?? "", vf);
                g.DrawString(ValueText ?? "", vf, vbr, padX - Ui.S(1), valY);
                if (!string.IsNullOrEmpty(UnitText))
                {
                    using (Font uf = Ui.Reg(9f))
                    using (SolidBrush ubr = new SolidBrush(Theme.TextMuted))
                    {
                        float ux = padX + sz.Width - Ui.S(2);
                        float uy = valY + sz.Height - Ui.S(22);
                        if (ux + Ui.S(30) < this.Width)
                            g.DrawString(UnitText, uf, ubr, ux, uy);
                    }
                }
            }

            using (Pen dp = new Pen(Theme.Border, 1f))
            {
                g.DrawLine(dp, padX, divY, this.Width - padX, divY);
            }

            int badgeW = 0;
            if (!string.IsNullOrEmpty(BadgeText))
            {
                using (Font bf = Ui.Semi(8f))
                {
                    SizeF bsz = g.MeasureString(BadgeText, bf);
                    badgeW = (int)bsz.Width + Ui.S(16);
                    int bh = Math.Max(Ui.S(20), (int)bsz.Height + Ui.S(4));
                    int by = divY + Math.Max(Ui.S(5), (Ui.S(36) - bh) / 2);
                    Rectangle brRect = new Rectangle(this.Width - badgeW - padX, by, badgeW, bh);
                    using (GraphicsPath bgp = Theme.RoundedPath(brRect, bh / 2))
                    using (SolidBrush bbg = new SolidBrush(BadgeBg))
                    using (SolidBrush bfg = new SolidBrush(BadgeColor))
                    {
                        g.FillPath(bbg, bgp);
                        StringFormat bsf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        g.DrawString(BadgeText, bf, bfg, brRect, bsf);
                    }
                }
            }

            using (Font ff = Ui.Reg(8.3f))
            using (SolidBrush fbr = new SolidBrush(Theme.TextMuted))
            {
                float availFootW = Math.Max(30, this.Width - padX * 2 - (badgeW > 0 ? badgeW + Ui.S(8) : 0));
                StringFormat fsf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                RectangleF footRect = new RectangleF(padX, divY + Ui.S(2), availFootW, Ui.S(32));
                g.DrawString(FooterLeft ?? "", ff, fbr, footRect, fsf);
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
            Segments = 36;
            this.Height = Ui.S(42);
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

            int textH = Ui.S(18);
            using (Font lf = Ui.Reg(8.6f))
            using (SolidBrush lbr = new SolidBrush(Theme.TextMuted))
            {
                textH = Math.Max(textH, (int)Math.Ceiling(g.MeasureString("Ag", lf).Height));
                g.DrawString(LabelText, lf, lbr, 0, 0);
            }

            Color valColor = Percent >= 85 ? Theme.Red : (Percent >= 70 ? Theme.Amber : Theme.Accent);
            using (Font vf = Ui.Semi(8.6f))
            using (SolidBrush vbr = new SolidBrush(valColor))
            {
                StringFormat sf = new StringFormat { Alignment = StringAlignment.Far };
                g.DrawString(ValueLabel, vf, vbr, new RectangleF(0, 0, this.Width, textH + 2), sf);
            }

            int top = textH + Ui.S(3);
            int barH = Math.Max(Ui.S(12), this.Height - top - Ui.S(4));
            int gap = Math.Max(2, Ui.S(3));
            int count = Math.Max(10, Segments);
            int segW = Math.Max(2, (this.Width - (count - 1) * gap) / count);
            int activeCount = (int)Math.Round((Math.Max(0, Math.Min(100, Percent)) / 100.0) * count);

            using (SolidBrush onBr = new SolidBrush(valColor))
            using (SolidBrush offBr = new SolidBrush(Color.FromArgb(40, 46, 58)))
            {
                for (int i = 0; i < count; i++)
                {
                    int x = i * (segW + gap);
                    Rectangle sr = new Rectangle(x, top, segW, barH);
                    using (GraphicsPath gp = Theme.RoundedPath(sr, Math.Max(1, segW / 2)))
                    {
                        g.FillPath(i < activeCount ? onBr : offBr, gp);
                    }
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
            int left = Ui.S(46);
            int right = this.Width - Ui.S(16);
            if (e.X < left || e.X > right)
            {
                if (_hoverIndex != -1) { _hoverIndex = -1; this.Invalidate(); }
                return;
            }
            if (_samples.Count == 1) { _hoverIndex = 0; this.Invalidate(); return; }
            float ratio = (e.X - left) / (float)Math.Max(1, right - left);
            int idx = (int)Math.Round(ratio * (_samples.Count - 1));
            idx = Math.Max(0, Math.Min(_samples.Count - 1, idx));
            if (idx != _hoverIndex) { _hoverIndex = idx; this.Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Theme.Card);

            int left = Ui.S(46);
            int top = Ui.S(30);
            int right = this.Width - Ui.S(16);
            int bottom = this.Height - Ui.S(26);
            int plotW = Math.Max(40, right - left);
            int plotH = Math.Max(40, bottom - top);

            int lx = left;
            lx = DrawLegendItem(g, lx, Ui.S(4), Theme.Accent, "CPU %");
            lx = DrawLegendItem(g, lx, Ui.S(4), Theme.Cyan, "Memory %");
            lx = DrawLegendItem(g, lx, Ui.S(4), Theme.Violet, "Disk I/O %");
            DrawLegendItem(g, lx, Ui.S(4), Theme.Green, "Ping (ms/2)");

            using (Pen gridPen = new Pen(Color.FromArgb(30, 36, 46), 1f))
            using (Font axFont = Ui.Reg(7.8f))
            using (SolidBrush axBr = new SolidBrush(Theme.TextDim))
            {
                gridPen.DashStyle = DashStyle.Dash;
                for (int pct = 0; pct <= 100; pct += 25)
                {
                    int y = bottom - (int)((pct / 100.0) * plotH);
                    g.DrawLine(gridPen, left, y, right, y);
                    g.DrawString(pct + "%", axFont, axBr, Ui.S(2), y - Ui.S(7));
                }
            }

            if (_samples.Count == 0)
            {
                using (Font ef = Ui.Reg(9.2f))
                using (SolidBrush eb = new SolidBrush(Theme.TextMuted))
                {
                    g.DrawString("Collecting live telemetry samples...", ef, eb, left + Ui.S(18), top + plotH / 2 - Ui.S(10));
                }
                return;
            }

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
                ptsLat[i] = new PointF(x, YForPct(Math.Min(100.0, s.LatencyMs / 2.0), top, plotH));
            }

            using (Font tf = Ui.Reg(7.8f))
            using (SolidBrush tb = new SolidBrush(Theme.TextDim))
            {
                int labelCount = Math.Min(6, n);
                int tw = Ui.S(48);
                for (int k = 0; k < labelCount; k++)
                {
                    int idx = labelCount == 1 ? 0 : (int)Math.Round(k * (n - 1) / (double)(labelCount - 1));
                    string tstr = _samples[idx].Time.ToString("HH:mm:ss");
                    float x = ptsCpu[idx].X;
                    g.DrawString(tstr, tf, tb, Math.Max(left, Math.Min(right - tw, x - tw / 2f)), bottom + Ui.S(5));
                }
            }

            if (n > 1)
            {
                GraphicsPath area = new GraphicsPath();
                area.AddCurve(ptsCpu, 0.25f);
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

            DrawSeries(g, ptsLat, Theme.Green, 1.6f);
            DrawSeries(g, ptsDisk, Theme.Violet, 1.6f);
            DrawSeries(g, ptsRam, Theme.Cyan, 1.8f);
            DrawSeries(g, ptsCpu, Theme.Accent, 2.2f);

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

                int tipW = Ui.S(198);
                int rowStep = Ui.S(18);
                int tipH = Ui.S(34) + rowStep * 4;
                int tx = (int)hx + Ui.S(14);
                if (tx + tipW > right) tx = (int)hx - tipW - Ui.S(14);
                if (tx < left) tx = left + Ui.S(4);
                int ty = top + Ui.S(6);

                Rectangle tipRect = new Rectangle(tx, ty, tipW, tipH);
                using (GraphicsPath tgp = Theme.RoundedPath(tipRect, Ui.S(12)))
                using (SolidBrush tbg = new SolidBrush(Color.FromArgb(244, 22, 26, 35)))
                using (Pen tpen = new Pen(Color.FromArgb(55, 65, 81), 1f))
                {
                    g.FillPath(tbg, tgp);
                    g.DrawPath(tpen, tgp);
                }

                using (Font hdrF = Ui.Semi(8.2f))
                using (Font rowF = Ui.Reg(8.2f))
                using (SolidBrush hdrBr = new SolidBrush(Theme.TextPrimary))
                using (SolidBrush mutBr = new SolidBrush(Theme.TextMuted))
                {
                    int pad = Ui.S(11);
                    int ry = ty + Ui.S(29);
                    g.DrawString(hs.Time.ToString("MMM dd, HH:mm:ss"), hdrF, hdrBr, tx + pad, ty + Ui.S(8));
                    DrawTipRow(g, tx + pad, ry, tipW - pad * 2, Theme.Accent, "CPU Load", string.Format("{0:F0}%", hs.CpuPercent), rowF, mutBr, hdrBr);
                    DrawTipRow(g, tx + pad, ry + rowStep, tipW - pad * 2, Theme.Cyan, "Memory", string.Format("{0:F0}%", hs.RamPercent), rowF, mutBr, hdrBr);
                    DrawTipRow(g, tx + pad, ry + rowStep * 2, tipW - pad * 2, Theme.Violet, "Disk I/O", string.Format("{0:F0}%", hs.DiskPercent), rowF, mutBr, hdrBr);
                    DrawTipRow(g, tx + pad, ry + rowStep * 3, tipW - pad * 2, Theme.Green, "Net Ping", string.Format("{0:F0} ms", hs.LatencyMs), rowF, mutBr, hdrBr);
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
            if (pts.Length == 1) { DrawDot(g, pts[0], col); return; }
            using (Pen p = new Pen(col, width))
            {
                p.LineJoin = LineJoin.Round;
                g.DrawCurve(p, pts, 0.25f);
            }
        }

        private void DrawDot(Graphics g, PointF pt, Color col)
        {
            int r = Ui.S(4);
            using (SolidBrush b = new SolidBrush(col))
            using (Pen ring = new Pen(Theme.Card, 1.5f))
            {
                g.FillEllipse(b, pt.X - r, pt.Y - r, r * 2, r * 2);
                g.DrawEllipse(ring, pt.X - r, pt.Y - r, r * 2, r * 2);
            }
        }

        private int DrawLegendItem(Graphics g, int x, int y, Color c, string text)
        {
            int dot = Ui.S(7);
            using (SolidBrush cb = new SolidBrush(c))
            using (Font f = Ui.Reg(8.1f))
            using (SolidBrush tb = new SolidBrush(Theme.TextMuted))
            {
                SizeF sz = g.MeasureString(text, f);
                g.FillEllipse(cb, x, y + (sz.Height - dot) / 2f, dot, dot);
                g.DrawString(text, f, tb, x + dot + Ui.S(4), y);
                return x + dot + (int)sz.Width + Ui.S(16);
            }
        }

        private void DrawTipRow(Graphics g, int x, int y, int w, Color dot, string name, string val, Font f, Brush mutBr, Brush valBr)
        {
            int d = Ui.S(6);
            using (SolidBrush db = new SolidBrush(dot))
                g.FillEllipse(db, x, y + Ui.S(4), d, d);
            g.DrawString(name, f, mutBr, x + Ui.S(11), y);
            StringFormat sf = new StringFormat { Alignment = StringAlignment.Far };
            g.DrawString(val, f, valBr, new RectangleF(x, y, w, Ui.S(16)), sf);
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
            this.Height = Ui.S(36);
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

            Rectangle r = new Rectangle(Ui.S(10), Ui.S(2), this.Width - Ui.S(20), this.Height - Ui.S(4));
            if (IsActive || _hover)
            {
                Color bg = IsActive ? Theme.CardAlt : Color.FromArgb(20, 24, 32);
                using (GraphicsPath gp = Theme.RoundedPath(r, Ui.S(11)))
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

            StringFormat vCenter = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
            using (Font gf = Ui.Reg(9.2f))
            using (SolidBrush gbr = new SolidBrush(iconCol))
            {
                StringFormat gsf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(Glyph ?? "•", gf, gbr, new RectangleF(Ui.S(16), 0, Ui.S(20), this.Height), gsf);
            }

            int badgeReserve = BadgeCount > 0 ? Ui.S(38) : Ui.S(14);
            using (Font tf = IsActive ? Ui.Semi(9f) : Ui.Reg(9f))
            using (SolidBrush tbr = new SolidBrush(fg))
            {
                RectangleF textRect = new RectangleF(Ui.S(40), 0, Math.Max(40, this.Width - Ui.S(40) - badgeReserve), this.Height);
                g.DrawString(this.Text, tf, tbr, textRect, vCenter);
            }

            if (BadgeCount > 0)
            {
                string btxt = BadgeCount.ToString();
                int bw = Math.Max(Ui.S(20), Ui.S(12) + btxt.Length * Ui.S(6));
                int bh = Ui.S(18);
                Rectangle brRect = new Rectangle(this.Width - bw - Ui.S(16), (this.Height - bh) / 2, bw, bh);
                using (GraphicsPath bgp = Theme.RoundedPath(brRect, bh / 2))
                using (SolidBrush bbg = new SolidBrush(Theme.RedBg))
                using (SolidBrush bfg = new SolidBrush(Theme.Red))
                using (Font bf = Ui.Bold(7.6f))
                {
                    g.FillPath(bbg, bgp);
                    StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(btxt, bf, bfg, brRect, sf);
                }
            }
        }
    }
}
