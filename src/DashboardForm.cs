using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SVGServerMonitor
{
    public class DashboardForm : Form
    {
        public static readonly int WM_SHOWME = NativeMethods.RegisterWindowMessage("WM_SVG_SERVER_MONITOR_SHOWME");

        private MonitorConfig _cfg;
        private string _configPath;
        private MonitorSnapshot _lastSnap;
        private bool _isRefreshing;
        private bool _forceExit;
        private bool _alertsOnly;
        private int _countdown;
        private Dictionary<string, StatusLevel> _prevAlerts = new Dictionary<string, StatusLevel>();

        // UI Controls
        private Label _lblTitle;
        private Label _lblHostInfo;
        private Label _lblOkPill;
        private Label _lblWarnPill;
        private Label _lblCritPill;
        private Label _lblInfoPill;
        private Label _lblRefreshState;

        private Button _btnFilterAll;
        private Button _btnFilterAlerts;
        private Button _btnAdd;
        private Button _btnEdit;
        private Button _btnDelete;
        private Button _btnRenew;
        private Button _btnRefresh;
        private Button _btnExport;
        private Button _btnSettings;

        private DataGridView _gridTracked;
        private DataGridView _gridInfra;
        private NotifyIcon _trayIcon;
        private System.Windows.Forms.Timer _timer;

        public DashboardForm(MonitorConfig cfg, string configPath, bool startMinimized)
        {
            _cfg = cfg;
            _configPath = configPath;
            _countdown = cfg.RefreshIntervalSeconds;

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

            TriggerRefreshAsync();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_SHOWME)
            {
                RestoreFromTray();
            }
            base.WndProc(ref m);
        }

        private void InitializeUi()
        {
            this.Text = string.Format("SVG Server Monitor - {0}", Environment.MachineName);
            this.Size = new Size(1220, 780);
            this.MinimumSize = new Size(960, 600);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(11, 17, 32);
            this.ForeColor = Color.FromArgb(226, 232, 240);
            this.Font = new Font("Segoe UI", 9.5f);
            this.Icon = IconHelper.CreateStatusIcon(StatusLevel.OK);

            // Top Header Panel
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 76;
            header.BackColor = Color.FromArgb(15, 23, 42);
            header.Padding = new Padding(16, 10, 16, 8);

            _lblTitle = new Label();
            _lblTitle.Text = "SVG SERVER MONITOR";
            _lblTitle.Font = new Font("Segoe UI Bold", 14f);
            _lblTitle.ForeColor = Color.FromArgb(56, 189, 248);
            _lblTitle.AutoSize = true;
            _lblTitle.Location = new Point(16, 10);

            _lblHostInfo = new Label();
            _lblHostInfo.Text = string.Format("{0} | Initializing probes...", Environment.MachineName);
            _lblHostInfo.Font = new Font("Segoe UI", 9.2f);
            _lblHostInfo.ForeColor = Color.FromArgb(148, 163, 184);
            _lblHostInfo.AutoSize = true;
            _lblHostInfo.Location = new Point(18, 42);

            _lblCritPill = MakePill("CRIT: 0", Color.FromArgb(127, 29, 29), Color.FromArgb(254, 202, 202));
            _lblWarnPill = MakePill("WARN: 0", Color.FromArgb(120, 53, 15), Color.FromArgb(253, 230, 138));
            _lblOkPill = MakePill("OK: 0", Color.FromArgb(6, 78, 59), Color.FromArgb(167, 243, 208));
            _lblInfoPill = MakePill("INFO: 0", Color.FromArgb(30, 41, 59), Color.FromArgb(203, 213, 225));

            FlowLayoutPanel pillFlow = new FlowLayoutPanel();
            pillFlow.Dock = DockStyle.Right;
            pillFlow.Width = 430;
            pillFlow.FlowDirection = FlowDirection.RightToLeft;
            pillFlow.Padding = new Padding(0, 6, 8, 0);
            pillFlow.BackColor = Color.Transparent;
            pillFlow.Controls.Add(_lblInfoPill);
            pillFlow.Controls.Add(_lblOkPill);
            pillFlow.Controls.Add(_lblWarnPill);
            pillFlow.Controls.Add(_lblCritPill);

            header.Controls.Add(_lblTitle);
            header.Controls.Add(_lblHostInfo);
            header.Controls.Add(pillFlow);

            // Action Toolbar
            Panel toolbar = new Panel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 48;
            toolbar.BackColor = Color.FromArgb(17, 24, 39);
            toolbar.Padding = new Padding(12, 8, 12, 8);

            FlowLayoutPanel leftBtns = new FlowLayoutPanel();
            leftBtns.Dock = DockStyle.Left;
            leftBtns.Width = 840;
            leftBtns.FlowDirection = FlowDirection.LeftToRight;
            leftBtns.WrapContents = false;

            _btnAdd = MakeActionBtn("+ Add Check", Color.FromArgb(14, 165, 233));
            _btnEdit = MakeActionBtn("Edit", Color.FromArgb(51, 65, 85));
            _btnDelete = MakeActionBtn("Delete", Color.FromArgb(153, 27, 27));
            _btnRenew = MakeActionBtn("Mark Renewed (+Cycle)", Color.FromArgb(5, 150, 105));
            _btnRefresh = MakeActionBtn("Refresh Now", Color.FromArgb(37, 99, 235));
            _btnExport = MakeActionBtn("Export Report", Color.FromArgb(51, 65, 85));
            _btnSettings = MakeActionBtn("Settings", Color.FromArgb(51, 65, 85));

            _btnAdd.Click += OnAddClick;
            _btnEdit.Click += OnEditClick;
            _btnDelete.Click += OnDeleteClick;
            _btnRenew.Click += OnRenewClick;
            _btnRefresh.Click += delegate { TriggerRefreshAsync(); };
            _btnExport.Click += OnExportClick;
            _btnSettings.Click += OnSettingsClick;

            leftBtns.Controls.AddRange(new Control[] {
                _btnAdd, _btnEdit, _btnDelete, _btnRenew, _btnRefresh, _btnExport, _btnSettings
            });

            FlowLayoutPanel rightBtns = new FlowLayoutPanel();
            rightBtns.Dock = DockStyle.Right;
            rightBtns.Width = 340;
            rightBtns.FlowDirection = FlowDirection.RightToLeft;
            rightBtns.WrapContents = false;

            _lblRefreshState = new Label();
            _lblRefreshState.Text = "Next: 60s";
            _lblRefreshState.ForeColor = Color.FromArgb(148, 163, 184);
            _lblRefreshState.AutoSize = true;
            _lblRefreshState.Margin = new Padding(10, 7, 4, 0);

            _btnFilterAlerts = MakeActionBtn("Alerts Only", Color.FromArgb(30, 41, 59));
            _btnFilterAll = MakeActionBtn("All Items", Color.FromArgb(14, 165, 233));

            _btnFilterAll.Click += delegate { SetFilterMode(false); };
            _btnFilterAlerts.Click += delegate { SetFilterMode(true); };

            rightBtns.Controls.Add(_lblRefreshState);
            rightBtns.Controls.Add(_btnFilterAlerts);
            rightBtns.Controls.Add(_btnFilterAll);

            toolbar.Controls.Add(leftBtns);
            toolbar.Controls.Add(rightBtns);

            // Split Container with 2 Grids
            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Horizontal;
            split.SplitterDistance = 350;
            split.SplitterWidth = 6;
            split.BackColor = Color.FromArgb(30, 41, 59);

            // Top Section: Tracked Services
            Panel topWrap = new Panel();
            topWrap.Dock = DockStyle.Fill;
            topWrap.BackColor = Color.FromArgb(11, 17, 32);
            topWrap.Padding = new Padding(12, 8, 12, 4);

            Label lblTop = new Label();
            lblTop.Text = "TRACKED SERVICES, TUNNELS, SSL & EXPIRATIONS";
            lblTop.Dock = DockStyle.Top;
            lblTop.Height = 24;
            lblTop.Font = new Font("Segoe UI Semibold", 9f);
            lblTop.ForeColor = Color.FromArgb(148, 163, 184);

            _gridTracked = CreateStyledGrid();
            _gridTracked.Columns.Add("Status", "Status");
            _gridTracked.Columns.Add("Category", "Category");
            _gridTracked.Columns.Add("Name", "Name");
            _gridTracked.Columns.Add("Target", "Target / Probe");
            _gridTracked.Columns.Add("Result", "Probe Result");
            _gridTracked.Columns.Add("Expiry", "Expires / Last");
            _gridTracked.Columns.Add("DaysLeft", "Remaining");
            _gridTracked.Columns.Add("Notes", "Notes");
            _gridTracked.Columns["Status"].Width = 72;
            _gridTracked.Columns["Category"].Width = 110;
            _gridTracked.Columns["Name"].Width = 210;
            _gridTracked.Columns["Target"].Width = 175;
            _gridTracked.Columns["Result"].Width = 185;
            _gridTracked.Columns["Expiry"].Width = 120;
            _gridTracked.Columns["DaysLeft"].Width = 95;
            _gridTracked.Columns["Notes"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

            _gridTracked.CellDoubleClick += delegate { OnEditClick(this, EventArgs.Empty); };
            _gridTracked.SelectionChanged += delegate { UpdateToolbarButtons(); };

            topWrap.Controls.Add(_gridTracked);
            topWrap.Controls.Add(lblTop);

            // Bottom Section: Auto-Discovered Infra
            Panel botWrap = new Panel();
            botWrap.Dock = DockStyle.Fill;
            botWrap.BackColor = Color.FromArgb(11, 17, 32);
            botWrap.Padding = new Padding(12, 4, 12, 12);

            Label lblBot = new Label();
            lblBot.Text = "LIVE SERVER & INFRASTRUCTURE HEALTH (AUTO-DISCOVERED)";
            lblBot.Dock = DockStyle.Top;
            lblBot.Height = 24;
            lblBot.Font = new Font("Segoe UI Semibold", 9f);
            lblBot.ForeColor = Color.FromArgb(148, 163, 184);

            _gridInfra = CreateStyledGrid();
            _gridInfra.Columns.Add("Status", "Status");
            _gridInfra.Columns.Add("Component", "Component");
            _gridInfra.Columns.Add("Summary", "Summary");
            _gridInfra.Columns.Add("Details", "Details");
            _gridInfra.Columns["Status"].Width = 72;
            _gridInfra.Columns["Component"].Width = 220;
            _gridInfra.Columns["Summary"].Width = 260;
            _gridInfra.Columns["Details"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

            botWrap.Controls.Add(_gridInfra);
            botWrap.Controls.Add(lblBot);

            split.Panel1.Controls.Add(topWrap);
            split.Panel2.Controls.Add(botWrap);

            this.Controls.Add(split);
            this.Controls.Add(toolbar);
            this.Controls.Add(header);

            this.FormClosing += OnFormClosing;
        }

        private void InitializeTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Open Dashboard", null, delegate { RestoreFromTray(); });
            menu.Items.Add("Refresh Now", null, delegate { TriggerRefreshAsync(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit SVG Server Monitor", null, delegate
            {
                _forceExit = true;
                this.Close();
            });

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = this.Icon;
            _trayIcon.Text = string.Format("SVG Server Monitor ({0})", Environment.MachineName);
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { RestoreFromTray(); };
        }

        private void RestoreFromTray()
        {
            this.Show();
            this.ShowInTaskbar = true;
            if (this.WindowState == FormWindowState.Minimized)
                this.WindowState = FormWindowState.Normal;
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
            if (_timer != null) _timer.Stop();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (_isRefreshing) return;
            _countdown--;
            if (_countdown <= 0)
            {
                _countdown = _cfg.RefreshIntervalSeconds;
                TriggerRefreshAsync();
            }
            else
            {
                _lblRefreshState.Text = string.Format("Next: {0}s", _countdown);
            }
        }

        private void TriggerRefreshAsync()
        {
            if (_isRefreshing) return;
            _isRefreshing = true;
            _lblRefreshState.Text = "Probing...";
            _btnRefresh.Enabled = false;

            Thread t = new Thread(delegate()
            {
                MonitorSnapshot snap = AutoDiscovery.CollectSnapshot(_cfg, _configPath);
                if (this.IsHandleCreated && !this.IsDisposed)
                {
                    try
                    {
                        this.BeginInvoke((MethodInvoker)delegate { ApplySnapshot(snap); });
                    }
                    catch { }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void ApplySnapshot(MonitorSnapshot snap)
        {
            _lastSnap = snap;
            _isRefreshing = false;
            _btnRefresh.Enabled = true;
            _countdown = _cfg.RefreshIntervalSeconds;
            _lblRefreshState.Text = string.Format("Updated {0} | Next: {1}s", snap.Timestamp.ToString("HH:mm:ss"), _countdown);

            string wanPart = string.IsNullOrEmpty(snap.Host.ActiveWan) || snap.Host.ActiveWan == "-"
                ? ""
                : string.Format(" | WAN: {0}", snap.Host.ActiveWan);
            _lblHostInfo.Text = string.Format("{0} ({1}) | {2} | IP: {3} | CPU: {4} | RAM: {5} | Up: {6}{7}",
                snap.Host.Hostname, snap.Host.DomainOrWorkgroup, snap.Host.OsName,
                snap.Host.LocalIps, snap.Host.CpuUsage, snap.Host.RamUsage, snap.Host.Uptime, wanPart);

            _lblOkPill.Text = string.Format("OK: {0}", snap.OkCount);
            _lblWarnPill.Text = string.Format("WARN: {0}", snap.WarnCount);
            _lblCritPill.Text = string.Format("CRIT: {0}", snap.CritCount);
            _lblInfoPill.Text = string.Format("INFO: {0}", snap.InfoCount);

            RenderGrids();
            UpdateTrayAndAlerts(snap);
        }

        private void RenderGrids()
        {
            if (_lastSnap == null) return;

            _gridTracked.SuspendLayout();
            _gridTracked.Rows.Clear();
            foreach (TrackedResult tr in _lastSnap.Tracked)
            {
                if (_alertsOnly && tr.Status != StatusLevel.WARN && tr.Status != StatusLevel.CRIT) continue;
                int idx = _gridTracked.Rows.Add(
                    tr.Status.ToString(), tr.Category, tr.Name, tr.TargetDisplay,
                    tr.ProbeStatus, tr.ExpiryDisplay, tr.DaysLeftDisplay, tr.Notes);
                DataGridViewRow row = _gridTracked.Rows[idx];
                row.Tag = tr;
                StyleRow(row, tr.Status);
            }
            _gridTracked.ResumeLayout();

            _gridInfra.SuspendLayout();
            _gridInfra.Rows.Clear();
            foreach (InfraResult ir in _lastSnap.Infra)
            {
                if (_alertsOnly && ir.Status != StatusLevel.WARN && ir.Status != StatusLevel.CRIT) continue;
                int idx = _gridInfra.Rows.Add(ir.Status.ToString(), ir.Component, ir.Summary, ir.Details);
                DataGridViewRow row = _gridInfra.Rows[idx];
                row.Tag = ir;
                StyleRow(row, ir.Status);
            }
            _gridInfra.ResumeLayout();
            UpdateToolbarButtons();
        }

        private void StyleRow(DataGridViewRow row, StatusLevel st)
        {
            Color badgeBg;
            Color badgeFg;
            Color rowBg = Color.FromArgb(15, 23, 42);
            switch (st)
            {
                case StatusLevel.CRIT:
                    badgeBg = Color.FromArgb(153, 27, 27);
                    badgeFg = Color.FromArgb(254, 202, 202);
                    rowBg = Color.FromArgb(38, 17, 24);
                    break;
                case StatusLevel.WARN:
                    badgeBg = Color.FromArgb(146, 64, 14);
                    badgeFg = Color.FromArgb(253, 230, 138);
                    rowBg = Color.FromArgb(33, 26, 17);
                    break;
                case StatusLevel.INFO:
                    badgeBg = Color.FromArgb(51, 65, 85);
                    badgeFg = Color.FromArgb(203, 213, 225);
                    break;
                default:
                    badgeBg = Color.FromArgb(6, 95, 70);
                    badgeFg = Color.FromArgb(167, 243, 208);
                    break;
            }
            row.DefaultCellStyle.BackColor = rowBg;
            row.DefaultCellStyle.ForeColor = Color.FromArgb(226, 232, 240);
            row.Cells[0].Style.BackColor = badgeBg;
            row.Cells[0].Style.ForeColor = badgeFg;
            row.Cells[0].Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            row.Cells[0].Style.Font = new Font("Segoe UI Bold", 8.5f);
        }

        private void UpdateTrayAndAlerts(MonitorSnapshot snap)
        {
            StatusLevel worst = snap.CritCount > 0 ? StatusLevel.CRIT : (snap.WarnCount > 0 ? StatusLevel.WARN : StatusLevel.OK);
            Icon newIcon = IconHelper.CreateStatusIcon(worst);
            Icon oldFormIcon = this.Icon;
            this.Icon = newIcon;
            _trayIcon.Icon = newIcon;
            if (oldFormIcon != null) oldFormIcon.Dispose();

            string tip = string.Format("SVG Monitor ({0}) - OK:{1} WARN:{2} CRIT:{3}",
                snap.Host.Hostname, snap.OkCount, snap.WarnCount, snap.CritCount);
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            _trayIcon.Text = tip;

            if (!_cfg.EnableTrayNotifications) return;

            List<string> newlyDegraded = new List<string>();
            Dictionary<string, StatusLevel> current = new Dictionary<string, StatusLevel>();

            foreach (TrackedResult tr in snap.Tracked)
            {
                string key = "T:" + tr.Id;
                current[key] = tr.Status;
                if ((tr.Status == StatusLevel.CRIT || tr.Status == StatusLevel.WARN) &&
                    (!_prevAlerts.ContainsKey(key) || _prevAlerts[key] < tr.Status))
                {
                    newlyDegraded.Add(string.Format("[{0}] {1}: {2}", tr.Status, tr.Name, tr.ProbeStatus));
                }
            }
            foreach (InfraResult ir in snap.Infra)
            {
                string key = "I:" + ir.Component;
                current[key] = ir.Status;
                if ((ir.Status == StatusLevel.CRIT || ir.Status == StatusLevel.WARN) &&
                    (!_prevAlerts.ContainsKey(key) || _prevAlerts[key] < ir.Status))
                {
                    newlyDegraded.Add(string.Format("[{0}] {1}: {2}", ir.Status, ir.Component, ir.Summary));
                }
            }
            _prevAlerts = current;

            if (newlyDegraded.Count > 0)
            {
                string body = string.Join("\n", newlyDegraded.GetRange(0, Math.Min(4, newlyDegraded.Count)).ToArray());
                _trayIcon.ShowBalloonTip(5000, "SVG Server Monitor Alert", body,
                    worst == StatusLevel.CRIT ? ToolTipIcon.Error : ToolTipIcon.Warning);
            }
        }

        private void SetFilterMode(bool alertsOnly)
        {
            _alertsOnly = alertsOnly;
            _btnFilterAll.BackColor = !alertsOnly ? Color.FromArgb(14, 165, 233) : Color.FromArgb(30, 41, 59);
            _btnFilterAlerts.BackColor = alertsOnly ? Color.FromArgb(217, 119, 6) : Color.FromArgb(30, 41, 59);
            RenderGrids();
        }

        private TrackedResult GetSelectedTracked()
        {
            if (_gridTracked.SelectedRows.Count == 0) return null;
            return _gridTracked.SelectedRows[0].Tag as TrackedResult;
        }

        private void UpdateToolbarButtons()
        {
            TrackedResult tr = GetSelectedTracked();
            bool editable = tr != null && tr.IsEditable && tr.SourceEntry != null;
            _btnEdit.Enabled = editable;
            _btnDelete.Enabled = editable;
            _btnRenew.Enabled = editable && !string.IsNullOrEmpty(tr.SourceEntry.ExpiryDate) &&
                !string.Equals(tr.SourceEntry.ExpiryDate, "Perpetual", StringComparison.OrdinalIgnoreCase);
        }

        private void OnAddClick(object sender, EventArgs e)
        {
            using (ServiceEditDialog dlg = new ServiceEditDialog(null))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _cfg.Services.Add(dlg.Result);
                    ConfigManager.Save(_configPath, _cfg);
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

            DateTime nextDate = baseDate.AddDays(cycle);
            tr.SourceEntry.ExpiryDate = nextDate.ToString("yyyy-MM-dd");
            ConfigManager.Save(_configPath, _cfg);
            TriggerRefreshAsync();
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
                sfd.FileName = string.Format("SVG-Monitor-{0}-{1}.txt",
                    Environment.MachineName, DateTime.Now.ToString("yyyyMMdd-HHmm"));
                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine(string.Format("SVG SERVER MONITOR REPORT - {0}", _lastSnap.Timestamp.ToString("yyyy-MM-dd HH:mm:ss")));
                    sb.AppendLine(string.Format("Host: {0} | {1} | {2}", _lastSnap.Host.Hostname, _lastSnap.Host.DomainOrWorkgroup, _lastSnap.Host.OsName));
                    sb.AppendLine(string.Format("Summary: OK={0} WARN={1} CRIT={2} INFO={3}", _lastSnap.OkCount, _lastSnap.WarnCount, _lastSnap.CritCount, _lastSnap.InfoCount));
                    sb.AppendLine();
                    sb.AppendLine("=== TRACKED SERVICES & EXPIRATIONS ===");
                    foreach (TrackedResult tr in _lastSnap.Tracked)
                    {
                        sb.AppendLine(string.Format("[{0}] {1} | {2} | {3} | Exp: {4} ({5}) | {6}",
                            tr.Status, tr.Category, tr.Name, tr.ProbeStatus, tr.ExpiryDisplay, tr.DaysLeftDisplay, tr.Notes));
                    }
                    sb.AppendLine();
                    sb.AppendLine("=== INFRASTRUCTURE HEALTH ===");
                    foreach (InfraResult ir in _lastSnap.Infra)
                    {
                        sb.AppendLine(string.Format("[{0}] {1}: {2} -- {3}", ir.Status, ir.Component, ir.Summary, ir.Details));
                    }
                    File.WriteAllText(sfd.FileName, sb.ToString());
                    MessageBox.Show("Report exported successfully.", "Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private DataGridView CreateStyledGrid()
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
            g.BackgroundColor = Color.FromArgb(15, 23, 42);
            g.BorderStyle = BorderStyle.None;
            g.GridColor = Color.FromArgb(30, 41, 59);
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersHeight = 32;
            g.RowTemplate.Height = 28;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(30, 41, 59);
            g.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(203, 213, 225);
            g.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9f);
            g.DefaultCellStyle.SelectionBackColor = Color.FromArgb(30, 58, 138);
            g.DefaultCellStyle.SelectionForeColor = Color.White;
            typeof(DataGridView).InvokeMember("DoubleBuffered",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.SetProperty,
                null, g, new object[] { true });
            return g;
        }

        private Label MakePill(string text, Color bg, Color fg)
        {
            Label l = new Label();
            l.Text = text;
            l.BackColor = bg;
            l.ForeColor = fg;
            l.Font = new Font("Segoe UI Bold", 9.5f);
            l.AutoSize = false;
            l.Size = new Size(92, 32);
            l.TextAlign = ContentAlignment.MiddleCenter;
            l.Margin = new Padding(6, 0, 0, 0);
            return l;
        }

        private Button MakeActionBtn(string text, Color bg)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.MinimumSize = new Size(80, 30);
            b.Padding = new Padding(8, 0, 8, 0);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = bg;
            b.ForeColor = Color.White;
            b.Font = new Font("Segoe UI Semibold", 9f);
            b.Margin = new Padding(0, 0, 6, 0);
            b.Cursor = Cursors.Hand;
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
    }
}
