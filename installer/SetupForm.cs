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
        [STAThread]
        private static int Main(string[] args)
        {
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

    public class SetupWizardForm : Form
    {
        private int _step = 0; // 0=Welcome, 1=Options, 2=Installing, 3=Finish
        private string _defaultDir;
        private bool _alreadyInstalled;

        private Panel _headerPanel;
        private Label _lblStepTitle;
        private Label _lblStepSub;
        private Image _logoImg;

        private Panel _page0;
        private Panel _page1;
        private Panel _page2;
        private Panel _page3;

        // Page 1 controls
        private TextBox _txtDir;
        private CheckBox _chkDesktop;
        private CheckBox _chkStartMenu;
        private CheckBox _chkAutostart;

        // Page 2 controls
        private ProgressBar _progress;
        private Label _lblInstallAction;
        private TextBox _txtLog;

        // Page 3 controls
        private Label _lblFinishText;
        private CheckBox _chkLaunchNow;

        // Footer buttons
        private Button _btnBack;
        private Button _btnNext;
        private Button _btnCancel;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);
        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern int RegisterWindowMessage(string message);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (GraphicsPath gp = RoundedPath(new Rectangle(0, 0, this.Width, this.Height), 18))
            {
                this.Region = new Region(gp);
            }
        }

        public SetupWizardForm(string defaultDir)
        {
            _defaultDir = defaultDir;
            _alreadyInstalled = File.Exists(Path.Combine(defaultDir, "MSServerMonitor.exe"));

            this.Text = "MS Server Monitor v2.5.1 - Setup";
            this.FormBorderStyle = FormBorderStyle.None;
            this.Size = new Size(576, 456);
            this.MaximizeBox = false;
            this.MinimizeBox = true;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(10, 12, 16);
            this.ForeColor = Color.FromArgb(244, 247, 252);
            this.Font = new Font("Segoe UI", 9.5f);
            this.DoubleBuffered = true;
            this.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = RoundedPath(new Rectangle(0, 0, this.Width - 1, this.Height - 1), 18))
                using (Pen p = new Pen(Color.FromArgb(38, 45, 58), 1f))
                    e.Graphics.DrawPath(p, gp);
            };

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

            BuildHeader();
            BuildFooter();
            BuildPages();
            ShowStep(0);
        }

        private void BuildHeader()
        {
            _headerPanel = new Panel();
            _headerPanel.Dock = DockStyle.Top;
            _headerPanel.Height = 76;
            _headerPanel.BackColor = Color.FromArgb(14, 17, 23);
            _headerPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                if (_logoImg != null)
                {
                    e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    e.Graphics.DrawImage(_logoImg, new Rectangle(20, 16, 42, 42));
                }
                using (Pen p = new Pen(Color.FromArgb(38, 45, 58), 1f))
                    e.Graphics.DrawLine(p, 0, _headerPanel.Height - 1, _headerPanel.Width, _headerPanel.Height - 1);
            };
            _headerPanel.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(this.Handle, 0xA1, 0x2, 0); }
            };

            _lblStepTitle = new Label();
            _lblStepTitle.Font = new Font("Segoe UI Bold", 13.5f);
            _lblStepTitle.ForeColor = Color.FromArgb(249, 115, 22);
            _lblStepTitle.AutoSize = true;
            _lblStepTitle.Location = new Point(74, 14);

            _lblStepSub = new Label();
            _lblStepSub.Font = new Font("Segoe UI", 9f);
            _lblStepSub.ForeColor = Color.FromArgb(142, 153, 172);
            _lblStepSub.AutoSize = true;
            _lblStepSub.Location = new Point(76, 43);

            Button btnCloseX = MakeBtn("✕", this.Width - 42, 14, 28, Color.FromArgb(27, 32, 43));
            btnCloseX.Height = 28;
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
            footer.Height = 60;
            footer.BackColor = Color.FromArgb(14, 17, 23);
            footer.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Color.FromArgb(38, 45, 58), 1f))
                    e.Graphics.DrawLine(p, 0, 0, footer.Width, 0);
            };

            _btnBack = MakeBtn("< Back", 240, 14, 92, Color.FromArgb(38, 45, 58));
            _btnNext = MakeBtn("Next >", 340, 14, 108, Color.FromArgb(249, 115, 22));
            _btnCancel = MakeBtn("Cancel", 456, 14, 92, Color.FromArgb(38, 45, 58));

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
            // Page 0: Welcome
            _page0 = MakePage();
            Label lblWelcome = new Label();
            lblWelcome.Text =
                "Welcome to the MS Server Monitor Setup Wizard (v2.5.1).\n\n" +
                "This wizard will install MS Server Monitor on this server so it automatically monitors:\n" +
                "  • Windows License, RDS Licensing, Local SSL Certs & win-acme renewals\n" +
                "  • TSplus / TSPrint / RDP Listeners & Active Sessions\n" +
                "  • FRP Tunnels (frpc.toml), No-IP DDNS & Custom TCP/HTTP/DNS endpoints\n" +
                "  • Fixed Disks, SMART Predictive Failure, SQL Server & Auto-Start Services\n" +
                "  • Windows Server Backup, Defender, AD/DNS/IIS & Network Link Speeds\n\n" +
                string.Format("Target Machine: {0} ({1})\n", Environment.MachineName, Environment.OSVersion.VersionString) +
                (_alreadyInstalled ? "Status: Existing installation detected (will upgrade & preserve config)." : "Status: Ready for fresh installation.");
            lblWelcome.SetBounds(24, 18, 500, 230);
            lblWelcome.ForeColor = Color.FromArgb(226, 232, 240);
            _page0.Controls.Add(lblWelcome);

            // Page 1: Destination & Options
            _page1 = MakePage();
            Label lblDir = new Label();
            lblDir.Text = "Destination Folder:";
            lblDir.ForeColor = Color.FromArgb(148, 163, 184);
            lblDir.SetBounds(24, 16, 200, 22);
            _page1.Controls.Add(lblDir);

            _txtDir = new TextBox();
            _txtDir.Text = _defaultDir;
            _txtDir.SetBounds(24, 40, 408, 26);
            _txtDir.BackColor = Color.FromArgb(30, 41, 59);
            _txtDir.ForeColor = Color.FromArgb(241, 245, 249);
            _page1.Controls.Add(_txtDir);

            Button btnBrowse = MakeBtn("Browse...", 440, 39, 86, Color.FromArgb(51, 65, 85));
            btnBrowse.Height = 27;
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

            int y = 86;
            _chkDesktop = MakeCheck(_page1, "Create Desktop shortcut (MS Server Monitor)", true, ref y);
            _chkStartMenu = MakeCheck(_page1, "Create Start Menu shortcuts & Apps and Features uninstaller", true, ref y);
            _chkAutostart = MakeCheck(_page1, "Start automatically in System Tray at Windows logon", true, ref y);

            Label lblData = new Label();
            lblData.Text = "Per-server settings are stored safely in ProgramData\\MS Server Monitor\\config.json.";
            lblData.ForeColor = Color.FromArgb(148, 163, 184);
            lblData.SetBounds(24, y + 10, 500, 24);
            _page1.Controls.Add(lblData);

            // Page 2: Installing
            _page2 = MakePage();
            _lblInstallAction = new Label();
            _lblInstallAction.Text = "Preparing installation...";
            _lblInstallAction.SetBounds(24, 18, 500, 24);
            _lblInstallAction.ForeColor = Color.FromArgb(226, 232, 240);

            _progress = new ProgressBar();
            _progress.SetBounds(24, 48, 502, 22);
            _progress.Minimum = 0;
            _progress.Maximum = 100;

            _txtLog = new TextBox();
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.SetBounds(24, 84, 502, 168);
            _txtLog.BackColor = Color.FromArgb(15, 23, 42);
            _txtLog.ForeColor = Color.FromArgb(148, 163, 184);
            _txtLog.Font = new Font("Consolas", 8.5f);

            _page2.Controls.Add(_lblInstallAction);
            _page2.Controls.Add(_progress);
            _page2.Controls.Add(_txtLog);

            // Page 3: Finish
            _page3 = MakePage();
            _lblFinishText = new Label();
            _lblFinishText.Text = "MS Server Monitor has been installed on this server.\n\nClick Finish to close this wizard.";
            _lblFinishText.SetBounds(24, 24, 500, 120);
            _lblFinishText.ForeColor = Color.FromArgb(226, 232, 240);

            _chkLaunchNow = new CheckBox();
            _chkLaunchNow.Text = "Launch MS Server Monitor now";
            _chkLaunchNow.Checked = true;
            _chkLaunchNow.SetBounds(24, 160, 320, 24);
            _chkLaunchNow.ForeColor = Color.FromArgb(241, 245, 249);

            _page3.Controls.Add(_lblFinishText);
            _page3.Controls.Add(_chkLaunchNow);

            this.Controls.Add(_page0);
            this.Controls.Add(_page1);
            this.Controls.Add(_page2);
            this.Controls.Add(_page3);
        }

        private Panel MakePage()
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Fill;
            p.BackColor = Color.FromArgb(10, 12, 16);
            p.Visible = false;
            return p;
        }

        private static GraphicsPath RoundedPath(Rectangle r, int radius)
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
                _lblStepSub.Text = "Step 2 of 4 — Choose install folder and shortcuts";
                _btnBack.Enabled = true;
                _btnNext.Enabled = true;
                _btnNext.Text = _alreadyInstalled ? "Upgrade >" : "Install >";
                _btnCancel.Enabled = true;
            }
            else if (step == 2)
            {
                _lblStepTitle.Text = "INSTALLING MS SERVER MONITOR";
                _lblStepSub.Text = "Step 3 of 4 — Extracting files and registering service";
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
            cb.Text = text;
            cb.Checked = isChecked;
            cb.SetBounds(24, y, 495, 24);
            cb.ForeColor = this.ForeColor;
            parent.Controls.Add(cb);
            y += 30;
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
            b.Font = new Font("Segoe UI Semibold", 9.2f);
            b.Cursor = Cursors.Hand;
            b.HandleCreated += delegate
            {
                using (GraphicsPath gp = RoundedPath(new Rectangle(0, 0, b.Width, b.Height), 14))
                    b.Region = new Region(gp);
            };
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
                uninst.SetValue("DisplayVersion", "2.5.1");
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
