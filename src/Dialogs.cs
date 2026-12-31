using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MSServerMonitor
{
    public class ServiceEditDialog : Form
    {
        public ServiceEntry Result { get; private set; }

        private TextBox _txtName;
        private ComboBox _cmbCategory;
        private ComboBox _cmbProbe;
        private TextBox _txtTarget;
        private NumericUpDown _numPort;
        private CheckBox _chkPerpetual;
        private CheckBox _chkNoExpiry;
        private DateTimePicker _dtExpiry;
        private NumericUpDown _numWarn;
        private NumericUpDown _numCrit;
        private NumericUpDown _numCycle;
        private TextBox _txtNotes;
        private CheckBox _chkEnabled;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowChromeHelper.ApplyDwmChrome(this);
            WindowChromeHelper.UpdateRoundedRegion(this, 16);
        }

        public ServiceEditDialog(ServiceEntry existing)
        {
            ServiceEntry src = existing != null ? existing.Clone() : new ServiceEntry();
            Result = src;

            this.Text = existing != null ? "Edit Service / Check" : "Add Service / Check";
            this.FormBorderStyle = FormBorderStyle.None;
            this.Size = new Size(496, 540);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Theme.Canvas;
            this.ForeColor = Theme.TextPrimary;
            this.Font = new Font("Segoe UI", 9.5f);
            this.DoubleBuffered = true;

            Panel hdr = DialogChrome.CreateHeader(this, this.Text);
            this.Controls.Add(hdr);
            this.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = Theme.RoundedPath(new Rectangle(0, 0, this.Width - 1, this.Height - 1), 16))
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawPath(p, gp);
            };

            int y = 58;
            _txtName = AddTextRow("Display Name:", src.Name, ref y);

            _cmbCategory = AddComboRow("Category:", new string[] {
                "AWS / Cloud", "No-IP DDNS", "SSL / Domain", "Database", "Tunnel", "License", "Web / API", "Custom"
            }, src.Category, true, ref y);

            _cmbProbe = AddComboRow("Probe Type:", new string[] {
                "TCP", "HTTP", "DNS", "PORT", "SERVICE", "EXPIRY"
            }, string.IsNullOrEmpty(src.ProbeType) ? "TCP" : src.ProbeType, false, ref y);

            _txtTarget = AddTextRow("Target (Host/URL/Svc):", src.Target, ref y);

            Label lblPort = MakeLabel("Port (TCP / PORT):", 18, y);
            _numPort = new NumericUpDown();
            _numPort.SetBounds(175, y - 2, 110, 26);
            _numPort.Minimum = 0;
            _numPort.Maximum = 65535;
            _numPort.Value = Math.Max(0, Math.Min(65535, src.Port));
            StyleInput(_numPort);
            this.Controls.Add(lblPort);
            this.Controls.Add(_numPort);
            y += 34;

            // Expiry section
            Label lblExp = MakeLabel("Expiration Date:", 18, y);
            _dtExpiry = new DateTimePicker();
            _dtExpiry.SetBounds(175, y - 2, 150, 26);
            _dtExpiry.Format = DateTimePickerFormat.Custom;
            _dtExpiry.CustomFormat = "yyyy-MM-dd";

            _chkNoExpiry = new CheckBox();
            _chkNoExpiry.Text = "None";
            _chkNoExpiry.SetBounds(332, y, 60, 24);
            _chkNoExpiry.ForeColor = this.ForeColor;

            _chkPerpetual = new CheckBox();
            _chkPerpetual.Text = "Perpetual";
            _chkPerpetual.SetBounds(395, y, 80, 24);
            _chkPerpetual.ForeColor = this.ForeColor;

            DateTime parsed;
            if (string.Equals(src.ExpiryDate, "Perpetual", StringComparison.OrdinalIgnoreCase))
            {
                _chkPerpetual.Checked = true;
                _dtExpiry.Enabled = false;
            }
            else if (DateTime.TryParse(src.ExpiryDate, out parsed))
            {
                _dtExpiry.Value = parsed;
            }
            else
            {
                _chkNoExpiry.Checked = true;
                _dtExpiry.Value = DateTime.Today.AddDays(30);
                _dtExpiry.Enabled = false;
            }

            _chkNoExpiry.CheckedChanged += delegate
            {
                if (_chkNoExpiry.Checked) _chkPerpetual.Checked = false;
                _dtExpiry.Enabled = !_chkNoExpiry.Checked && !_chkPerpetual.Checked;
            };
            _chkPerpetual.CheckedChanged += delegate
            {
                if (_chkPerpetual.Checked) _chkNoExpiry.Checked = false;
                _dtExpiry.Enabled = !_chkNoExpiry.Checked && !_chkPerpetual.Checked;
            };

            this.Controls.Add(lblExp);
            this.Controls.Add(_dtExpiry);
            this.Controls.Add(_chkNoExpiry);
            this.Controls.Add(_chkPerpetual);
            y += 34;

            // Thresholds
            Label lblWarn = MakeLabel("Warn / Crit Days:", 18, y);
            _numWarn = new NumericUpDown();
            _numWarn.SetBounds(175, y - 2, 70, 26);
            _numWarn.Minimum = 1;
            _numWarn.Maximum = 365;
            _numWarn.Value = Math.Max(1, Math.Min(365, src.WarnDays > 0 ? src.WarnDays : 14));
            StyleInput(_numWarn);

            _numCrit = new NumericUpDown();
            _numCrit.SetBounds(255, y - 2, 70, 26);
            _numCrit.Minimum = 0;
            _numCrit.Maximum = 365;
            _numCrit.Value = Math.Max(0, Math.Min(365, src.CritDays >= 0 ? src.CritDays : 5));
            StyleInput(_numCrit);
            this.Controls.Add(lblWarn);
            this.Controls.Add(_numWarn);
            this.Controls.Add(_numCrit);
            y += 34;

            Label lblCycle = MakeLabel("Renewal Cycle (days):", 18, y);
            _numCycle = new NumericUpDown();
            _numCycle.SetBounds(175, y - 2, 90, 26);
            _numCycle.Minimum = 1;
            _numCycle.Maximum = 3650;
            _numCycle.Value = Math.Max(1, Math.Min(3650, src.CycleDays > 0 ? src.CycleDays : 30));
            StyleInput(_numCycle);
            this.Controls.Add(lblCycle);
            this.Controls.Add(_numCycle);
            y += 34;

            _txtNotes = AddTextRow("Notes:", src.Notes, ref y);

            _chkEnabled = new CheckBox();
            _chkEnabled.Text = "Enabled";
            _chkEnabled.Checked = src.Enabled;
            _chkEnabled.SetBounds(175, y, 120, 24);
            _chkEnabled.ForeColor = this.ForeColor;
            this.Controls.Add(_chkEnabled);
            y += 40;

            PillButton btnSave = MakeButton("Save", 265, y, 96, Theme.Accent, Color.White);
            btnSave.Click += OnSaveClick;
            PillButton btnCancel = MakeButton("Cancel", 370, y, 96, Theme.CardAlt, Theme.TextPrimary);
            btnCancel.Click += delegate { this.DialogResult = DialogResult.Cancel; this.Close(); };

            this.Controls.Add(btnSave);
            this.Controls.Add(btnCancel);
        }

        private void OnSaveClick(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_txtName.Text))
            {
                MessageBox.Show("Display Name is required.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Result.Name = _txtName.Text.Trim();
            Result.Category = _cmbCategory.Text.Trim();
            Result.ProbeType = _cmbProbe.Text.Trim().ToUpperInvariant();
            Result.Target = _txtTarget.Text.Trim();
            Result.Port = (int)_numPort.Value;
            Result.WarnDays = (int)_numWarn.Value;
            Result.CritDays = (int)_numCrit.Value;
            Result.CycleDays = (int)_numCycle.Value;
            Result.Notes = _txtNotes.Text.Trim();
            Result.Enabled = _chkEnabled.Checked;

            if (_chkPerpetual.Checked) Result.ExpiryDate = "Perpetual";
            else if (_chkNoExpiry.Checked) Result.ExpiryDate = "";
            else Result.ExpiryDate = _dtExpiry.Value.ToString("yyyy-MM-dd");

            this.DialogResult = DialogResult.OK;
            this.Close();
        }

        private Label MakeLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(x, y + 2, 150, 22);
            l.ForeColor = Color.FromArgb(148, 163, 184);
            return l;
        }

        private TextBox AddTextRow(string label, string value, ref int y)
        {
            this.Controls.Add(MakeLabel(label, 18, y));
            TextBox tb = new TextBox();
            tb.SetBounds(175, y - 2, 290, 26);
            tb.Text = value ?? "";
            StyleInput(tb);
            this.Controls.Add(tb);
            y += 34;
            return tb;
        }

        private ComboBox AddComboRow(string label, string[] items, string value, bool editable, ref int y)
        {
            this.Controls.Add(MakeLabel(label, 18, y));
            ComboBox cb = new ComboBox();
            cb.SetBounds(175, y - 2, 290, 26);
            cb.DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList;
            cb.Items.AddRange(items);
            cb.Text = value ?? "";
            if (!editable && cb.SelectedIndex < 0 && items.Length > 0) cb.SelectedIndex = 0;
            StyleInput(cb);
            this.Controls.Add(cb);
            y += 34;
            return cb;
        }

        private void StyleInput(Control c)
        {
            c.BackColor = Theme.CardAlt;
            c.ForeColor = Theme.TextPrimary;
        }

        private PillButton MakeButton(string text, int x, int y, int w, Color bg, Color fg)
        {
            PillButton b = new PillButton();
            b.Text = text;
            b.SetBounds(x, y, w, 34);
            b.CornerRadius = 15;
            b.FillColor = bg;
            b.HoverColor = ControlPaint.Light(bg, 0.08f);
            b.BorderColor = Theme.Border;
            b.ForeColor = fg;
            return b;
        }
    }

    public class SettingsDialog : Form
    {
        private MonitorConfig _cfg;
        private string _configPath;
        private NumericUpDown _numRefresh;
        private NumericUpDown _numDiskWarn;
        private NumericUpDown _numDiskCrit;
        private NumericUpDown _numCertWarn;
        private NumericUpDown _numDataCapGb;
        private CheckBox _chkTrayNotify;
        private CheckBox _chkMinClose;
        private CheckBox _chkAutostart;
        private TextBox _txtIgnored;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowChromeHelper.ApplyDwmChrome(this);
            WindowChromeHelper.UpdateRoundedRegion(this, 16);
        }

        public SettingsDialog(MonitorConfig cfg, string configPath)
        {
            _cfg = cfg;
            _configPath = configPath;

            this.Text = "MS Server Monitor - Settings";
            this.FormBorderStyle = FormBorderStyle.None;
            this.Size = new Size(504, 526);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Theme.Canvas;
            this.ForeColor = Theme.TextPrimary;
            this.Font = new Font("Segoe UI", 9.5f);
            this.DoubleBuffered = true;

            this.Controls.Add(DialogChrome.CreateHeader(this, "Settings"));
            this.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = Theme.RoundedPath(new Rectangle(0, 0, this.Width - 1, this.Height - 1), 16))
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawPath(p, gp);
            };

            int y = 58;
            _numRefresh = AddNum("Refresh Interval (sec):", cfg.RefreshIntervalSeconds, 15, 3600, ref y);
            _numDiskWarn = AddNum("Disk Warn Free (%):", cfg.DiskWarnPercentFree, 2, 50, ref y);
            _numDiskCrit = AddNum("Disk Crit Free (%):", cfg.DiskCritPercentFree, 1, 30, ref y);
            _numCertWarn = AddNum("Cert Warn Days:", cfg.CertWarnDays, 1, 90, ref y);
            _numDataCapGb = AddNum("Monthly Data Cap (GB, 0=Off):", (int)Math.Round(cfg.MonthlyDataCapGb), 0, 100000, ref y);

            _chkTrayNotify = AddCheck("Show Tray Balloon Alerts on WARN/CRIT", cfg.EnableTrayNotifications, ref y);
            _chkMinClose = AddCheck("Minimize to System Tray on Close (X)", cfg.MinimizeToTrayOnClose, ref y);
            _chkAutostart = AddCheck("Start Automatically at Windows Logon", IsAutostartEnabled(), ref y);

            Label lblIgn = new Label();
            lblIgn.Text = "Ignored Auto-Start Services (comma-separated):";
            lblIgn.SetBounds(18, y, 440, 22);
            lblIgn.ForeColor = Color.FromArgb(148, 163, 184);
            this.Controls.Add(lblIgn);
            y += 24;

            _txtIgnored = new TextBox();
            _txtIgnored.Multiline = true;
            _txtIgnored.ScrollBars = ScrollBars.Vertical;
            _txtIgnored.SetBounds(18, y, 448, 86);
            _txtIgnored.BackColor = Theme.CardAlt;
            _txtIgnored.ForeColor = Theme.TextPrimary;
            _txtIgnored.Text = cfg.IgnoredAutoServices != null ? string.Join(", ", cfg.IgnoredAutoServices.ToArray()) : "";
            this.Controls.Add(_txtIgnored);
            y += 100;

            PillButton btnFolder = MakeBtn("Open Config Folder", 18, y, 155, Theme.CardAlt, Theme.TextPrimary);
            btnFolder.Click += delegate
            {
                try { Process.Start("explorer.exe", Path.GetDirectoryName(_configPath)); } catch { }
            };

            PillButton btnSave = MakeBtn("Save", 272, y, 94, Theme.Accent, Color.White);
            btnSave.Click += OnSave;
            PillButton btnCancel = MakeBtn("Cancel", 374, y, 94, Theme.CardAlt, Theme.TextPrimary);
            btnCancel.Click += delegate { this.DialogResult = DialogResult.Cancel; this.Close(); };

            this.Controls.Add(btnFolder);
            this.Controls.Add(btnSave);
            this.Controls.Add(btnCancel);
        }

        private void OnSave(object sender, EventArgs e)
        {
            _cfg.RefreshIntervalSeconds = (int)_numRefresh.Value;
            _cfg.DiskWarnPercentFree = (int)_numDiskWarn.Value;
            _cfg.DiskCritPercentFree = (int)_numDiskCrit.Value;
            _cfg.CertWarnDays = (int)_numCertWarn.Value;
            _cfg.MonthlyDataCapGb = (double)_numDataCapGb.Value;
            _cfg.EnableTrayNotifications = _chkTrayNotify.Checked;
            _cfg.MinimizeToTrayOnClose = _chkMinClose.Checked;

            List<string> ign = new List<string>();
            foreach (string part in _txtIgnored.Text.Split(new char[] { ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = part.Trim();
                if (t.Length > 0) ign.Add(t);
            }
            _cfg.IgnoredAutoServices = ign;

            SetAutostart(_chkAutostart.Checked);
            ConfigManager.Save(_configPath, _cfg);

            this.DialogResult = DialogResult.OK;
            this.Close();
        }

        private bool IsAutostartEnabled()
        {
            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", false))
                {
                    if (rk != null && rk.GetValue("MSServerMonitor") != null) return true;
                }
                using (RegistryKey rk = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", false))
                {
                    if (rk != null && rk.GetValue("MSServerMonitor") != null) return true;
                }
            }
            catch { }
            return false;
        }

        private void SetAutostart(bool enable)
        {
            string exe = Application.ExecutablePath;
            string cmd = string.Format("\"{0}\" --minimized", exe);
            bool saved = false;
            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (rk != null)
                    {
                        if (enable) rk.SetValue("MSServerMonitor", cmd);
                        else rk.DeleteValue("MSServerMonitor", false);
                        saved = true;
                    }
                }
            }
            catch { }

            if (!saved)
            {
                try
                {
                    using (RegistryKey rk = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true))
                    {
                        if (rk != null)
                        {
                            if (enable) rk.SetValue("MSServerMonitor", cmd);
                            else rk.DeleteValue("MSServerMonitor", false);
                        }
                    }
                }
                catch { }
            }
        }

        private NumericUpDown AddNum(string label, int val, int min, int max, ref int y)
        {
            Label l = new Label();
            l.Text = label;
            l.SetBounds(18, y + 2, 200, 22);
            l.ForeColor = Color.FromArgb(148, 163, 184);
            this.Controls.Add(l);

            NumericUpDown n = new NumericUpDown();
            n.SetBounds(225, y - 2, 100, 26);
            n.Minimum = min;
            n.Maximum = max;
            n.Value = Math.Max(min, Math.Min(max, val));
            n.BackColor = Color.FromArgb(30, 41, 59);
            n.ForeColor = Color.FromArgb(241, 245, 249);
            this.Controls.Add(n);
            y += 32;
            return n;
        }

        private CheckBox AddCheck(string text, bool checkedVal, ref int y)
        {
            CheckBox cb = new CheckBox();
            cb.Text = text;
            cb.Checked = checkedVal;
            cb.SetBounds(18, y, 440, 24);
            cb.ForeColor = this.ForeColor;
            this.Controls.Add(cb);
            y += 28;
            return cb;
        }

        private PillButton MakeBtn(string text, int x, int y, int w, Color bg, Color fg)
        {
            PillButton b = new PillButton();
            b.Text = text;
            b.SetBounds(x, y, w, 34);
            b.CornerRadius = 15;
            b.FillColor = bg;
            b.HoverColor = ControlPaint.Light(bg, 0.08f);
            b.BorderColor = Theme.Border;
            b.ForeColor = fg;
            return b;
        }
    }

    internal static class DialogChrome
    {
        public static Panel CreateHeader(Form dlg, string title)
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Top;
            p.Height = 42;
            p.BackColor = Theme.Sidebar;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawLine(pen, 0, p.Height - 1, p.Width, p.Height - 1);
            };
            p.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) WindowChromeHelper.DragMove(dlg);
            };

            Label lbl = new Label();
            lbl.Text = title;
            lbl.Font = new Font("Segoe UI Semibold", 10f);
            lbl.ForeColor = Theme.TextPrimary;
            lbl.AutoSize = true;
            lbl.Location = new Point(16, 11);
            lbl.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) WindowChromeHelper.DragMove(dlg);
            };

            PillButton btnX = new PillButton();
            btnX.Text = "✕";
            btnX.Size = new Size(28, 26);
            btnX.CornerRadius = 13;
            btnX.FillColor = Theme.CardAlt;
            btnX.HoverColor = Color.FromArgb(185, 28, 28);
            btnX.BorderColor = Color.Transparent;
            btnX.ForeColor = Theme.TextMuted;
            btnX.Location = new Point(dlg.Width - 38, 8);
            btnX.Click += delegate { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };

            p.Controls.Add(lbl);
            p.Controls.Add(btnX);
            return p;
        }
    }

    public class RouterEditDialog : Form
    {
        public RouterProfile Result { get; private set; }

        private TextBox _txtName;
        private TextBox _txtGateway;
        private TextBox _txtPortal;
        private ComboBox _cmbType;
        private TextBox _txtSubnet;
        private TextBox _txtUser;
        private TextBox _txtPass;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowChromeHelper.ApplyDwmChrome(this);
            WindowChromeHelper.UpdateRoundedRegion(this, 16);
        }

        public RouterEditDialog(RouterProfile existing)
        {
            RouterProfile src = existing != null ? existing.Clone() : new RouterProfile();
            Result = src;

            this.Text = existing != null ? "Edit Router" : "Add Router";
            this.FormBorderStyle = FormBorderStyle.None;
            this.Size = new Size(496, 430);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Theme.Canvas;
            this.ForeColor = Theme.TextPrimary;
            this.Font = new Font("Segoe UI", 9.5f);
            this.DoubleBuffered = true;

            this.Controls.Add(DialogChrome.CreateHeader(this, this.Text));
            this.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = Theme.RoundedPath(new Rectangle(0, 0, this.Width - 1, this.Height - 1), 16))
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawPath(p, gp);
            };

            int y = 58;
            _txtName = AddRow("Router Name:", src.Name, false, ref y);
            _txtGateway = AddRow("Router / Gateway IP:", src.GatewayIp, false, ref y);
            _txtPortal = AddRow("Web Portal URL:", string.IsNullOrEmpty(src.PortalUrl) ? "http://192.168.1.1" : src.PortalUrl, false, ref y);

            Label lt = new Label { Text = "Adapter / Type:", ForeColor = Theme.TextMuted };
            lt.SetBounds(18, y + 2, 155, 22);
            _cmbType = new ComboBox();
            _cmbType.SetBounds(180, y - 2, 290, 26);
            _cmbType.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbType.Items.AddRange(new string[] { "Universal", "HuaweiONT", "MikroTik", "OpenWrt", "Huawei", "WebPortal" });
            _cmbType.Text = string.IsNullOrEmpty(src.RouterType) ? "Universal" : src.RouterType;
            if (_cmbType.SelectedIndex < 0) _cmbType.SelectedIndex = 0;
            _cmbType.BackColor = Theme.CardAlt;
            _cmbType.ForeColor = Theme.TextPrimary;
            this.Controls.Add(lt);
            this.Controls.Add(_cmbType);
            y += 36;

            _txtSubnet = AddRow("Subnet (optional):", src.SubnetCidr, false, ref y);
            _txtUser = AddRow("API Username:", src.Username, false, ref y);
            _txtPass = AddRow("API Password:", ConfigManager.UnprotectSecret(src.EncryptedPassword), true, ref y);

            Label hint = new Label();
            hint.Text = "MikroTik/OpenWrt pull per-user GB; HuaweiONT (HG8145V5) pulls ports & MAC block.";
            hint.ForeColor = Theme.TextDim;
            hint.Font = new Font("Segoe UI", 8.2f);
            hint.SetBounds(18, y, 456, 20);
            this.Controls.Add(hint);
            y += 32;

            PillButton btnSave = new PillButton { Text = "Save", CornerRadius = 15, FillColor = Theme.Accent, HoverColor = ControlPaint.Light(Theme.Accent, 0.08f), BorderColor = Theme.Border, ForeColor = Color.White };
            btnSave.SetBounds(268, y, 96, 34);
            btnSave.Click += OnSave;

            PillButton btnCancel = new PillButton { Text = "Cancel", CornerRadius = 15, FillColor = Theme.CardAlt, HoverColor = Color.FromArgb(38, 45, 60), BorderColor = Theme.Border, ForeColor = Theme.TextPrimary };
            btnCancel.SetBounds(372, y, 96, 34);
            btnCancel.Click += delegate { this.DialogResult = DialogResult.Cancel; this.Close(); };

            this.Controls.Add(btnSave);
            this.Controls.Add(btnCancel);
        }

        private TextBox AddRow(string label, string val, bool isPassword, ref int y)
        {
            Label l = new Label { Text = label, ForeColor = Theme.TextMuted };
            l.SetBounds(18, y + 2, 155, 22);
            TextBox tb = new TextBox();
            tb.SetBounds(180, y - 2, 290, 26);
            tb.Text = val ?? "";
            tb.BackColor = Theme.CardAlt;
            tb.ForeColor = Theme.TextPrimary;
            if (isPassword) tb.UseSystemPasswordChar = true;
            this.Controls.Add(l);
            this.Controls.Add(tb);
            y += 36;
            return tb;
        }

        private void OnSave(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_txtGateway.Text))
            {
                MessageBox.Show("Gateway IP is required.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Result.Name = string.IsNullOrWhiteSpace(_txtName.Text) ? ("Router (" + _txtGateway.Text.Trim() + ")") : _txtName.Text.Trim();
            Result.GatewayIp = _txtGateway.Text.Trim();
            Result.PortalUrl = string.IsNullOrWhiteSpace(_txtPortal.Text) ? ("http://" + Result.GatewayIp) : _txtPortal.Text.Trim();
            Result.RouterType = _cmbType.Text;
            Result.SubnetCidr = _txtSubnet.Text.Trim();
            Result.Username = _txtUser.Text.Trim();
            Result.EncryptedPassword = string.IsNullOrEmpty(_txtPass.Text) ? "" : ConfigManager.ProtectSecret(_txtPass.Text);
            this.DialogResult = DialogResult.OK;
            this.Close();
        }
    }

    public class OpenPortsDialog : Form
    {
        private LanDevice _device;
        private Label _lblStatus;
        private ProgressBar _progress;
        private DataGridView _grid;
        private PillButton _btnCommon;
        private PillButton _btnWellKnown;
        private PillButton _btnFull;
        private PillButton _btnStop;
        private volatile bool _scanning;
        private volatile bool _cancelled;

        public bool PortsUpdated { get; private set; }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowChromeHelper.ApplyDwmChrome(this);
            WindowChromeHelper.UpdateRoundedRegion(this, 16);
        }

        public OpenPortsDialog(LanDevice device)
        {
            _device = device;
            string hostLabel = (device.Hostname != null && device.Hostname != "-" && device.Hostname.Length > 0)
                ? string.Format("{0} ({1})", device.IpAddress, device.Hostname)
                : device.IpAddress;

            this.Text = "Open Ports — " + hostLabel;
            this.FormBorderStyle = FormBorderStyle.None;
            this.Size = new Size(640, 480);
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Theme.Canvas;
            this.ForeColor = Theme.TextPrimary;
            this.Font = new Font("Segoe UI", 9.5f);
            this.DoubleBuffered = true;

            this.Controls.Add(DialogChrome.CreateHeader(this, this.Text));
            this.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = Theme.RoundedPath(new Rectangle(0, 0, this.Width - 1, this.Height - 1), 16))
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawPath(p, gp);
            };

            _lblStatus = new Label
            {
                Text = string.Format("MAC: {0}  •  Vendor: {1}  •  {2} open common port(s) found",
                    string.IsNullOrEmpty(device.MacAddress) ? "-" : device.MacAddress,
                    string.IsNullOrEmpty(device.Vendor) ? "-" : device.Vendor,
                    device.OpenPorts != null ? device.OpenPorts.Count : 0),
                ForeColor = Theme.TextMuted,
                Font = new Font("Segoe UI", 8.8f),
                AutoSize = false
            };
            _lblStatus.SetBounds(18, 52, 604, 22);
            this.Controls.Add(_lblStatus);

            _btnCommon = new PillButton { Text = "Common (52)", CornerRadius = 14, FillColor = Theme.CardAlt, HoverColor = Color.FromArgb(38, 45, 60), BorderColor = Theme.Border, ForeColor = Theme.TextPrimary, Font = new Font("Segoe UI Semibold", 8.5f) };
            _btnCommon.SetBounds(18, 80, 108, 30);
            _btnCommon.Click += delegate { StartScan(0); };

            _btnWellKnown = new PillButton { Text = "Scan 1 - 1024", CornerRadius = 14, FillColor = Theme.CardAlt, HoverColor = Color.FromArgb(38, 45, 60), BorderColor = Theme.Border, ForeColor = Theme.Cyan, Font = new Font("Segoe UI Semibold", 8.5f) };
            _btnWellKnown.SetBounds(132, 80, 112, 30);
            _btnWellKnown.Click += delegate { StartScan(1); };

            _btnFull = new PillButton { Text = "Scan ALL (1-65535)", CornerRadius = 14, FillColor = Theme.AccentSoft, HoverColor = Color.FromArgb(70, 32, 16), BorderColor = Color.FromArgb(124, 45, 18), ForeColor = Theme.Accent, Font = new Font("Segoe UI Semibold", 8.5f) };
            _btnFull.SetBounds(250, 80, 150, 30);
            _btnFull.Click += delegate { StartScan(2); };

            _btnStop = new PillButton { Text = "Stop", CornerRadius = 14, FillColor = Theme.RedBg, HoverColor = Color.FromArgb(70, 24, 30), BorderColor = Theme.Red, ForeColor = Theme.Red, Font = new Font("Segoe UI Semibold", 8.5f), Enabled = false };
            _btnStop.SetBounds(408, 80, 68, 30);
            _btnStop.Click += delegate { _cancelled = true; };

            PillButton btnCopy = new PillButton { Text = "Copy All", CornerRadius = 14, FillColor = Theme.CardAlt, HoverColor = Color.FromArgb(38, 45, 60), BorderColor = Theme.Border, ForeColor = Theme.TextPrimary, Font = new Font("Segoe UI Semibold", 8.5f) };
            btnCopy.SetBounds(538, 80, 84, 30);
            btnCopy.Click += delegate
            {
                StringBuilder sb = new StringBuilder();
                foreach (DataGridViewRow r in _grid.Rows)
                {
                    sb.AppendLine(string.Format("{0}:{1} ({2})", _device.IpAddress, r.Cells[0].Value, r.Cells[2].Value));
                }
                if (sb.Length > 0) try { Clipboard.SetText(sb.ToString()); } catch { }
            };

            this.Controls.AddRange(new Control[] { _btnCommon, _btnWellKnown, _btnFull, _btnStop, btnCopy });

            _progress = new ProgressBar();
            _progress.SetBounds(18, 118, 604, 8);
            _progress.Style = ProgressBarStyle.Continuous;
            _progress.Maximum = 100;
            this.Controls.Add(_progress);

            _grid = new DataGridView();
            _grid.SetBounds(18, 134, 604, 286);
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.BorderStyle = BorderStyle.None;
            _grid.BackgroundColor = Theme.Card;
            _grid.GridColor = Theme.Border;
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.CardAlt;
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.TextMuted;
            _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 8.5f);
            _grid.ColumnHeadersHeight = 30;
            _grid.DefaultCellStyle.BackColor = Theme.Card;
            _grid.DefaultCellStyle.ForeColor = Theme.TextPrimary;
            _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(40, 249, 115, 22);
            _grid.DefaultCellStyle.SelectionForeColor = Color.White;
            _grid.RowTemplate.Height = 28;
            _grid.Columns.Add("Port", "Port");
            _grid.Columns.Add("Proto", "Protocol");
            _grid.Columns.Add("Service", "Service / Application");
            _grid.Columns.Add("Endpoint", "Address");
            _grid.Columns["Port"].Width = 86;
            _grid.Columns["Proto"].Width = 76;
            _grid.Columns["Service"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _grid.Columns["Endpoint"].Width = 175;
            _grid.CellDoubleClick += delegate
            {
                if (_grid.SelectedRows.Count == 0) return;
                int p;
                if (!int.TryParse(_grid.SelectedRows[0].Cells[0].Value.ToString(), out p)) return;
                if (p == 80 || p == 81 || p == 3000 || p == 5000 || p == 8000 || p == 8080 || p == 8081 || p == 8888 || p == 9000 || p == 9090)
                    try { Process.Start(string.Format("http://{0}:{1}", _device.IpAddress, p)); } catch { }
                else if (p == 443 || p == 4443 || p == 8443)
                    try { Process.Start(string.Format("https://{0}:{1}", _device.IpAddress, p)); } catch { }
                else
                    try { Clipboard.SetText(string.Format("{0}:{1}", _device.IpAddress, p)); } catch { }
            };
            this.Controls.Add(_grid);

            Label tip = new Label
            {
                Text = "Double-click any web port to open in browser, or any other port to copy IP:Port.",
                ForeColor = Theme.TextDim,
                Font = new Font("Segoe UI", 8.2f)
            };
            tip.SetBounds(18, 434, 460, 22);
            this.Controls.Add(tip);

            PillButton btnClose = new PillButton { Text = "Close", CornerRadius = 15, FillColor = Theme.CardAlt, HoverColor = Color.FromArgb(38, 45, 60), BorderColor = Theme.Border, ForeColor = Theme.TextPrimary };
            btnClose.SetBounds(526, 428, 96, 34);
            btnClose.Click += delegate { _cancelled = true; this.Close(); };
            this.Controls.Add(btnClose);

            this.FormClosing += delegate { _cancelled = true; };

            PopulateGrid(device.OpenPorts);
        }

        private void PopulateGrid(List<int> ports)
        {
            _grid.SuspendLayout();
            _grid.Rows.Clear();
            if (ports != null)
            {
                foreach (int p in ports)
                {
                    _grid.Rows.Add(p.ToString(), "TCP", RouterManager.GetPortServiceName(p),
                        string.Format("{0}:{1}", _device.IpAddress, p));
                }
            }
            _grid.ResumeLayout();
        }

        private void StartScan(int mode)
        {
            if (_scanning) return;
            _scanning = true;
            _cancelled = false;
            _btnCommon.Enabled = false;
            _btnWellKnown.Enabled = false;
            _btnFull.Enabled = false;
            _btnStop.Enabled = true;
            _progress.Value = 0;

            HashSet<int> merged = new HashSet<int>(_device.OpenPorts ?? new List<int>());
            Thread t = new Thread(delegate()
            {
                Stopwatch sw = Stopwatch.StartNew();
                List<int> found;
                if (mode == 0)
                {
                    found = RouterManager.ScanCommonPortsForIp(_device.IpAddress, 220, delegate { return _cancelled; });
                    foreach (int p in found) merged.Add(p);
                }
                else
                {
                    int endPort = (mode == 1) ? 1024 : 65535;
                    int timeout = (mode == 1) ? 140 : 95;
                    DateTime lastUi = DateTime.MinValue;
                    found = RouterManager.ScanTcpPortRange(_device.IpAddress, 1, endPort, timeout,
                        delegate { return _cancelled; },
                        delegate(int scanned, int total, int newPort)
                        {
                            if (newPort > 0) lock (merged) merged.Add(newPort);
                            if ((DateTime.UtcNow - lastUi).TotalMilliseconds < 120 && newPort <= 0 && scanned < total) return;
                            lastUi = DateTime.UtcNow;
                            if (!this.IsHandleCreated || this.IsDisposed) return;
                            try
                            {
                                List<int> snap;
                                lock (merged) snap = new List<int>(merged);
                                snap.Sort();
                                this.BeginInvoke((MethodInvoker)delegate
                                {
                                    int pct = total > 0 ? Math.Min(100, (int)((scanned * 100L) / total)) : 0;
                                    _progress.Value = pct;
                                    _lblStatus.Text = string.Format("Scanning {0}... {1}/{2} ports ({3} open) • {4:0.0}s",
                                        _device.IpAddress, Math.Min(scanned, total), total, snap.Count, sw.Elapsed.TotalSeconds);
                                    if (snap.Count != _grid.Rows.Count) PopulateGrid(snap);
                                });
                            }
                            catch { }
                        });
                    foreach (int p in found) lock (merged) merged.Add(p);
                }

                List<int> finalPorts;
                lock (merged) finalPorts = new List<int>(merged);
                finalPorts.Sort();

                if (this.IsHandleCreated && !this.IsDisposed)
                {
                    try
                    {
                        this.BeginInvoke((MethodInvoker)delegate
                        {
                            _scanning = false;
                            _btnCommon.Enabled = true;
                            _btnWellKnown.Enabled = true;
                            _btnFull.Enabled = true;
                            _btnStop.Enabled = false;
                            _progress.Value = _cancelled ? _progress.Value : 100;

                            _device.OpenPorts = finalPorts;
                            _device.OpenPortsSummary = RouterManager.FormatOpenPortsSummary(finalPorts);
                            PortsUpdated = true;
                            PopulateGrid(finalPorts);

                            _lblStatus.Text = string.Format("{0}: {1} open TCP port(s) {2} in {3:0.0}s",
                                _device.IpAddress, finalPorts.Count,
                                _cancelled ? "(stopped)" : "found", sw.Elapsed.TotalSeconds);
                        });
                    }
                    catch { }
                }
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
