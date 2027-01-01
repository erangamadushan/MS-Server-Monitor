using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MSServerMonitorSetup
{
    internal static class SetupProgram
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static int Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }

            bool silent = false;
            bool uninstall = false;
            bool relaunch = false;
            string customDir = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = (args[i] ?? "").Trim();
                    string low = a.ToLowerInvariant();
                    if (low == "/s" || low == "--silent" || low == "-s") silent = true;
                    else if (low == "/u" || low == "--uninstall") uninstall = true;
                    else if (low == "/relaunch" || low == "--relaunch") relaunch = true;
                    else if (low.StartsWith("/d=")) customDir = a.Substring(3).Trim('"');
                }
            }

            if (!IsAdministrator())
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath,
                        args != null && args.Length > 0 ? string.Join(" ", args) : "");
                    psi.Verb = "runas";
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                }
                catch
                {
                    if (!silent)
                        MessageBox.Show("Administrator privileges are required to install MS Server Monitor.",
                            "MS Server Monitor Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return 0;
            }

            string defaultDir = !string.IsNullOrEmpty(customDir)
                ? customDir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MS Server Monitor");

            if (uninstall)
            {
                string installedExe = Path.Combine(defaultDir, "MSServerMonitor.exe");
                if (File.Exists(installedExe))
                {
                    Process.Start(installedExe, silent ? "--uninstall --silent" : "--uninstall");
                }
                return 0;
            }

            if (silent)
            {
                try
                {
                    InstallerEngine.Install(defaultDir, true, true, true, relaunch, null);
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.Message);
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupWizardForm(defaultDir));
            return 0;
        }

        private static bool IsAdministrator()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal p = new WindowsPrincipal(id);
                return p.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }
    }

    internal static class SetupUi
    {
        private static float _scale = -1f;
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
        public static int S(int px) { return (int)Math.Round(px * Scale); }
        public static Font Reg(float pt) { return new Font("Segoe UI", pt, FontStyle.Regular); }
        public static Font Bold(float pt) { return new Font("Segoe UI", pt, FontStyle.Bold); }
        public static Font Semi(float pt)
        {
            try
            {
                using (Font test = new Font("Segoe UI Semibold", pt))
                    if (string.Equals(test.Name, "Segoe UI Semibold", StringComparison.OrdinalIgnoreCase))
                        return new Font("Segoe UI Semibold", pt, FontStyle.Regular);
            }
            catch { }
            return new Font("Segoe UI", pt, FontStyle.Bold);
        }
    }

    internal class WizardPillButton : Control
    {
        public Color FillColor { get; set; }
        public Color HoverColor { get; set; }
        public Color BorderColor { get; set; }
        public int CornerRadius { get; set; }
        private bool _hover;

        public WizardPillButton()
        {
            FillColor = Color.FromArgb(30, 36, 48);
            HoverColor = Color.FromArgb(44, 52, 68);
            BorderColor = Color.FromArgb(50, 58, 74);
            ForeColor = Color.FromArgb(244, 247, 252);
            CornerRadius = 15;
            Font = SetupUi.Semi(9.2f);
            Cursor = Cursors.Hand;
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.MouseEnter += delegate { _hover = true; this.Invalidate(); };
            this.MouseLeave += delegate { _hover = false; this.Invalidate(); };
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color bg = this.Parent != null ? this.Parent.BackColor : Color.FromArgb(14, 17, 23);
            using (SolidBrush br = new SolidBrush(bg))
                e.Graphics.FillRectangle(br, this.ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Rectangle r = new Rectangle(0, 0, this.Width - 1, this.Height - 1);
            if (r.Width <= 2 || r.Height <= 2) return;

            Color bg = !this.Enabled ? Color.FromArgb(22, 26, 34) : (_hover ? HoverColor : FillColor);
            Color fg = !this.Enabled ? Color.FromArgb(90, 100, 118) : this.ForeColor;
            int rad = Math.Min(SetupUi.S(CornerRadius), r.Height / 2);

            using (GraphicsPath gp = SetupWizardForm.RoundedPath(r, rad))
            using (SolidBrush br = new SolidBrush(bg))
            using (Pen pen = new Pen(!this.Enabled ? Color.FromArgb(35, 41, 52) : BorderColor, 1f))
            {
                g.FillPath(br, gp);
                if (BorderColor != Color.Transparent) g.DrawPath(pen, gp);
            }

            using (SolidBrush tb = new SolidBrush(fg))
            {
                StringFormat sf = new StringFormat();
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(this.Text, this.Font, tb, r, sf);
            }
        }
    }

    public class SetupWizardForm : Form
    {
        private int _step = 0; // 0=Welcome, 1=Options, 2=Installing, 3=Finish
        private string _defaultDir;
        private bool _alreadyInstalled;

        private Panel _headerPanel;
        private Panel _contentArea;
        private Label _lblStepTitle;
        private Label _lblStepSub;
        private Image _logoImg;

        private Panel _page0;
        private Panel _page1;
        private Panel _page2;
        private Panel _page3;

        private TextBox _txtDir;
        private CheckBox _chkDesktop;
        private CheckBox _chkStartMenu;
        private CheckBox _chkAutostart;

        private ProgressBar _progress;
        private Label _lblInstallAction;
        private TextBox _txtLog;

        private Label _lblFinishText;
        private CheckBox _chkLaunchNow;

        private WizardPillButton _btnBack;
        private WizardPillButton _btnNext;
        private WizardPillButton _btnCancel;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);
        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern int RegisterWindowMessage(string message);
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dwmRounded = -1;
            try
            {
                int pref = 2; // DWMWCP_ROUND (Windows 11)
                dwmRounded = DwmSetWindowAttribute(this.Handle, 33, ref pref, sizeof(int));
            }
            catch { }

            if (dwmRounded != 0)
            {
                using (GraphicsPath gp = RoundedPath(new Rectangle(0, 0, this.Width, this.Height), 12))
                    this.Region = new Region(gp);
            }
        }

        public SetupWizardForm(string defaultDir)
        {
            _defaultDir = defaultDir;
            _alreadyInstalled = File.Exists(Path.Combine(defaultDir, "MSServerMonitor.exe"));

            this.Text = "MS Server Monitor v2.9.3 - Setup";
            this.FormBorderStyle = FormBorderStyle.None;
            this.AutoScaleMode = AutoScaleMode.None;
            Screen scr = Screen.FromPoint(Cursor.Position);
            if (scr == null) scr = Screen.PrimaryScreen;
            Rectangle wa = scr.WorkingArea;
            int fw = Math.Min(SetupUi.S(600), Math.Max(SetupUi.S(460), wa.Width - SetupUi.S(24)));
            int fh = Math.Min(SetupUi.S(480), Math.Max(SetupUi.S(380), wa.Height - SetupUi.S(24)));
            this.Size = new Size(fw, fh);
            this.MaximizeBox = false;
            this.MinimizeBox = true;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(10, 12, 16);
            this.ForeColor = Color.FromArgb(244, 247, 252);
            this.Font = SetupUi.Reg(9.5f);
            this.Padding = new Padding(1);
            this.DoubleBuffered = true;

            try
            {
                using (Stream icoStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MSServerMonitor.ico"))
                {
                    if (icoStream != null) this.Icon = new Icon(icoStream);
                }
                using (Stream pngStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ms-logo.png"))
                {
                    if (pngStream != null) _logoImg = Image.FromStream(pngStream);
                }
            }
            catch { }

            this.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = RoundedPath(new Rectangle(0, 0, this.Width - 1, this.Height - 1), SetupUi.S(12)))
                using (Pen p = new Pen(Color.FromArgb(42, 50, 66), 1f))
                    e.Graphics.DrawPath(p, gp);
            };

            // Add content area first, then footer, then header, then BringToFront on contentArea so Dock=Fill NEVER goes behind header!
            _contentArea = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(10, 12, 16), AutoScroll = true };
            this.Controls.Add(_contentArea);
            BuildFooter();
            BuildHeader();
            _contentArea.BringToFront();

            BuildPages();
            ShowStep(0);
        }

        private void BuildHeader()
        {
            _headerPanel = new Panel();
            _headerPanel.Dock = DockStyle.Top;
            _headerPanel.Height = SetupUi.S(76);
            _headerPanel.BackColor = Color.FromArgb(14, 17, 23);
            _headerPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                if (_logoImg != null)
                {
                    e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    e.Graphics.DrawImage(_logoImg, new Rectangle(SetupUi.S(20), SetupUi.S(16), SetupUi.S(42), SetupUi.S(42)));
                }
                using (Pen p = new Pen(Color.FromArgb(38, 45, 58), 1f))
                    e.Graphics.DrawLine(p, 0, _headerPanel.Height - 1, _headerPanel.Width, _headerPanel.Height - 1);
            };
            _headerPanel.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(this.Handle, 0xA1, 0x2, 0); }
            };

            _lblStepTitle = new Label();
            _lblStepTitle.UseMnemonic = false;
            _lblStepTitle.Font = SetupUi.Bold(13f);
            _lblStepTitle.ForeColor = Color.FromArgb(249, 115, 22);
            _lblStepTitle.AutoSize = true;
            _lblStepTitle.Location = new Point(SetupUi.S(74), SetupUi.S(14));

            _lblStepSub = new Label();
            _lblStepSub.UseMnemonic = false;
            _lblStepSub.Font = SetupUi.Reg(9f);
            _lblStepSub.ForeColor = Color.FromArgb(142, 153, 172);
            _lblStepSub.AutoSize = true;
            _lblStepSub.Location = new Point(SetupUi.S(76), SetupUi.S(43));

            WizardPillButton btnCloseX = new WizardPillButton
            {
                Text = "✕",
                CornerRadius = 14,
                FillColor = Color.FromArgb(27, 32, 43),
                HoverColor = Color.FromArgb(185, 28, 28),
                BorderColor = Color.Transparent,
                ForeColor = Color.FromArgb(160, 170, 188)
            };
            btnCloseX.SetBounds(this.Width - SetupUi.S(46), SetupUi.S(14), SetupUi.S(30), SetupUi.S(28));
            btnCloseX.Click += delegate { this.Close(); };

            _headerPanel.Controls.Add(_lblStepTitle);
            _headerPanel.Controls.Add(_lblStepSub);
            _headerPanel.Controls.Add(btnCloseX);
            this.Controls.Add(_headerPanel);
        }

        private void BuildFooter()
        {
            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = SetupUi.S(62);
            footer.BackColor = Color.FromArgb(14, 17, 23);
            footer.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Color.FromArgb(38, 45, 58), 1f))
                    e.Graphics.DrawLine(p, 0, 0, footer.Width, 0);
            };

            int padR = SetupUi.S(24);
            int gap = SetupUi.S(10);
            int wCan = SetupUi.S(94);
            int wNext = SetupUi.S(112);
            int wBack = SetupUi.S(94);
            int fy = SetupUi.S(14);
            _btnCancel = MakeBtn("Cancel", this.Width - padR - wCan, fy, wCan, Color.FromArgb(30, 36, 48), Color.FromArgb(46, 54, 70), Color.FromArgb(220, 228, 240));
            _btnNext = MakeBtn("Next >", _btnCancel.Left - gap - wNext, fy, wNext, Color.FromArgb(249, 115, 22), Color.FromArgb(234, 88, 12), Color.White);
            _btnBack = MakeBtn("< Back", _btnNext.Left - gap - wBack, fy, wBack, Color.FromArgb(30, 36, 48), Color.FromArgb(46, 54, 70), Color.FromArgb(220, 228, 240));

            _btnBack.Click += delegate { if (_step == 1) ShowStep(0); };
            _btnNext.Click += OnNextClick;
            _btnCancel.Click += delegate { this.Close(); };

            footer.Controls.Add(_btnBack);
            footer.Controls.Add(_btnNext);
            footer.Controls.Add(_btnCancel);
            this.Controls.Add(footer);
        }

        private void BuildPages()
        {
            string osCaption = GetFriendlyOsName();
            int padX = SetupUi.S(26);
            int pageW = Math.Max(SetupUi.S(360), this.Width - padX * 2);

            _page0 = MakePage();
            Label lblWelcome = new Label();
            lblWelcome.UseMnemonic = false;
            lblWelcome.Text =
                "Welcome to the MS Server Monitor Setup Wizard (v2.9.3).\n\n" +
                "This wizard installs MS Server Monitor to automatically monitor:\n" +
                "  • Windows License, RDS Licensing, Local SSL Certs & win-acme renewals\n" +
                "  • TSplus / TSPrint / RDP Listeners & Active Sessions\n" +
                "  • FRP Tunnels (frpc.toml), No-IP DDNS & Custom TCP/HTTP/DNS checks\n" +
                "  • Router & Connected LAN Devices (IP/MAC/Open Ports/Block) + Data Usage\n" +
                "  • Fixed Disks, SMART Health, SQL Server, Backup & Auto-Start Services\n\n" +
                string.Format("Target Machine: {0} ({1})\n", Environment.MachineName, osCaption) +
                (_alreadyInstalled ? "Status: Existing installation detected (upgrades & preserves config)." : "Status: Ready for fresh installation.");
            lblWelcome.SetBounds(padX, SetupUi.S(20), pageW, SetupUi.S(285));
            lblWelcome.ForeColor = Color.FromArgb(226, 232, 240);
            _page0.Controls.Add(lblWelcome);

            _page1 = MakePage();
            Label lblDir = new Label();
            lblDir.UseMnemonic = false;
            lblDir.Text = "Destination Folder:";
            lblDir.ForeColor = Color.FromArgb(148, 163, 184);
            lblDir.SetBounds(padX, SetupUi.S(20), SetupUi.S(220), SetupUi.S(22));
            _page1.Controls.Add(lblDir);

            int btnBw = SetupUi.S(96);
            _txtDir = new TextBox();
            _txtDir.Text = _defaultDir;
            _txtDir.SetBounds(padX, SetupUi.S(46), Math.Max(SetupUi.S(200), pageW - btnBw - SetupUi.S(10)), SetupUi.S(26));
            _txtDir.BackColor = Color.FromArgb(27, 32, 43);
            _txtDir.ForeColor = Color.FromArgb(241, 245, 249);
            _page1.Controls.Add(_txtDir);

            WizardPillButton btnBrowse = MakeBtn("Browse...", _txtDir.Right + SetupUi.S(10), SetupUi.S(43), btnBw, Color.FromArgb(30, 36, 48), Color.FromArgb(46, 54, 70), Color.White);
            btnBrowse.Height = SetupUi.S(30);
            btnBrowse.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.SelectedPath = _txtDir.Text;
                    if (fbd.ShowDialog(this) == DialogResult.OK)
                        _txtDir.Text = Path.Combine(fbd.SelectedPath, "MS Server Monitor");
                }
            };
            _page1.Controls.Add(btnBrowse);

            int y = SetupUi.S(94);
            _chkDesktop = MakeCheck(_page1, "Create Desktop shortcut (MS Server Monitor)", true, ref y);
            _chkStartMenu = MakeCheck(_page1, "Create Start Menu shortcuts & Apps and Features uninstaller", true, ref y);
            _chkAutostart = MakeCheck(_page1, "Start automatically in System Tray at Windows logon", true, ref y);

            Label lblData = new Label();
            lblData.UseMnemonic = false;
            lblData.Text = "Per-server settings & usage history are stored in ProgramData\\MS Server Monitor.";
            lblData.ForeColor = Color.FromArgb(148, 163, 184);
            lblData.SetBounds(padX, y + SetupUi.S(12), pageW, SetupUi.S(24));
            _page1.Controls.Add(lblData);

            _page2 = MakePage();
            _lblInstallAction = new Label();
            _lblInstallAction.UseMnemonic = false;
            _lblInstallAction.Text = "Preparing installation...";
            _lblInstallAction.SetBounds(padX, SetupUi.S(22), pageW, SetupUi.S(24));
            _lblInstallAction.ForeColor = Color.FromArgb(226, 232, 240);

            _progress = new ProgressBar();
            _progress.SetBounds(padX, SetupUi.S(54), pageW, SetupUi.S(22));
            _progress.Minimum = 0;
            _progress.Maximum = 100;

            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.SetBounds(padX, SetupUi.S(90), pageW, SetupUi.S(195));
            _txtLog.BackColor = Color.FromArgb(15, 20, 28);
            _txtLog.ForeColor = Color.FromArgb(148, 163, 184);
            _txtLog.Font = new Font("Consolas", 8.8f);

            _page2.Controls.Add(_lblInstallAction);
            _page2.Controls.Add(_progress);
            _page2.Controls.Add(_txtLog);

            _page3 = MakePage();
            _lblFinishText = new Label();
            _lblFinishText.UseMnemonic = false;
            _lblFinishText.Text = "MS Server Monitor has been installed on this server.\n\nClick Finish to close this wizard.";
            _lblFinishText.SetBounds(padX, SetupUi.S(26), pageW, SetupUi.S(120));
            _lblFinishText.ForeColor = Color.FromArgb(226, 232, 240);

            _chkLaunchNow = new CheckBox();
            _chkLaunchNow.UseMnemonic = false;
            _chkLaunchNow.Text = "Launch MS Server Monitor now";
            _chkLaunchNow.Checked = true;
            _chkLaunchNow.SetBounds(padX, SetupUi.S(165), pageW, SetupUi.S(24));
            _chkLaunchNow.ForeColor = Color.FromArgb(241, 245, 249);

            _page3.Controls.Add(_lblFinishText);
            _page3.Controls.Add(_chkLaunchNow);

            _contentArea.Controls.Add(_page0);
            _contentArea.Controls.Add(_page1);
            _contentArea.Controls.Add(_page2);
            _contentArea.Controls.Add(_page3);
        }

        private string GetFriendlyOsName()
        {
            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (rk != null)
                    {
                        string prod = Convert.ToString(rk.GetValue("ProductName", ""));
                        string build = Convert.ToString(rk.GetValue("CurrentBuild", ""));
                        if (!string.IsNullOrEmpty(prod)) return string.Format("{0} (Build {1})", prod, build);
                    }
                }
            }
            catch { }
            return Environment.OSVersion.VersionString;
        }

        private Panel MakePage()
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.BackColor = Color.FromArgb(10, 12, 16);
            p.Visible = false;
            return p;
        }

        public static GraphicsPath RoundedPath(Rectangle r, int radius)
        {
            GraphicsPath gp = new GraphicsPath();
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }

        private void ShowStep(int step)
        {
            _step = step;
            _page0.Visible = (step == 0);
            _page1.Visible = (step == 1);
            _page2.Visible = (step == 2);
            _page3.Visible = (step == 3);

            if (step == 0)
            {
                _lblStepTitle.Text = "MS SERVER MONITOR SETUP";
                _lblStepSub.Text = "Step 1 of 4 — Welcome";
                _btnBack.Enabled = false;
                _btnNext.Enabled = true;
                _btnNext.Text = "Next >";
                _btnCancel.Enabled = true;
            }
            else if (step == 1)
            {
                _lblStepTitle.Text = "INSTALLATION OPTIONS";
                _lblStepSub.Text = "Step 2 of 4 — Choose install folder & shortcuts";
                _btnBack.Enabled = true;
                _btnNext.Enabled = true;
                _btnNext.Text = _alreadyInstalled ? "Upgrade >" : "Install >";
                _btnCancel.Enabled = true;
            }
            else if (step == 2)
            {
                _lblStepTitle.Text = "INSTALLING MS SERVER MONITOR";
                _lblStepSub.Text = "Step 3 of 4 — Extracting files & registering service";
                _btnBack.Enabled = false;
                _btnNext.Enabled = false;
                _btnCancel.Enabled = false;
            }
            else if (step == 3)
            {
                _lblStepTitle.Text = "INSTALLATION COMPLETE";
                _lblStepSub.Text = "Step 4 of 4 — Ready to monitor";
                _btnBack.Enabled = false;
                _btnNext.Enabled = true;
                _btnNext.Text = "Finish";
                _btnCancel.Enabled = false;
            }
        }

        private void OnNextClick(object sender, EventArgs e)
        {
            if (_step == 0)
            {
                ShowStep(1);
            }
            else if (_step == 1)
            {
                string dir = _txtDir.Text.Trim();
                if (string.IsNullOrEmpty(dir))
                {
                    MessageBox.Show("Select a valid destination folder.", "Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                RunInstall(dir, _chkDesktop.Checked, _chkStartMenu.Checked, _chkAutostart.Checked);
            }
            else if (_step == 3)
            {
                if (_chkLaunchNow.Checked)
                {
                    string exe = Path.Combine(_txtDir.Text.Trim(), "MSServerMonitor.exe");
                    if (File.Exists(exe))
                    {
                        try
                        {
                            ProcessStartInfo psi = new ProcessStartInfo(exe);
                            psi.WorkingDirectory = Path.GetDirectoryName(exe);
                            psi.UseShellExecute = true;
                            Process.Start(psi);
                        }
                        catch { }
                    }
                }
                this.Close();
            }
        }

        private void RunInstall(string dir, bool desk, bool startMenu, bool autostart)
        {
            ShowStep(2);
            _txtLog.Clear();

            Thread t = new Thread(delegate()
            {
                try
                {
                    InstallerEngine.Install(dir, desk, startMenu, autostart, false, delegate(int pct, string msg)
                    {
                        this.BeginInvoke((MethodInvoker)delegate
                        {
                            _progress.Value = Math.Max(0, Math.Min(100, pct));
                            _lblInstallAction.Text = msg;
                            _txtLog.AppendText(string.Format("[{0,3}%] {1}\r\n", pct, msg));
                        });
                    });

                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        _progress.Value = 100;
                        _lblFinishText.Text = string.Format(
                            "MS Server Monitor has been installed to:\n{0}\n\n" +
                            "You can uninstall anytime from Windows Apps & Features or the Start Menu.\n" +
                            "Click Finish to exit the wizard.", dir);
                        ShowStep(3);
                    });
                }
                catch (Exception ex)
                {
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        _lblInstallAction.Text = "Error: " + ex.Message;
                        _txtLog.AppendText("[ERR ] " + ex.Message + "\r\n");
                        _btnCancel.Enabled = true;
                        MessageBox.Show("Installation failed:\n" + ex.Message, "Setup Error",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private CheckBox MakeCheck(Panel parent, string text, bool isChecked, ref int y)
        {
            CheckBox cb = new CheckBox();
            cb.UseMnemonic = false;
            cb.Text = text;
            cb.Checked = isChecked;
            cb.SetBounds(SetupUi.S(26), y, Math.Max(SetupUi.S(280), this.Width - SetupUi.S(52)), SetupUi.S(24));
            cb.ForeColor = this.ForeColor;
            parent.Controls.Add(cb);
            y += SetupUi.S(30);
            return cb;
        }

        private WizardPillButton MakeBtn(string text, int x, int y, int w, Color bg, Color hover, Color fg)
        {
            WizardPillButton b = new WizardPillButton();
            b.Text = text;
            b.SetBounds(x, y, w, SetupUi.S(34));
            b.CornerRadius = 15;
            b.FillColor = bg;
            b.HoverColor = hover;
            b.BorderColor = Color.FromArgb(50, 58, 74);
            b.ForeColor = fg;
            return b;
        }
    }

    internal static class InstallerEngine
    {
        public delegate void ProgressCallback(int percent, string message);

        public static void Install(string installDir, bool desktopShortcut, bool startMenuShortcut,
            bool autoStart, bool launchAfter, ProgressCallback cb)
        {
            Report(cb, 10, "Checking for running MSServerMonitor instances...");
            int exitMsg = SetupWizardForm.RegisterWindowMessage("WM_MS_SERVER_MONITOR_EXIT");
            SetupWizardForm.PostMessage((IntPtr)0xffff, exitMsg, IntPtr.Zero, IntPtr.Zero);
            foreach (Process p in Process.GetProcessesByName("MSServerMonitor"))
            {
                try
                {
                    if (!p.WaitForExit(1500)) { p.Kill(); p.WaitForExit(2000); }
                }
                catch { }
            }
            Thread.Sleep(250);

            Report(cb, 25, "Creating installation directory: " + installDir);
            if (!Directory.Exists(installDir))
                Directory.CreateDirectory(installDir);

            Report(cb, 45, "Extracting MSServerMonitor.exe and MSServerMonitor.ico...");
            string exePath = Path.Combine(installDir, "MSServerMonitor.exe");
            string icoPath = Path.Combine(installDir, "MSServerMonitor.ico");
            ExtractResource("MSServerMonitor.exe", exePath);
            ExtractResource("MSServerMonitor.ico", icoPath);

            long exeSizeKb = new FileInfo(exePath).Length / 1024;

            Report(cb, 65, "Creating shortcuts...");
            if (desktopShortcut)
            {
                string deskLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "MS Server Monitor.lnk");
                CreateShortcut(deskLnk, exePath, "", icoPath, installDir, "MS Server Monitor Dashboard");
            }

            if (startMenuShortcut)
            {
                string startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), @"Programs\MS Server Monitor");
                if (!Directory.Exists(startDir)) Directory.CreateDirectory(startDir);
                CreateShortcut(Path.Combine(startDir, "MS Server Monitor.lnk"), exePath, "", icoPath, installDir, "MS Server Monitor Dashboard");
                CreateShortcut(Path.Combine(startDir, "Uninstall MS Server Monitor.lnk"), exePath, "--uninstall", icoPath, installDir, "Uninstall MS Server Monitor");
            }

            Report(cb, 82, "Registering startup & Apps & Features entry...");
            using (RegistryKey runKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true))
            {
                if (runKey != null)
                {
                    if (autoStart) runKey.SetValue("MSServerMonitor", string.Format("\"{0}\" --minimized", exePath));
                    else runKey.DeleteValue("MSServerMonitor", false);
                }
            }

            using (RegistryKey uninst = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MSServerMonitor"))
            {
                uninst.SetValue("DisplayName", "MS Server Monitor");
                uninst.SetValue("DisplayVersion", "2.9.3");
                uninst.SetValue("Publisher", "MS");
                uninst.SetValue("DisplayIcon", icoPath);
                uninst.SetValue("InstallLocation", installDir);
                uninst.SetValue("UninstallString", string.Format("\"{0}\" --uninstall", exePath));
                uninst.SetValue("QuietUninstallString", string.Format("\"{0}\" --uninstall --silent", exePath));
                uninst.SetValue("NoModify", 1, RegistryValueKind.DWord);
                uninst.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                uninst.SetValue("EstimatedSize", (int)Math.Max(100, exeSizeKb), RegistryValueKind.DWord);
            }

            string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MS Server Monitor");
            if (!Directory.Exists(dataDir)) Directory.CreateDirectory(dataDir);

            Report(cb, 100, "Done!");
            if (launchAfter)
            {
                ProcessStartInfo psi = new ProcessStartInfo(exePath);
                psi.WorkingDirectory = installDir;
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
        }

        private static void Report(ProgressCallback cb, int pct, string msg)
        {
            if (cb != null) cb(pct, msg);
        }

        private static void ExtractResource(string resName, string outPath)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resName))
            {
                if (s == null) throw new Exception("Embedded resource missing: " + resName);
                using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
                {
                    s.CopyTo(fs);
                }
            }
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string args, string iconPath, string workDir, string desc)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type scType = shortcut.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { args });
            scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconPath + ",0" });
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workDir });
            scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { desc });
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
    }
}
