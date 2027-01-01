using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MSServerMonitor
{
    public class DashboardForm : Form
    {
        public static readonly int WM_SHOWME = NativeMethods.RegisterWindowMessage("WM_MS_SERVER_MONITOR_SHOWME");
        public static readonly int WM_EXIT_CLEAN = NativeMethods.RegisterWindowMessage("WM_MS_SERVER_MONITOR_EXIT");

        private StatusLevel? _lastTrayStatus;

        private MonitorConfig _cfg;
        private string _configPath;
        private bool _portableMode;
        private MonitorSnapshot _lastSnap;
        private bool _isRefreshing;
        private bool _forceExit;
        private int _countdown;
        private string _activePage = "Dashboard";
        private string _summaryFilter = "All"; // All, Tracked, Infra, Alerts
        private string _searchQuery = "";

        private double _prevCpu = -1;
        private double _prevRam = -1;
        private List<TelemetrySample> _history = new List<TelemetrySample>();
        private List<ActivityLogEntry> _logs = new List<ActivityLogEntry>();
        private Dictionary<string, StatusLevel> _prevAlerts = new Dictionary<string, StatusLevel>();

        // Sidebar navs
        private List<NavButton> _navButtons = new List<NavButton>();
        private NavButton _navDashboard;
        private NavButton _navServices;
        private NavButton _navInfra;
        private NavButton _navRouter;
        private NavButton _navDataUsage;
        private NavButton _navAlerts;
        private NavButton _navLogs;
        private NavButton _navPerf;
        private NavButton _navUpdate;
        private Label _lblSideHost;
        private Label _lblSideSub;

        // Top bar
        private TextBox _txtSearch;
        private RoundedCard _searchCard;
        private CaptionPanel _winTitleBar;

        // Hero
        private Label _lblHeroWelcome;
        private Label _lblHeroUser;
        private Label _lblHeroSub;

        // KPI Cards & Responsive Containers
        private TableLayoutPanel _kpiRow;
        private TableLayoutPanel _midRow;
        private RoundedCard _chartCard;
        private RoundedCard _resCard;
        private RoundedCard _sumCard;
        private bool _dashStackedMode;
        private KpiCard _kpiChecks;
        private KpiCard _kpiCpu;
        private KpiCard _kpiRam;
        private KpiCard _kpiNet;

        // Middle Panels
        private TelemetryChartControl _chartMain;
        private SegmentedMeterControl _meterCpu;
        private SegmentedMeterControl _meterRam;
        private SegmentedMeterControl _meterDisk;
        private SegmentedMeterControl _meterNet;
        private Label _lblAnomalyHeader;
        private Label _lblAnomalyBody;

        // Grids & Page Containers
        private Panel _contentHost;
        private Panel _pageDashboard;
        private Panel _pageSingleGrid;
        private Panel _pageRouter;
        private Panel _pageDataUsage;
        private Label _lblPageTitle;
        private FlowLayoutPanel _pageToolbar;
        private PillButton _btnGridAdd;
        private PillButton _btnGridEdit;
        private PillButton _btnGridDelete;
        private PillButton _btnGridRenew;

        // Router page controls
        private ComboBox _cmbRouters;
        private DataGridView _gridRouter;
        private Label _lblRouterStatus;
        private PillButton _btnScanLan;
        private PillButton _btnBlockDev;
        private PillButton _btnUnblockDev;
        private List<LanDevice> _lanDevices = new List<LanDevice>();
        private bool _isScanningLan;

        // Data Usage page controls
        private KpiCard _duToday;
        private KpiCard _duMonth;
        private KpiCard _duSpeed;
        private KpiCard _duSession;
        private DataGridView _gridAdapters;
        private DataGridView _gridUsageHist;

        private DataGridView _gridSummary;
        private DataGridView _gridDetail;
        private PillButton _btnSumAll;
        private PillButton _btnSumTracked;
        private PillButton _btnSumInfra;
        private PillButton _btnSumAlerts;
        private PillButton _btnAddTop;
        private PillButton _btnBellTop;
        private PillButton _btnMaxWin;

        private NotifyIcon _trayIcon;
        private System.Windows.Forms.Timer _timer;

        public DashboardForm(MonitorConfig cfg, string configPath, bool startMinimized, bool portableMode)
        {
            _cfg = cfg;
            _configPath = configPath;
            _portableMode = portableMode;
            _countdown = cfg.RefreshIntervalSeconds;

            DataUsageTracker.Initialize(Path.GetDirectoryName(configPath));
            InitializeUi();
            InitializeTray();

            if (startMinimized)
            {
                this.WindowState = FormWindowState.Minimized;
                this.ShowInTaskbar = false;
            }

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 1000;
            _timer.Tick += OnTimerTick;
            _timer.Start();

            AddLog(StatusLevel.INFO, "System", string.Format("MS Server Monitor v{0} started on {1}", AppInfo.Version, Environment.MachineName));
            TriggerRefreshAsync();
            CheckUpdatesBackground();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_THICKFRAME | WS_SYSMENU -> Native Windows Aero Snap, System Menu, Resize & Taskbar toggle
                cp.Style |= 0x00020000 | 0x00010000 | 0x00040000 | 0x00080000;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                NativeMethods.ChangeWindowMessageFilterEx(this.Handle, WM_SHOWME, 1, IntPtr.Zero);
                NativeMethods.ChangeWindowMessageFilterEx(this.Handle, WM_EXIT_CLEAN, 1, IntPtr.Zero);
            }
            catch { }
            WindowChromeHelper.ApplyDwmChrome(this);
            WindowChromeHelper.UpdateRoundedRegion(this, 14);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (this.IsHandleCreated)
            {
                WindowChromeHelper.UpdateRoundedRegion(this, 14);
                if (_btnMaxWin != null)
                    _btnMaxWin.Text = (this.WindowState == FormWindowState.Maximized) ? "❐" : "□";
                UpdateDashboardResponsiveness();
                AdjustRouterGridColumns();
                this.Invalidate();
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_SHOWME) { RestoreFromTray(); return; }
            if (m.Msg == WM_EXIT_CLEAN) { _forceExit = true; this.Close(); return; }
            if (WindowChromeHelper.HandleNcCalcSize(this, ref m)) return;
            int capH = (_winTitleBar != null) ? _winTitleBar.Height : Ui.S(38);
            if (WindowChromeHelper.HandleResizeHitTest(this, ref m, 6, capH)) return;
            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.K) || keyData == (Keys.Control | Keys.F))
            {
                _txtSearch.Focus();
                _txtSearch.SelectAll();
                return true;
            }
            if (keyData == Keys.F5)
            {
                if (_activePage == "Router") TriggerLanScanAsync();
                else TriggerRefreshAsync();
                return true;
            }
            if (keyData == Keys.Escape && _txtSearch != null && _txtSearch.Focused && !string.IsNullOrEmpty(_txtSearch.Text))
            {
                _txtSearch.Clear();
                return true;
            }
            if (keyData == (Keys.Control | Keys.D1)) { SwitchPage("Dashboard"); return true; }
            if (keyData == (Keys.Control | Keys.D2)) { SwitchPage("Services"); return true; }
            if (keyData == (Keys.Control | Keys.D3)) { SwitchPage("Infra"); return true; }
            if (keyData == (Keys.Control | Keys.D4)) { SwitchPage("Router"); return true; }
            if (keyData == (Keys.Control | Keys.D5)) { SwitchPage("DataUsage"); return true; }
            if (keyData == (Keys.Control | Keys.D6)) { SwitchPage("Alerts"); return true; }
            if (keyData == (Keys.Control | Keys.D7)) { SwitchPage("Logs"); return true; }
            if (keyData == (Keys.Control | Keys.D8)) { SwitchPage("Perf"); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void InitializeUi()
        {
            this.Text = string.Format("MS Server Monitor v{0} - {1}", AppInfo.Version, Environment.MachineName);
            this.FormBorderStyle = FormBorderStyle.None;
            Ui.FitWindowToScreen(this, 1340, 880, 760, 520);
            this.StartPosition = FormStartPosition.Manual;
            this.BackColor = Theme.Canvas;
            this.ForeColor = Theme.TextPrimary;
            this.Font = Ui.Reg(9.5f);
            this.Padding = new Padding(1);
            this.DoubleBuffered = true;
            this.Icon = IconHelper.CreateStatusIcon(StatusLevel.OK);

            // 0. Custom Curvy Dark Window Title Bar
            Panel winTitleBar = BuildWindowTitleBar();

            // 1. Body Container (Sidebar + Right Content)
            Panel bodyWrap = new Panel();
            bodyWrap.Dock = DockStyle.Fill;
            bodyWrap.BackColor = Theme.Canvas;

            Panel sidebar = BuildSidebar();

            Panel rightMain = new Panel();
            rightMain.Dock = DockStyle.Fill;
            rightMain.BackColor = Theme.Canvas;

            Panel topBar = BuildTopBar();

            _contentHost = new Panel();
            _contentHost.Dock = DockStyle.Fill;
            _contentHost.BackColor = Theme.Canvas;
            _contentHost.Padding = Ui.Pad(20, 10, 20, 14);
            _contentHost.Resize += delegate { UpdateDashboardResponsiveness(); };

            _pageDashboard = BuildDashboardPage();
            _pageSingleGrid = BuildDetailPage();
            _pageRouter = BuildRouterPage();
            _pageDataUsage = BuildDataUsagePage();
            _contentHost.Controls.Add(_pageDataUsage);
            _contentHost.Controls.Add(_pageRouter);
            _contentHost.Controls.Add(_pageSingleGrid);
            _contentHost.Controls.Add(_pageDashboard);

            rightMain.Controls.Add(_contentHost);
            rightMain.Controls.Add(topBar);

            bodyWrap.Controls.Add(rightMain);
            bodyWrap.Controls.Add(sidebar);

            this.Controls.Add(bodyWrap);
            this.Controls.Add(winTitleBar);
            this.Paint += delegate(object s, PaintEventArgs e)
            {
                if (Ui.IsWindows11 || this.WindowState == FormWindowState.Maximized) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = Theme.RoundedPath(new Rectangle(0, 0, this.Width - 1, this.Height - 1), Ui.S(14)))
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawPath(p, gp);
            };
            this.Load += delegate { UpdateDashboardResponsiveness(); AdjustRouterGridColumns(); };
            this.FormClosing += OnFormClosing;

            SwitchPage("Dashboard");
        }

        private Panel BuildWindowTitleBar()
        {
            _winTitleBar = new CaptionPanel();
            _winTitleBar.Dock = DockStyle.Top;
            _winTitleBar.Height = Ui.S(38);
            _winTitleBar.BackColor = Theme.Sidebar;
            Bitmap logo = IconHelper.LoadEmbeddedLogo(null);
            string titleStr = string.Format("MS Server Monitor  v{0}  •  {1}", AppInfo.Version, Environment.MachineName);

            _winTitleBar.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                int icoSz = Ui.S(20);
                int icoX = Ui.S(14);
                int icoY = (_winTitleBar.Height - icoSz) / 2;
                if (logo != null)
                    e.Graphics.DrawImage(logo, new Rectangle(icoX, icoY, icoSz, icoSz));
                using (Font tf = Ui.Semi(8.8f))
                using (SolidBrush tb = new SolidBrush(Theme.TextMuted))
                {
                    StringFormat sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                    e.Graphics.DrawString(titleStr, tf, tb, new RectangleF(icoX + icoSz + Ui.S(8), 0, Math.Max(80, _winTitleBar.Width - Ui.S(180)), _winTitleBar.Height), sf);
                }
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawLine(p, 0, _winTitleBar.Height - 1, _winTitleBar.Width, _winTitleBar.Height - 1);
            };

            CaptionFlowPanel winBtns = new CaptionFlowPanel();
            winBtns.Dock = DockStyle.Right;
            winBtns.Width = Ui.S(130);
            winBtns.FlowDirection = FlowDirection.RightToLeft;
            winBtns.Padding = Ui.Pad(0, 6, 14, 0);
            winBtns.BackColor = Theme.Sidebar;

            PillButton btnClose = new PillButton
            {
                Text = "✕",
                Size = Ui.Sz(30, 26),
                CornerRadius = 13,
                FillColor = Theme.CardAlt,
                HoverColor = Color.FromArgb(185, 28, 28),
                BorderColor = Color.Transparent,
                ForeColor = Theme.TextMuted,
                Font = Ui.Reg(8.5f),
                Margin = Ui.Pad(6, 0, 0, 0)
            };
            btnClose.Click += delegate { this.Close(); };

            _btnMaxWin = new PillButton
            {
                Text = "□",
                Size = Ui.Sz(30, 26),
                CornerRadius = 13,
                FillColor = Theme.CardAlt,
                HoverColor = Color.FromArgb(45, 53, 68),
                BorderColor = Color.Transparent,
                ForeColor = Theme.TextMuted,
                Font = Ui.Reg(8.8f),
                Margin = Ui.Pad(6, 0, 0, 0)
            };
            _btnMaxWin.Click += delegate { ToggleMaximize(); };

            PillButton btnMin = new PillButton
            {
                Text = "─",
                Size = Ui.Sz(30, 26),
                CornerRadius = 13,
                FillColor = Theme.CardAlt,
                HoverColor = Color.FromArgb(45, 53, 68),
                BorderColor = Color.Transparent,
                ForeColor = Theme.TextMuted,
                Font = Ui.Reg(8.5f),
                Margin = new Padding(0)
            };
            btnMin.Click += delegate { this.WindowState = FormWindowState.Minimized; };

            winBtns.Controls.Add(btnClose);
            winBtns.Controls.Add(_btnMaxWin);
            winBtns.Controls.Add(btnMin);

            _winTitleBar.Controls.Add(winBtns);
            return _winTitleBar;
        }

        private void ToggleMaximize()
        {
            this.WindowState = (this.WindowState == FormWindowState.Maximized)
                ? FormWindowState.Normal
                : FormWindowState.Maximized;
        }

        private Panel BuildSidebar()
        {
            Panel sb = new Panel();
            sb.Dock = DockStyle.Left;
            sb.Width = Ui.S(222);
            sb.BackColor = Theme.Sidebar;
            sb.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawLine(p, sb.Width - 1, 0, sb.Width - 1, sb.Height);
            };

            // Brand header
            Panel brand = new Panel();
            brand.Dock = DockStyle.Top;
            brand.Height = Ui.S(58);
            brand.BackColor = Theme.Sidebar;
            Bitmap brandLogo = IconHelper.LoadEmbeddedLogo(null);
            brand.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                int boxSz = Ui.S(36);
                Rectangle box = new Rectangle(Ui.S(14), (brand.Height - boxSz) / 2, boxSz, boxSz);
                using (GraphicsPath gp = Theme.RoundedPath(box, Ui.S(8)))
                using (SolidBrush br = new SolidBrush(Theme.Card))
                using (Pen bp = new Pen(Theme.Border, 1f))
                {
                    e.Graphics.FillPath(br, gp);
                    e.Graphics.DrawPath(bp, gp);
                }
                if (brandLogo != null)
                {
                    int pad = Ui.S(3);
                    e.Graphics.DrawImage(brandLogo, new Rectangle(box.X + pad, box.Y + pad, box.Width - pad * 2, box.Height - pad * 2));
                }
                using (Font tf = Ui.Bold(12f))
                using (SolidBrush tb = new SolidBrush(Theme.TextPrimary))
                {
                    StringFormat sf = new StringFormat { LineAlignment = StringAlignment.Center };
                    e.Graphics.DrawString("MONITOR", tf, tb, new RectangleF(box.Right + Ui.S(10), 0, Math.Max(40, brand.Width - box.Right - Ui.S(14)), brand.Height), sf);
                }
            };

            // Bottom Host Card
            Panel hostCard = new Panel();
            hostCard.Dock = DockStyle.Bottom;
            hostCard.Height = Ui.S(66);
            hostCard.BackColor = Theme.Sidebar;
            hostCard.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawLine(p, Ui.S(12), 0, hostCard.Width - Ui.S(12), 0);
                int avSz = Ui.S(34);
                Rectangle av = new Rectangle(Ui.S(16), (hostCard.Height - avSz) / 2, avSz, avSz);
                using (GraphicsPath gp = Theme.RoundedPath(av, Ui.S(8)))
                using (SolidBrush br = new SolidBrush(Theme.Accent))
                    e.Graphics.FillPath(br, gp);
                using (Font af = Ui.Bold(9.5f))
                using (SolidBrush wb = new SolidBrush(Color.White))
                {
                    StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    string init = Environment.MachineName.Length >= 2
                        ? Environment.MachineName.Substring(0, 2).ToUpperInvariant()
                        : "MS";
                    e.Graphics.DrawString(init, af, wb, av, sf);
                }
            };

            _lblSideHost = new Label();
            _lblSideHost.UseMnemonic = false;
            _lblSideHost.Text = Environment.MachineName;
            _lblSideHost.Font = Ui.Semi(9f);
            _lblSideHost.ForeColor = Theme.TextPrimary;
            _lblSideHost.AutoEllipsis = true;
            _lblSideHost.SetBounds(Ui.S(58), Ui.S(15), Ui.S(152), Ui.S(19));

            _lblSideSub = new Label();
            _lblSideSub.UseMnemonic = false;
            _lblSideSub.Text = "Probing...";
            _lblSideSub.Font = Ui.Reg(8f);
            _lblSideSub.ForeColor = Theme.TextMuted;
            _lblSideSub.AutoEllipsis = true;
            _lblSideSub.SetBounds(Ui.S(58), Ui.S(34), Ui.S(152), Ui.S(18));
            hostCard.Controls.Add(_lblSideHost);
            hostCard.Controls.Add(_lblSideSub);

            // Bottom system section
            Panel sysWrap = new Panel();
            sysWrap.Dock = DockStyle.Bottom;
            sysWrap.Height = Ui.S(144);
            sysWrap.BackColor = Theme.Sidebar;

            Label lblSys = MakeSideHeader("SYSTEM", Ui.S(8));
            NavButton navExport = MakeNav("Export Report", "↓", Ui.S(28));
            navExport.Click += OnExportClick;
            _navUpdate = MakeNav("Check for Updates", "↑", Ui.S(66));
            _navUpdate.Click += OnUpdateClick;
            NavButton navSettings = MakeNav("Settings", "⚙", Ui.S(104));
            navSettings.Click += OnSettingsClick;
            sysWrap.Controls.Add(lblSys);
            sysWrap.Controls.Add(navExport);
            sysWrap.Controls.Add(_navUpdate);
            sysWrap.Controls.Add(navSettings);

            // Main nav section
            Panel navWrap = new Panel();
            navWrap.Dock = DockStyle.Fill;
            navWrap.BackColor = Theme.Sidebar;
            navWrap.AutoScroll = true;

            Label lblMain = MakeSideHeader("MAIN NAVIGATION", Ui.S(10));
            _navDashboard = MakeNav("Dashboard", "◈", Ui.S(32));
            _navServices = MakeNav("Services & Checks", "▣", Ui.S(70));
            _navInfra = MakeNav("Infrastructure", "▤", Ui.S(108));
            _navRouter = MakeNav("Router & Devices", "⇄", Ui.S(146));
            _navDataUsage = MakeNav("Data Usage", "⇅", Ui.S(184));
            _navAlerts = MakeNav("Alerts & Incidents", "⚠", Ui.S(222));
            _navLogs = MakeNav("Logs & Activity", "≡", Ui.S(260));
            _navPerf = MakeNav("Performance", "⚡", Ui.S(298));

            _navDashboard.Click += delegate { SwitchPage("Dashboard"); };
            _navServices.Click += delegate { SwitchPage("Services"); };
            _navInfra.Click += delegate { SwitchPage("Infra"); };
            _navRouter.Click += delegate { SwitchPage("Router"); };
            _navDataUsage.Click += delegate { SwitchPage("DataUsage"); };
            _navAlerts.Click += delegate { SwitchPage("Alerts"); };
            _navLogs.Click += delegate { SwitchPage("Logs"); };
            _navPerf.Click += delegate { SwitchPage("Perf"); };

            _navButtons.AddRange(new NavButton[] { _navDashboard, _navServices, _navInfra, _navRouter, _navDataUsage, _navAlerts, _navLogs, _navPerf });

            navWrap.Controls.Add(lblMain);
            navWrap.Controls.Add(_navDashboard);
            navWrap.Controls.Add(_navServices);
            navWrap.Controls.Add(_navInfra);
            navWrap.Controls.Add(_navRouter);
            navWrap.Controls.Add(_navDataUsage);
            navWrap.Controls.Add(_navAlerts);
            navWrap.Controls.Add(_navLogs);
            navWrap.Controls.Add(_navPerf);

            sb.Controls.Add(navWrap);
            sb.Controls.Add(sysWrap);
            sb.Controls.Add(hostCard);
            sb.Controls.Add(brand);
            return sb;
        }

        private Label MakeSideHeader(string text, int y)
        {
            Label l = new Label();
            l.UseMnemonic = false;
            l.Text = text;
            l.Font = Ui.Semi(7.6f);
            l.ForeColor = Theme.TextDim;
            l.SetBounds(Ui.S(18), y, Ui.S(184), Ui.S(16));
            return l;
        }

        private NavButton MakeNav(string text, string glyph, int y)
        {
            NavButton b = new NavButton();
            b.Text = text;
            b.Glyph = glyph;
            b.SetBounds(0, y, Ui.S(220), Ui.S(36));
            return b;
        }

        private Panel BuildTopBar()
        {
            Panel tb = new Panel();
            tb.Dock = DockStyle.Top;
            tb.Height = Ui.S(54);
            tb.BackColor = Theme.Canvas;
            tb.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawLine(p, 0, tb.Height - 1, tb.Width, tb.Height - 1);
            };

            // Search box card (vector magnifying glass + dynamically resized width)
            _searchCard = new RoundedCard();
            _searchCard.CornerRadius = 15;
            _searchCard.FillColor = Theme.Card;
            _searchCard.BorderColor = Theme.Border;
            _searchCard.SetBounds(Ui.S(20), Ui.S(10), Ui.S(340), Ui.S(34));
            _searchCard.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int cy = _searchCard.Height / 2;
                int r = Ui.S(5);
                int cx = Ui.S(16);
                using (Pen gp = new Pen(Theme.TextDim, Math.Max(1.3f, Ui.Sf(1.4f))))
                {
                    e.Graphics.DrawEllipse(gp, cx - r, cy - r - Ui.S(1), r * 2, r * 2);
                    e.Graphics.DrawLine(gp, cx + r - Ui.S(1), cy + r - Ui.S(2), cx + r + Ui.S(4), cy + r + Ui.S(3));
                }
            };

            _txtSearch = new TextBox();
            _txtSearch.BorderStyle = BorderStyle.None;
            _txtSearch.BackColor = Theme.Card;
            _txtSearch.ForeColor = Theme.TextPrimary;
            _txtSearch.Font = Ui.Reg(9.2f);
            _txtSearch.SetBounds(Ui.S(32), Ui.S(8), _searchCard.Width - Ui.S(88), Ui.S(20));
            _txtSearch.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            _txtSearch.HandleCreated += delegate
            {
                try { NativeMethods.SendMessage(_txtSearch.Handle, 0x1501, (IntPtr)1, "Search checks, services, ports..."); } catch { }
            };
            _txtSearch.TextChanged += delegate
            {
                _searchQuery = _txtSearch.Text.Trim();
                RenderCurrentView();
            };

            Label lblShortcut = new Label();
            lblShortcut.UseMnemonic = false;
            lblShortcut.Text = "Ctrl+K";
            lblShortcut.ForeColor = Theme.TextDim;
            lblShortcut.BackColor = Theme.CardAlt;
            lblShortcut.Font = Ui.Reg(7.8f);
            lblShortcut.TextAlign = ContentAlignment.MiddleCenter;
            lblShortcut.SetBounds(_searchCard.Width - Ui.S(54), Ui.S(7), Ui.S(46), Ui.S(20));
            lblShortcut.Anchor = AnchorStyles.Right | AnchorStyles.Top;

            _searchCard.Controls.Add(_txtSearch);
            _searchCard.Controls.Add(lblShortcut);
            tb.Controls.Add(_searchCard);

            // Right controls
            FlowLayoutPanel rightFlow = new FlowLayoutPanel();
            rightFlow.Dock = DockStyle.Right;
            rightFlow.AutoSize = true;
            rightFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            rightFlow.FlowDirection = FlowDirection.RightToLeft;
            rightFlow.Padding = Ui.Pad(0, 10, 20, 0);
            rightFlow.WrapContents = false;

            _btnBellTop = MakeTopBtn("⚠", Theme.Card, Theme.Border, Theme.TextMuted, 36);
            _btnBellTop.CornerRadius = 16;
            _btnBellTop.Click += delegate { SwitchPage("Alerts"); };

            PillButton btnRefresh = MakeTopBtn("↻ Refresh", Theme.Card, Theme.Border, Theme.TextPrimary, 92);
            btnRefresh.CornerRadius = 16;
            btnRefresh.Click += delegate { TriggerRefreshAsync(); };

            _btnAddTop = MakeTopBtn("+ Add Check", Theme.AccentSoft, Color.FromArgb(124, 45, 18), Theme.Accent, 114);
            _btnAddTop.CornerRadius = 16;
            _btnAddTop.Click += OnAddClick;

            rightFlow.Controls.Add(_btnBellTop);
            rightFlow.Controls.Add(btnRefresh);
            rightFlow.Controls.Add(_btnAddTop);
            tb.Controls.Add(rightFlow);

            tb.Resize += delegate
            {
                int maxW = Math.Max(Ui.S(150), tb.ClientSize.Width - rightFlow.Width - Ui.S(44));
                _searchCard.Width = Math.Min(Ui.S(360), maxW);
            };

            return tb;
        }

        private Panel BuildDashboardPage()
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.BackColor = Theme.Canvas;
            p.AutoScroll = true;

            // Hero greeting
            Panel hero = new Panel();
            hero.Dock = DockStyle.Top;
            hero.Height = Ui.S(58);
            hero.BackColor = Theme.Canvas;

            FlowLayoutPanel heroTitleFlow = new FlowLayoutPanel();
            heroTitleFlow.Dock = DockStyle.Top;
            heroTitleFlow.AutoSize = true;
            heroTitleFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            heroTitleFlow.WrapContents = false;
            heroTitleFlow.Margin = new Padding(0);
            heroTitleFlow.Padding = new Padding(0);
            heroTitleFlow.BackColor = Theme.Canvas;

            _lblHeroWelcome = new Label();
            _lblHeroWelcome.UseMnemonic = false;
            _lblHeroWelcome.Text = "Welcome back, ";
            _lblHeroWelcome.Font = Ui.Semi(15.5f);
            _lblHeroWelcome.ForeColor = Theme.TextPrimary;
            _lblHeroWelcome.AutoSize = true;
            _lblHeroWelcome.Margin = new Padding(0);

            _lblHeroUser = new Label();
            _lblHeroUser.UseMnemonic = false;
            _lblHeroUser.Text = Environment.UserName;
            _lblHeroUser.Font = Ui.Semi(15.5f);
            _lblHeroUser.ForeColor = Theme.Accent;
            _lblHeroUser.AutoSize = true;
            _lblHeroUser.Margin = new Padding(0);

            heroTitleFlow.Controls.Add(_lblHeroWelcome);
            heroTitleFlow.Controls.Add(_lblHeroUser);

            _lblHeroSub = new Label();
            _lblHeroSub.UseMnemonic = false;
            _lblHeroSub.Text = "Initializing live server health probes...";
            _lblHeroSub.Font = Ui.Reg(8.8f);
            _lblHeroSub.ForeColor = Theme.TextMuted;
            _lblHeroSub.Dock = DockStyle.Top;
            _lblHeroSub.AutoEllipsis = true;
            _lblHeroSub.Height = Ui.S(22);

            hero.Controls.Add(_lblHeroSub);
            hero.Controls.Add(heroTitleFlow);

            // 4 KPI Cards Row (collapses 4x1 -> 2x2 on narrow viewports)
            _kpiRow = new TableLayoutPanel();
            _kpiRow.Dock = DockStyle.Top;
            _kpiRow.Height = Ui.S(136);
            _kpiRow.ColumnCount = 4;
            _kpiRow.RowCount = 1;
            _kpiRow.Padding = Ui.Pad(0, 4, 0, 8);
            for (int i = 0; i < 4; i++)
                _kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            _kpiRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            _kpiChecks = new KpiCard { Dock = DockStyle.Fill, TitleText = "Active Checks", ValueText = "0", UnitText = "Checks", Glyph = "▣", FooterLeft = "Probing...", BadgeText = "INIT" };
            _kpiCpu = new KpiCard { Dock = DockStyle.Fill, TitleText = "CPU Load", ValueText = "0%", UnitText = "", Glyph = "⚙", FooterLeft = "Local processor", BadgeText = "0%" };
            _kpiRam = new KpiCard { Dock = DockStyle.Fill, TitleText = "Memory Usage", ValueText = "0%", UnitText = "", Glyph = "◈", FooterLeft = "RAM", BadgeText = "0%" };
            _kpiNet = new KpiCard { Dock = DockStyle.Fill, TitleText = "Data Usage (Today)", ValueText = "0 MB", UnitText = "", Glyph = "⇅", FooterLeft = "↓ 0 MB  ↑ 0 MB", BadgeText = "...", Margin = new Padding(0) };

            _kpiRow.Controls.Add(_kpiChecks, 0, 0);
            _kpiRow.Controls.Add(_kpiCpu, 1, 0);
            _kpiRow.Controls.Add(_kpiRam, 2, 0);
            _kpiRow.Controls.Add(_kpiNet, 3, 0);

            // Middle Row: Chart (65%) + Resource Usage Card (35%) (stacks vertically on narrow viewports)
            _midRow = new TableLayoutPanel();
            _midRow.Dock = DockStyle.Top;
            _midRow.Height = Ui.S(304);
            _midRow.ColumnCount = 2;
            _midRow.RowCount = 1;
            _midRow.Padding = Ui.Pad(0, 4, 0, 10);
            _midRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65f));
            _midRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35f));
            _midRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // Chart Card
            _chartCard = new RoundedCard();
            _chartCard.Dock = DockStyle.Fill;
            _chartCard.Margin = Ui.Pad(0, 0, 12, 0);
            _chartCard.Padding = Ui.Pad(14, 12, 14, 10);

            Label lblChartTitle = new Label();
            lblChartTitle.UseMnemonic = false;
            lblChartTitle.Text = "●  Live Response Time & Resource Telemetry";
            lblChartTitle.Font = Ui.Semi(10f);
            lblChartTitle.ForeColor = Theme.TextPrimary;
            lblChartTitle.Dock = DockStyle.Top;
            lblChartTitle.Height = Ui.S(26);

            _chartMain = new TelemetryChartControl();
            _chartMain.Dock = DockStyle.Fill;

            _chartCard.Controls.Add(_chartMain);
            _chartCard.Controls.Add(lblChartTitle);

            // Resource Usage Card
            _resCard = new RoundedCard();
            _resCard.Dock = DockStyle.Fill;
            _resCard.Margin = new Padding(0);
            _resCard.Padding = Ui.Pad(16, 12, 16, 12);

            Label lblResTitle = new Label();
            lblResTitle.UseMnemonic = false;
            lblResTitle.Text = "▤  Resource Usage (live)";
            lblResTitle.Font = Ui.Semi(10f);
            lblResTitle.ForeColor = Theme.TextPrimary;
            lblResTitle.Dock = DockStyle.Top;
            lblResTitle.Height = Ui.S(26);

            Panel resBody = new Panel();
            resBody.Dock = DockStyle.Fill;
            resBody.BackColor = Theme.Card;

            _meterCpu = new SegmentedMeterControl { LabelText = "CPU Load", Dock = DockStyle.Top };
            _meterRam = new SegmentedMeterControl { LabelText = "Memory", Dock = DockStyle.Top };
            _meterDisk = new SegmentedMeterControl { LabelText = "Disk I/O", Dock = DockStyle.Top };
            _meterNet = new SegmentedMeterControl { LabelText = "Network Traffic", Dock = DockStyle.Top };

            RoundedCard anomalyBox = new RoundedCard();
            anomalyBox.CornerRadius = 12;
            anomalyBox.FillColor = Theme.CardAlt;
            anomalyBox.BorderColor = Theme.Border;
            anomalyBox.Dock = DockStyle.Bottom;
            anomalyBox.Height = Ui.S(58);
            anomalyBox.Padding = Ui.Pad(10, 6, 10, 6);

            _lblAnomalyHeader = new Label();
            _lblAnomalyHeader.UseMnemonic = false;
            _lblAnomalyHeader.Text = "✓  All systems healthy";
            _lblAnomalyHeader.Font = Ui.Semi(8.5f);
            _lblAnomalyHeader.ForeColor = Theme.Green;
            _lblAnomalyHeader.Dock = DockStyle.Top;
            _lblAnomalyHeader.Height = Ui.S(19);

            _lblAnomalyBody = new Label();
            _lblAnomalyBody.UseMnemonic = false;
            _lblAnomalyBody.Text = "No active warnings or critical anomalies.";
            _lblAnomalyBody.Font = Ui.Reg(8f);
            _lblAnomalyBody.ForeColor = Theme.TextMuted;
            _lblAnomalyBody.Dock = DockStyle.Fill;

            anomalyBox.Controls.Add(_lblAnomalyBody);
            anomalyBox.Controls.Add(_lblAnomalyHeader);

            resBody.Controls.Add(anomalyBox);
            resBody.Controls.Add(_meterNet);
            resBody.Controls.Add(_meterDisk);
            resBody.Controls.Add(_meterRam);
            resBody.Controls.Add(_meterCpu);

            _resCard.Controls.Add(resBody);
            _resCard.Controls.Add(lblResTitle);

            _midRow.Controls.Add(_chartCard, 0, 0);
            _midRow.Controls.Add(_resCard, 1, 0);

            // Bottom Card: Summary Table
            _sumCard = new RoundedCard();
            _sumCard.Dock = DockStyle.Fill;
            _sumCard.MinimumSize = new Size(0, Ui.S(210));
            _sumCard.Padding = Ui.Pad(14, 10, 14, 10);

            Panel sumHdr = new Panel();
            sumHdr.Dock = DockStyle.Top;
            sumHdr.Height = Ui.S(36);
            sumHdr.BackColor = Theme.Card;

            Label lblSumTitle = new Label();
            lblSumTitle.UseMnemonic = false;
            lblSumTitle.Text = "▤  Server & Service Summary";
            lblSumTitle.Font = Ui.Semi(10f);
            lblSumTitle.ForeColor = Theme.TextPrimary;
            lblSumTitle.AutoSize = true;
            lblSumTitle.Location = new Point(Ui.S(2), Ui.S(6));

            FlowLayoutPanel sumFilterFlow = new FlowLayoutPanel();
            sumFilterFlow.Dock = DockStyle.Right;
            sumFilterFlow.AutoSize = true;
            sumFilterFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            sumFilterFlow.FlowDirection = FlowDirection.RightToLeft;
            sumFilterFlow.WrapContents = false;
            sumFilterFlow.BackColor = Theme.Card;

            _btnSumAlerts = MakeFilterPill("Alerts", false);
            _btnSumInfra = MakeFilterPill("Infra", false);
            _btnSumTracked = MakeFilterPill("Tracked", false);
            _btnSumAll = MakeFilterPill("All", true);

            _btnSumAll.Click += delegate { SetSummaryFilter("All"); };
            _btnSumTracked.Click += delegate { SetSummaryFilter("Tracked"); };
            _btnSumInfra.Click += delegate { SetSummaryFilter("Infra"); };
            _btnSumAlerts.Click += delegate { SetSummaryFilter("Alerts"); };

            sumFilterFlow.Controls.AddRange(new Control[] { _btnSumAlerts, _btnSumInfra, _btnSumTracked, _btnSumAll });
            sumHdr.Controls.Add(lblSumTitle);
            sumHdr.Controls.Add(sumFilterFlow);

            _gridSummary = CreateModernGrid();
            _gridSummary.Columns.Add("Type", "Type");
            _gridSummary.Columns.Add("Name", "Service / Component");
            _gridSummary.Columns.Add("Status", "Status");
            _gridSummary.Columns.Add("Target", "Target");
            _gridSummary.Columns.Add("Result", "Probe / Summary");
            _gridSummary.Columns.Add("Expiry", "Expiry / Detail");
            _gridSummary.Columns.Add("Notes", "Notes");
            _gridSummary.Columns["Type"].Width = Ui.S(76);
            _gridSummary.Columns["Name"].Width = Ui.S(175);
            _gridSummary.Columns["Status"].Width = Ui.S(84);
            _gridSummary.Columns["Target"].Width = Ui.S(130);
            _gridSummary.Columns["Result"].Width = Ui.S(175);
            _gridSummary.Columns["Expiry"].Width = Ui.S(120);
            _gridSummary.Columns["Notes"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            AttachGridMenus(_gridSummary);

            _sumCard.Controls.Add(_gridSummary);
            _sumCard.Controls.Add(sumHdr);

            p.Controls.Add(_sumCard);
            p.Controls.Add(_midRow);
            p.Controls.Add(_kpiRow);
            p.Controls.Add(hero);
            return p;
        }

        private void UpdateDashboardResponsiveness()
        {
            if (_contentHost == null || _kpiRow == null || _midRow == null || _sumCard == null) return;
            int availW = Math.Max(Ui.S(360), _contentHost.ClientSize.Width - _contentHost.Padding.Horizontal);
            int availH = Math.Max(Ui.S(360), _contentHost.ClientSize.Height - _contentHost.Padding.Vertical);
            bool narrow = availW < Ui.S(840);

            if (narrow != _dashStackedMode)
            {
                _dashStackedMode = narrow;
                _kpiRow.SuspendLayout();
                _kpiRow.ColumnStyles.Clear();
                _kpiRow.RowStyles.Clear();
                if (narrow)
                {
                    _kpiRow.ColumnCount = 2;
                    _kpiRow.RowCount = 2;
                    _kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
                    _kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
                    _kpiRow.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
                    _kpiRow.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
                    _kpiRow.SetCellPosition(_kpiChecks, new TableLayoutPanelCellPosition(0, 0));
                    _kpiRow.SetCellPosition(_kpiCpu, new TableLayoutPanelCellPosition(1, 0));
                    _kpiRow.SetCellPosition(_kpiRam, new TableLayoutPanelCellPosition(0, 1));
                    _kpiRow.SetCellPosition(_kpiNet, new TableLayoutPanelCellPosition(1, 1));
                    _kpiChecks.Margin = Ui.Pad(0, 0, 10, 8);
                    _kpiCpu.Margin = Ui.Pad(0, 0, 0, 8);
                    _kpiRam.Margin = Ui.Pad(0, 0, 10, 0);
                    _kpiNet.Margin = new Padding(0);
                    _kpiRow.Height = Ui.S(256);
                }
                else
                {
                    _kpiRow.ColumnCount = 4;
                    _kpiRow.RowCount = 1;
                    for (int i = 0; i < 4; i++) _kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
                    _kpiRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                    _kpiRow.SetCellPosition(_kpiChecks, new TableLayoutPanelCellPosition(0, 0));
                    _kpiRow.SetCellPosition(_kpiCpu, new TableLayoutPanelCellPosition(1, 0));
                    _kpiRow.SetCellPosition(_kpiRam, new TableLayoutPanelCellPosition(2, 0));
                    _kpiRow.SetCellPosition(_kpiNet, new TableLayoutPanelCellPosition(3, 0));
                    _kpiChecks.Margin = Ui.Pad(0, 0, 12, 0);
                    _kpiCpu.Margin = Ui.Pad(0, 0, 12, 0);
                    _kpiRam.Margin = Ui.Pad(0, 0, 12, 0);
                    _kpiNet.Margin = new Padding(0);
                    _kpiRow.Height = Ui.S(136);
                }
                _kpiRow.ResumeLayout();

                _midRow.SuspendLayout();
                _midRow.ColumnStyles.Clear();
                _midRow.RowStyles.Clear();
                if (narrow)
                {
                    _midRow.ColumnCount = 1;
                    _midRow.RowCount = 2;
                    _midRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
                    _midRow.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(230)));
                    _midRow.RowStyles.Add(new RowStyle(SizeType.Absolute, Ui.S(256)));
                    _midRow.SetCellPosition(_chartCard, new TableLayoutPanelCellPosition(0, 0));
                    _midRow.SetCellPosition(_resCard, new TableLayoutPanelCellPosition(0, 1));
                    _chartCard.Margin = Ui.Pad(0, 0, 0, 10);
                    _resCard.Margin = new Padding(0);
                    _midRow.Height = Ui.S(500);
                }
                else
                {
                    _midRow.ColumnCount = 2;
                    _midRow.RowCount = 1;
                    _midRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65f));
                    _midRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35f));
                    _midRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                    _midRow.SetCellPosition(_chartCard, new TableLayoutPanelCellPosition(0, 0));
                    _midRow.SetCellPosition(_resCard, new TableLayoutPanelCellPosition(1, 0));
                    _chartCard.Margin = Ui.Pad(0, 0, 12, 0);
                    _resCard.Margin = new Padding(0);
                }
                _midRow.ResumeLayout();
            }

            if (!narrow)
            {
                // Leave generous room for _sumCard on shorter screens (e.g. 768p laptops)
                int targetMidH = Math.Max(Ui.S(236), Math.Min(Ui.S(314), availH - _kpiRow.Height - Ui.S(275)));
                if (Math.Abs(_midRow.Height - targetMidH) > 4)
                    _midRow.Height = targetMidH;
            }
        }

        private void AdjustRouterGridColumns()
        {
            if (_gridRouter == null || _gridRouter.Columns.Count < 11) return;
            int w = _gridRouter.ClientSize.Width;
            if (w <= 100) return;

            // Proportionally scale fixed columns cleanly so horizontal scrollbar doesn't trigger at 1366x768 or 1920x1080
            bool compact = w < Ui.S(960);
            _gridRouter.Columns["Status"].Width = Ui.S(compact ? 58 : 64);
            _gridRouter.Columns["IP"].Width = Ui.S(compact ? 94 : 102);
            _gridRouter.Columns["MAC"].Width = Ui.S(compact ? 110 : 120);
            _gridRouter.Columns["Hostname"].Width = Ui.S(compact ? 112 : 128);
            _gridRouter.Columns["Vendor"].Visible = w >= Ui.S(820);
            _gridRouter.Columns["Vendor"].Width = Ui.S(92);
            _gridRouter.Columns["Conn"].Width = Ui.S(compact ? 92 : 108);
            _gridRouter.Columns["DL"].Width = Ui.S(compact ? 62 : 68);
            _gridRouter.Columns["UL"].Width = Ui.S(compact ? 62 : 68);
            _gridRouter.Columns["TotData"].Visible = w >= Ui.S(760);
            _gridRouter.Columns["TotData"].Width = Ui.S(70);
            _gridRouter.Columns["Ping"].Width = Ui.S(54);
        }

        private Panel BuildDetailPage()
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.BackColor = Theme.Canvas;

            Panel hdr = new Panel();
            hdr.Dock = DockStyle.Top;
            hdr.Height = Ui.S(46);
            hdr.BackColor = Theme.Canvas;

            _lblPageTitle = new Label();
            _lblPageTitle.UseMnemonic = false;
            _lblPageTitle.Text = "Services & Checks";
            _lblPageTitle.Font = Ui.Semi(14f);
            _lblPageTitle.ForeColor = Theme.TextPrimary;
            _lblPageTitle.AutoSize = true;
            _lblPageTitle.Location = new Point(0, Ui.S(8));

            _pageToolbar = new FlowLayoutPanel();
            _pageToolbar.Dock = DockStyle.Right;
            _pageToolbar.AutoSize = true;
            _pageToolbar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _pageToolbar.FlowDirection = FlowDirection.RightToLeft;
            _pageToolbar.WrapContents = false;
            _pageToolbar.Padding = Ui.Pad(0, 6, 0, 0);

            _btnGridDelete = MakeTopBtn("Delete", Theme.RedBg, Theme.Red, Theme.Red, 76);
            _btnGridEdit = MakeTopBtn("Edit", Theme.CardAlt, Theme.Border, Theme.TextPrimary, 72);
            _btnGridRenew = MakeTopBtn("Mark Renewed (+Cycle)", Theme.GreenBg, Theme.Green, Theme.Green, 165);
            _btnGridAdd = MakeTopBtn("+ Add Check", Theme.AccentSoft, Theme.Accent, Theme.Accent, 105);

            _btnGridAdd.Click += OnAddClick;
            _btnGridEdit.Click += OnEditClick;
            _btnGridDelete.Click += OnDeleteClick;
            _btnGridRenew.Click += OnRenewClick;

            _pageToolbar.Controls.AddRange(new Control[] { _btnGridDelete, _btnGridEdit, _btnGridRenew, _btnGridAdd });
            hdr.Controls.Add(_lblPageTitle);
            hdr.Controls.Add(_pageToolbar);

            RoundedCard gridCard = new RoundedCard();
            gridCard.Dock = DockStyle.Fill;
            gridCard.Padding = Ui.Pad(14, 12, 14, 12);

            _gridDetail = CreateModernGrid();
            AttachGridMenus(_gridDetail);
            gridCard.Controls.Add(_gridDetail);

            p.Controls.Add(gridCard);
            p.Controls.Add(hdr);
            return p;
        }

        private Panel BuildRouterPage()
        {
            RouterManager.EnsureDefaultRouters(_cfg, _configPath);

            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.BackColor = Theme.Canvas;

            // Header row
            Panel hdr = new Panel { Dock = DockStyle.Top, Height = Ui.S(52), BackColor = Theme.Canvas };
            Label lblTitle = new Label
            {
                UseMnemonic = false,
                Text = "Router & Connected LAN Devices",
                Font = Ui.Semi(14f),
                ForeColor = Theme.TextPrimary,
                AutoSize = true,
                Location = new Point(0, Ui.S(6))
            };
            _lblRouterStatus = new Label
            {
                UseMnemonic = false,
                Text = "Select a router and click Scan LAN to view connected devices",
                Font = Ui.Reg(8.8f),
                ForeColor = Theme.TextMuted,
                Dock = DockStyle.Bottom,
                Height = Ui.S(20),
                AutoEllipsis = true
            };
            hdr.Controls.Add(lblTitle);
            hdr.Controls.Add(_lblRouterStatus);

            // Responsive wrapping Router + Device Action Card
            RoundedCard barCard = new RoundedCard
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = Ui.Pad(10, 8, 10, 8),
                Margin = Ui.Pad(0, 6, 0, 10)
            };

            FlowLayoutPanel actionWrap = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = Theme.Card
            };

            _cmbRouters = new ComboBox
            {
                Width = Ui.S(155),
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Theme.CardAlt,
                ForeColor = Theme.TextPrimary,
                Font = Ui.Reg(9f),
                Margin = Ui.Pad(0, 4, 6, 4)
            };
            RefreshRouterCombo();
            _cmbRouters.SelectedIndexChanged += delegate { if (_activePage == "Router") TriggerLanScanAsync(); };

            PillButton btnAddRouter = MakeTopBtn("+ Router", Theme.AccentSoft, Color.FromArgb(124, 45, 18), Theme.Accent, 72);
            btnAddRouter.Margin = Ui.Pad(4, 2, 2, 2);
            btnAddRouter.Click += OnAddRouterClick;
            PillButton btnEditRouter = MakeTopBtn("Edit", Theme.CardAlt, Theme.Border, Theme.TextPrimary, 46);
            btnEditRouter.Margin = Ui.Pad(4, 2, 2, 2);
            btnEditRouter.Click += OnEditRouterClick;
            PillButton btnDelRouter = MakeTopBtn("Del", Theme.RedBg, Theme.Red, Theme.Red, 42);
            btnDelRouter.Margin = Ui.Pad(4, 2, 2, 2);
            btnDelRouter.Click += OnDeleteRouterClick;
            PillButton btnPortal = MakeTopBtn("Portal", Theme.CardAlt, Theme.Border, Theme.Cyan, 56);
            btnPortal.Margin = Ui.Pad(4, 2, 12, 2);
            btnPortal.Click += OnOpenRouterPortalClick;

            _btnScanLan = MakeTopBtn("↻ Scan LAN", Theme.AccentSoft, Color.FromArgb(124, 45, 18), Theme.Accent, 88);
            _btnScanLan.Margin = Ui.Pad(4, 2, 2, 2);
            _btnScanLan.Click += delegate { TriggerLanScanAsync(); };
            PillButton btnPorts = MakeTopBtn("Ports", Theme.CardAlt, Theme.Border, Theme.Cyan, 58);
            btnPorts.Margin = Ui.Pad(4, 2, 2, 2);
            btnPorts.Click += OnInspectPortsClick;
            _btnBlockDev = MakeTopBtn("Block", Theme.RedBg, Theme.Red, Theme.Red, 58);
            _btnBlockDev.Margin = Ui.Pad(4, 2, 2, 2);
            _btnBlockDev.Click += OnBlockDeviceClick;
            _btnUnblockDev = MakeTopBtn("Unblock", Theme.GreenBg, Theme.Green, Theme.Green, 66);
            _btnUnblockDev.Margin = Ui.Pad(4, 2, 2, 2);
            _btnUnblockDev.Click += OnUnblockDeviceClick;
            PillButton btnWol = MakeTopBtn("Wake LAN", Theme.CardAlt, Theme.Border, Theme.TextPrimary, 74);
            btnWol.Margin = Ui.Pad(4, 2, 2, 2);
            btnWol.Click += OnWakeOnLanClick;
            PillButton btnRename = MakeTopBtn("Rename", Theme.CardAlt, Theme.Border, Theme.TextPrimary, 66);
            btnRename.Margin = Ui.Pad(4, 2, 2, 2);
            btnRename.Click += OnRenameDeviceClick;
            PillButton btnCopyMac = MakeTopBtn("Copy MAC", Theme.CardAlt, Theme.Border, Theme.TextPrimary, 74);
            btnCopyMac.Margin = Ui.Pad(4, 2, 2, 2);
            btnCopyMac.Click += OnCopyDeviceMacClick;

            actionWrap.Controls.AddRange(new Control[] {
                _cmbRouters, btnAddRouter, btnEditRouter, btnDelRouter, btnPortal,
                _btnScanLan, btnPorts, _btnBlockDev, _btnUnblockDev, btnWol, btnRename, btnCopyMac
            });
            barCard.Controls.Add(actionWrap);

            // Devices Grid Card
            RoundedCard gridCard = new RoundedCard
            {
                Dock = DockStyle.Fill,
                Padding = Ui.Pad(14, 12, 14, 12)
            };

            _gridRouter = CreateModernGrid();
            _gridRouter.Columns.Add("Status", "Status");
            _gridRouter.Columns.Add("IP", "IP Address");
            _gridRouter.Columns.Add("MAC", "MAC Address");
            _gridRouter.Columns.Add("Hostname", "Device Name");
            _gridRouter.Columns.Add("Vendor", "Vendor");
            _gridRouter.Columns.Add("Conn", "Connection");
            _gridRouter.Columns.Add("DL", "Download ↓");
            _gridRouter.Columns.Add("UL", "Upload ↑");
            _gridRouter.Columns.Add("TotData", "Total Data");
            _gridRouter.Columns.Add("Ping", "Latency");
            _gridRouter.Columns.Add("OpenPorts", "Open Ports");
            _gridRouter.Columns["Status"].Width = Ui.S(64);
            _gridRouter.Columns["IP"].Width = Ui.S(102);
            _gridRouter.Columns["MAC"].Width = Ui.S(120);
            _gridRouter.Columns["Hostname"].Width = Ui.S(128);
            _gridRouter.Columns["Vendor"].Width = Ui.S(96);
            _gridRouter.Columns["Conn"].Width = Ui.S(108);
            _gridRouter.Columns["DL"].Width = Ui.S(68);
            _gridRouter.Columns["UL"].Width = Ui.S(68);
            _gridRouter.Columns["TotData"].Width = Ui.S(74);
            _gridRouter.Columns["Ping"].Width = Ui.S(58);
            _gridRouter.Columns["OpenPorts"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _gridRouter.Columns["OpenPorts"].MinimumWidth = Ui.S(100);
            _gridRouter.Resize += delegate { AdjustRouterGridColumns(); };

            ContextMenuStrip rctx = new ContextMenuStrip();
            rctx.Items.Add("Inspect / Scan All Ports (1-65535)", null, OnInspectPortsClick);
            rctx.Items.Add("Rename Device", null, OnRenameDeviceClick);
            rctx.Items.Add("Block / Remove Device", null, OnBlockDeviceClick);
            rctx.Items.Add("Unblock Device", null, OnUnblockDeviceClick);
            rctx.Items.Add("Open Router Portal (Copy MAC)", null, OnOpenPortalWithMacClick);
            rctx.Items.Add(new ToolStripSeparator());
            rctx.Items.Add("Send Wake-on-LAN", null, OnWakeOnLanClick);
            rctx.Items.Add("Copy MAC Address", null, OnCopyDeviceMacClick);
            rctx.Items.Add("Copy IP Address", null, OnCopyDeviceIpClick);
            _gridRouter.ContextMenuStrip = rctx;
            _gridRouter.CellDoubleClick += OnRenameDeviceClick;

            gridCard.Controls.Add(_gridRouter);

            Panel spacer = new Panel { Dock = DockStyle.Top, Height = Ui.S(10), BackColor = Theme.Canvas };
            p.Controls.Add(gridCard);
            p.Controls.Add(spacer);
            p.Controls.Add(barCard);
            p.Controls.Add(hdr);
            return p;
        }

        private void RefreshRouterCombo()
        {
            if (_cmbRouters == null) return;
            int prev = _cmbRouters.SelectedIndex;
            _cmbRouters.Items.Clear();
            foreach (RouterProfile rp in _cfg.Routers)
            {
                _cmbRouters.Items.Add(string.Format("{0} ({1})", rp.Name, rp.GatewayIp));
            }
            if (_cmbRouters.Items.Count > 0)
                _cmbRouters.SelectedIndex = (prev >= 0 && prev < _cmbRouters.Items.Count) ? prev : 0;
        }

        private RouterProfile GetSelectedRouter()
        {
            if (_cmbRouters == null || _cmbRouters.SelectedIndex < 0 || _cmbRouters.SelectedIndex >= _cfg.Routers.Count)
                return null;
            return _cfg.Routers[_cmbRouters.SelectedIndex];
        }

        private void TriggerLanScanAsync()
        {
            if (_isScanningLan) return;
            RouterProfile router = GetSelectedRouter();
            if (router == null)
            {
                MessageBox.Show(this, "Add a router first (+ Router).", "Router Scanner", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _isScanningLan = true;
            _btnScanLan.Enabled = false;
            _lblRouterStatus.Text = string.Format("Scanning {0} ({1}) subnet...", router.Name, router.GatewayIp);

            Thread t = new Thread(delegate()
            {
                List<LanDevice> devs = RouterManager.ScanRouterNetwork(router, _cfg);
                if (this.IsHandleCreated && !this.IsDisposed)
                {
                    try
                    {
                        this.BeginInvoke((MethodInvoker)delegate
                        {
                            _lanDevices = devs;
                            _isScanningLan = false;
                            _btnScanLan.Enabled = true;
                            int blockedCount = 0;
                            long sumRouterBytes = 0;
                            foreach (LanDevice ld in devs)
                            {
                                if (ld.IsBlocked) blockedCount++;
                                sumRouterBytes += ld.DownloadBytes + ld.UploadBytes;
                            }
                            string byteNote = sumRouterBytes > 0
                                ? ("Total Router Data: " + DataUsageTracker.FormatBytes(sumRouterBytes))
                                : "Per-user GB requires MikroTik / OpenWrt router";
                            _lblRouterStatus.Text = string.Format("{0} ({1})  •  {2} online  •  {3} blocked  •  {4}  •  {5}",
                                router.Name, router.GatewayIp, devs.Count, blockedCount, byteNote, DateTime.Now.ToString("HH:mm:ss"));
                            _navRouter.BadgeCount = devs.Count;
                            _navRouter.Invalidate();
                            RenderRouterGrid();
                        });
                    }
                    catch { }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void RenderRouterGrid()
        {
            if (_gridRouter == null) return;
            _gridRouter.SuspendLayout();
            _gridRouter.Rows.Clear();
            foreach (LanDevice d in _lanDevices)
            {
                if (!MatchesSearch(d.IpAddress, d.MacAddress, d.Hostname, d.Vendor, d.ConnectionType, d.OpenPortsSummary)) continue;
                bool hasBytes = d.DownloadBytes > 0 || d.UploadBytes > 0;
                string dlStr = hasBytes ? DataUsageTracker.FormatBytes(d.DownloadBytes) : "-";
                string ulStr = hasBytes ? DataUsageTracker.FormatBytes(d.UploadBytes) : "-";
                string totStr = hasBytes ? DataUsageTracker.FormatBytes(d.DownloadBytes + d.UploadBytes) : "-";
                string portsStr = string.IsNullOrEmpty(d.OpenPortsSummary) ? "-" : d.OpenPortsSummary;
                int idx = _gridRouter.Rows.Add(
                    d.IsBlocked ? "Blocked" : "Online",
                    d.IpAddress, d.MacAddress, d.Hostname, d.Vendor, d.ConnectionType,
                    dlStr, ulStr, totStr, d.LatencyMs, portsStr);
                _gridRouter.Rows[idx].Cells["OpenPorts"].ToolTipText = RouterManager.FormatOpenPortsTooltip(d.OpenPorts);
                _gridRouter.Rows[idx].Tag = d;
            }
            _gridRouter.ResumeLayout();
        }

        private LanDevice GetSelectedLanDevice()
        {
            if (_gridRouter == null || _gridRouter.SelectedRows.Count == 0) return null;
            return _gridRouter.SelectedRows[0].Tag as LanDevice;
        }

        private void OnAddRouterClick(object sender, EventArgs e)
        {
            using (RouterEditDialog dlg = new RouterEditDialog(null))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _cfg.Routers.Add(dlg.Result);
                    ConfigManager.Save(_configPath, _cfg);
                    RefreshRouterCombo();
            _cmbRouters.SelectedIndexChanged += delegate { if (_activePage == "Router") TriggerLanScanAsync(); };
                    _cmbRouters.SelectedIndex = _cfg.Routers.Count - 1;
                    TriggerLanScanAsync();
                }
            }
        }

        private void OnEditRouterClick(object sender, EventArgs e)
        {
            RouterProfile rp = GetSelectedRouter();
            if (rp == null) return;
            using (RouterEditDialog dlg = new RouterEditDialog(rp))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _cfg.Routers[_cmbRouters.SelectedIndex] = dlg.Result;
                    ConfigManager.Save(_configPath, _cfg);
                    RefreshRouterCombo();
            _cmbRouters.SelectedIndexChanged += delegate { if (_activePage == "Router") TriggerLanScanAsync(); };
                    TriggerLanScanAsync();
                }
            }
        }

        private void OnDeleteRouterClick(object sender, EventArgs e)
        {
            RouterProfile rp = GetSelectedRouter();
            if (rp == null) return;
            if (MessageBox.Show(this, string.Format("Remove router '{0}'?", rp.Name), "Delete Router",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _cfg.Routers.RemoveAt(_cmbRouters.SelectedIndex);
                ConfigManager.Save(_configPath, _cfg);
                RefreshRouterCombo();
            _cmbRouters.SelectedIndexChanged += delegate { if (_activePage == "Router") TriggerLanScanAsync(); };
                _lanDevices.Clear();
                RenderRouterGrid();
            }
        }

        private void OnOpenRouterPortalClick(object sender, EventArgs e)
        {
            RouterProfile rp = GetSelectedRouter();
            if (rp == null) return;
            string url = string.IsNullOrEmpty(rp.PortalUrl) ? ("http://" + rp.GatewayIp) : rp.PortalUrl;
            try { System.Diagnostics.Process.Start(url); } catch { }
        }

        private void OnOpenPortalWithMacClick(object sender, EventArgs e)
        {
            LanDevice d = GetSelectedLanDevice();
            if (d != null && !string.IsNullOrEmpty(d.MacAddress) && d.MacAddress != "-")
                try { Clipboard.SetText(d.MacAddress); } catch { }
            OnOpenRouterPortalClick(sender, e);
        }

        private void OnBlockDeviceClick(object sender, EventArgs e)
        {
            LanDevice d = GetSelectedLanDevice();
            RouterProfile rp = GetSelectedRouter();
            if (d == null) return;
            if (d.IsGateway || d.IsLocalHost)
            {
                MessageBox.Show(this, "Cannot block the router gateway or this server itself.", "Block Device",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (MessageBox.Show(this,
                string.Format("Block / Remove device?\n\nIP: {0}\nMAC: {1}\nHost: {2}\n\n" +
                    "This blocks traffic on this server's firewall (and on MikroTik if configured), and copies the MAC so you can also add it to your router's MAC filter if needed.",
                    d.IpAddress, d.MacAddress, d.Hostname),
                "Block / Remove Device", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            string msg;
            bool ok = RouterManager.BlockDevice(rp, d, _cfg, _configPath, out msg);
            if (!string.IsNullOrEmpty(d.MacAddress) && d.MacAddress != "-")
                try { Clipboard.SetText(d.MacAddress); } catch { }
            if (ok)
            {
                d.IsBlocked = true;
                d.Status = "Blocked";
                AddLog(StatusLevel.WARN, "Router", msg);
                RenderRouterGrid();
            }
            MessageBox.Show(this, msg, "Block Device", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        private void OnUnblockDeviceClick(object sender, EventArgs e)
        {
            LanDevice d = GetSelectedLanDevice();
            RouterProfile rp = GetSelectedRouter();
            if (d == null) return;
            string msg;
            RouterManager.UnblockDevice(rp, d, _cfg, _configPath, out msg);
            d.IsBlocked = false;
            d.Status = "Online";
            AddLog(StatusLevel.OK, "Router", msg);
            RenderRouterGrid();
            MessageBox.Show(this, msg, "Unblock Device", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnWakeOnLanClick(object sender, EventArgs e)
        {
            LanDevice d = GetSelectedLanDevice();
            if (d == null || string.IsNullOrEmpty(d.MacAddress) || d.MacAddress == "-")
            {
                MessageBox.Show(this, "Selected device has no valid MAC address.", "Wake-on-LAN", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (RouterManager.SendWakeOnLan(d.MacAddress))
                MessageBox.Show(this, "Magic packet sent to " + d.MacAddress, "Wake-on-LAN", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnRenameDeviceClick(object sender, EventArgs e)
        {
            LanDevice d = GetSelectedLanDevice();
            if (d == null || string.IsNullOrEmpty(d.MacAddress) || d.MacAddress == "-") return;

            using (Form dlg = new Form())
            {
                dlg.Text = "Rename Device";
                dlg.FormBorderStyle = FormBorderStyle.None;
                Ui.FitDialogToScreen(dlg, 410, 180);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.BackColor = Theme.Canvas;
                dlg.ForeColor = Theme.TextPrimary;
                dlg.Font = Ui.Reg(9.5f);
                dlg.Controls.Add(DialogChrome.CreateHeader(dlg, string.Format("Rename {0}", d.IpAddress)));

                Label lbl = new Label { UseMnemonic = false, Text = string.Format("Device Name for {0} ({1}):", d.IpAddress, d.MacAddress), ForeColor = Theme.TextMuted };
                lbl.SetBounds(Ui.S(18), Ui.S(54), dlg.Width - Ui.S(36), Ui.S(20));
                TextBox tb = new TextBox { Text = d.Hostname == "-" ? "" : d.Hostname, BackColor = Theme.CardAlt, ForeColor = Theme.TextPrimary };
                tb.SetBounds(Ui.S(18), Ui.S(80), dlg.Width - Ui.S(36), Ui.S(26));

                PillButton btnOk = new PillButton { Text = "Save", CornerRadius = 14, FillColor = Theme.Accent, HoverColor = ControlPaint.Light(Theme.Accent, 0.08f), BorderColor = Theme.Border, ForeColor = Color.White };
                btnOk.SetBounds(dlg.Width - Ui.S(190), Ui.S(122), Ui.S(82), Ui.S(32));
                btnOk.Click += delegate { dlg.DialogResult = DialogResult.OK; dlg.Close(); };

                PillButton btnCan = new PillButton { Text = "Cancel", CornerRadius = 14, FillColor = Theme.CardAlt, HoverColor = Color.FromArgb(38, 45, 60), BorderColor = Theme.Border, ForeColor = Theme.TextPrimary };
                btnCan.SetBounds(dlg.Width - Ui.S(100), Ui.S(122), Ui.S(82), Ui.S(32));
                btnCan.Click += delegate { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };

                tb.KeyDown += delegate(object ks, KeyEventArgs ke)
                {
                    if (ke.KeyCode == Keys.Enter) { dlg.DialogResult = DialogResult.OK; dlg.Close(); }
                    else if (ke.KeyCode == Keys.Escape) { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); }
                };
                dlg.Paint += delegate(object ps, PaintEventArgs pe)
                {
                    pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath gp = Theme.RoundedPath(new Rectangle(0, 0, dlg.Width - 1, dlg.Height - 1), Ui.S(14)))
                    using (Pen p = new Pen(Theme.Border, 1f))
                        pe.Graphics.DrawPath(p, gp);
                };

                dlg.Controls.AddRange(new Control[] { lbl, tb, btnOk, btnCan });
                dlg.HandleCreated += delegate { WindowChromeHelper.ApplyDwmChrome(dlg); WindowChromeHelper.UpdateRoundedRegion(dlg, 14); };

                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    if (_cfg.DeviceAliases == null) _cfg.DeviceAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    string val = tb.Text.Trim();
                    if (string.IsNullOrEmpty(val)) _cfg.DeviceAliases.Remove(d.MacAddress);
                    else _cfg.DeviceAliases[d.MacAddress] = val;
                    ConfigManager.Save(_configPath, _cfg);
                    d.Hostname = string.IsNullOrEmpty(val) ? "-" : val;
                    RenderRouterGrid();
                }
            }
        }

        private void OnInspectPortsClick(object sender, EventArgs e)
        {
            LanDevice d = GetSelectedLanDevice();
            if (d == null)
            {
                MessageBox.Show(this, "Select a device from the list first.", "Open Ports", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (OpenPortsDialog dlg = new OpenPortsDialog(d))
            {
                dlg.ShowDialog(this);
                if (dlg.PortsUpdated) RenderRouterGrid();
            }
        }

        private void OnCopyDeviceMacClick(object sender, EventArgs e)
        {
            LanDevice d = GetSelectedLanDevice();
            if (d != null && !string.IsNullOrEmpty(d.MacAddress))
                try { Clipboard.SetText(d.MacAddress); } catch { }
        }

        private void OnCopyDeviceIpClick(object sender, EventArgs e)
        {
            LanDevice d = GetSelectedLanDevice();
            if (d != null && !string.IsNullOrEmpty(d.IpAddress))
                try { Clipboard.SetText(d.IpAddress); } catch { }
        }

        private Panel BuildDataUsagePage()
        {
            Panel p = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Canvas };

            Panel hdr = new Panel { Dock = DockStyle.Top, Height = Ui.S(50), BackColor = Theme.Canvas };
            Label lblTitle = new Label
            {
                UseMnemonic = false,
                Text = "Data Usage & Bandwidth Tracker",
                Font = Ui.Semi(14f),
                ForeColor = Theme.TextPrimary,
                AutoSize = true,
                Location = new Point(0, Ui.S(8))
            };
            FlowLayoutPanel hdrBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                Padding = Ui.Pad(0, 8, 0, 0),
                BackColor = Theme.Canvas
            };
            PillButton btnResetToday = MakeTopBtn("Reset Today", Theme.RedBg, Theme.Red, Theme.Red, 102);
            btnResetToday.Click += delegate
            {
                if (MessageBox.Show(this, "Reset today's data usage counter to 0?", "Reset Today",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    DataUsageTracker.ResetToday();
                    RenderDataUsagePage();
                }
            };
            PillButton btnExportCsv = MakeTopBtn("Export CSV", Theme.CardAlt, Theme.Border, Theme.TextPrimary, 100);
            btnExportCsv.Click += OnExportUsageCsvClick;
            hdrBtns.Controls.Add(btnResetToday);
            hdrBtns.Controls.Add(btnExportCsv);
            hdr.Controls.Add(lblTitle);
            hdr.Controls.Add(hdrBtns);

            TableLayoutPanel kpiRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = Ui.S(136),
                ColumnCount = 4,
                RowCount = 1,
                Padding = Ui.Pad(0, 4, 0, 10)
            };
            for (int i = 0; i < 4; i++) kpiRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));

            _duToday = new KpiCard { Dock = DockStyle.Fill, TitleText = "Today Total", ValueText = "0 B", Glyph = "⇅", FooterLeft = "↓ 0 B  ↑ 0 B", BadgeText = "Today" };
            _duMonth = new KpiCard { Dock = DockStyle.Fill, TitleText = "This Month", ValueText = "0 B", Glyph = "▤", FooterLeft = "↓ 0 B  ↑ 0 B", BadgeText = "Month" };
            _duSpeed = new KpiCard { Dock = DockStyle.Fill, TitleText = "Live Speed", ValueText = "0.0", UnitText = "Mbps", Glyph = "⚡", FooterLeft = "↓ 0.0  ↑ 0.0 Mbps", BadgeText = "Live" };
            _duSession = new KpiCard { Dock = DockStyle.Fill, TitleText = "This Session", ValueText = "0 B", Glyph = "●", FooterLeft = "Since app start", BadgeText = "Active", Margin = new Padding(0) };

            kpiRow.Controls.Add(_duToday, 0, 0);
            kpiRow.Controls.Add(_duMonth, 1, 0);
            kpiRow.Controls.Add(_duSpeed, 2, 0);
            kpiRow.Controls.Add(_duSession, 3, 0);

            SplitContainer split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterDistance = Ui.S(210),
                SplitterWidth = Ui.S(10),
                BackColor = Theme.Canvas
            };

            RoundedCard adCard = new RoundedCard { Dock = DockStyle.Fill, Padding = Ui.Pad(14, 10, 14, 10) };
            Label lblAd = new Label { UseMnemonic = false, Text = "Network Adapters (Live Rate & Session)", Font = Ui.Semi(10f), ForeColor = Theme.TextPrimary, Dock = DockStyle.Top, Height = Ui.S(26) };
            _gridAdapters = CreateModernGrid();
            _gridAdapters.Columns.Add("Status", "Status");
            _gridAdapters.Columns.Add("Adapter", "Adapter");
            _gridAdapters.Columns.Add("IP", "IP Address");
            _gridAdapters.Columns.Add("Link", "Link Speed");
            _gridAdapters.Columns.Add("DownRate", "Download ↓");
            _gridAdapters.Columns.Add("UpRate", "Upload ↑");
            _gridAdapters.Columns.Add("SessDown", "Session DL");
            _gridAdapters.Columns.Add("SessUp", "Session UL");
            _gridAdapters.Columns.Add("SessTot", "Session Total");
            _gridAdapters.Columns["Status"].Width = Ui.S(80);
            _gridAdapters.Columns["Adapter"].Width = Ui.S(155);
            _gridAdapters.Columns["IP"].Width = Ui.S(115);
            _gridAdapters.Columns["Link"].Width = Ui.S(90);
            _gridAdapters.Columns["DownRate"].Width = Ui.S(95);
            _gridAdapters.Columns["UpRate"].Width = Ui.S(95);
            _gridAdapters.Columns["SessDown"].Width = Ui.S(98);
            _gridAdapters.Columns["SessUp"].Width = Ui.S(98);
            _gridAdapters.Columns["SessTot"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            adCard.Controls.Add(_gridAdapters);
            adCard.Controls.Add(lblAd);

            RoundedCard histCard = new RoundedCard { Dock = DockStyle.Fill, Padding = Ui.Pad(14, 10, 14, 10) };
            Label lblHist = new Label { UseMnemonic = false, Text = "Daily Data Usage History (Persistent across reboots)", Font = Ui.Semi(10f), ForeColor = Theme.TextPrimary, Dock = DockStyle.Top, Height = Ui.S(26) };
            _gridUsageHist = CreateModernGrid();
            _gridUsageHist.Columns.Add("Date", "Date");
            _gridUsageHist.Columns.Add("DL", "Download ↓");
            _gridUsageHist.Columns.Add("UL", "Upload ↑");
            _gridUsageHist.Columns.Add("Total", "Total Data");
            _gridUsageHist.Columns.Add("Peak", "Peak Speed");
            _gridUsageHist.Columns["Date"].Width = Ui.S(140);
            _gridUsageHist.Columns["DL"].Width = Ui.S(150);
            _gridUsageHist.Columns["UL"].Width = Ui.S(150);
            _gridUsageHist.Columns["Total"].Width = Ui.S(160);
            _gridUsageHist.Columns["Peak"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            histCard.Controls.Add(_gridUsageHist);
            histCard.Controls.Add(lblHist);

            split.Panel1.Controls.Add(adCard);
            split.Panel2.Controls.Add(histCard);

            p.Controls.Add(split);
            p.Controls.Add(kpiRow);
            p.Controls.Add(hdr);
            return p;
        }

        private void OnExportUsageCsvClick(object sender, EventArgs e)
        {
            DataUsageSummary du = DataUsageTracker.GetSummary();
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Filter = "CSV (*.csv)|*.csv";
                sfd.FileName = string.Format("MS-DataUsage-{0}-{1}.csv", Environment.MachineName, DateTime.Now.ToString("yyyyMMdd"));
                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("Date,DownloadBytes,UploadBytes,TotalBytes,PeakMbps");
                    foreach (DailyUsageRecord r in du.History)
                        sb.AppendLine(string.Format("{0},{1},{2},{3},{4:F2}", r.Date, r.DownloadBytes, r.UploadBytes, r.DownloadBytes + r.UploadBytes, r.PeakMbps));
                    File.WriteAllText(sfd.FileName, sb.ToString());
                    MessageBox.Show(this, "Usage CSV exported.", "Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private void RenderDataUsagePage()
        {
            DataUsageSummary du = DataUsageTracker.GetSummary();
            long todayTot = du.TodayDownBytes + du.TodayUpBytes;
            long monthTot = du.MonthDownBytes + du.MonthUpBytes;
            long sessTot = du.SessionDownBytes + du.SessionUpBytes;

            _duToday.ValueText = DataUsageTracker.FormatBytes(todayTot);
            _duToday.FooterLeft = string.Format("↓ {0}  ↑ {1}", DataUsageTracker.FormatBytes(du.TodayDownBytes), DataUsageTracker.FormatBytes(du.TodayUpBytes));
            _duToday.Invalidate();

            _duMonth.ValueText = DataUsageTracker.FormatBytes(monthTot);
            _duMonth.FooterLeft = string.Format("↓ {0}  ↑ {1}", DataUsageTracker.FormatBytes(du.MonthDownBytes), DataUsageTracker.FormatBytes(du.MonthUpBytes));
            if (_cfg.MonthlyDataCapGb > 0)
            {
                double pct = ((monthTot / 1073741824.0) / _cfg.MonthlyDataCapGb) * 100.0;
                _duMonth.BadgeText = string.Format("{0:F0}% Cap", pct);
                _duMonth.BadgeColor = pct >= 100 ? Theme.Red : (pct >= 85 ? Theme.Amber : Theme.Green);
                _duMonth.BadgeBg = pct >= 100 ? Theme.RedBg : (pct >= 85 ? Theme.AmberBg : Theme.GreenBg);
            }
            else
            {
                _duMonth.BadgeText = DateTime.Today.ToString("MMM yyyy");
            }
            _duMonth.Invalidate();

            _duSpeed.ValueText = string.Format("{0:F1}", du.LiveDownMbps + du.LiveUpMbps);
            _duSpeed.FooterLeft = string.Format("↓ {0:F2}  ↑ {1:F2} Mbps", du.LiveDownMbps, du.LiveUpMbps);
            _duSpeed.Invalidate();

            _duSession.ValueText = DataUsageTracker.FormatBytes(sessTot);
            _duSession.FooterLeft = string.Format("↓ {0}  ↑ {1}", DataUsageTracker.FormatBytes(du.SessionDownBytes), DataUsageTracker.FormatBytes(du.SessionUpBytes));
            _duSession.Invalidate();

            _gridAdapters.SuspendLayout();
            _gridAdapters.Rows.Clear();
            foreach (AdapterUsageRow a in du.Adapters)
            {
                _gridAdapters.Rows.Add(
                    a.Status == "Up" ? "Healthy" : "Info",
                    a.Name, a.IpAddress, a.LinkSpeed,
                    string.Format("{0:F2} Mbps", a.DownMbps),
                    string.Format("{0:F2} Mbps", a.UpMbps),
                    DataUsageTracker.FormatBytes(a.SessionDownBytes),
                    DataUsageTracker.FormatBytes(a.SessionUpBytes),
                    DataUsageTracker.FormatBytes(a.SessionDownBytes + a.SessionUpBytes));
            }
            _gridAdapters.ResumeLayout();

            _gridUsageHist.SuspendLayout();
            _gridUsageHist.Rows.Clear();
            foreach (DailyUsageRecord r in du.History)
            {
                _gridUsageHist.Rows.Add(
                    r.Date,
                    DataUsageTracker.FormatBytes(r.DownloadBytes),
                    DataUsageTracker.FormatBytes(r.UploadBytes),
                    DataUsageTracker.FormatBytes(r.DownloadBytes + r.UploadBytes),
                    string.Format("{0:F2} Mbps", r.PeakMbps));
            }
            _gridUsageHist.ResumeLayout();
        }

        private void SwitchPage(string page)
        {
            _activePage = page;
            _navDashboard.IsActive = (page == "Dashboard");
            _navServices.IsActive = (page == "Services");
            _navInfra.IsActive = (page == "Infra");
            _navRouter.IsActive = (page == "Router");
            _navDataUsage.IsActive = (page == "DataUsage");
            _navAlerts.IsActive = (page == "Alerts");
            _navLogs.IsActive = (page == "Logs");
            _navPerf.IsActive = (page == "Perf");

            foreach (NavButton nb in _navButtons) nb.Invalidate();

            _pageDashboard.Visible = (page == "Dashboard");
            _pageRouter.Visible = (page == "Router");
            _pageDataUsage.Visible = (page == "DataUsage");
            _pageSingleGrid.Visible = (page != "Dashboard" && page != "Router" && page != "DataUsage");

            if (page == "Router" && _lanDevices.Count == 0 && !_isScanningLan)
            {
                TriggerLanScanAsync();
            }

            if (page == "Services")
            {
                _lblPageTitle.Text = "Tracked Services, Tunnels, SSL & Expirations";
                _pageToolbar.Visible = true;
            }
            else if (page == "Infra")
            {
                _lblPageTitle.Text = "Auto-Discovered Server & Infrastructure Health";
                _pageToolbar.Visible = false;
            }
            else if (page == "Alerts")
            {
                _lblPageTitle.Text = "Active Alerts & Incidents (WARN / CRIT)";
                _pageToolbar.Visible = false;
            }
            else if (page == "Logs")
            {
                _lblPageTitle.Text = "Probe & State Change Activity Log";
                _pageToolbar.Visible = false;
            }
            else if (page == "Perf")
            {
                _lblPageTitle.Text = "Performance & Telemetry History";
                _pageToolbar.Visible = false;
            }

            RenderCurrentView();
        }

        private void SetSummaryFilter(string filter)
        {
            _summaryFilter = filter;
            StyleFilterPill(_btnSumAll, filter == "All");
            StyleFilterPill(_btnSumTracked, filter == "Tracked");
            StyleFilterPill(_btnSumInfra, filter == "Infra");
            StyleFilterPill(_btnSumAlerts, filter == "Alerts");
            RenderSummaryGrid();
        }

        private void StyleFilterPill(PillButton b, bool active)
        {
            b.FillColor = active ? Theme.AccentSoft : Theme.CardAlt;
            b.HoverColor = active ? Theme.AccentSoft : Color.FromArgb(38, 45, 60);
            b.BorderColor = active ? Color.FromArgb(124, 45, 18) : Theme.Border;
            b.ForeColor = active ? Theme.Accent : Theme.TextMuted;
            b.Invalidate();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (!_isRefreshing && _lastSnap != null)
            {
                AutoDiscovery.SampleFastTelemetry(_lastSnap.Host);
                UpdateLiveResourceViews(_lastSnap.Host);
                RecordTelemetry(_lastSnap.Host);
                _chartMain.SetSamples(_history);
                if (_activePage == "DataUsage") RenderDataUsagePage();
            }

            if (_isRefreshing) return;
            _countdown--;
            if (_countdown <= 0)
            {
                _countdown = _cfg.RefreshIntervalSeconds;
                TriggerRefreshAsync();
            }
        }

        private void UpdateLiveResourceViews(HostSummary host)
        {
            double cpuD = _prevCpu >= 0 ? host.CpuPercent - _prevCpu : 0;
            _prevCpu = host.CpuPercent;
            _kpiCpu.ValueText = string.Format("{0:F0}%", host.CpuPercent);
            _kpiCpu.FooterLeft = host.Hostname;
            _kpiCpu.BadgeText = string.Format("{0}{1:F0}%", cpuD >= 0 ? "+" : "", cpuD);
            _kpiCpu.BadgeColor = host.CpuPercent >= 85 ? Theme.Red : Theme.Green;
            _kpiCpu.BadgeBg = host.CpuPercent >= 85 ? Theme.RedBg : Theme.GreenBg;
            _kpiCpu.Invalidate();

            double ramD = _prevRam >= 0 ? host.RamPercent - _prevRam : 0;
            _prevRam = host.RamPercent;
            _kpiRam.ValueText = string.Format("{0:F0}%", host.RamPercent);
            _kpiRam.FooterLeft = host.RamUsage;
            _kpiRam.BadgeText = string.Format("{0}{1:F0}%", ramD >= 0 ? "+" : "", ramD);
            _kpiRam.BadgeColor = host.RamPercent >= 88 ? Theme.Red : Theme.Amber;
            _kpiRam.BadgeBg = host.RamPercent >= 88 ? Theme.RedBg : Theme.AmberBg;
            _kpiRam.Invalidate();

            DataUsageSummary du = DataUsageTracker.GetSummary();
            long todayTot = du.TodayDownBytes + du.TodayUpBytes;
            bool netUp = host.InternetLatencyMs > 0;
            _kpiNet.ValueText = DataUsageTracker.FormatBytes(todayTot);
            _kpiNet.UnitText = "";
            _kpiNet.FooterLeft = string.Format("↓{0} ↑{1}", DataUsageTracker.FormatBytes(du.TodayDownBytes), DataUsageTracker.FormatBytes(du.TodayUpBytes));
            _kpiNet.BadgeText = netUp ? string.Format("{0:F0} ms", host.InternetLatencyMs) : "Offline";
            _kpiNet.BadgeColor = netUp ? Theme.Green : Theme.Red;
            _kpiNet.BadgeBg = netUp ? Theme.GreenBg : Theme.RedBg;
            _kpiNet.Invalidate();

            _meterCpu.Percent = host.CpuPercent;
            _meterCpu.ValueLabel = string.Format("{0:F0}%", host.CpuPercent);
            _meterCpu.Invalidate();

            _meterRam.Percent = host.RamPercent;
            _meterRam.ValueLabel = string.Format("{0:F0}%", host.RamPercent);
            _meterRam.Invalidate();

            _meterDisk.Percent = host.DiskIoPercent;
            _meterDisk.ValueLabel = string.Format("{0:F0}%", host.DiskIoPercent);
            _meterDisk.Invalidate();

            double netPct = Math.Min(100.0, host.NetMbps * 2.0);
            _meterNet.Percent = netPct;
            _meterNet.ValueLabel = string.Format("↓{0:F1} ↑{1:F1} Mbps", host.NetDownMbps, host.NetUpMbps);
            _meterNet.Invalidate();
        }

        private void TriggerRefreshAsync()
        {
            if (_isRefreshing) return;
            _isRefreshing = true;

            Thread t = new Thread(delegate()
            {
                MonitorSnapshot snap = AutoDiscovery.CollectSnapshot(_cfg, _configPath);
                if (this.IsHandleCreated && !this.IsDisposed)
                {
                    try { this.BeginInvoke((MethodInvoker)delegate { ApplySnapshot(snap); }); } catch { }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void ApplySnapshot(MonitorSnapshot snap)
        {
            _lastSnap = snap;
            _isRefreshing = false;
            _countdown = _cfg.RefreshIntervalSeconds;

            RecordTelemetry(snap.Host);

            // Hero + Sidebar
            int total = snap.OkCount + snap.WarnCount + snap.CritCount + snap.InfoCount;
            int healthy = snap.OkCount + snap.InfoCount;
            double healthPct = total > 0 ? (healthy / (double)total) * 100.0 : 100.0;

            _lblHeroSub.Text = string.Format(
                "Host health at {0:F1}%  •  OK: {1}  |  WARN: {2}  |  CRIT: {3}  |  Uptime: {4}  |  {5}",
                healthPct, snap.OkCount, snap.WarnCount, snap.CritCount, snap.Host.Uptime, snap.Host.OsName);
            string firstIp = snap.Host.LocalIps ?? "-";
            int commaIdx = firstIp.IndexOf(',');
            if (commaIdx > 0) firstIp = firstIp.Substring(0, commaIdx).Trim();
            _lblSideSub.Text = string.Format("{0} • v{1}", firstIp, AppInfo.Version);

            // KPI Cards
            _kpiChecks.ValueText = total.ToString();
            _kpiChecks.UnitText = "Checks";
            _kpiChecks.FooterLeft = string.Format("{0} Healthy", healthy);
            if (snap.CritCount > 0)
            {
                _kpiChecks.BadgeText = snap.CritCount + " CRIT";
                _kpiChecks.BadgeColor = Theme.Red;
                _kpiChecks.BadgeBg = Theme.RedBg;
            }
            else if (snap.WarnCount > 0)
            {
                _kpiChecks.BadgeText = snap.WarnCount + " WARN";
                _kpiChecks.BadgeColor = Theme.Amber;
                _kpiChecks.BadgeBg = Theme.AmberBg;
            }
            else
            {
                _kpiChecks.BadgeText = "All OK";
                _kpiChecks.BadgeColor = Theme.Green;
                _kpiChecks.BadgeBg = Theme.GreenBg;
            }
            _kpiChecks.Invalidate();
            UpdateLiveResourceViews(snap.Host);

            _chartMain.SetSamples(_history);

            // Anomalies box
            List<string> issues = new List<string>();
            foreach (TrackedResult tr in snap.Tracked)
                if (tr.Status == StatusLevel.CRIT || tr.Status == StatusLevel.WARN)
                    issues.Add(string.Format("■ {0}: {1}", tr.Name, tr.ProbeStatus));
            foreach (InfraResult ir in snap.Infra)
                if (ir.Status == StatusLevel.CRIT || ir.Status == StatusLevel.WARN)
                    issues.Add(string.Format("■ {0}: {1}", ir.Component, ir.Summary));

            _navAlerts.BadgeCount = issues.Count;
            _navAlerts.Invalidate();
            _btnBellTop.ForeColor = issues.Count > 0 ? (snap.CritCount > 0 ? Theme.Red : Theme.Amber) : Theme.TextMuted;
            _btnBellTop.BorderColor = issues.Count > 0 ? (snap.CritCount > 0 ? Theme.Red : Theme.Amber) : Theme.Border;
            _btnBellTop.FillColor = issues.Count > 0 ? (snap.CritCount > 0 ? Theme.RedBg : Theme.AmberBg) : Theme.Card;
            _btnBellTop.Invalidate();

            if (issues.Count == 0)
            {
                _lblAnomalyHeader.Text = "✓  0 active anomalies detected";
                _lblAnomalyHeader.ForeColor = Theme.Green;
                _lblAnomalyBody.Text = "All monitored checks and server roles are healthy.";
            }
            else
            {
                _lblAnomalyHeader.Text = string.Format("⚠  {0} active alert(s) detected", issues.Count);
                _lblAnomalyHeader.ForeColor = snap.CritCount > 0 ? Theme.Red : Theme.Amber;
                _lblAnomalyBody.Text = string.Join("\n", issues.GetRange(0, Math.Min(2, issues.Count)).ToArray());
            }

            UpdateTrayAndAlerts(snap);
            RenderCurrentView();
        }

        private void RecordTelemetry(HostSummary host)
        {
            _history.Add(new TelemetrySample
            {
                Time = DateTime.Now,
                CpuPercent = host.CpuPercent,
                RamPercent = host.RamPercent,
                DiskPercent = host.DiskIoPercent,
                LatencyMs = host.InternetLatencyMs,
                NetMbps = host.NetMbps
            });
            if (_history.Count > 45) _history.RemoveAt(0);
        }

        private void RenderCurrentView()
        {
            if (_activePage == "Dashboard") RenderSummaryGrid();
            else if (_activePage == "Router") RenderRouterGrid();
            else if (_activePage == "DataUsage") RenderDataUsagePage();
            else RenderDetailGrid();
        }

        private void RenderSummaryGrid()
        {
            if (_lastSnap == null) return;
            _gridSummary.SuspendLayout();
            _gridSummary.Rows.Clear();

            if (_summaryFilter == "All" || _summaryFilter == "Tracked" || _summaryFilter == "Alerts")
            {
                foreach (TrackedResult tr in _lastSnap.Tracked)
                {
                    if (_summaryFilter == "Alerts" && tr.Status != StatusLevel.WARN && tr.Status != StatusLevel.CRIT) continue;
                    if (!MatchesSearch(tr.Name, tr.Category, tr.TargetDisplay, tr.ProbeStatus, tr.Notes)) continue;
                    int idx = _gridSummary.Rows.Add(tr.Category, tr.Name, StatusLabel(tr.Status),
                        tr.TargetDisplay, tr.ProbeStatus,
                        tr.ExpiryDisplay == "-" ? tr.DaysLeftDisplay : string.Format("{0} ({1})", tr.ExpiryDisplay, tr.DaysLeftDisplay),
                        tr.Notes);
                    _gridSummary.Rows[idx].Tag = tr;
                }
            }

            if (_summaryFilter == "All" || _summaryFilter == "Infra" || _summaryFilter == "Alerts")
            {
                foreach (InfraResult ir in _lastSnap.Infra)
                {
                    if (_summaryFilter == "Alerts" && ir.Status != StatusLevel.WARN && ir.Status != StatusLevel.CRIT) continue;
                    if (!MatchesSearch(ir.Component, ir.Summary, ir.Details, "", "")) continue;
                    int idx = _gridSummary.Rows.Add("Infra", ir.Component, StatusLabel(ir.Status),
                        Environment.MachineName, ir.Summary, "-", ir.Details);
                    _gridSummary.Rows[idx].Tag = ir;
                }
            }
            _gridSummary.ResumeLayout();
        }

        private void RenderDetailGrid()
        {
            _gridDetail.SuspendLayout();
            _gridDetail.Columns.Clear();
            _gridDetail.Rows.Clear();

            if (_activePage == "Services")
            {
                _gridDetail.Columns.Add("Status", "Status");
                _gridDetail.Columns.Add("Category", "Category");
                _gridDetail.Columns.Add("Name", "Name");
                _gridDetail.Columns.Add("Target", "Target / Probe");
                _gridDetail.Columns.Add("Result", "Probe Result");
                _gridDetail.Columns.Add("Expiry", "Expires / Last");
                _gridDetail.Columns.Add("DaysLeft", "Remaining");
                _gridDetail.Columns.Add("Notes", "Notes");
                _gridDetail.Columns["Status"].Width = Ui.S(88);
                _gridDetail.Columns["Category"].Width = Ui.S(115);
                _gridDetail.Columns["Name"].Width = Ui.S(200);
                _gridDetail.Columns["Target"].Width = Ui.S(175);
                _gridDetail.Columns["Result"].Width = Ui.S(180);
                _gridDetail.Columns["Expiry"].Width = Ui.S(115);
                _gridDetail.Columns["DaysLeft"].Width = Ui.S(96);
                _gridDetail.Columns["Notes"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

                if (_lastSnap != null)
                {
                    foreach (TrackedResult tr in _lastSnap.Tracked)
                    {
                        if (!MatchesSearch(tr.Name, tr.Category, tr.TargetDisplay, tr.ProbeStatus, tr.Notes)) continue;
                        int idx = _gridDetail.Rows.Add(StatusLabel(tr.Status), tr.Category, tr.Name,
                            tr.TargetDisplay, tr.ProbeStatus, tr.ExpiryDisplay, tr.DaysLeftDisplay, tr.Notes);
                        _gridDetail.Rows[idx].Tag = tr;
                    }
                }
            }
            else if (_activePage == "Infra")
            {
                _gridDetail.Columns.Add("Status", "Status");
                _gridDetail.Columns.Add("Component", "Component");
                _gridDetail.Columns.Add("Summary", "Summary");
                _gridDetail.Columns.Add("Details", "Details");
                _gridDetail.Columns["Status"].Width = Ui.S(88);
                _gridDetail.Columns["Component"].Width = Ui.S(220);
                _gridDetail.Columns["Summary"].Width = Ui.S(260);
                _gridDetail.Columns["Details"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

                if (_lastSnap != null)
                {
                    foreach (InfraResult ir in _lastSnap.Infra)
                    {
                        if (!MatchesSearch(ir.Component, ir.Summary, ir.Details, "", "")) continue;
                        int idx = _gridDetail.Rows.Add(StatusLabel(ir.Status), ir.Component, ir.Summary, ir.Details);
                        _gridDetail.Rows[idx].Tag = ir;
                    }
                }
            }
            else if (_activePage == "Alerts")
            {
                _gridDetail.Columns.Add("Status", "Status");
                _gridDetail.Columns.Add("Source", "Source");
                _gridDetail.Columns.Add("Name", "Item");
                _gridDetail.Columns.Add("Detail", "Alert Detail");
                _gridDetail.Columns["Status"].Width = Ui.S(88);
                _gridDetail.Columns["Source"].Width = Ui.S(130);
                _gridDetail.Columns["Name"].Width = Ui.S(225);
                _gridDetail.Columns["Detail"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

                if (_lastSnap != null)
                {
                    foreach (TrackedResult tr in _lastSnap.Tracked)
                    {
                        if (tr.Status != StatusLevel.WARN && tr.Status != StatusLevel.CRIT) continue;
                        int idx = _gridDetail.Rows.Add(StatusLabel(tr.Status), tr.Category, tr.Name,
                            string.Format("{0} | Exp: {1} ({2})", tr.ProbeStatus, tr.ExpiryDisplay, tr.DaysLeftDisplay));
                        _gridDetail.Rows[idx].Tag = tr;
                    }
                    foreach (InfraResult ir in _lastSnap.Infra)
                    {
                        if (ir.Status != StatusLevel.WARN && ir.Status != StatusLevel.CRIT) continue;
                        int idx = _gridDetail.Rows.Add(StatusLabel(ir.Status), "Infrastructure", ir.Component,
                            string.Format("{0} — {1}", ir.Summary, ir.Details));
                        _gridDetail.Rows[idx].Tag = ir;
                    }
                }
            }
            else if (_activePage == "Logs")
            {
                _gridDetail.Columns.Add("Time", "Timestamp");
                _gridDetail.Columns.Add("Status", "Status");
                _gridDetail.Columns.Add("Source", "Source");
                _gridDetail.Columns.Add("Message", "Event");
                _gridDetail.Columns["Time"].Width = Ui.S(150);
                _gridDetail.Columns["Status"].Width = Ui.S(88);
                _gridDetail.Columns["Source"].Width = Ui.S(150);
                _gridDetail.Columns["Message"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

                for (int i = _logs.Count - 1; i >= 0; i--)
                {
                    ActivityLogEntry le = _logs[i];
                    _gridDetail.Rows.Add(le.Time.ToString("yyyy-MM-dd HH:mm:ss"), StatusLabel(le.Level), le.Source, le.Message);
                }
            }
            else if (_activePage == "Perf")
            {
                _gridDetail.Columns.Add("Time", "Sample Time");
                _gridDetail.Columns.Add("CPU", "CPU %");
                _gridDetail.Columns.Add("RAM", "Memory %");
                _gridDetail.Columns.Add("Disk", "Disk Used %");
                _gridDetail.Columns.Add("Ping", "Internet Ping");
                _gridDetail.Columns.Add("Net", "Network I/O");
                _gridDetail.Columns["Time"].Width = Ui.S(140);
                _gridDetail.Columns["CPU"].Width = Ui.S(100);
                _gridDetail.Columns["RAM"].Width = Ui.S(100);
                _gridDetail.Columns["Disk"].Width = Ui.S(105);
                _gridDetail.Columns["Ping"].Width = Ui.S(120);
                _gridDetail.Columns["Net"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

                for (int i = _history.Count - 1; i >= 0; i--)
                {
                    TelemetrySample s = _history[i];
                    _gridDetail.Rows.Add(s.Time.ToString("HH:mm:ss"),
                        string.Format("{0:F0}%", s.CpuPercent),
                        string.Format("{0:F0}%", s.RamPercent),
                        string.Format("{0:F0}%", s.DiskPercent),
                        string.Format("{0:F0} ms", s.LatencyMs),
                        string.Format("{0:F2} Mbps", s.NetMbps));
                }
            }

            _gridDetail.ResumeLayout();
            UpdateDetailToolbar();
        }

        private bool MatchesSearch(params string[] fields)
        {
            if (string.IsNullOrEmpty(_searchQuery)) return true;
            foreach (string f in fields)
            {
                if (!string.IsNullOrEmpty(f) && f.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private string StatusLabel(StatusLevel st)
        {
            switch (st)
            {
                case StatusLevel.CRIT: return "Critical";
                case StatusLevel.WARN: return "Warning";
                case StatusLevel.INFO: return "Info";
                default: return "Healthy";
            }
        }

        private DataGridView CreateModernGrid()
        {
            DataGridView g = new DataGridView();
            g.Dock = DockStyle.Fill;
            g.ReadOnly = true;
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = false;
            g.AllowUserToResizeRows = false;
            g.RowHeadersVisible = false;
            g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            g.MultiSelect = false;
            g.BackgroundColor = Theme.Card;
            g.BorderStyle = BorderStyle.None;
            g.GridColor = Theme.Border;
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersHeight = Ui.S(34);
            g.RowTemplate.Height = Ui.S(34);
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.ColumnHeadersDefaultCellStyle.BackColor = Theme.CardAlt;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Theme.TextMuted;
            g.ColumnHeadersDefaultCellStyle.Font = Ui.Semi(8.8f);
            g.DefaultCellStyle.BackColor = Theme.Card;
            g.DefaultCellStyle.ForeColor = Theme.TextPrimary;
            g.DefaultCellStyle.SelectionBackColor = Color.FromArgb(30, 38, 52);
            g.DefaultCellStyle.SelectionForeColor = Color.White;
            g.DefaultCellStyle.Padding = Ui.Pad(4, 0, 4, 0);

            g.CellPainting += OnGridCellPainting;
            typeof(DataGridView).InvokeMember("DoubleBuffered",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.SetProperty,
                null, g, new object[] { true });
            return g;
        }

        private void OnGridCellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            DataGridView g = sender as DataGridView;
            if (g == null || !string.Equals(g.Columns[e.ColumnIndex].Name, "Status", StringComparison.OrdinalIgnoreCase))
                return;

            e.PaintBackground(e.CellBounds, true);
            string txt = Convert.ToString(e.Value ?? "");
            Color fg = Theme.Green;
            Color bg = Theme.GreenBg;
            if (txt == "Critical" || txt == "Blocked") { fg = Theme.Red; bg = Theme.RedBg; }
            else if (txt == "Warning") { fg = Theme.Amber; bg = Theme.AmberBg; }
            else if (txt == "Info") { fg = Theme.TextMuted; bg = Theme.CardAlt; }

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            Rectangle pill = new Rectangle(e.CellBounds.X + Ui.S(6), e.CellBounds.Y + Ui.S(6), Math.Max(Ui.S(24), e.CellBounds.Width - Ui.S(12)), Math.Max(Ui.S(16), e.CellBounds.Height - Ui.S(12)));
            using (GraphicsPath gp = Theme.RoundedPath(pill, Ui.S(9)))
            using (SolidBrush bbg = new SolidBrush(bg))
            using (SolidBrush bfg = new SolidBrush(fg))
            using (Font pf = Ui.Semi(8f))
            {
                e.Graphics.FillPath(bbg, gp);
                StringFormat sf = new StringFormat();
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                e.Graphics.DrawString(txt, pf, bfg, pill, sf);
            }
            e.Handled = true;
        }

        private void AttachGridMenus(DataGridView g)
        {
            g.CellDoubleClick += delegate { OnEditClick(this, EventArgs.Empty); };
            g.SelectionChanged += delegate { UpdateDetailToolbar(); };

            ContextMenuStrip ctx = new ContextMenuStrip();
            ctx.Items.Add("Edit Check", null, OnEditClick);
            ctx.Items.Add("Mark Renewed (+Cycle)", null, OnRenewClick);
            ctx.Items.Add("Delete Check", null, OnDeleteClick);
            g.ContextMenuStrip = ctx;
        }

        private TrackedResult GetSelectedTracked()
        {
            DataGridView g = _activePage == "Dashboard" ? _gridSummary : _gridDetail;
            if (g.SelectedRows.Count == 0) return null;
            return g.SelectedRows[0].Tag as TrackedResult;
        }

        private void UpdateDetailToolbar()
        {
            TrackedResult tr = GetSelectedTracked();
            bool editable = tr != null && tr.IsEditable && tr.SourceEntry != null;
            if (_btnGridEdit != null) _btnGridEdit.Enabled = editable;
            if (_btnGridDelete != null) _btnGridDelete.Enabled = editable;
            if (_btnGridRenew != null) _btnGridRenew.Enabled = editable && !string.IsNullOrEmpty(tr.SourceEntry.ExpiryDate) &&
                !string.Equals(tr.SourceEntry.ExpiryDate, "Perpetual", StringComparison.OrdinalIgnoreCase);
        }

        private void UpdateTrayAndAlerts(MonitorSnapshot snap)
        {
            StatusLevel worst = snap.CritCount > 0 ? StatusLevel.CRIT : (snap.WarnCount > 0 ? StatusLevel.WARN : StatusLevel.OK);
            if (!_lastTrayStatus.HasValue || _lastTrayStatus.Value != worst)
            {
                _lastTrayStatus = worst;
                Icon newIcon = IconHelper.CreateStatusIcon(worst);
                Icon oldIcon = this.Icon;
                this.Icon = newIcon;
                _trayIcon.Icon = newIcon;
                if (oldIcon != null) oldIcon.Dispose();
            }

            string tip = string.Format("MS Monitor ({0}) - OK:{1} WARN:{2} CRIT:{3}",
                snap.Host.Hostname, snap.OkCount, snap.WarnCount, snap.CritCount);
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            _trayIcon.Text = tip;

            List<string> newlyDegraded = new List<string>();
            Dictionary<string, StatusLevel> current = new Dictionary<string, StatusLevel>();

            foreach (TrackedResult tr in snap.Tracked)
            {
                string key = "T:" + tr.Id;
                current[key] = tr.Status;
                if ((tr.Status == StatusLevel.CRIT || tr.Status == StatusLevel.WARN) &&
                    (!_prevAlerts.ContainsKey(key) || _prevAlerts[key] < tr.Status))
                {
                    string msg = string.Format("{0}: {1}", tr.Name, tr.ProbeStatus);
                    newlyDegraded.Add("[" + tr.Status + "] " + msg);
                    AddLog(tr.Status, tr.Category, msg);
                }
            }
            foreach (InfraResult ir in snap.Infra)
            {
                string key = "I:" + ir.Component;
                current[key] = ir.Status;
                if ((ir.Status == StatusLevel.CRIT || ir.Status == StatusLevel.WARN) &&
                    (!_prevAlerts.ContainsKey(key) || _prevAlerts[key] < ir.Status))
                {
                    string msg = string.Format("{0}: {1}", ir.Component, ir.Summary);
                    newlyDegraded.Add("[" + ir.Status + "] " + msg);
                    AddLog(ir.Status, "Infrastructure", msg);
                }
            }
            _prevAlerts = current;

            if (_cfg.EnableTrayNotifications && newlyDegraded.Count > 0)
            {
                string body = string.Join("\n", newlyDegraded.GetRange(0, Math.Min(4, newlyDegraded.Count)).ToArray());
                _trayIcon.ShowBalloonTip(5000, "MS Server Monitor Alert", body,
                    worst == StatusLevel.CRIT ? ToolTipIcon.Error : ToolTipIcon.Warning);
            }
        }

        private void AddLog(StatusLevel level, string source, string msg)
        {
            _logs.Add(new ActivityLogEntry { Time = DateTime.Now, Level = level, Source = source, Message = msg });
            if (_logs.Count > 300) _logs.RemoveAt(0);
        }

        private void InitializeTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Open Dashboard", null, delegate { RestoreFromTray(); });
            menu.Items.Add("Refresh Now", null, delegate { TriggerRefreshAsync(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit MS Server Monitor", null, delegate { _forceExit = true; this.Close(); });

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = this.Icon;
            _trayIcon.Text = string.Format("MS Server Monitor ({0})", Environment.MachineName);
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { RestoreFromTray(); };
        }

        private void RestoreFromTray()
        {
            this.Show();
            this.ShowInTaskbar = true;
            if (this.WindowState == FormWindowState.Minimized) this.WindowState = FormWindowState.Normal;
            this.Activate();
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_forceExit && _cfg.MinimizeToTrayOnClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                this.Hide();
                this.ShowInTaskbar = false;
                return;
            }
            DataUsageTracker.SaveNow();
            if (_timer != null) _timer.Stop();
            if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
        }

        private void OnAddClick(object sender, EventArgs e)
        {
            using (ServiceEditDialog dlg = new ServiceEditDialog(null))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _cfg.Services.Add(dlg.Result);
                    ConfigManager.Save(_configPath, _cfg);
                    AddLog(StatusLevel.INFO, "Config", "Added check: " + dlg.Result.Name);
                    TriggerRefreshAsync();
                }
            }
        }

        private void OnEditClick(object sender, EventArgs e)
        {
            TrackedResult tr = GetSelectedTracked();
            if (tr == null || !tr.IsEditable || tr.SourceEntry == null) return;
            using (ServiceEditDialog dlg = new ServiceEditDialog(tr.SourceEntry))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    int idx = _cfg.Services.FindIndex(delegate(ServiceEntry x) { return x.Id == tr.SourceEntry.Id; });
                    if (idx >= 0) _cfg.Services[idx] = dlg.Result;
                    ConfigManager.Save(_configPath, _cfg);
                    AddLog(StatusLevel.INFO, "Config", "Updated check: " + dlg.Result.Name);
                    TriggerRefreshAsync();
                }
            }
        }

        private void OnDeleteClick(object sender, EventArgs e)
        {
            TrackedResult tr = GetSelectedTracked();
            if (tr == null || !tr.IsEditable || tr.SourceEntry == null) return;
            if (MessageBox.Show(string.Format("Delete '{0}'?", tr.Name), "Confirm Delete",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _cfg.Services.RemoveAll(delegate(ServiceEntry x) { return x.Id == tr.SourceEntry.Id; });
                ConfigManager.Save(_configPath, _cfg);
                AddLog(StatusLevel.INFO, "Config", "Deleted check: " + tr.Name);
                TriggerRefreshAsync();
            }
        }

        private void OnRenewClick(object sender, EventArgs e)
        {
            TrackedResult tr = GetSelectedTracked();
            if (tr == null || !tr.IsEditable || tr.SourceEntry == null) return;
            int cycle = tr.SourceEntry.CycleDays > 0 ? tr.SourceEntry.CycleDays : 30;
            DateTime baseDate = DateTime.Today;
            DateTime parsed;
            if (DateTime.TryParse(tr.SourceEntry.ExpiryDate, out parsed) && parsed > DateTime.Today)
                baseDate = parsed;
            tr.SourceEntry.ExpiryDate = baseDate.AddDays(cycle).ToString("yyyy-MM-dd");
            ConfigManager.Save(_configPath, _cfg);
            AddLog(StatusLevel.OK, "Renewal", tr.Name + " -> " + tr.SourceEntry.ExpiryDate);
            TriggerRefreshAsync();
        }

        private void CheckUpdatesBackground()
        {
            Thread t = new Thread(delegate()
            {
                Thread.Sleep(2500);
                ReleaseCheckResult res = AppUpdater.CheckLatest();
                if (res != null && res.Success && res.UpdateAvailable && this.IsHandleCreated && !this.IsDisposed)
                {
                    try
                    {
                        this.BeginInvoke((MethodInvoker)delegate
                        {
                            _navUpdate.BadgeCount = 1;
                            _navUpdate.Text = "Update v" + res.LatestVersion;
                            _navUpdate.Invalidate();
                            AddLog(StatusLevel.INFO, "Updater", "New version available: v" + res.LatestVersion);
                        });
                    }
                    catch { }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void OnUpdateClick(object sender, EventArgs e)
        {
            AppUpdater.RunInteractiveUpdate(this, null, _portableMode);
        }

        private void OnSettingsClick(object sender, EventArgs e)
        {
            using (SettingsDialog dlg = new SettingsDialog(_cfg, _configPath))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _countdown = _cfg.RefreshIntervalSeconds;
                    TriggerRefreshAsync();
                }
            }
        }

        private void OnExportClick(object sender, EventArgs e)
        {
            if (_lastSnap == null) return;
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Filter = "Text Report (*.txt)|*.txt";
                sfd.FileName = string.Format("MS-Monitor-{0}-{1}.txt",
                    Environment.MachineName, DateTime.Now.ToString("yyyyMMdd-HHmm"));
                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine(string.Format("MS SERVER MONITOR REPORT - {0}", _lastSnap.Timestamp.ToString("yyyy-MM-dd HH:mm:ss")));
                    sb.AppendLine(string.Format("Host: {0} | {1} | {2}", _lastSnap.Host.Hostname, _lastSnap.Host.DomainOrWorkgroup, _lastSnap.Host.OsName));
                    sb.AppendLine(string.Format("Summary: OK={0} WARN={1} CRIT={2} INFO={3}", _lastSnap.OkCount, _lastSnap.WarnCount, _lastSnap.CritCount, _lastSnap.InfoCount));
                    sb.AppendLine();
                    foreach (TrackedResult tr in _lastSnap.Tracked)
                        sb.AppendLine(string.Format("[{0}] {1} | {2} | {3} | Exp: {4} ({5})", tr.Status, tr.Category, tr.Name, tr.ProbeStatus, tr.ExpiryDisplay, tr.DaysLeftDisplay));
                    sb.AppendLine();
                    foreach (InfraResult ir in _lastSnap.Infra)
                        sb.AppendLine(string.Format("[{0}] {1}: {2} -- {3}", ir.Status, ir.Component, ir.Summary, ir.Details));
                    File.WriteAllText(sfd.FileName, sb.ToString());
                    MessageBox.Show("Report exported.", "Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private PillButton MakeTopBtn(string text, Color bg, Color border, Color fg, int width)
        {
            PillButton b = new PillButton();
            b.Text = text;
            b.Size = Ui.Sz(width, 32);
            b.CornerRadius = 15;
            b.FillColor = bg;
            b.HoverColor = ControlPaint.Light(bg, 0.08f);
            b.BorderColor = border;
            b.ForeColor = fg;
            b.Font = Ui.Semi(8.6f);
            b.Margin = Ui.Pad(6, 0, 0, 0);
            return b;
        }

        private PillButton MakeFilterPill(string text, bool active)
        {
            PillButton b = new PillButton();
            b.Text = text;
            b.Size = Ui.Sz(74, 26);
            b.CornerRadius = 13;
            b.Font = Ui.Semi(8.4f);
            b.Margin = Ui.Pad(6, 4, 0, 0);
            StyleFilterPill(b, active);
            return b;
        }
    }

    internal static class NativeMethods
    {
        public static readonly IntPtr HWND_BROADCAST = (IntPtr)0xffff;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wparam, IntPtr lparam);

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        public static extern int RegisterWindowMessage(string message);

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        public static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, int message, uint action, IntPtr pChangeFilterStruct);

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
    }
}
