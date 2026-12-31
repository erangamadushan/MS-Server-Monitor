using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SVGServerMonitorSetup
{
    internal static class SetupProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool silent = false;
            bool uninstall = false;
            string customDir = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = (args[i] ?? "").Trim();
                    string low = a.ToLowerInvariant();
                    if (low == "/s" || low == "--silent" || low == "-s") silent = true;
                    else if (low == "/u" || low == "--uninstall") uninstall = true;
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
                        MessageBox.Show("Administrator privileges are required to install SVG Server Monitor.",
                            "SVG Server Monitor Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return 0;
            }

            string defaultDir = !string.IsNullOrEmpty(customDir)
                ? customDir
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "SVG Server Monitor");

            if (uninstall)
            {
                string installedExe = Path.Combine(defaultDir, "SVGServerMonitor.exe");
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
                    InstallerEngine.Install(defaultDir, true, true, true, false, null);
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
            Application.Run(new SetupForm(defaultDir));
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

    public class SetupForm : Form
    {
        private TextBox _txtDir;
        private CheckBox _chkDesktop;
        private CheckBox _chkStartMenu;
        private CheckBox _chkAutostart;
        private CheckBox _chkLaunch;
        private ProgressBar _progress;
        private Label _lblStatus;
        private Button _btnInstall;
        private Button _btnCancel;

        public SetupForm(string defaultDir)
        {
            this.Text = "SVG Server Monitor v2.0 - Setup";
            this.Size = new Size(540, 420);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = true;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(11, 17, 32);
            this.ForeColor = Color.FromArgb(226, 232, 240);
            this.Font = new Font("Segoe UI", 9.5f);

            try
            {
                using (Stream icoStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SVGServerMonitor.ico"))
                {
                    if (icoStream != null) this.Icon = new Icon(icoStream);
                }
            }
            catch { }

            Panel banner = new Panel();
            banner.Dock = DockStyle.Top;
            banner.Height = 76;
            banner.BackColor = Color.FromArgb(15, 23, 42);

            Label lblHead = new Label();
            lblHead.Text = "SVG SERVER MONITOR";
            lblHead.Font = new Font("Segoe UI Bold", 15f);
            lblHead.ForeColor = Color.FromArgb(56, 189, 248);
            lblHead.AutoSize = true;
            lblHead.Location = new Point(20, 12);

            Label lblSub = new Label();
            lblSub.Text = string.Format("Universal Windows Server Health, License, SSL & Tunnel Monitor  |  Host: {0}", Environment.MachineName);
            lblSub.Font = new Font("Segoe UI", 8.8f);
            lblSub.ForeColor = Color.FromArgb(148, 163, 184);
            lblSub.AutoSize = true;
            lblSub.Location = new Point(22, 44);

            banner.Controls.Add(lblHead);
            banner.Controls.Add(lblSub);
            this.Controls.Add(banner);

            int y = 96;
            Label lblDir = new Label();
            lblDir.Text = "Install Location:";
            lblDir.ForeColor = Color.FromArgb(148, 163, 184);
            lblDir.SetBounds(22, y, 120, 22);
            this.Controls.Add(lblDir);
            y += 24;

            _txtDir = new TextBox();
            _txtDir.Text = defaultDir;
            _txtDir.SetBounds(22, y, 405, 26);
            _txtDir.BackColor = Color.FromArgb(30, 41, 59);
            _txtDir.ForeColor = Color.FromArgb(241, 245, 249);
            this.Controls.Add(_txtDir);

            Button btnBrowse = new Button();
            btnBrowse.Text = "Browse...";
            btnBrowse.SetBounds(434, y - 1, 80, 27);
            btnBrowse.FlatStyle = FlatStyle.Flat;
            btnBrowse.FlatAppearance.BorderSize = 0;
            btnBrowse.BackColor = Color.FromArgb(51, 65, 85);
            btnBrowse.ForeColor = Color.White;
            btnBrowse.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.SelectedPath = _txtDir.Text;
                    if (fbd.ShowDialog(this) == DialogResult.OK)
                    {
                        _txtDir.Text = Path.Combine(fbd.SelectedPath, "SVG Server Monitor");
                    }
                }
            };
            this.Controls.Add(btnBrowse);
            y += 40;

            _chkDesktop = MakeCheck("Create Desktop shortcut (SVG Server Monitor)", true, ref y);
            _chkStartMenu = MakeCheck("Create Start Menu shortcut", true, ref y);
            _chkAutostart = MakeCheck("Start automatically in System Tray on Windows logon", true, ref y);
            _chkLaunch = MakeCheck("Launch SVG Server Monitor when setup finishes", true, ref y);

            y += 8;
            _progress = new ProgressBar();
            _progress.SetBounds(22, y, 492, 18);
            _progress.Minimum = 0;
            _progress.Maximum = 100;
            this.Controls.Add(_progress);
            y += 24;

            _lblStatus = new Label();
            _lblStatus.Text = "Ready to install. Config will be stored in ProgramData\\SVG Server Monitor.";
            _lblStatus.ForeColor = Color.FromArgb(148, 163, 184);
            _lblStatus.SetBounds(22, y, 492, 22);
            this.Controls.Add(_lblStatus);
            y += 32;

            bool alreadyInstalled = File.Exists(Path.Combine(defaultDir, "SVGServerMonitor.exe"));
            _btnInstall = new Button();
            _btnInstall.Text = alreadyInstalled ? "Upgrade / Reinstall" : "Install";
            _btnInstall.SetBounds(302, y, 130, 34);
            _btnInstall.FlatStyle = FlatStyle.Flat;
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.BackColor = Color.FromArgb(14, 165, 233);
            _btnInstall.ForeColor = Color.White;
            _btnInstall.Font = new Font("Segoe UI Semibold", 9.5f);
            _btnInstall.Cursor = Cursors.Hand;
            _btnInstall.Click += OnInstallClick;

            _btnCancel = new Button();
            _btnCancel.Text = "Close";
            _btnCancel.SetBounds(438, y, 76, 34);
            _btnCancel.FlatStyle = FlatStyle.Flat;
            _btnCancel.FlatAppearance.BorderSize = 0;
            _btnCancel.BackColor = Color.FromArgb(51, 65, 85);
            _btnCancel.ForeColor = Color.White;
            _btnCancel.Click += delegate { this.Close(); };

            this.Controls.Add(_btnInstall);
            this.Controls.Add(_btnCancel);
        }

        private CheckBox MakeCheck(string text, bool isChecked, ref int y)
        {
            CheckBox cb = new CheckBox();
            cb.Text = text;
            cb.Checked = isChecked;
            cb.SetBounds(22, y, 490, 24);
            cb.ForeColor = this.ForeColor;
            this.Controls.Add(cb);
            y += 28;
            return cb;
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            string targetDir = _txtDir.Text.Trim();
            if (string.IsNullOrEmpty(targetDir))
            {
                MessageBox.Show("Select a valid install folder.", "Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _btnInstall.Enabled = false;
            _btnCancel.Enabled = false;
            bool desk = _chkDesktop.Checked;
            bool start = _chkStartMenu.Checked;
            bool auto = _chkAutostart.Checked;
            bool launch = _chkLaunch.Checked;

            Thread t = new Thread(delegate()
            {
                try
                {
                    InstallerEngine.Install(targetDir, desk, start, auto, launch, delegate(int pct, string msg)
                    {
                        this.BeginInvoke((MethodInvoker)delegate
                        {
                            _progress.Value = Math.Max(0, Math.Min(100, pct));
                            _lblStatus.Text = msg;
                        });
                    });

                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        _progress.Value = 100;
                        _lblStatus.Text = "Installation completed successfully!";
                        _btnCancel.Enabled = true;
                        MessageBox.Show("SVG Server Monitor has been installed successfully!",
                            "Setup Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        this.Close();
                    });
                }
                catch (Exception ex)
                {
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        _btnInstall.Enabled = true;
                        _btnCancel.Enabled = true;
                        _lblStatus.Text = "Failed: " + ex.Message;
                        MessageBox.Show("Installation failed:\n" + ex.Message, "Setup Error",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
                }
            });
            t.IsBackground = true;
            t.Start();
        }
    }

    internal static class InstallerEngine
    {
        public delegate void ProgressCallback(int percent, string message);

        public static void Install(string installDir, bool desktopShortcut, bool startMenuShortcut,
            bool autoStart, bool launchAfter, ProgressCallback cb)
        {
            Report(cb, 10, "Stopping any running SVGServerMonitor instances...");
            foreach (Process p in Process.GetProcessesByName("SVGServerMonitor"))
            {
                try { p.Kill(); p.WaitForExit(3000); } catch { }
            }
            Thread.Sleep(300);

            Report(cb, 25, "Creating installation directory...");
            if (!Directory.Exists(installDir))
                Directory.CreateDirectory(installDir);

            Report(cb, 45, "Extracting SVGServerMonitor.exe and icon...");
            string exePath = Path.Combine(installDir, "SVGServerMonitor.exe");
            string icoPath = Path.Combine(installDir, "SVGServerMonitor.ico");
            ExtractResource("SVGServerMonitor.exe", exePath);
            ExtractResource("SVGServerMonitor.ico", icoPath);

            long exeSizeKb = new FileInfo(exePath).Length / 1024;

            Report(cb, 65, "Creating shortcuts...");
            if (desktopShortcut)
            {
                string deskLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "SVG Server Monitor.lnk");
                CreateShortcut(deskLnk, exePath, "", icoPath, installDir, "SVG Server Monitor Dashboard");
            }

            if (startMenuShortcut)
            {
                string startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), @"Programs\SVG Server Monitor");
                if (!Directory.Exists(startDir)) Directory.CreateDirectory(startDir);
                CreateShortcut(Path.Combine(startDir, "SVG Server Monitor.lnk"), exePath, "", icoPath, installDir, "SVG Server Monitor Dashboard");
                CreateShortcut(Path.Combine(startDir, "Uninstall SVG Server Monitor.lnk"), exePath, "--uninstall", icoPath, installDir, "Uninstall SVG Server Monitor");
            }

            Report(cb, 80, "Configuring startup and Apps & Features registration...");
            using (RegistryKey runKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true))
            {
                if (runKey != null)
                {
                    if (autoStart) runKey.SetValue("SVGServerMonitor", string.Format("\"{0}\" --minimized", exePath));
                    else runKey.DeleteValue("SVGServerMonitor", false);
                }
            }

            using (RegistryKey uninst = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SVGServerMonitor"))
            {
                uninst.SetValue("DisplayName", "SVG Server Monitor");
                uninst.SetValue("DisplayVersion", "2.0.0");
                uninst.SetValue("Publisher", "Softvision IT Group (Pvt) Ltd");
                uninst.SetValue("DisplayIcon", icoPath);
                uninst.SetValue("InstallLocation", installDir);
                uninst.SetValue("UninstallString", string.Format("\"{0}\" --uninstall", exePath));
                uninst.SetValue("QuietUninstallString", string.Format("\"{0}\" --uninstall --silent", exePath));
                uninst.SetValue("NoModify", 1, RegistryValueKind.DWord);
                uninst.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                uninst.SetValue("EstimatedSize", (int)Math.Max(100, exeSizeKb), RegistryValueKind.DWord);
            }

            // Ensure ProgramData folder exists
            string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SVG Server Monitor");
            if (!Directory.Exists(dataDir)) Directory.CreateDirectory(dataDir);

            if (launchAfter)
            {
                Report(cb, 95, "Launching SVG Server Monitor...");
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
