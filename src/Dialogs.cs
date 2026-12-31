using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SVGServerMonitor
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

        public ServiceEditDialog(ServiceEntry existing)
        {
            ServiceEntry src = existing != null ? existing.Clone() : new ServiceEntry();
            Result = src;

            this.Text = existing != null ? "Edit Service / Check" : "Add Service / Check";
            this.Size = new Size(490, 520);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Color.FromArgb(15, 23, 42);
            this.ForeColor = Color.FromArgb(226, 232, 240);
            this.Font = new Font("Segoe UI", 9.5f);

            int y = 16;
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

            Button btnSave = MakeButton("Save", 265, y, 95, Color.FromArgb(14, 165, 233));
            btnSave.Click += OnSaveClick;
            Button btnCancel = MakeButton("Cancel", 370, y, 95, Color.FromArgb(51, 65, 85));
            btnCancel.Click += delegate { this.DialogResult = DialogResult.Cancel; this.Close(); };

            this.Controls.Add(btnSave);
            this.Controls.Add(btnCancel);
            this.AcceptButton = btnSave;
            this.CancelButton = btnCancel;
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
            c.BackColor = Color.FromArgb(30, 41, 59);
            c.ForeColor = Color.FromArgb(241, 245, 249);
        }

        private Button MakeButton(string text, int x, int y, int w, Color bg)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 32);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = bg;
            b.ForeColor = Color.White;
            b.Font = new Font("Segoe UI Semibold", 9.5f);
            b.Cursor = Cursors.Hand;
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
        private CheckBox _chkTrayNotify;
        private CheckBox _chkMinClose;
        private CheckBox _chkAutostart;
        private TextBox _txtIgnored;

        public SettingsDialog(MonitorConfig cfg, string configPath)
        {
            _cfg = cfg;
            _configPath = configPath;

            this.Text = "SVG Server Monitor - Settings";
            this.Size = new Size(500, 460);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Color.FromArgb(15, 23, 42);
            this.ForeColor = Color.FromArgb(226, 232, 240);
            this.Font = new Font("Segoe UI", 9.5f);

            int y = 18;
            _numRefresh = AddNum("Refresh Interval (sec):", cfg.RefreshIntervalSeconds, 15, 3600, ref y);
            _numDiskWarn = AddNum("Disk Warn Free (%):", cfg.DiskWarnPercentFree, 2, 50, ref y);
            _numDiskCrit = AddNum("Disk Crit Free (%):", cfg.DiskCritPercentFree, 1, 30, ref y);
            _numCertWarn = AddNum("Cert Warn Days:", cfg.CertWarnDays, 1, 90, ref y);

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
            _txtIgnored.BackColor = Color.FromArgb(30, 41, 59);
            _txtIgnored.ForeColor = Color.FromArgb(241, 245, 249);
            _txtIgnored.Text = cfg.IgnoredAutoServices != null ? string.Join(", ", cfg.IgnoredAutoServices.ToArray()) : "";
            this.Controls.Add(_txtIgnored);
            y += 100;

            Button btnFolder = MakeBtn("Open Config Folder", 18, y, 150, Color.FromArgb(51, 65, 85));
            btnFolder.Click += delegate
            {
                try { Process.Start("explorer.exe", Path.GetDirectoryName(_configPath)); } catch { }
            };

            Button btnSave = MakeBtn("Save", 272, y, 92, Color.FromArgb(14, 165, 233));
            btnSave.Click += OnSave;
            Button btnCancel = MakeBtn("Cancel", 374, y, 92, Color.FromArgb(51, 65, 85));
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
                    if (rk != null && rk.GetValue("SVGServerMonitor") != null) return true;
                }
                using (RegistryKey rk = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", false))
                {
                    if (rk != null && rk.GetValue("SVGServerMonitor") != null) return true;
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
                        if (enable) rk.SetValue("SVGServerMonitor", cmd);
                        else rk.DeleteValue("SVGServerMonitor", false);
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
                            if (enable) rk.SetValue("SVGServerMonitor", cmd);
                            else rk.DeleteValue("SVGServerMonitor", false);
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

        private Button MakeBtn(string text, int x, int y, int w, Color bg)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, 32);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = bg;
            b.ForeColor = Color.White;
            b.Font = new Font("Segoe UI Semibold", 9.5f);
            b.Cursor = Cursors.Hand;
            return b;
        }
    }
}
