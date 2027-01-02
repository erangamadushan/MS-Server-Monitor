using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MSServerMonitor
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static int Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            bool testMode = false;
            bool jsonMode = false;
            bool scanLanMode = false;
            bool minimized = false;
            bool portable = false;
            bool uninstall = false;
            bool silent = false;
            bool newInstance = false;

            if (args != null)
            {
                foreach (string a in args)
                {
                    string low = (a ?? "").Trim().ToLowerInvariant();
                    if (low == "--test" || low == "-testonly" || low == "--cli") testMode = true;
                    else if (low == "--json") jsonMode = true;
                    else if (low == "--scan-lan") scanLanMode = true;
                    else if (low == "--minimized" || low == "-m") minimized = true;
                    else if (low == "--portable") portable = true;
                    else if (low == "--uninstall" || low == "/uninstall") uninstall = true;
                    else if (low == "--silent" || low == "/s") silent = true;
                    else if (low == "--new-instance") newInstance = true;
                }
            }

            if (File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "portable.flag")))
                portable = true;

            if (uninstall)
            {
                return RunUninstall(silent);
            }

            string configPath = ConfigManager.GetConfigPath(portable);
            DiagnosticLog.Initialize(Path.GetDirectoryName(configPath));
            MonitorConfig cfg = ConfigManager.Load(configPath);
            DataUsageTracker.Initialize(Path.GetDirectoryName(configPath));

            if (scanLanMode)
            {
                if (!Console.IsOutputRedirected) AttachConsole(-1);
                RouterManager.EnsureDefaultRouters(cfg, configPath);
                RouterProfile rp = cfg.Routers.Count > 0 ? cfg.Routers[0] : new RouterProfile { Name = "Local LAN", GatewayIp = "" };
                System.Collections.Generic.List<LanDevice> devs;
                try { devs = RouterManager.ScanRouterNetwork(rp, cfg); }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 2; }
                Console.WriteLine(string.Format("LAN SCAN: {0} ({1}) -> {2} device(s)", rp.Name, rp.GatewayIp, devs.Count));
                foreach (LanDevice d in devs)
                {
                    Console.WriteLine(string.Format("  [{0,-7}] {1,-15} | {2,-17} | {3,-22} | {4,-16} | Ports: {5}",
                        d.Status, d.IpAddress, d.MacAddress, d.Hostname, d.ConnectionType,
                        string.IsNullOrEmpty(d.OpenPortsSummary) ? "-" : d.OpenPortsSummary));
                }
                return 0;
            }

            if (testMode || jsonMode)
            {
                if (!Console.IsOutputRedirected) AttachConsole(-1);
                MonitorSnapshot snap = AutoDiscovery.CollectSnapshot(cfg, configPath);
                if (jsonMode)
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    js.MaxJsonLength = int.MaxValue;
                    Console.WriteLine(JsonPrettyHelper.FormatJson(js.Serialize(snap)));
                }
                else
                {
                    PrintCliReport(snap, configPath);
                }
                if (snap.CritCount > 0) return 2;
                if (snap.WarnCount > 0) return 1;
                return 0;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, @"Global\MSServerMonitor_SingleInstance", out createdNew))
            {
                if (!createdNew && !newInstance)
                {
                    NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, DashboardForm.WM_SHOWME, IntPtr.Zero, IntPtr.Zero);
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { };
                Application.Run(new DashboardForm(cfg, configPath, minimized, portable));
            }
            return 0;
        }

        private static void PrintCliReport(MonitorSnapshot snap, string configPath)
        {
            Console.WriteLine("======================================================================");
            Console.WriteLine(string.Format("MS SERVER MONITOR | {0} | {1}", snap.Host.Hostname, snap.Timestamp.ToString("yyyy-MM-dd HH:mm:ss")));
            Console.WriteLine(string.Format("OS: {0} | {1} | Up: {2}", snap.Host.OsName, snap.Host.DomainOrWorkgroup, snap.Host.Uptime));
            Console.WriteLine(string.Format("CPU: {0} | RAM: {1} | IP: {2}", snap.Host.CpuUsage, snap.Host.RamUsage, snap.Host.LocalIps));
            Console.WriteLine(string.Format("Config: {0}", configPath));
            Console.WriteLine(string.Format("Summary: OK={0} | WARN={1} | CRIT={2} | INFO={3}", snap.OkCount, snap.WarnCount, snap.CritCount, snap.InfoCount));
            Console.WriteLine("----------------------------------------------------------------------");
            Console.WriteLine("[TRACKED SERVICES & EXPIRATIONS]");
            foreach (TrackedResult tr in snap.Tracked)
            {
                Console.WriteLine(string.Format("  [{0,-4}] {1,-15} | {2,-28} | {3,-24} | Exp: {4} ({5})",
                    tr.Status, tr.Category, tr.Name, tr.ProbeStatus, tr.ExpiryDisplay, tr.DaysLeftDisplay));
            }
            Console.WriteLine("----------------------------------------------------------------------");
            Console.WriteLine("[INFRASTRUCTURE HEALTH]");
            foreach (InfraResult ir in snap.Infra)
            {
                Console.WriteLine(string.Format("  [{0,-4}] {1,-26} | {2} -- {3}",
                    ir.Status, ir.Component, ir.Summary, ir.Details));
            }
            Console.WriteLine("======================================================================");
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

        private static bool IsRegisteredInstall()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MSServerMonitor"))
                {
                    string location = key == null ? "" : Convert.ToString(key.GetValue("InstallLocation", ""));
                    if (string.IsNullOrEmpty(location)) return false;
                    string registered = Path.GetFullPath(location).TrimEnd('\\');
                    string current = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd('\\');
                    string root = Path.GetPathRoot(current).TrimEnd('\\');
                    return !string.Equals(current, root, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(registered, current, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception ex) { DiagnosticLog.Record("Program.IsRegisteredInstall", ex); return false; }
        }

        private static int RunUninstall(bool silent)
        {
            if (!IsRegisteredInstall())
            {
                if (!silent) MessageBox.Show("Uninstall is available only for a registered installation. Remove portable files manually.", "Uninstall", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
            if (!IsAdministrator())
            {
                try
                {
                    ProcessStartInfo elev = new ProcessStartInfo(Application.ExecutablePath,
                        silent ? "--uninstall --silent" : "--uninstall");
                    elev.Verb = "runas";
                    elev.UseShellExecute = true;
                    Process.Start(elev);
                }
                catch { }
                return 0;
            }

            if (!silent)
            {
                DialogResult dr = MessageBox.Show(
                    "Uninstall MS Server Monitor from this server?\n\nYour custom config in ProgramData can be kept or removed next.",
                    "Uninstall MS Server Monitor",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (dr != DialogResult.Yes) return 0;
            }

            bool removeData = false;
            if (!silent)
            {
                DialogResult drData = MessageBox.Show(
                    "Also delete saved monitor configuration (ProgramData\\MS Server Monitor)?",
                    "Remove Configuration?",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                removeData = (drData == DialogResult.Yes);
            }

            // Gracefully close running instances so NotifyIcon cleans up, then force-kill stragglers
            int myPid = Process.GetCurrentProcess().Id;
            NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, DashboardForm.WM_EXIT_CLEAN, IntPtr.Zero, IntPtr.Zero);
            foreach (Process p in Process.GetProcessesByName("MSServerMonitor"))
            {
                if (p.Id != myPid)
                {
                    try
                    {
                        if (!p.WaitForExit(1500)) { p.Kill(); p.WaitForExit(1500); }
                    }
                    catch { }
                }
            }

            // Remove Run keys
            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (rk != null) rk.DeleteValue("MSServerMonitor", false);
                }
            }
            catch { }
            try
            {
                using (RegistryKey rk = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (rk != null) rk.DeleteValue("MSServerMonitor", false);
                }
            }
            catch { }

            // Remove Uninstall entry
            try
            {
                Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MSServerMonitor", false);
            }
            catch { }

            // Remove Desktop and Start Menu shortcuts
            TryDeleteFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "MS Server Monitor.lnk"));
            TryDeleteFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "MS Server Monitor.lnk"));
            string startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), @"Programs\MS Server Monitor");
            try { if (Directory.Exists(startDir)) Directory.Delete(startDir, true); } catch { }

            if (removeData)
            {
                string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MS Server Monitor");
                try { if (Directory.Exists(dataDir)) Directory.Delete(dataDir, true); } catch { }
            }

            // Delete only files installed by setup after this process exits.
            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            try
            {
                string literal = "'" + appDir.Replace("'", "''") + "'";
                string script = "$ErrorActionPreference='SilentlyContinue'; Wait-Process -Id " + myPid +
                    "; $dir=" + literal + "; Remove-Item -LiteralPath (Join-Path $dir 'MSServerMonitor.exe') -Force; " +
                    "Remove-Item -LiteralPath (Join-Path $dir 'MSServerMonitor.ico') -Force; " +
                    "try { [System.IO.Directory]::Delete($dir, $false) } catch {}";
                string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -EncodedCommand " + encoded);
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                Process.Start(psi);
            }
            catch (Exception ex) { DiagnosticLog.Record("Program.UninstallCleanup", ex); }

            if (!silent)
            {
                MessageBox.Show("MS Server Monitor has been uninstalled.", "Uninstall Complete",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return 0;
        }

        private static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);
    }
}
