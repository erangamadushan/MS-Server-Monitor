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
            WindowChromeHelper.UpdateRoundedRegion(this, 14);
        }

        public ServiceEditDialog(ServiceEntry existing)
        {
            ServiceEntry src = existing != null ? existing.Clone() : new ServiceEntry();
            Result = src;

            this.Text = existing != null ? "Edit Service / Check" : "Add Service / Check";
            this.FormBorderStyle = FormBorderStyle.None;
            Ui.FitDialogToScreen(this, 510, 540);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Theme.Canvas;
            this.ForeColor = Theme.TextPrimary;
            this.Font = Ui.Reg(9.5f);
            this.DoubleBuffered = true;
            this.KeyPreview = true;
            this.KeyDown += delegate(object ks, KeyEventArgs ke)
            {
                if (ke.KeyCode == Keys.Escape) { this.DialogResult = DialogResult.Cancel; this.Close(); }
            };

            Panel hdr = DialogChrome.CreateHeader(this, this.Text);
            Panel body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Canvas, AutoScroll = true };
            this.Controls.Add(body);
            this.Controls.Add(hdr);
            this.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = Theme.RoundedPath(new Rectangle(0, 0, this.Width - 1, this.Height - 1), Ui.S(14)))
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawPath(p, gp);
            };

            int padX = Ui.S(18);
            int inputX = Ui.S(178);
            int inputW = Math.Max(Ui.S(200), this.Width - inputX - Ui.S(24));
            int y = Ui.S(16);

            _txtName = AddTextRow(body, "Display Name:", src.Name, padX, inputX, inputW, ref y);

            _cmbCategory = AddComboRow(body, "Category:", new string[] {
                "AWS / Cloud", "No-IP DDNS", "SSL / Domain", "Database", "Tunnel", "License", "Web / API", "Custom"
            }, src.Category, true, padX, inputX, inputW, ref y);

            _cmbProbe = AddComboRow(body, "Probe Type:", new string[] {
                "TCP", "HTTP", "DNS", "PORT", "SERVICE", "EXPIRY"
            }, string.IsNullOrEmpty(src.ProbeType) ? "TCP" : src.ProbeType, false, padX, inputX, inputW, ref y);

            _txtTarget = AddTextRow(body, "Target (Host/URL/Svc):", src.Target, padX, inputX, inputW, ref y);

            Label lblPort = MakeLabel("Port (TCP / PORT):", padX, y);
            _numPort = new NumericUpDown();
            _numPort.SetBounds(inputX, y - Ui.S(2), Ui.S(110), Ui.S(26));
            _numPort.Minimum = 0;
            _numPort.Maximum = 65535;
            _numPort.Value = Math.Max(0, Math.Min(65535, src.Port));
            StyleInput(_numPort);
            body.Controls.Add(lblPort);
            body.Controls.Add(_numPort);
            y += Ui.S(35);

            Label lblExp = MakeLabel("Expiration Date:", padX, y);
            _dtExpiry = new DateTimePicker();
            _dtExpiry.SetBounds(inputX, y - Ui.S(2), Ui.S(142), Ui.S(26));
            _dtExpiry.Format = DateTimePickerFormat.Custom;
            _dtExpiry.CustomFormat = "yyyy-MM-dd";

            _chkNoExpiry = new CheckBox { Text = "None", UseMnemonic = false, AutoSize = true, ForeColor = this.ForeColor };
            _chkNoExpiry.Location = new Point(_dtExpiry.Right + Ui.S(8), y + Ui.S(1));

            _chkPerpetual = new CheckBox { Text = "Perpetual", UseMnemonic = false, AutoSize = true, ForeColor = this.ForeColor };
            _chkPerpetual.Location = new Point(_dtExpiry.Right + Ui.S(70), y + Ui.S(1));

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

            body.Controls.Add(lblExp);
            body.Controls.Add(_dtExpiry);
            body.Controls.Add(_chkNoExpiry);
            body.Controls.Add(_chkPerpetual);
            y += Ui.S(35);

            Label lblWarn = MakeLabel("Warn / Crit Days:", padX, y);
            _numWarn = new NumericUpDown();
            _numWarn.SetBounds(inputX, y - Ui.S(2), Ui.S(72), Ui.S(26));
            _numWarn.Minimum = 1;
            _numWarn.Maximum = 365;
            _numWarn.Value = Math.Max(1, Math.Min(365, src.WarnDays > 0 ? src.WarnDays : 14));
            StyleInput(_numWarn);

            _numCrit = new NumericUpDown();
            _numCrit.SetBounds(inputX + Ui.S(82), y - Ui.S(2), Ui.S(72), Ui.S(26));
            _numCrit.Minimum = 0;
            _numCrit.Maximum = 365;
            _numCrit.Value = Math.Max(0, Math.Min(365, src.CritDays >= 0 ? src.CritDays : 5));
            StyleInput(_numCrit);
            body.Controls.Add(lblWarn);
            body.Controls.Add(_numWarn);
            body.Controls.Add(_numCrit);
            y += Ui.S(35);

            Label lblCycle = MakeLabel("Renewal Cycle (days):", padX, y);
            _numCycle = new NumericUpDown();
            _numCycle.SetBounds(inputX, y - Ui.S(2), Ui.S(92), Ui.S(26));
            _numCycle.Minimum = 1;
            _numCycle.Maximum = 3650;
            _numCycle.Value = Math.Max(1, Math.Min(3650, src.CycleDays > 0 ? src.CycleDays : 30));
            StyleInput(_numCycle);
            body.Controls.Add(lblCycle);
            body.Controls.Add(_numCycle);
            y += Ui.S(35);

            _txtNotes = AddTextRow(body, "Notes:", src.Notes, padX, inputX, inputW, ref y);

            _chkEnabled = new CheckBox { Text = "Enabled", UseMnemonic = false, AutoSize = true, Checked = src.Enabled, ForeColor = this.ForeColor };
            _chkEnabled.Location = new Point(inputX, y + Ui.S(2));
            body.Controls.Add(_chkEnabled);
            y += Ui.S(40);

            int btnW = Ui.S(96);
            PillButton btnSave = MakeButton("Save", this.Width - btnW * 2 - Ui.S(34), y, btnW, Theme.Accent, Color.White);
            btnSave.Click += OnSaveClick;
            PillButton btnCancel = MakeButton("Cancel", this.Width - btnW - Ui.S(24), y, btnW, Theme.CardAlt, Theme.TextPrimary);
            btnCancel.Click += delegate { this.DialogResult = DialogResult.Cancel; this.Close(); };

            body.Controls.Add(btnSave);
            body.Controls.Add(btnCancel);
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
            l.UseMnemonic = false;
            l.Text = text;
            l.SetBounds(x, y + Ui.S(2), Ui.S(155), Ui.S(22));
            l.ForeColor = Theme.TextMuted;
            return l;
        }

        private TextBox AddTextRow(Panel parent, string label, string value, int padX, int inputX, int inputW, ref int y)
        {
            parent.Controls.Add(MakeLabel(label, padX, y));
            TextBox tb = new TextBox();
            tb.SetBounds(inputX, y - Ui.S(2), inputW, Ui.S(26));
            tb.Text = value ?? "";
            StyleInput(tb);
            parent.Controls.Add(tb);
            y += Ui.S(35);
            return tb;
        }

        private ComboBox AddComboRow(Panel parent, string label, string[] items, string value, bool editable, int padX, int inputX, int inputW, ref int y)
        {
            parent.Controls.Add(MakeLabel(label, padX, y));
            ComboBox cb = new ComboBox();
            cb.SetBounds(inputX, y - Ui.S(2), inputW, Ui.S(26));
            cb.DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList;
            cb.Items.AddRange(items);
            cb.Text = value ?? "";
            if (!editable && cb.SelectedIndex < 0 && items.Length > 0) cb.SelectedIndex = 0;
            StyleInput(cb);
            parent.Controls.Add(cb);
            y += Ui.S(35);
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
            b.SetBounds(x, y, w, Ui.S(34));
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
        private TextBox _txtAcronisDcUrl;
        private TextBox _txtAcronisClientId;
        private TextBox _txtAcronisSecret;
        private NumericUpDown _numAcronisQuotaGb;
        private CheckBox _chkTrayNotify;
        private CheckBox _chkMinClose;
        private CheckBox _chkAutostart;
        private TextBox _txtIgnored;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowChromeHelper.ApplyDwmChrome(this);
            WindowChromeHelper.UpdateRoundedRegion(this, 14);
        }

        public SettingsDialog(MonitorConfig cfg, string configPath)
        {
            _cfg = cfg;
            _configPath = configPath;

            this.Text = "MS Server Monitor - Settings";
            this.FormBorderStyle = FormBorderStyle.None;
            Ui.FitDialogToScreen(this, 520, 535);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Theme.Canvas;
            this.ForeColor = Theme.TextPrimary;
            this.Font = Ui.Reg(9.5f);
            this.DoubleBuffered = true;
            this.KeyPreview = true;
            this.KeyDown += delegate(object ks, KeyEventArgs ke)
            {
                if (ke.KeyCode == Keys.Escape) { this.DialogResult = DialogResult.Cancel; this.Close(); }
            };

            Panel hdr = DialogChrome.CreateHeader(this, "Settings");
            Panel body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Canvas, AutoScroll = true };
            this.Controls.Add(body);
            this.Controls.Add(hdr);
            this.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = Theme.RoundedPath(new Rectangle(0, 0, this.Width - 1, this.Height - 1), Ui.S(14)))
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawPath(p, gp);
            };

            int padX = Ui.S(18);
            int y = Ui.S(16);
            _numRefresh = AddNum(body, "Refresh Interval (sec):", cfg.RefreshIntervalSeconds, 15, 3600, padX, ref y);
            _numDiskWarn = AddNum(body, "Disk Warn Free (%):", cfg.DiskWarnPercentFree, 2, 50, padX, ref y);
            _numDiskCrit = AddNum(body, "Disk Crit Free (%):", cfg.DiskCritPercentFree, 1, 30, padX, ref y);
            _numCertWarn = AddNum(body, "Cert Warn Days:", cfg.CertWarnDays, 1, 90, padX, ref y);
            _numDataCapGb = AddNum(body, "Monthly Data Cap (GB, 0=Off):", (int)Math.Round(cfg.MonthlyDataCapGb), 0, 100000, padX, ref y);

            Label lblAcr = new Label();
            lblAcr.UseMnemonic = false;
            lblAcr.Text = "Acronis Cyber Protect Cloud API:";
            lblAcr.Font = Ui.Semi(9f);
            lblAcr.ForeColor = Theme.Accent;
            lblAcr.AutoSize = true;
            lblAcr.Location = new Point(padX, y + Ui.S(4));
            body.Controls.Add(lblAcr);
            y += Ui.S(26);

            _txtAcronisDcUrl = AddText(body, "Acronis DC URL:", string.IsNullOrEmpty(cfg.AcronisDcUrl) ? "https://in01-cloud.acronis.com" : cfg.AcronisDcUrl, false, padX, ref y);
            _txtAcronisClientId = AddText(body, "Acronis Client ID:", cfg.AcronisClientId ?? "", false, padX, ref y);
            _txtAcronisSecret = AddText(body, "Acronis Client Secret:", ConfigManager.UnprotectSecret(cfg.AcronisEncryptedSecret), true, padX, ref y);
            _numAcronisQuotaGb = AddNum(body, "Acronis Quota (GB):", (int)Math.Round(cfg.AcronisQuotaGb > 0 ? cfg.AcronisQuotaGb : 120), 1, 1000000, padX, ref y);

            _chkTrayNotify = AddCheck(body, "Show Tray Balloon Alerts on WARN/CRIT", cfg.EnableTrayNotifications, padX, ref y);
            _chkMinClose = AddCheck(body, "Minimize to System Tray on Close (X)", cfg.MinimizeToTrayOnClose, padX, ref y);
            _chkAutostart = AddCheck(body, "Start Automatically at Windows Logon", IsAutostartEnabled(), padX, ref y);

            Label lblIgn = new Label();
            lblIgn.UseMnemonic = false;
            lblIgn.Text = "Ignored Auto-Start Services (comma-separated):";
            lblIgn.AutoSize = true;
            lblIgn.Location = new Point(padX, y);
            lblIgn.ForeColor = Theme.TextMuted;
            body.Controls.Add(lblIgn);
            y += Ui.S(24);

            _txtIgnored = new TextBox();
            _txtIgnored.Multiline = true;
            _txtIgnored.ScrollBars = ScrollBars.Vertical;
            _txtIgnored.SetBounds(padX, y, this.Width - padX * 2 - Ui.S(6), Ui.S(86));
            _txtIgnored.BackColor = Theme.CardAlt;
            _txtIgnored.ForeColor = Theme.TextPrimary;
            _txtIgnored.Text = cfg.IgnoredAutoServices != null ? string.Join(", ", cfg.IgnoredAutoServices.ToArray()) : "";
            body.Controls.Add(_txtIgnored);
            y += Ui.S(102);

            PillButton btnFolder = MakeBtn("Open Config Folder", padX, y, Ui.S(155), Theme.CardAlt, Theme.TextPrimary);
            btnFolder.Click += delegate
            {
                try { Process.Start("explorer.exe", Path.GetDirectoryName(_configPath)); } catch { }
            };

            int btnW = Ui.S(94);
            PillButton btnSave = MakeBtn("Save", this.Width - btnW * 2 - Ui.S(34), y, btnW, Theme.Accent, Color.White);
            btnSave.Click += OnSave;
            PillButton btnCancel = MakeBtn("Cancel", this.Width - btnW - Ui.S(24), y, btnW, Theme.CardAlt, Theme.TextPrimary);
            btnCancel.Click += delegate { this.DialogResult = DialogResult.Cancel; this.Close(); };

            body.Controls.Add(btnFolder);
            body.Controls.Add(btnSave);
            body.Controls.Add(btnCancel);
        }

        private void OnSave(object sender, EventArgs e)
        {
            _cfg.RefreshIntervalSeconds = (int)_numRefresh.Value;
            _cfg.DiskWarnPercentFree = (int)_numDiskWarn.Value;
            _cfg.DiskCritPercentFree = (int)_numDiskCrit.Value;
            _cfg.CertWarnDays = (int)_numCertWarn.Value;
            _cfg.MonthlyDataCapGb = (double)_numDataCapGb.Value;
            _cfg.AcronisDcUrl = (_txtAcronisDcUrl.Text ?? "").Trim().TrimEnd('/');
            if (string.IsNullOrEmpty(_cfg.AcronisDcUrl)) _cfg.AcronisDcUrl = "https://in01-cloud.acronis.com";
            _cfg.AcronisClientId = (_txtAcronisClientId.Text ?? "").Trim();
            string acrSec = (_txtAcronisSecret.Text ?? "").Trim();
            _cfg.AcronisEncryptedSecret = string.IsNullOrEmpty(acrSec) ? "" : ConfigManager.ProtectSecret(acrSec);
            _cfg.AcronisQuotaGb = (double)_numAcronisQuotaGb.Value;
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

        private NumericUpDown AddNum(Panel parent, string label, int val, int min, int max, int padX, ref int y)
        {
            Label l = new Label();
            l.UseMnemonic = false;
            l.Text = label;
            l.SetBounds(padX, y + Ui.S(2), Ui.S(215), Ui.S(22));
            l.ForeColor = Theme.TextMuted;
            parent.Controls.Add(l);

            NumericUpDown n = new NumericUpDown();
            n.SetBounds(padX + Ui.S(222), y - Ui.S(2), Ui.S(105), Ui.S(26));
            n.Minimum = min;
            n.Maximum = max;
            n.Value = Math.Max(min, Math.Min(max, val));
            n.BackColor = Theme.CardAlt;
            n.ForeColor = Theme.TextPrimary;
            parent.Controls.Add(n);
            y += Ui.S(33);
            return n;
        }

        private TextBox AddText(Panel parent, string label, string val, bool isPassword, int padX, ref int y)
        {
            Label l = new Label();
            l.UseMnemonic = false;
            l.Text = label;
            l.SetBounds(padX, y + Ui.S(2), Ui.S(165), Ui.S(22));
            l.ForeColor = Theme.TextMuted;
            parent.Controls.Add(l);

            TextBox tb = new TextBox();
            tb.SetBounds(padX + Ui.S(172), y - Ui.S(2), this.Width - padX * 2 - Ui.S(182), Ui.S(24));
            tb.BackColor = Theme.CardAlt;
            tb.ForeColor = Theme.TextPrimary;
            tb.Text = val ?? "";
            if (isPassword) tb.UseSystemPasswordChar = true;
            parent.Controls.Add(tb);
            y += Ui.S(30);
            return tb;
        }

        private CheckBox AddCheck(Panel parent, string text, bool checkedVal, int padX, ref int y)
        {
            CheckBox cb = new CheckBox();
            cb.UseMnemonic = false;
            cb.Text = text;
            cb.Checked = checkedVal;
            cb.AutoSize = true;
            cb.Location = new Point(padX, y);
            cb.ForeColor = this.ForeColor;
            parent.Controls.Add(cb);
            y += Ui.S(28);
            return cb;
        }

        private PillButton MakeBtn(string text, int x, int y, int w, Color bg, Color fg)
        {
            PillButton b = new PillButton();
            b.Text = text;
            b.SetBounds(x, y, w, Ui.S(34));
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
            p.Height = Ui.S(42);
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
            lbl.UseMnemonic = false;
            lbl.Text = title;
            lbl.Font = Ui.Semi(10f);
            lbl.ForeColor = Theme.TextPrimary;
            lbl.AutoSize = false;
            lbl.TextAlign = ContentAlignment.MiddleLeft;
            lbl.SetBounds(Ui.S(16), Ui.S(4), Math.Max(120, dlg.Width - Ui.S(64)), Ui.S(34));
            lbl.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lbl.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) WindowChromeHelper.DragMove(dlg);
            };

            PillButton btnX = new PillButton();
            btnX.Text = "✕";
            btnX.Size = Ui.Sz(28, 26);
            btnX.CornerRadius = 13;
            btnX.FillColor = Theme.CardAlt;
            btnX.HoverColor = Color.FromArgb(185, 28, 28);
            btnX.BorderColor = Color.Transparent;
            btnX.ForeColor = Theme.TextMuted;
            btnX.Location = new Point(dlg.Width - Ui.S(38), Ui.S(8));
            btnX.Anchor = AnchorStyles.Top | AnchorStyles.Right;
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
        private CheckBox _chkInsecure;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowChromeHelper.ApplyDwmChrome(this);
            WindowChromeHelper.UpdateRoundedRegion(this, 14);
        }

        public RouterEditDialog(RouterProfile existing)
        {
            RouterProfile src = existing != null ? existing.Clone() : new RouterProfile();
            Result = src;

            this.Text = existing != null ? "Edit Router" : "Add Router";
            this.FormBorderStyle = FormBorderStyle.None;
            Ui.FitDialogToScreen(this, 510, 440);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Theme.Canvas;
            this.ForeColor = Theme.TextPrimary;
            this.Font = Ui.Reg(9.5f);
            this.DoubleBuffered = true;
            this.KeyPreview = true;
            this.KeyDown += delegate(object ks, KeyEventArgs ke)
            {
                if (ke.KeyCode == Keys.Escape) { this.DialogResult = DialogResult.Cancel; this.Close(); }
            };

            Panel hdr = DialogChrome.CreateHeader(this, this.Text);
            Panel body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Canvas, AutoScroll = true };
            this.Controls.Add(body);
            this.Controls.Add(hdr);
            this.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = Theme.RoundedPath(new Rectangle(0, 0, this.Width - 1, this.Height - 1), Ui.S(14)))
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawPath(p, gp);
            };

            int padX = Ui.S(18);
            int inputX = Ui.S(178);
            int inputW = Math.Max(Ui.S(200), this.Width - inputX - Ui.S(24));
            int y = Ui.S(16);

            _txtName = AddRow(body, "Router Name:", src.Name, false, padX, inputX, inputW, ref y);
            _txtGateway = AddRow(body, "Router / Gateway IP:", src.GatewayIp, false, padX, inputX, inputW, ref y);
            _txtPortal = AddRow(body, "Web Portal URL:", string.IsNullOrEmpty(src.PortalUrl) ? "http://192.168.1.1" : src.PortalUrl, false, padX, inputX, inputW, ref y);

            Label lt = new Label { Text = "Adapter / Type:", UseMnemonic = false, ForeColor = Theme.TextMuted };
            lt.SetBounds(padX, y + Ui.S(2), Ui.S(155), Ui.S(22));
            _cmbType = new ComboBox();
            _cmbType.SetBounds(inputX, y - Ui.S(2), inputW, Ui.S(26));
            _cmbType.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbType.Items.AddRange(new string[] { "Universal", "HuaweiONT", "MikroTik", "OpenWrt", "Huawei", "WebPortal" });
            _cmbType.Text = string.IsNullOrEmpty(src.RouterType) ? "Universal" : src.RouterType;
            if (_cmbType.SelectedIndex < 0) _cmbType.SelectedIndex = 0;
            _cmbType.BackColor = Theme.CardAlt;
            _cmbType.ForeColor = Theme.TextPrimary;
            body.Controls.Add(lt);
            body.Controls.Add(_cmbType);
            y += Ui.S(36);

            _txtSubnet = AddRow(body, "Subnet (optional):", src.SubnetCidr, false, padX, inputX, inputW, ref y);
            _txtUser = AddRow(body, "API Username:", src.Username, false, padX, inputX, inputW, ref y);
            _txtPass = AddRow(body, "API Password:", ConfigManager.UnprotectSecret(src.EncryptedPassword), true, padX, inputX, inputW, ref y);

            _chkInsecure = new CheckBox { Text = "Allow unencrypted HTTP for legacy router APIs", UseMnemonic = false,
                AutoSize = true, Checked = src.AllowInsecureHttp, ForeColor = Theme.Amber };
            _chkInsecure.Location = new Point(padX, y);
            body.Controls.Add(_chkInsecure);
            y += Ui.S(30);

            Label hint = new Label();
            hint.UseMnemonic = false;
            hint.Text = "MikroTik/OpenWrt pull per-user GB; HuaweiONT (HG8145V5) pulls ports & MAC block.";
            hint.ForeColor = Theme.TextDim;
            hint.Font = Ui.Reg(8.2f);
            hint.SetBounds(padX, y, this.Width - padX * 2, Ui.S(22));
            body.Controls.Add(hint);
            y += Ui.S(32);

            int btnW = Ui.S(96);
            PillButton btnSave = new PillButton { Text = "Save", CornerRadius = 15, FillColor = Theme.Accent, HoverColor = ControlPaint.Light(Theme.Accent, 0.08f), BorderColor = Theme.Border, ForeColor = Color.White };
            btnSave.SetBounds(this.Width - btnW * 2 - Ui.S(34), y, btnW, Ui.S(34));
            btnSave.Click += OnSave;

            PillButton btnCancel = new PillButton { Text = "Cancel", CornerRadius = 15, FillColor = Theme.CardAlt, HoverColor = Color.FromArgb(38, 45, 60), BorderColor = Theme.Border, ForeColor = Theme.TextPrimary };
            btnCancel.SetBounds(this.Width - btnW - Ui.S(24), y, btnW, Ui.S(34));
            btnCancel.Click += delegate { this.DialogResult = DialogResult.Cancel; this.Close(); };

            body.Controls.Add(btnSave);
            body.Controls.Add(btnCancel);
        }

        private TextBox AddRow(Panel parent, string label, string val, bool isPassword, int padX, int inputX, int inputW, ref int y)
        {
            Label l = new Label { Text = label, UseMnemonic = false, ForeColor = Theme.TextMuted };
            l.SetBounds(padX, y + Ui.S(2), Ui.S(155), Ui.S(22));
            TextBox tb = new TextBox();
            tb.SetBounds(inputX, y - Ui.S(2), inputW, Ui.S(26));
            tb.Text = val ?? "";
            tb.BackColor = Theme.CardAlt;
            tb.ForeColor = Theme.TextPrimary;
            if (isPassword) tb.UseSystemPasswordChar = true;
            parent.Controls.Add(l);
            parent.Controls.Add(tb);
            y += Ui.S(36);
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
            System.Net.IPAddress gateway;
            if (!System.Net.IPAddress.TryParse(_txtGateway.Text.Trim(), out gateway) ||
                gateway.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            {
                MessageBox.Show("Enter a valid IPv4 gateway.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            NetworkRange range;
            if (!string.IsNullOrWhiteSpace(_txtSubnet.Text) &&
                (!NetworkRange.TryParse(_txtSubnet.Text.Trim(), out range) || range.Count > 65536))
            {
                MessageBox.Show("Enter a valid IPv4 CIDR with at most 65,536 addresses.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Result.AllowInsecureHttp = _chkInsecure.Checked;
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
            WindowChromeHelper.UpdateRoundedRegion(this, 14);
        }

        public OpenPortsDialog(LanDevice device)
        {
            _device = device;
            string hostLabel = (device.Hostname != null && device.Hostname != "-" && device.Hostname.Length > 0)
                ? string.Format("{0} ({1})", device.IpAddress, device.Hostname)
                : device.IpAddress;

            this.Text = "Open Ports — " + hostLabel;
            this.FormBorderStyle = FormBorderStyle.None;
            Ui.FitDialogToScreen(this, 660, 500);
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Theme.Canvas;
            this.ForeColor = Theme.TextPrimary;
            this.Font = Ui.Reg(9.5f);
            this.DoubleBuffered = true;
            this.KeyPreview = true;
            this.KeyDown += delegate(object ks, KeyEventArgs ke)
            {
                if (ke.KeyCode == Keys.Escape) { _cancelled = true; this.Close(); }
            };

            Panel hdr = DialogChrome.CreateHeader(this, this.Text);
            this.Controls.Add(hdr);
            this.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = Theme.RoundedPath(new Rectangle(0, 0, this.Width - 1, this.Height - 1), Ui.S(14)))
                using (Pen p = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawPath(p, gp);
            };

            int padX = Ui.S(18);
            int contentW = this.Width - padX * 2;
            int y = hdr.Height + Ui.S(10);

            _lblStatus = new Label
            {
                UseMnemonic = false,
                Text = string.Format("MAC: {0}  •  Vendor: {1}  •  {2} open common port(s) found",
                    string.IsNullOrEmpty(device.MacAddress) ? "-" : device.MacAddress,
                    string.IsNullOrEmpty(device.Vendor) ? "-" : device.Vendor,
                    device.OpenPorts != null ? device.OpenPorts.Count : 0),
                ForeColor = Theme.TextMuted,
                Font = Ui.Reg(8.8f),
                AutoSize = false
            };
            _lblStatus.SetBounds(padX, y, contentW, Ui.S(22));
            this.Controls.Add(_lblStatus);
            y += Ui.S(28);

            FlowLayoutPanel btnFlow = new FlowLayoutPanel
            {
                Location = new Point(padX, y),
                Size = new Size(contentW, Ui.S(34)),
                WrapContents = true,
                AutoSize = true,
                BackColor = Theme.Canvas
            };

            _btnCommon = new PillButton { Text = "Common (52)", Size = Ui.Sz(110, 30), CornerRadius = 14, FillColor = Theme.CardAlt, HoverColor = Color.FromArgb(38, 45, 60), BorderColor = Theme.Border, ForeColor = Theme.TextPrimary, Font = Ui.Semi(8.5f) };
            _btnCommon.Click += delegate { StartScan(0); };

            _btnWellKnown = new PillButton { Text = "Scan 1 - 1024", Size = Ui.Sz(116, 30), CornerRadius = 14, FillColor = Theme.CardAlt, HoverColor = Color.FromArgb(38, 45, 60), BorderColor = Theme.Border, ForeColor = Theme.Cyan, Font = Ui.Semi(8.5f) };
            _btnWellKnown.Click += delegate { StartScan(1); };

            _btnFull = new PillButton { Text = "Scan ALL (1-65535)", Size = Ui.Sz(152, 30), CornerRadius = 14, FillColor = Theme.AccentSoft, HoverColor = Color.FromArgb(70, 32, 16), BorderColor = Color.FromArgb(124, 45, 18), ForeColor = Theme.Accent, Font = Ui.Semi(8.5f) };
            _btnFull.Click += delegate { StartScan(2); };

            _btnStop = new PillButton { Text = "Stop", Size = Ui.Sz(68, 30), CornerRadius = 14, FillColor = Theme.RedBg, HoverColor = Color.FromArgb(70, 24, 30), BorderColor = Theme.Red, ForeColor = Theme.Red, Font = Ui.Semi(8.5f), Enabled = false };
            _btnStop.Click += delegate { _cancelled = true; };

            PillButton btnCopy = new PillButton { Text = "Copy All", Size = Ui.Sz(84, 30), CornerRadius = 14, FillColor = Theme.CardAlt, HoverColor = Color.FromArgb(38, 45, 60), BorderColor = Theme.Border, ForeColor = Theme.TextPrimary, Font = Ui.Semi(8.5f) };
            btnCopy.Click += delegate
            {
                StringBuilder sb = new StringBuilder();
                foreach (DataGridViewRow r in _grid.Rows)
                    sb.AppendLine(string.Format("{0}:{1} ({2})", _device.IpAddress, r.Cells[0].Value, r.Cells[2].Value));
                if (sb.Length > 0) try { Clipboard.SetText(sb.ToString()); } catch { }
            };

            btnFlow.Controls.AddRange(new Control[] { _btnCommon, _btnWellKnown, _btnFull, _btnStop, btnCopy });
            this.Controls.Add(btnFlow);
            y += btnFlow.PreferredSize.Height + Ui.S(8);

            _progress = new ProgressBar();
            _progress.SetBounds(padX, y, contentW, Ui.S(8));
            _progress.Style = ProgressBarStyle.Continuous;
            _progress.Maximum = 100;
            this.Controls.Add(_progress);
            y += Ui.S(16);

            int footerH = Ui.S(52);
            int gridH = Math.Max(Ui.S(140), this.Height - y - footerH);

            _grid = new DataGridView();
            _grid.SetBounds(padX, y, contentW, gridH);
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
            _grid.ColumnHeadersDefaultCellStyle.Font = Ui.Semi(8.5f);
            _grid.ColumnHeadersHeight = Ui.S(30);
            _grid.DefaultCellStyle.BackColor = Theme.Card;
            _grid.DefaultCellStyle.ForeColor = Theme.TextPrimary;
            _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(40, 249, 115, 22);
            _grid.DefaultCellStyle.SelectionForeColor = Color.White;
            _grid.RowTemplate.Height = Ui.S(28);
            _grid.Columns.Add("Port", "Port");
            _grid.Columns.Add("Proto", "Protocol");
            _grid.Columns.Add("Service", "Service / Application");
            _grid.Columns.Add("Endpoint", "Address");
            _grid.Columns["Port"].Width = Ui.S(84);
            _grid.Columns["Proto"].Width = Ui.S(74);
            _grid.Columns["Service"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _grid.Columns["Endpoint"].Width = Ui.S(165);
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

            int fy = _grid.Bottom + Ui.S(10);
            Label tip = new Label
            {
                UseMnemonic = false,
                Text = "Double-click web ports to open in browser, or other ports to copy IP:Port.",
                ForeColor = Theme.TextDim,
                Font = Ui.Reg(8.2f)
            };
            tip.SetBounds(padX, fy + Ui.S(6), Math.Max(Ui.S(200), contentW - Ui.S(108)), Ui.S(22));
            this.Controls.Add(tip);

            PillButton btnClose = new PillButton { Text = "Close", Size = Ui.Sz(96, 34), CornerRadius = 15, FillColor = Theme.CardAlt, HoverColor = Color.FromArgb(38, 45, 60), BorderColor = Theme.Border, ForeColor = Theme.TextPrimary };
            btnClose.Location = new Point(this.Width - padX - Ui.S(96), fy);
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
