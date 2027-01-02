using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MSServerMonitor
{
    public static class AutoDiscovery
    {
        private static PerformanceCounter _cpuCounter;
        private static PerformanceCounter _diskIoCounter;
        private static bool _countersInit;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
            public MEMORYSTATUSEX()
            {
                this.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        private static void EnsurePerfCounters()
        {
            if (_countersInit) return;
            _countersInit = true;
            try
            {
                _cpuCounter = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total");
                _cpuCounter.NextValue();
            }
            catch
            {
                try
                {
                    _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
                    _cpuCounter.NextValue();
                }
                catch { _cpuCounter = null; }
            }

            try
            {
                _diskIoCounter = new PerformanceCounter("PhysicalDisk", "% Disk Time", "_Total");
                _diskIoCounter.NextValue();
            }
            catch { _diskIoCounter = null; }
        }

        // P/Invoke for WTS Active RDP Sessions
        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern IntPtr WTSOpenServer([MarshalAs(UnmanagedType.LPStr)] string pServerName);

        [DllImport("wtsapi32.dll")]
        private static extern void WTSCloseServer(IntPtr hServer);

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern int WTSEnumerateSessions(
            IntPtr hServer, int Reserved, int Version,
            ref IntPtr ppSessionInfo, ref int pCount);

        [DllImport("wtsapi32.dll")]
        private static extern void WTSFreeMemory(IntPtr pMemory);

        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern bool WTSQuerySessionInformation(
            IntPtr hServer, int sessionId, WTS_INFO_CLASS wtsInfoClass,
            out IntPtr ppBuffer, out int pBytesReturned);

        private enum WTS_INFO_CLASS
        {
            WTSUserName = 5,
            WTSDomainName = 7,
            WTSConnectState = 8
        }

        private enum WTS_CONNECTSTATE_CLASS
        {
            WTSActive = 0,
            WTSConnected = 1,
            WTSConnectQuery = 2,
            WTSShadow = 3,
            WTSDisconnected = 4,
            WTSIdle = 5,
            WTSListen = 6,
            WTSReset = 7,
            WTSDown = 8,
            WTSInit = 9
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WTS_SESSION_INFO
        {
            public int SessionID;
            [MarshalAs(UnmanagedType.LPStr)]
            public string pWinStationName;
            public WTS_CONNECTSTATE_CLASS State;
        }

        public static void SampleFastTelemetry(HostSummary host)
        {
            if (host == null) return;
            EnsurePerfCounters();

            try
            {
                if (_cpuCounter != null)
                {
                    float cpu = _cpuCounter.NextValue();
                    host.CpuPercent = Math.Max(0, Math.Min(100, cpu));
                    host.CpuUsage = string.Format("{0:F0}%", host.CpuPercent);
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.SampleFastTelemetry", error); }

            try
            {
                MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
                if (GlobalMemoryStatusEx(mem) && mem.ullTotalPhys > 0)
                {
                    double totalGb = mem.ullTotalPhys / 1024.0 / 1024.0 / 1024.0;
                    double availGb = mem.ullAvailPhys / 1024.0 / 1024.0 / 1024.0;
                    double usedGb = Math.Max(0, totalGb - availGb);
                    host.RamPercent = (usedGb / totalGb) * 100.0;
                    host.RamUsage = string.Format("{0:F1}/{1:F1} GB ({2:F0}%)", usedGb, totalGb, host.RamPercent);
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.SampleFastTelemetry", error); }

            try
            {
                if (_diskIoCounter != null)
                {
                    float dio = _diskIoCounter.NextValue();
                    host.DiskIoPercent = Math.Max(0, Math.Min(100, dio));
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.SampleFastTelemetry", error); }

            try
            {
                DataUsageTracker.Sample(host);
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.SampleFastTelemetry", error); }
        }

        public static MonitorSnapshot CollectSnapshot(MonitorConfig cfg, string configPath)
        {
            MonitorSnapshot snap = new MonitorSnapshot();
            snap.Timestamp = DateTime.Now;

            HashSet<int> listeningPorts = ProbeRunner.GetListeningTcpPorts();
            Dictionary<string, ServiceController> serviceMap = GetServiceMap();

            // 1. Host Summary
            PopulateHostSummary(snap.Host);

            // 2. Auto-Discovered Tracked Expirations & Endpoints
            DiscoverWindowsLicense(snap, cfg);
            DiscoverRdsGrace(snap, serviceMap);
            DiscoverLocalCertificates(snap, cfg);
            DiscoverWinAcme(snap, cfg);
            DiscoverTsPlus(snap, serviceMap, listeningPorts);
            DiscoverTsPrint(snap, serviceMap);
            DiscoverFrpcTunnels(snap, cfg, serviceMap, listeningPorts);
            DiscoverNoIp(snap, cfg, configPath, serviceMap);
            DiscoverWindowsBackup(snap, serviceMap);
            DiscoverAcronisCloud(snap, cfg);

            // 3. Custom User-Configured Services
            foreach (ServiceEntry entry in cfg.Services)
            {
                if (!entry.Enabled) continue;
                snap.Tracked.Add(ProbeRunner.RunServiceProbe(entry, cfg, listeningPorts));
            }

            // 4. Infrastructure Health Grid
            DiscoverSystemResourcesInfra(snap);
            DiscoverDisksAndSmartInfra(snap, cfg);
            DiscoverSqlServersInfra(snap, serviceMap, listeningPorts);
            DiscoverRdpAndSessionsInfra(snap, serviceMap, listeningPorts);
            DiscoverServerRolesInfra(snap, serviceMap);
            DiscoverDefenderInfra(snap, serviceMap);
            DiscoverNetworkAndWanInfra(snap, snap.Host, cfg);
            DiscoverAutoStartServicesWatchInfra(snap, cfg, serviceMap);

            // 5. Tally Counts
            foreach (TrackedResult tr in snap.Tracked)
            {
                Tally(snap, tr.Status);
            }
            foreach (InfraResult ir in snap.Infra)
            {
                Tally(snap, ir.Status);
            }

            return snap;
        }

        private static void Tally(MonitorSnapshot snap, StatusLevel st)
        {
            if (st == StatusLevel.CRIT) snap.CritCount++;
            else if (st == StatusLevel.WARN) snap.WarnCount++;
            else if (st == StatusLevel.INFO) snap.InfoCount++;
            else snap.OkCount++;
        }

        private static Dictionary<string, ServiceController> GetServiceMap()
        {
            Dictionary<string, ServiceController> map = new Dictionary<string, ServiceController>(StringComparer.OrdinalIgnoreCase);
            try
            {
                ServiceController[] list = ServiceController.GetServices();
                foreach (ServiceController sc in list)
                {
                    if (!map.ContainsKey(sc.ServiceName))
                        map[sc.ServiceName] = sc;
                }
            }
            catch
            {
            }
            return map;
        }

        private static void PopulateHostSummary(HostSummary host)
        {
            host.Hostname = Environment.MachineName;
            host.DomainOrWorkgroup = Environment.UserDomainName;
            host.OsName = "Windows";
            host.Uptime = "-";
            host.CpuUsage = "-";
            host.RamUsage = "-";
            host.LocalIps = "-";
            host.ActiveWan = "-";

            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Domain, PartOfDomain FROM Win32_ComputerSystem"))
                {
                    foreach (ManagementObject mo in s.Get())
                    {
                        bool part = mo["PartOfDomain"] != null && Convert.ToBoolean(mo["PartOfDomain"]);
                        string dom = mo["Domain"] != null ? mo["Domain"].ToString() : "";
                        host.DomainOrWorkgroup = part ? string.Format("Domain: {0}", dom) : string.Format("Workgroup: {0}", dom);
                        break;
                    }
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.PopulateHostSummary", error); }

            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Caption, TotalVisibleMemorySize, FreePhysicalMemory, LastBootUpTime FROM Win32_OperatingSystem"))
                {
                    foreach (ManagementObject mo in s.Get())
                    {
                        if (mo["Caption"] != null)
                        {
                            host.OsName = mo["Caption"].ToString().Replace("Microsoft ", "").Trim();
                        }
                        if (mo["TotalVisibleMemorySize"] != null && mo["FreePhysicalMemory"] != null)
                        {
                            double totalGb = Convert.ToDouble(mo["TotalVisibleMemorySize"]) / 1024.0 / 1024.0;
                            double freeGb = Convert.ToDouble(mo["FreePhysicalMemory"]) / 1024.0 / 1024.0;
                            double usedGb = Math.Max(0, totalGb - freeGb);
                            int pct = totalGb > 0 ? (int)Math.Round((usedGb / totalGb) * 100.0) : 0;
                            host.RamUsage = string.Format("{0:F1}/{1:F1} GB ({2}%)", usedGb, totalGb, pct);
                            host.RamPercent = totalGb > 0 ? (usedGb / totalGb) * 100.0 : 0;
                        }
                        if (mo["LastBootUpTime"] != null)
                        {
                            DateTime boot = ManagementDateTimeConverter.ToDateTime(mo["LastBootUpTime"].ToString());
                            TimeSpan up = DateTime.Now - boot;
                            host.Uptime = string.Format("{0}d {1}h {2}m", (int)up.TotalDays, up.Hours, up.Minutes);
                        }
                        break;
                    }
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.PopulateHostSummary", error); }

            bool needSleep = !_countersInit;
            EnsurePerfCounters();
            if (needSleep) System.Threading.Thread.Sleep(250);
            SampleFastTelemetry(host);

            try
            {
                List<string> ips = new List<string>();
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            ips.Add(ua.Address.ToString());
                        }
                    }
                }
                host.LocalIps = ips.Count > 0 ? string.Join(", ", ips.ToArray()) : "-";
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.PopulateHostSummary", error); }
        }

        private static void DiscoverWindowsLicense(MonitorSnapshot snap, MonitorConfig cfg)
        {
            try
            {
                string query = "SELECT Name, LicenseStatus, GracePeriodRemaining, PartialProductKey FROM SoftwareLicensingProduct WHERE ApplicationID = '55c92734-d682-4d71-983e-d6ec3f16059f' AND PartialProductKey IS NOT NULL";
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(query))
                {
                    foreach (ManagementObject mo in s.Get())
                    {
                        string name = mo["Name"] != null ? mo["Name"].ToString() : "Windows";
                        int licStatus = mo["LicenseStatus"] != null ? Convert.ToInt32(mo["LicenseStatus"]) : 0;
                        long graceMin = mo["GracePeriodRemaining"] != null ? Convert.ToInt64(mo["GracePeriodRemaining"]) : 0;

                        TrackedResult tr = new TrackedResult();
                        tr.Id = "auto-win-lic";
                        tr.Category = "OS License";
                        tr.Name = name.Replace(", Volume:GVLK edition", "").Trim();
                        tr.TargetDisplay = "Local WMI";
                        tr.IsEditable = false;

                        if (licStatus == 1)
                        {
                            if (graceMin > 0 && graceMin < 5256000) // Evaluation or KMS finite grace
                            {
                                DateTime exp = DateTime.Now.AddMinutes(graceMin);
                                string ed, dd;
                                StatusLevel el;
                                ProbeRunner.EvaluateExpiry(exp.ToString("yyyy-MM-dd"), 20, 7, out ed, out dd, out el);
                                tr.Status = el;
                                tr.ProbeStatus = "Licensed (Grace/Eval)";
                                tr.ExpiryDisplay = ed;
                                tr.DaysLeftDisplay = dd;
                                tr.Notes = string.Format("Grace remaining: {0:F0} days", graceMin / 1440.0);
                            }
                            else
                            {
                                tr.Status = StatusLevel.OK;
                                tr.ProbeStatus = "Activated";
                                tr.ExpiryDisplay = "Perpetual";
                                tr.DaysLeftDisplay = "Never";
                                tr.Notes = "Windows permanently activated";
                            }
                        }
                        else if (licStatus == 2 || licStatus == 3 || licStatus == 4 || licStatus == 6)
                        {
                            DateTime exp = DateTime.Now.AddMinutes(graceMin);
                            tr.Status = graceMin <= (7 * 1440) ? StatusLevel.CRIT : StatusLevel.WARN;
                            tr.ProbeStatus = string.Format("Grace Period (Status {0})", licStatus);
                            tr.ExpiryDisplay = graceMin > 0 ? exp.ToString("yyyy-MM-dd") : "Expired";
                            tr.DaysLeftDisplay = graceMin > 0 ? string.Format("{0} d", (int)(graceMin / 1440)) : "0 d";
                            tr.Notes = "Activation required";
                        }
                        else
                        {
                            tr.Status = StatusLevel.WARN;
                            tr.ProbeStatus = string.Format("Unlicensed / Notification (Status {0})", licStatus);
                            tr.ExpiryDisplay = "Activate";
                            tr.DaysLeftDisplay = "0 d";
                            tr.Notes = "Run slmgr /ipk & slmgr /ato";
                        }

                        snap.Tracked.Add(tr);
                        break;
                    }
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverWindowsLicense", error); }
        }

        private static void DiscoverRdsGrace(MonitorSnapshot snap, Dictionary<string, ServiceController> serviceMap)
        {
            try
            {
                bool hasRdsLicensing = serviceMap.ContainsKey("TermServLicensing");
                byte[] graceBytes = null;
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Terminal Server\RCM\GracePeriod"))
                {
                    if (rk != null)
                    {
                        foreach (string valName in rk.GetValueNames())
                        {
                            if (valName.StartsWith("L$", StringComparison.OrdinalIgnoreCase))
                            {
                                graceBytes = rk.GetValue(valName) as byte[];
                                break;
                            }
                        }
                    }
                }

                if (!hasRdsLicensing && graceBytes == null) return;

                TrackedResult tr = new TrackedResult();
                tr.Id = "auto-rds-lic";
                tr.Category = "RDS License";
                tr.Name = "RDS Licensing & Grace";
                tr.TargetDisplay = "TermServLicensing";
                tr.IsEditable = false;

                int calCount = 0;
                try
                {
                    using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\cimv2", "SELECT TotalLicenses FROM Win32_TSLicenseKeyPack WHERE KeyPackType <> 6"))
                    {
                        foreach (ManagementObject mo in s.Get())
                        {
                            if (mo["TotalLicenses"] != null) calCount += Convert.ToInt32(mo["TotalLicenses"]);
                        }
                    }
                }
                catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverRdsGrace", error); }

                if (calCount > 0)
                {
                    tr.Status = StatusLevel.OK;
                    tr.ProbeStatus = string.Format("{0} RDS CALs Installed", calCount);
                    tr.ExpiryDisplay = "Perpetual";
                    tr.DaysLeftDisplay = "Never";
                    tr.Notes = "RD Licensing active";
                }
                else
                {
                    tr.Status = StatusLevel.INFO;
                    tr.ProbeStatus = hasRdsLicensing ? serviceMap["TermServLicensing"].Status.ToString() : "Grace Mode";
                    tr.ExpiryDisplay = "Grace Active";
                    tr.DaysLeftDisplay = "-";
                    tr.Notes = "No RDS CAL KeyPack installed (using grace / TSplus)";
                }
                snap.Tracked.Add(tr);
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverRdsGrace", error); }
        }

        private static void DiscoverLocalCertificates(MonitorSnapshot snap, MonitorConfig cfg)
        {
            try
            {
                X509Store store = new X509Store(StoreName.My, StoreLocation.LocalMachine);
                store.Open(OpenFlags.ReadOnly);
                try
                {
                    foreach (X509Certificate2 cert in store.Certificates)
                    {
                        string cn = cert.GetNameInfo(X509NameType.SimpleName, false);
                        if (string.IsNullOrEmpty(cn)) cn = cert.Subject;
                        // Skip Microsoft internal/expired ancient certs older than 90 days
                        if ((DateTime.Now - cert.NotAfter).TotalDays > 90) continue;

                        string ed, dd;
                        StatusLevel el;
                        ProbeRunner.EvaluateExpiry(cert.NotAfter.ToString("yyyy-MM-dd"),
                            cfg.CertWarnDays, cfg.CertCritDays, out ed, out dd, out el);

                        TrackedResult tr = new TrackedResult();
                        tr.Id = "auto-cert-" + cert.Thumbprint.Substring(0, 8);
                        tr.Category = "Certificate";
                        tr.Name = string.Format("Cert: {0}", cn);
                        tr.TargetDisplay = "LocalMachine\\My";
                        tr.ProbeStatus = el == StatusLevel.CRIT ? "Expiring/Expired" : "Valid";
                        tr.ExpiryDisplay = ed;
                        tr.DaysLeftDisplay = dd;
                        tr.Status = el;
                        tr.Notes = string.Format("Issuer: {0}", cert.GetNameInfo(X509NameType.SimpleName, true));
                        tr.IsEditable = false;
                        snap.Tracked.Add(tr);
                    }
                }
                finally
                {
                    store.Close();
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverLocalCertificates", error); }
        }

        private static void DiscoverWinAcme(MonitorSnapshot snap, MonitorConfig cfg)
        {
            string baseDir = @"C:\ProgramData\win-acme";
            if (!Directory.Exists(baseDir)) return;

            try
            {
                string[] files = Directory.GetFiles(baseDir, "*.renewal.json", SearchOption.AllDirectories);
                foreach (string f in files)
                {
                    string raw = File.ReadAllText(f);
                    Match mName = Regex.Match(raw, "\"LastFriendlyName\"\\s*:\\s*\"([^\"]+)\"");
                    Match mRenew = Regex.Match(raw, "\"RenewDate\"\\s*:\\s*\"([0-9]{4}-[0-9]{2}-[0-9]{2})");
                    if (!mName.Success) continue;

                    string name = mName.Groups[1].Value;
                    string renewDate = mRenew.Success ? mRenew.Groups[1].Value : "";
                    string ed, dd;
                    StatusLevel el;
                    ProbeRunner.EvaluateExpiry(renewDate, cfg.CertWarnDays, cfg.CertCritDays, out ed, out dd, out el);

                    TrackedResult tr = new TrackedResult();
                    tr.Id = "auto-wacs-" + name;
                    tr.Category = "SSL Renewal";
                    tr.Name = string.Format("win-acme: {0}", name);
                    tr.TargetDisplay = "win-acme";
                    tr.ProbeStatus = "Scheduled";
                    tr.ExpiryDisplay = ed;
                    tr.DaysLeftDisplay = dd;
                    tr.Status = el;
                    tr.Notes = "Next auto-renewal date";
                    tr.IsEditable = false;
                    snap.Tracked.Add(tr);
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverWinAcme", error); }
        }

        private static void DiscoverTsPlus(MonitorSnapshot snap, Dictionary<string, ServiceController> serviceMap, HashSet<int> listeningPorts)
        {
            string tsDir = @"C:\Program Files (x86)\TSplus";
            if (!Directory.Exists(tsDir) && !serviceMap.ContainsKey("SVCW") && !serviceMap.ContainsKey("SVCM")) return;

            string[] svcs = new string[] { "SVCM", "SVCW", "SVCE", "APSC", "vpprnlicsvc" };
            List<string> down = new List<string>();
            int found = 0;
            foreach (string s in svcs)
            {
                if (serviceMap.ContainsKey(s))
                {
                    found++;
                    if (serviceMap[s].Status != ServiceControllerStatus.Running)
                        down.Add(s + ":" + serviceMap[s].Status);
                }
            }

            bool html5Proc = Process.GetProcessesByName("HTML5service").Length > 0;
            bool webPort = listeningPorts.Contains(80) || listeningPorts.Contains(443);

            string licPath = Path.Combine(tsDir, @"UserDesktop\files\license.lic");
            string expDate = "";
            string licNote = "TSplus detected";
            if (File.Exists(licPath))
            {
                try
                {
                    string licText = File.ReadAllText(licPath);
                    Match mExp = Regex.Match(licText, "(?im)^(?:expiration|expire|trial_end|end_date)\\s*=\\s*([0-9]{4}[-/][0-9]{2}[-/][0-9]{2})");
                    if (mExp.Success) expDate = mExp.Groups[1].Value.Replace('/', '-');
                    Match mEd = Regex.Match(licText, "(?im)^edition\\s*=\\s*(.+)$");
                    Match mUsr = Regex.Match(licText, "(?im)^users\\s*=\\s*(.+)$");
                    if (mEd.Success || mUsr.Success)
                    {
                        licNote = string.Format("Edition: {0} | Users: {1}",
                            mEd.Success ? mEd.Groups[1].Value.Trim() : "?",
                            mUsr.Success ? mUsr.Groups[1].Value.Trim() : "?");
                    }
                }
                catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverTsPlus", error); }
            }

            string ed, dd;
            StatusLevel el;
            ProbeRunner.EvaluateExpiry(expDate, 14, 5, out ed, out dd, out el);

            TrackedResult tr = new TrackedResult();
            tr.Id = "auto-tsplus";
            tr.Category = "Remote Desktop";
            tr.Name = "TSplus Stack";
            tr.TargetDisplay = "SVCM/SVCW/HTML5";
            if (down.Count > 0)
            {
                tr.Status = StatusLevel.CRIT;
                tr.ProbeStatus = "Stopped: " + string.Join(", ", down.ToArray());
            }
            else if (!html5Proc && serviceMap.ContainsKey("SVCW"))
            {
                tr.Status = StatusLevel.WARN;
                tr.ProbeStatus = "SVCW up, HTML5service missing";
            }
            else
            {
                tr.Status = el;
                tr.ProbeStatus = string.Format("Running ({0} svcs{1})", found, webPort ? ", Web OK" : "");
            }
            tr.ExpiryDisplay = ed;
            tr.DaysLeftDisplay = dd;
            tr.Notes = licNote;
            tr.IsEditable = false;
            snap.Tracked.Add(tr);
        }

        private static void DiscoverTsPrint(MonitorSnapshot snap, Dictionary<string, ServiceController> serviceMap)
        {
            string licPath = @"C:\Program Files (x86)\TerminalWorks\TSPrint Server\TSPrint.twlic";
            bool hasSvc = serviceMap.ContainsKey("TSPrintManagement") || serviceMap.ContainsKey("TSPrint Dynamic Redirection");
            if (!hasSvc && !File.Exists(licPath)) return;

            List<string> down = new List<string>();
            if (serviceMap.ContainsKey("TSPrintManagement") && serviceMap["TSPrintManagement"].Status != ServiceControllerStatus.Running)
                down.Add("TSPrintManagement");
            if (serviceMap.ContainsKey("TSPrint Dynamic Redirection") && serviceMap["TSPrint Dynamic Redirection"].Status != ServiceControllerStatus.Running)
                down.Add("TSPrintDynRedir");

            string exp = File.Exists(licPath) ? "Perpetual" : "";
            string notes = File.Exists(licPath) ? "TSPrint.twlic present" : "Service detected";
            if (File.Exists(licPath))
            {
                try
                {
                    string txt = File.ReadAllText(licPath);
                    if (txt.IndexOf("Unlimited", StringComparison.OrdinalIgnoreCase) >= 0)
                        notes = "Offline Perpetual (Unlimited users)";
                }
                catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverTsPrint", error); }
            }

            TrackedResult tr = new TrackedResult();
            tr.Id = "auto-tsprint";
            tr.Category = "Printing";
            tr.Name = "TSPrint Server";
            tr.TargetDisplay = "TSPrintManagement";
            tr.Status = down.Count > 0 ? StatusLevel.CRIT : StatusLevel.OK;
            tr.ProbeStatus = down.Count > 0 ? "Stopped: " + string.Join(", ", down.ToArray()) : "All Running";
            tr.ExpiryDisplay = string.IsNullOrEmpty(exp) ? "-" : exp;
            tr.DaysLeftDisplay = string.IsNullOrEmpty(exp) ? "-" : "Never";
            tr.Notes = notes;
            tr.IsEditable = false;
            snap.Tracked.Add(tr);
        }

        private static void DiscoverFrpcTunnels(MonitorSnapshot snap, MonitorConfig cfg,
            Dictionary<string, ServiceController> serviceMap, HashSet<int> listeningPorts)
        {
            string[] candidates = new string[]
            {
                @"C:\frp\frpc.toml",
                @"C:\Program Files\frp\frpc.toml",
                @"C:\frpc\frpc.toml"
            };
            string tomlPath = null;
            foreach (string p in candidates)
            {
                if (File.Exists(p)) { tomlPath = p; break; }
            }
            if (tomlPath == null && !serviceMap.ContainsKey("frpc")) return;

            bool frpcRunning = Process.GetProcessesByName("frpc").Length > 0 ||
                (serviceMap.ContainsKey("frpc") && serviceMap["frpc"].Status == ServiceControllerStatus.Running);

            if (tomlPath == null)
            {
                TrackedResult tr = new TrackedResult();
                tr.Id = "auto-frpc";
                tr.Category = "Tunnel";
                tr.Name = "FRP Client (frpc)";
                tr.TargetDisplay = "Service";
                tr.Status = frpcRunning ? StatusLevel.OK : StatusLevel.CRIT;
                tr.ProbeStatus = frpcRunning ? "Running" : "Stopped";
                tr.ExpiryDisplay = "-";
                tr.DaysLeftDisplay = "-";
                tr.Notes = "frpc.toml not found in default paths";
                snap.Tracked.Add(tr);
                return;
            }

            try
            {
                string[] lines = File.ReadAllLines(tomlPath);
                string serverAddr = "";
                int serverPort = 7000;
                List<Dictionary<string, string>> proxies = new List<Dictionary<string, string>>();
                Dictionary<string, string> cur = null;

                foreach (string rawLine in lines)
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    if (line.StartsWith("[[proxies]]"))
                    {
                        cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        proxies.Add(cur);
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim().Trim('"', '\'');
                    if (cur == null)
                    {
                        if (string.Equals(k, "serverAddr", StringComparison.OrdinalIgnoreCase)) serverAddr = v;
                        else if (string.Equals(k, "serverPort", StringComparison.OrdinalIgnoreCase)) int.TryParse(v, out serverPort);
                    }
                    else
                    {
                        cur[k] = v;
                    }
                }

                // Relay server check
                if (!string.IsNullOrEmpty(serverAddr))
                {
                    long ms;
                    string err;
                    bool relayOk = ProbeRunner.TcpCheck(serverAddr, serverPort, cfg.TcpTimeoutMs, out ms, out err);
                    TrackedResult trRelay = new TrackedResult();
                    trRelay.Id = "auto-frp-relay";
                    trRelay.Category = "FRP Relay";
                    trRelay.Name = string.Format("frpc -> {0}:{1}", serverAddr, serverPort);
                    trRelay.TargetDisplay = string.Format("{0}:{1}", serverAddr, serverPort);
                    trRelay.Status = (!frpcRunning || !relayOk) ? StatusLevel.CRIT : StatusLevel.OK;
                    trRelay.ProbeStatus = !frpcRunning
                        ? "frpc STOPPED"
                        : (relayOk ? string.Format("Connected ({0} ms)", ms) : string.Format("Relay DOWN ({0})", err));
                    trRelay.ExpiryDisplay = "-";
                    trRelay.DaysLeftDisplay = "-";
                    trRelay.Notes = string.Format("{0} tunnel(s) in {1}", proxies.Count, Path.GetFileName(tomlPath));
                    snap.Tracked.Add(trRelay);
                }

                foreach (Dictionary<string, string> px in proxies)
                {
                    string pname = px.ContainsKey("name") ? px["name"] : "proxy";
                    string ptype = px.ContainsKey("type") ? px["type"] : "tcp";
                    int lport = 0;
                    int rport = 0;
                    if (px.ContainsKey("localPort")) int.TryParse(px["localPort"], out lport);
                    if (px.ContainsKey("remotePort")) int.TryParse(px["remotePort"], out rport);

                    bool localOk = lport > 0 && listeningPorts.Contains(lport);
                    TrackedResult trPx = new TrackedResult();
                    trPx.Id = "auto-frp-px-" + pname;
                    trPx.Category = "FRP Tunnel";
                    trPx.Name = string.Format("Tunnel: {0} ({1})", pname, ptype.ToUpperInvariant());
                    trPx.TargetDisplay = rport > 0
                        ? string.Format("127.0.0.1:{0} -> :{1}", lport, rport)
                        : string.Format("127.0.0.1:{0}", lport);
                    trPx.Status = (!frpcRunning || !localOk) ? StatusLevel.CRIT : StatusLevel.OK;
                    trPx.ProbeStatus = !frpcRunning
                        ? "frpc STOPPED"
                        : (localOk ? string.Format("Local :{0} Listening", lport) : string.Format("Local :{0} NOT Listening", lport));
                    trPx.ExpiryDisplay = "-";
                    trPx.DaysLeftDisplay = "-";
                    trPx.Notes = "Auto-discovered from frpc.toml";
                    snap.Tracked.Add(trPx);
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverFrpcTunnels", error); }
        }

        private static void DiscoverNoIp(MonitorSnapshot snap, MonitorConfig cfg, string configPath, Dictionary<string, ServiceController> serviceMap)
        {
            bool hasNoIp = serviceMap.ContainsKey("NoipClientService") || serviceMap.ContainsKey("DUC");
            string noipExe = @"C:\Program Files\No-IP\DUC\noip.exe";
            if (!File.Exists(noipExe)) noipExe = @"C:\Program Files (x86)\No-IP\DUC40\noip.exe";
            if (!hasNoIp && !File.Exists(noipExe)) return;

            bool svcOk = true;
            string svcState = "Installed";
            if (serviceMap.ContainsKey("NoipClientService"))
            {
                svcOk = serviceMap["NoipClientService"].Status == ServiceControllerStatus.Running;
                svcState = serviceMap["NoipClientService"].Status.ToString();
            }

            List<string> hosts = new List<string>();
            string currentIp = "";
            if (File.Exists(noipExe))
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(noipExe, "status");
                    psi.UseShellExecute = false;
                    psi.RedirectStandardOutput = true;
                    psi.CreateNoWindow = true;
                    using (Process p = Process.Start(psi))
                    {
                        if (p.WaitForExit(3000))
                        {
                            string outText = p.StandardOutput.ReadToEnd();
                            Match mIp = Regex.Match(outText, @"IP\s*[:=]\s*([0-9]+\.[0-9]+\.[0-9]+\.[0-9]+)", RegexOptions.IgnoreCase);
                            if (mIp.Success) currentIp = mIp.Groups[1].Value;
                            foreach (Match mh in Regex.Matches(outText, @"([a-zA-Z0-9\-\.]+\.(?:ddns\.net|no-ip\.org|hopto\.org|zapto\.org|sytes\.net))", RegexOptions.IgnoreCase))
                            {
                                string h = mh.Groups[1].Value.ToLowerInvariant();
                                if (!hosts.Contains(h)) hosts.Add(h);
                            }
                        }
                    }
                }
                catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverNoIp", error); }
            }

            if (hosts.Count == 0)
            {
                TrackedResult tr = new TrackedResult();
                tr.Id = "auto-noip";
                tr.Category = "DDNS";
                tr.Name = "No-IP Client";
                tr.TargetDisplay = "NoipClientService";
                tr.Status = svcOk ? StatusLevel.OK : StatusLevel.CRIT;
                tr.ProbeStatus = svcState;
                tr.ExpiryDisplay = "-";
                tr.DaysLeftDisplay = "-";
                tr.Notes = string.IsNullOrEmpty(currentIp) ? "DDNS agent" : "IP: " + currentIp;
                snap.Tracked.Add(tr);
                return;
            }

            // Ensure discovered No-IP hostnames exist in editable config so user can track 30-day renewals
            bool added = false;
            foreach (string h in hosts)
            {
                bool exists = false;
                foreach (ServiceEntry se in cfg.Services)
                {
                    if (string.Equals(se.Target, h, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    ServiceEntry se = new ServiceEntry();
                    se.Name = "No-IP: " + h;
                    se.Category = "No-IP DDNS";
                    se.ProbeType = "DNS";
                    se.Target = h;
                    se.ExpiryDate = DateTime.Today.AddDays(30).ToString("yyyy-MM-dd");
                    se.WarnDays = 10;
                    se.CritDays = 3;
                    se.CycleDays = 30;
                    se.AutoDiscovered = true;
                    se.Notes = string.IsNullOrEmpty(currentIp) ? "Auto-discovered No-IP host" : "Public IP: " + currentIp;
                    cfg.Services.Add(se);
                    added = true;
                }
            }
            if (added && !string.IsNullOrEmpty(configPath))
            {
                try { ConfigManager.Save(configPath, cfg); } catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverNoIp", error); }
            }
        }

        private static void DiscoverWindowsBackup(MonitorSnapshot snap, Dictionary<string, ServiceController> serviceMap)
        {
            // Check task XML / Schedule COM safely without ever invoking wbengine
            string taskXmlPath = @"C:\Windows\System32\Tasks\Microsoft\Windows\Backup\Microsoft-Windows-WindowsBackup";
            bool hasWbSvc = serviceMap.ContainsKey("wbengine");
            if (!File.Exists(taskXmlPath) && !hasWbSvc) return;

            bool taskEnabled = false;
            bool taskExists = File.Exists(taskXmlPath);
            if (taskExists)
            {
                try
                {
                    string xml = File.ReadAllText(taskXmlPath);
                    taskEnabled = xml.IndexOf("<Enabled>false</Enabled>", StringComparison.OrdinalIgnoreCase) < 0;
                }
                catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverWindowsBackup", error); }
            }

            if (!taskExists) return; // Windows Server Backup installed as feature, no scheduled backup configured

            TrackedResult tr = new TrackedResult();
            tr.Id = "auto-wsb";
            tr.Category = "Backup";
            tr.Name = "Windows Server Backup";
            tr.TargetDisplay = "WSB Policy";
            tr.IsEditable = false;

            if (!taskEnabled)
            {
                tr.Status = StatusLevel.INFO;
                tr.ProbeStatus = "Paused (Task Disabled)";
                tr.ExpiryDisplay = "-";
                tr.DaysLeftDisplay = "-";
                tr.Notes = "Scheduled backup task is disabled";
                snap.Tracked.Add(tr);
                return;
            }

            try
            {
                EventLogQuery q = new EventLogQuery("Microsoft-Windows-Backup/Operational", PathType.LogName,
                    "*[System[(EventID=4 or EventID=5 or EventID=9 or EventID=19 or EventID=49 or EventID=517)]]");
                q.ReverseDirection = true;
                using (EventLogReader r = new EventLogReader(q))
                {
                    EventRecord rec = r.ReadEvent();
                    if (rec == null)
                    {
                        tr.Status = StatusLevel.WARN;
                        tr.ProbeStatus = "No backup history yet";
                        tr.ExpiryDisplay = "-";
                        tr.DaysLeftDisplay = "-";
                        tr.Notes = "Backup policy enabled, awaiting first run";
                    }
                    else
                    {
                        DateTime when = rec.TimeCreated.HasValue ? rec.TimeCreated.Value : DateTime.MinValue;
                        double hoursAgo = (DateTime.Now - when).TotalHours;
                        bool ok = (rec.Id == 4);
                        tr.ExpiryDisplay = when.ToString("yyyy-MM-dd HH:mm");
                        tr.DaysLeftDisplay = string.Format("{0:F0}h ago", hoursAgo);
                        if (!ok)
                        {
                            tr.Status = StatusLevel.CRIT;
                            tr.ProbeStatus = string.Format("Last Backup FAILED (Event {0})", rec.Id);
                            tr.Notes = "Check Microsoft-Windows-Backup log";
                        }
                        else if (hoursAgo > 72)
                        {
                            tr.Status = StatusLevel.CRIT;
                            tr.ProbeStatus = "Backup Overdue (>72h)";
                            tr.Notes = "Last OK > 3 days ago";
                        }
                        else if (hoursAgo > 36)
                        {
                            tr.Status = StatusLevel.WARN;
                            tr.ProbeStatus = "Backup Aging (>36h)";
                            tr.Notes = "Last OK > 36 hours ago";
                        }
                        else
                        {
                            tr.Status = StatusLevel.OK;
                            tr.ProbeStatus = "Last Backup OK";
                            tr.Notes = "Healthy schedule";
                        }
                    }
                }
            }
            catch
            {
                tr.Status = StatusLevel.INFO;
                tr.ProbeStatus = "Enabled (Log Restricted)";
                tr.ExpiryDisplay = "-";
                tr.DaysLeftDisplay = "-";
                tr.Notes = "Run as Administrator to read Backup log";
            }

            snap.Tracked.Add(tr);
        }

        private static void DiscoverAcronisCloud(MonitorSnapshot snap, MonitorConfig cfg)
        {
            string cid = (cfg.AcronisClientId ?? "").Trim();
            string sec = ConfigManager.UnprotectSecret(cfg.AcronisEncryptedSecret);
            if (string.IsNullOrEmpty(cid) && string.IsNullOrEmpty(sec)) return;

            string dc = string.IsNullOrEmpty(cfg.AcronisDcUrl) ? "https://in01-cloud.acronis.com" : cfg.AcronisDcUrl.Trim().TrimEnd('/');
            double quotaGb = cfg.AcronisQuotaGb > 0 ? cfg.AcronisQuotaGb : 120.0;

            TrackedResult tr = new TrackedResult();
            tr.Id = "auto-acronis";
            tr.Category = "Backup";
            tr.Name = "Acronis Cloud Backup";
            tr.TargetDisplay = dc.Replace("https://", "").Replace("http://", "");
            tr.IsEditable = false;

            if (string.IsNullOrEmpty(cid) || string.IsNullOrEmpty(sec))
            {
                tr.Status = StatusLevel.WARN;
                tr.ProbeStatus = "Incomplete API Credentials";
                tr.ExpiryDisplay = "-";
                tr.DaysLeftDisplay = "-";
                tr.Notes = "Set both Acronis Client ID and Client Secret in Settings";
                snap.Tracked.Add(tr);
                return;
            }

            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = int.MaxValue;

                string authPair = Convert.ToBase64String(Encoding.ASCII.GetBytes(cid + ":" + sec));
                string tokenJson = AcronisHttpRequest("POST", dc + "/api/2/idp/token", "Basic " + authPair,
                    "grant_type=client_credentials", "application/x-www-form-urlencoded");
                Dictionary<string, object> tokenObj = js.DeserializeObject(tokenJson) as Dictionary<string, object>;
                string accessToken = tokenObj != null && tokenObj.ContainsKey("access_token") ? Convert.ToString(tokenObj["access_token"]) : "";
                if (string.IsNullOrEmpty(accessToken)) throw new Exception("Empty access token");

                string bearer = "Bearer " + accessToken;
                string clientJson = AcronisHttpRequest("GET", dc + "/api/2/clients/" + Uri.EscapeDataString(cid), bearer, null, null);
                Dictionary<string, object> clientObj = js.DeserializeObject(clientJson) as Dictionary<string, object>;
                string tenantId = clientObj != null && clientObj.ContainsKey("tenant_id") ? Convert.ToString(clientObj["tenant_id"]) : "";
                if (string.IsNullOrEmpty(tenantId)) throw new Exception("Missing tenant_id");

                string usagesJson = AcronisHttpRequest("GET", dc + "/api/2/tenants/" + Uri.EscapeDataString(tenantId) + "/usages", bearer, null, null);
                Dictionary<string, object> usagesObj = js.DeserializeObject(usagesJson) as Dictionary<string, object>;
                double totalBytes = 0;
                double immutBytes = 0;
                object[] usageItems = usagesObj != null && usagesObj.ContainsKey("items") ? usagesObj["items"] as object[] : null;
                if (usageItems != null)
                {
                    foreach (object uo in usageItems)
                    {
                        Dictionary<string, object> ud = uo as Dictionary<string, object>;
                        if (ud == null || !ud.ContainsKey("usage_name")) continue;
                        string uname = Convert.ToString(ud["usage_name"]);
                        double uval = ud.ContainsKey("value") && ud["value"] != null ? Convert.ToDouble(ud["value"]) : 0;
                        if (uname == "storage_total") totalBytes = uval;
                        else if (uname == "immutable_storage") immutBytes = uval;
                    }
                }

                double totalGb = totalBytes / (1024.0 * 1024.0 * 1024.0);
                double immutGb = immutBytes / (1024.0 * 1024.0 * 1024.0);

                string alertsJson = AcronisHttpRequest("GET", dc + "/api/alert_manager/v1/alerts?limit=20", bearer, null, null);
                Dictionary<string, object> alertsObj = js.DeserializeObject(alertsJson) as Dictionary<string, object>;
                object[] alertItems = alertsObj != null && alertsObj.ContainsKey("items") ? alertsObj["items"] as object[] : null;
                int alertCount = alertItems != null ? alertItems.Length : 0;

                string agentsJson = AcronisHttpRequest("GET", dc + "/api/agent_manager/v2/agents", bearer, null, null);
                Dictionary<string, object> agentsObj = js.DeserializeObject(agentsJson) as Dictionary<string, object>;
                object[] agentItems = agentsObj != null && agentsObj.ContainsKey("items") ? agentsObj["items"] as object[] : null;
                bool? machineOnline = null;
                string machineVer = "";
                if (agentItems != null)
                {
                    string host = Environment.MachineName;
                    foreach (object ao in agentItems)
                    {
                        Dictionary<string, object> ad = ao as Dictionary<string, object>;
                        if (ad == null || !ad.ContainsKey("hostname")) continue;
                        string ah = Convert.ToString(ad["hostname"]);
                        if (string.Equals(ah.Split('.')[0], host, StringComparison.OrdinalIgnoreCase))
                        {
                            machineOnline = ad.ContainsKey("online") && Convert.ToBoolean(ad["online"]);
                            Dictionary<string, object> cv = ad.ContainsKey("core_version") ? ad["core_version"] as Dictionary<string, object> : null;
                            Dictionary<string, object> cur = cv != null && cv.ContainsKey("current") ? cv["current"] as Dictionary<string, object> : null;
                            if (cur != null && cur.ContainsKey("release_id"))
                                machineVer = Convert.ToString(cur["release_id"]);
                            break;
                        }
                    }
                }

                tr.ExpiryDisplay = string.Format("{0:F1}/{1:F0} GB", totalGb, quotaGb);
                tr.DaysLeftDisplay = immutGb > 0.05 ? string.Format("{0:F1}G Immut", immutGb) : (alertCount > 0 ? string.Format("{0} alerts", alertCount) : "OK");

                string agentNote = machineOnline.HasValue
                    ? string.Format("Agent: {0}{1}", machineOnline.Value ? "ONLINE" : "OFFLINE", string.IsNullOrEmpty(machineVer) ? "" : " (" + machineVer + ")")
                    : "Agent: n/a";
                tr.Notes = string.Format("Immut: {0:F1} GB | Alerts: {1} | {2}", immutGb, alertCount, agentNote);

                if (totalGb >= quotaGb || alertCount > 0 || (machineOnline.HasValue && !machineOnline.Value))
                {
                    tr.Status = StatusLevel.CRIT;
                    if (totalGb >= quotaGb)
                        tr.ProbeStatus = string.Format("OVER QUOTA ({0:F1}/{1:F0} GB)", totalGb, quotaGb);
                    else if (machineOnline.HasValue && !machineOnline.Value)
                        tr.ProbeStatus = "Agent OFFLINE";
                    else
                        tr.ProbeStatus = string.Format("{0} Active Alert(s)", alertCount);
                }
                else if (totalGb >= quotaGb * 0.85 || immutGb > 0.05)
                {
                    tr.Status = StatusLevel.WARN;
                    tr.ProbeStatus = string.Format("OK ({0:F1}/{1:F0} GB)", totalGb, quotaGb);
                }
                else
                {
                    tr.Status = StatusLevel.OK;
                    tr.ProbeStatus = string.Format("OK ({0:F1}/{1:F0} GB)", totalGb, quotaGb);
                }
            }
            catch (Exception ex)
            {
                tr.Status = StatusLevel.WARN;
                tr.ProbeStatus = "API Error";
                tr.ExpiryDisplay = "-";
                tr.DaysLeftDisplay = "-";
                tr.Notes = ex.Message;
            }

            snap.Tracked.Add(tr);
        }

        private static string AcronisHttpRequest(string method, string url, string authHeader, string body, string contentType)
        {
            Uri endpoint = new Uri(url);
            if (endpoint.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(endpoint.UserInfo))
                throw new InvalidOperationException("Acronis API requires an HTTPS URL without embedded credentials.");
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(endpoint);
            req.Method = method;
            req.Timeout = 8000;
            req.ReadWriteTimeout = 8000;
            req.Headers["Authorization"] = authHeader;
            if (!string.IsNullOrEmpty(body))
            {
                req.ContentType = contentType ?? "application/json";
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                req.ContentLength = bytes.Length;
                using (Stream s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
            }
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private static void DiscoverSystemResourcesInfra(MonitorSnapshot snap)
        {
            InfraResult ir = new InfraResult();
            ir.Component = "System Resources";
            ir.Status = StatusLevel.OK;
            ir.Summary = string.Format("CPU {0} | RAM {1}", snap.Host.CpuUsage, snap.Host.RamUsage);
            ir.Details = string.Format("Host: {0} | OS: {1} | Uptime: {2}",
                snap.Host.Hostname, snap.Host.OsName, snap.Host.Uptime);
            snap.Infra.Add(ir);
        }

        private static void DiscoverDisksAndSmartInfra(MonitorSnapshot snap, MonitorConfig cfg)
        {
            List<string> smartWarnings = new List<string>();
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus"))
                {
                    foreach (ManagementObject mo in s.Get())
                    {
                        bool pred = mo["PredictFailure"] != null && Convert.ToBoolean(mo["PredictFailure"]);
                        if (pred)
                        {
                            string inst = mo["InstanceName"] != null ? mo["InstanceName"].ToString() : "Disk";
                            smartWarnings.Add(inst);
                        }
                    }
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverDisksAndSmartInfra", error); }

            if (smartWarnings.Count > 0)
            {
                snap.Infra.Add(new InfraResult
                {
                    Status = StatusLevel.CRIT,
                    Component = "SMART Disk Health",
                    Summary = string.Format("PREDICTIVE FAILURE ({0} disk)", smartWarnings.Count),
                    Details = string.Join("; ", smartWarnings.ToArray())
                });
            }

            try
            {
                List<string> diskParts = new List<string>();
                StatusLevel worst = StatusLevel.OK;
                double sumTotal = 0;
                double sumUsed = 0;
                foreach (DriveInfo di in DriveInfo.GetDrives())
                {
                    if (di.DriveType != DriveType.Fixed || !di.IsReady) continue;
                    double totalGb = di.TotalSize / 1024.0 / 1024.0 / 1024.0;
                    double freeGb = di.AvailableFreeSpace / 1024.0 / 1024.0 / 1024.0;
                    sumTotal += totalGb;
                    sumUsed += Math.Max(0, totalGb - freeGb);
                    double pct = totalGb > 0 ? (freeGb / totalGb) * 100.0 : 0;

                    if (pct <= cfg.DiskCritPercentFree) worst = StatusLevel.CRIT;
                    else if (pct <= cfg.DiskWarnPercentFree && worst < StatusLevel.WARN) worst = StatusLevel.WARN;

                    string lbl = string.IsNullOrEmpty(di.VolumeLabel) ? "" : string.Format(" ({0})", di.VolumeLabel);
                    diskParts.Add(string.Format("{0}{1} {2:F1}/{3:F1} GB ({4:F0}% free)",
                        di.Name.TrimEnd('\\'), lbl, freeGb, totalGb, pct));
                }
                snap.Host.DiskPercent = sumTotal > 0 ? (sumUsed / sumTotal) * 100.0 : 0;

                snap.Infra.Add(new InfraResult
                {
                    Status = worst,
                    Component = "Storage Volumes",
                    Summary = worst == StatusLevel.OK ? "Healthy" : (worst == StatusLevel.WARN ? "Low Disk Space" : "CRITICAL Disk Space"),
                    Details = string.Join(" | ", diskParts.ToArray())
                });
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverDisksAndSmartInfra", error); }
        }

        private static void DiscoverSqlServersInfra(MonitorSnapshot snap, Dictionary<string, ServiceController> serviceMap, HashSet<int> listeningPorts)
        {
            List<string> instances = new List<string>();
            foreach (string key in serviceMap.Keys)
            {
                if (string.Equals(key, "MSSQLSERVER", StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith("MSSQL$", StringComparison.OrdinalIgnoreCase))
                {
                    if (key.IndexOf("MICROSOFT##WID", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    instances.Add(key);
                }
            }
            if (instances.Count == 0) return;

            StatusLevel worst = StatusLevel.OK;
            List<string> details = new List<string>();

            foreach (string svcName in instances)
            {
                ServiceController sc = serviceMap[svcName];
                string instName = svcName.Equals("MSSQLSERVER", StringComparison.OrdinalIgnoreCase)
                    ? "MSSQLSERVER"
                    : svcName.Substring(6);

                if (sc.Status != ServiceControllerStatus.Running)
                {
                    worst = StatusLevel.CRIT;
                    details.Add(string.Format("{0}: {1}", svcName, sc.Status));
                    continue;
                }

                int port = GetSqlTcpPort(instName);
                string portInfo = port > 0
                    ? (listeningPorts.Contains(port) ? string.Format("TCP :{0} OK", port) : string.Format("TCP :{0} NOT listening", port))
                    : "TCP dynamic/off";
                if (port > 0 && !listeningPorts.Contains(port) && worst < StatusLevel.WARN)
                    worst = StatusLevel.WARN;

                details.Add(string.Format("{0}: Running ({1})", svcName, portInfo));
            }

            snap.Infra.Add(new InfraResult
            {
                Status = worst,
                Component = "SQL Server",
                Summary = worst == StatusLevel.OK ? string.Format("{0} Instance(s) Running", instances.Count) : "Attention Needed",
                Details = string.Join(" | ", details.ToArray())
            });
        }

        private static int GetSqlTcpPort(string instanceName)
        {
            try
            {
                using (RegistryKey namesKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL"))
                {
                    if (namesKey == null) return 0;
                    object idObj = namesKey.GetValue(instanceName);
                    if (idObj == null) return 0;
                    string regPath = string.Format(@"SOFTWARE\Microsoft\Microsoft SQL Server\{0}\MSSQLServer\SuperSocketNetLib\Tcp\IPAll", idObj);
                    using (RegistryKey ipAll = Registry.LocalMachine.OpenSubKey(regPath))
                    {
                        if (ipAll == null) return 0;
                        string tp = Convert.ToString(ipAll.GetValue("TcpPort", ""));
                        if (string.IsNullOrEmpty(tp)) tp = Convert.ToString(ipAll.GetValue("TcpDynamicPorts", ""));
                        int port;
                        if (int.TryParse(tp.Split(',')[0].Trim(), out port)) return port;
                    }
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.GetSqlTcpPort", error); }
            return 0;
        }

        private static void DiscoverRdpAndSessionsInfra(MonitorSnapshot snap, Dictionary<string, ServiceController> serviceMap, HashSet<int> listeningPorts)
        {
            bool rdpDisabled = false;
            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Terminal Server"))
                {
                    if (rk != null)
                    {
                        object deny = rk.GetValue("fDenyTSConnections");
                        if (deny != null && Convert.ToInt32(deny) == 1)
                            rdpDisabled = true;
                    }
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverRdpAndSessionsInfra", error); }

            List<string> rdpSvcs = new List<string>();
            StatusLevel st = StatusLevel.OK;
            foreach (string s in new string[] { "TermService", "SessionEnv", "UmRdpService" })
            {
                if (serviceMap.ContainsKey(s))
                {
                    if (serviceMap[s].Status != ServiceControllerStatus.Running)
                    {
                        if (!rdpDisabled) st = StatusLevel.CRIT;
                        rdpSvcs.Add(s + ":" + serviceMap[s].Status);
                    }
                    else
                    {
                        rdpSvcs.Add(s + ":OK");
                    }
                }
            }

            bool rdpPort = listeningPorts.Contains(3389);
            if (rdpDisabled && !rdpPort && !serviceMap.ContainsKey("SVCW"))
            {
                st = StatusLevel.INFO;
            }
            else if (!rdpPort && st < StatusLevel.WARN)
            {
                st = StatusLevel.WARN;
            }

            List<string> activeUsers = GetActiveRdpUsers();
            string sessInfo = activeUsers.Count > 0
                ? string.Format("{0} active ({1})", activeUsers.Count, string.Join(", ", activeUsers.ToArray()))
                : "0 active sessions";

            snap.Infra.Add(new InfraResult
            {
                Status = st,
                Component = "Remote Desktop & Sessions",
                Summary = rdpDisabled && !rdpPort
                    ? string.Format("RDP Disabled | {0}", sessInfo)
                    : string.Format("Port 3389 {0} | {1}", rdpPort ? "Listening" : "Closed", sessInfo),
                Details = string.Join(", ", rdpSvcs.ToArray())
            });
        }

        private static List<string> GetActiveRdpUsers()
        {
            List<string> users = new List<string>();
            IntPtr server = IntPtr.Zero;
            IntPtr ppSessionInfo = IntPtr.Zero;
            try
            {
                server = WTSOpenServer(null);
                int count = 0;
                if (WTSEnumerateSessions(server, 0, 1, ref ppSessionInfo, ref count) != 0)
                {
                    int dataSize = Marshal.SizeOf(typeof(WTS_SESSION_INFO));
                    long current = (long)ppSessionInfo;
                    for (int i = 0; i < count; i++)
                    {
                        WTS_SESSION_INFO si = (WTS_SESSION_INFO)Marshal.PtrToStructure((IntPtr)current, typeof(WTS_SESSION_INFO));
                        current += dataSize;
                        if (si.State == WTS_CONNECTSTATE_CLASS.WTSActive || si.State == WTS_CONNECTSTATE_CLASS.WTSDisconnected)
                        {
                            IntPtr userPtr = IntPtr.Zero;
                            int bytes = 0;
                            if (WTSQuerySessionInformation(server, si.SessionID, WTS_INFO_CLASS.WTSUserName, out userPtr, out bytes))
                            {
                                string uname = Marshal.PtrToStringAnsi(userPtr);
                                WTSFreeMemory(userPtr);
                                if (!string.IsNullOrEmpty(uname))
                                {
                                    string label = si.State == WTS_CONNECTSTATE_CLASS.WTSDisconnected ? uname + "(disc)" : uname;
                                    users.Add(label);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.GetActiveRdpUsers", error); }
            finally
            {
                if (ppSessionInfo != IntPtr.Zero) WTSFreeMemory(ppSessionInfo);
                if (server != IntPtr.Zero) WTSCloseServer(server);
            }
            return users;
        }

        private static void DiscoverServerRolesInfra(MonitorSnapshot snap, Dictionary<string, ServiceController> serviceMap)
        {
            // Group 1: Active Directory & DNS (only if NTDS or DNS installed)
            if (serviceMap.ContainsKey("NTDS") || serviceMap.ContainsKey("DNS"))
            {
                CheckServiceGroup(snap, serviceMap, "AD DS / DNS / Netlogon", new string[] { "NTDS", "DNS", "Netlogon", "DFSR", "kdc" });
            }

            // Group 2: DHCP / IIS / Time / Spooler / Tailscale
            if (serviceMap.ContainsKey("DHCPServer"))
                CheckServiceGroup(snap, serviceMap, "DHCP Server", new string[] { "DHCPServer" });

            if (serviceMap.ContainsKey("W3SVC"))
                CheckServiceGroup(snap, serviceMap, "IIS Web Server", new string[] { "W3SVC", "WAS" });

            if (serviceMap.ContainsKey("W32Time"))
            {
                bool isAuto = IsServiceAutoStart("W32Time") || serviceMap.ContainsKey("NTDS");
                if (isAuto || serviceMap["W32Time"].Status == ServiceControllerStatus.Running)
                    CheckServiceGroup(snap, serviceMap, "Windows Time (NTP)", new string[] { "W32Time" });
                else
                    snap.Infra.Add(new InfraResult
                    {
                        Status = StatusLevel.INFO,
                        Component = "Windows Time (NTP)",
                        Summary = "Manual / Trigger-Start (" + serviceMap["W32Time"].Status + ")",
                        Details = "W32Time is configured as Manual start on this host"
                    });
            }

            if (serviceMap.ContainsKey("Spooler"))
                CheckServiceGroup(snap, serviceMap, "Print Spooler", new string[] { "Spooler" });

            if (serviceMap.ContainsKey("Tailscale"))
                CheckServiceGroup(snap, serviceMap, "Tailscale VPN", new string[] { "Tailscale" });
        }

        private static bool IsServiceAutoStart(string svcName)
        {
            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + svcName))
                {
                    if (rk != null)
                    {
                        object start = rk.GetValue("Start");
                        if (start != null && Convert.ToInt32(start) == 2) return true;
                    }
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.IsServiceAutoStart", error); }
            return false;
        }

        private static void CheckServiceGroup(MonitorSnapshot snap, Dictionary<string, ServiceController> serviceMap,
            string title, string[] names)
        {
            List<string> ok = new List<string>();
            List<string> down = new List<string>();
            foreach (string n in names)
            {
                if (!serviceMap.ContainsKey(n)) continue;
                ServiceController sc = serviceMap[n];
                if (sc.Status == ServiceControllerStatus.Running) ok.Add(n);
                else down.Add(n + ":" + sc.Status);
            }
            if (ok.Count == 0 && down.Count == 0) return;

            snap.Infra.Add(new InfraResult
            {
                Status = down.Count > 0 ? StatusLevel.CRIT : StatusLevel.OK,
                Component = title,
                Summary = down.Count > 0 ? ("Stopped: " + string.Join(", ", down.ToArray())) : "All Running",
                Details = "Services: " + string.Join(", ", ok.ToArray()) + (down.Count > 0 ? " | Down: " + string.Join(", ", down.ToArray()) : "")
            });
        }

        private static void DiscoverDefenderInfra(MonitorSnapshot snap, Dictionary<string, ServiceController> serviceMap)
        {
            if (!serviceMap.ContainsKey("WinDefend")) return;
            ServiceController sc = serviceMap["WinDefend"];
            StatusLevel st = sc.Status == ServiceControllerStatus.Running ? StatusLevel.OK : StatusLevel.CRIT;
            string detail = "Service: " + sc.Status;

            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender", "SELECT RealTimeProtectionEnabled, AntivirusSignatureAge FROM MSFT_MpComputerStatus"))
                {
                    foreach (ManagementObject mo in s.Get())
                    {
                        bool rtp = mo["RealTimeProtectionEnabled"] != null && Convert.ToBoolean(mo["RealTimeProtectionEnabled"]);
                        int sigAge = mo["AntivirusSignatureAge"] != null ? Convert.ToInt32(mo["AntivirusSignatureAge"]) : -1;
                        detail = string.Format("RTP: {0} | Sig Age: {1}d", rtp ? "ON" : "OFF", sigAge);
                        if (!rtp && st < StatusLevel.WARN) st = StatusLevel.WARN;
                        if (sigAge > 7 && st < StatusLevel.WARN) st = StatusLevel.WARN;
                        break;
                    }
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverDefenderInfra", error); }

            snap.Infra.Add(new InfraResult
            {
                Status = st,
                Component = "Windows Defender",
                Summary = sc.Status == ServiceControllerStatus.Running ? "Protected" : "Service Stopped",
                Details = detail
            });
        }

        private static void DiscoverNetworkAndWanInfra(MonitorSnapshot snap, HostSummary host, MonitorConfig cfg)
        {
            List<string> nicLines = new List<string>();
            StatusLevel nicStatus = StatusLevel.OK;

            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    string descLower = (ni.Description ?? "").ToLowerInvariant();
                    if (descLower.Contains("virtual") && ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (descLower.Contains("bluetooth") || descLower.Contains("wi-fi direct")) continue;

                    long mbps = ni.Speed > 0 ? ni.Speed / 1000000L : 0;
                    string ipStr = "";
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            ipStr = ua.Address.ToString();
                            break;
                        }
                    }

                    if (ni.OperationalStatus == OperationalStatus.Up)
                    {
                        if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet && mbps > 0 && mbps <= 10)
                        {
                            nicStatus = StatusLevel.WARN;
                            nicLines.Add(string.Format("{0}: UP {1}Mbps [SLOW!] ({2})", ni.Name, mbps, ipStr));
                        }
                        else
                        {
                            nicLines.Add(string.Format("{0}: UP {1}Mbps ({2})", ni.Name, mbps, ipStr));
                        }
                    }
                    else
                    {
                        nicLines.Add(string.Format("{0}: {1}", ni.Name, ni.OperationalStatus));
                    }
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverNetworkAndWanInfra", error); }

            // Check Internet TCP/53 reachability (take best of 2 fast endpoints to avoid cold-socket spikes)
            long bestMs = long.MaxValue;
            bool netUp = false;
            foreach (string probeHost in new string[] { "1.1.1.1", "8.8.8.8" })
            {
                long pms;
                string perr;
                if (ProbeRunner.TcpCheck(probeHost, 53, 1500, out pms, out perr))
                {
                    netUp = true;
                    if (pms < bestMs) bestMs = pms;
                }
            }
            long pingMs = netUp ? bestMs : 0;
            host.InternetLatencyMs = pingMs;
            if (!netUp && nicStatus < StatusLevel.WARN) nicStatus = StatusLevel.WARN;

            // Optional Dual-WAN Failover state file
            string wanNote = netUp ? string.Format("Internet OK ({0} ms)", pingMs) : "Internet Unreachable";
            string wanFile = @"C:\Scripts\wan-failover-state.json";
            if (File.Exists(wanFile))
            {
                try
                {
                    string raw = File.ReadAllText(wanFile);
                    Match m = Regex.Match(raw, "\"ActiveWAN\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        host.ActiveWan = m.Groups[1].Value;
                        wanNote += " | Active WAN: " + host.ActiveWan;
                    }
                }
                catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverNetworkAndWanInfra", error); }
            }

            snap.Infra.Add(new InfraResult
            {
                Status = nicStatus,
                Component = "Network & Internet",
                Summary = wanNote,
                Details = nicLines.Count > 0 ? string.Join(" | ", nicLines.ToArray()) : "No physical NICs"
            });

            if (cfg != null && cfg.MonthlyDataCapGb > 0)
            {
                DataUsageSummary du = DataUsageTracker.GetSummary();
                double monthGb = (du.MonthDownBytes + du.MonthUpBytes) / 1073741824.0;
                double pctCap = (monthGb / cfg.MonthlyDataCapGb) * 100.0;
                StatusLevel capSt = pctCap >= 100.0 ? StatusLevel.CRIT : (pctCap >= 85.0 ? StatusLevel.WARN : StatusLevel.OK);
                snap.Infra.Add(new InfraResult
                {
                    Status = capSt,
                    Component = "Monthly Data Quota",
                    Summary = string.Format("{0:F2} / {1:F0} GB ({2:F0}%)", monthGb, cfg.MonthlyDataCapGb, pctCap),
                    Details = string.Format("Today: {0} | Month DL: {1} | UL: {2}",
                        DataUsageTracker.FormatBytes(du.TodayDownBytes + du.TodayUpBytes),
                        DataUsageTracker.FormatBytes(du.MonthDownBytes),
                        DataUsageTracker.FormatBytes(du.MonthUpBytes))
                });
            }
        }

        private static void DiscoverAutoStartServicesWatchInfra(MonitorSnapshot snap, MonitorConfig cfg,
            Dictionary<string, ServiceController> serviceMap)
        {
            HashSet<string> ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (cfg.IgnoredAutoServices != null)
            {
                foreach (string s in cfg.IgnoredAutoServices)
                    if (!string.IsNullOrEmpty(s)) ignored.Add(s.Trim());
            }

            List<string> stoppedAuto = new List<string>();
            int totalAuto = 0;

            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Name, State, StartMode, DelayedAutoStart FROM Win32_Service WHERE StartMode = 'Auto'"))
                {
                    foreach (ManagementObject mo in s.Get())
                    {
                        totalAuto++;
                        string name = mo["Name"] != null ? mo["Name"].ToString() : "";
                        string state = mo["State"] != null ? mo["State"].ToString() : "";
                        bool delayed = mo["DelayedAutoStart"] != null && Convert.ToBoolean(mo["DelayedAutoStart"]);

                        if (string.Equals(state, "Running", StringComparison.OrdinalIgnoreCase)) continue;
                        if (IsServiceIgnored(name, ignored)) continue;
                        if (delayed) continue; // Delayed auto-start services may legitimately sleep or wait

                        stoppedAuto.Add(string.Format("{0} ({1})", name, state));
                    }
                }
            }
            catch (Exception error) { DiagnosticLog.Record("AutoDiscovery.DiscoverAutoStartServicesWatchInfra", error); }

            snap.Infra.Add(new InfraResult
            {
                Status = stoppedAuto.Count > 0 ? StatusLevel.WARN : StatusLevel.OK,
                Component = "Auto-Start Services Watch",
                Summary = stoppedAuto.Count > 0
                    ? string.Format("{0} Auto Service(s) Stopped", stoppedAuto.Count)
                    : string.Format("All {0} Auto Services Healthy", totalAuto),
                Details = stoppedAuto.Count > 0
                    ? string.Join(", ", stoppedAuto.ToArray())
                    : "0 unexpected stopped automatic services"
            });
        }

        private static bool IsServiceIgnored(string name, HashSet<string> ignored)
        {
            if (ignored.Contains(name)) return true;
            if (name.IndexOf('_') > 0)
            {
                string prefix = name.Substring(0, name.IndexOf('_'));
                if (ignored.Contains(prefix)) return true;
            }
            foreach (string pat in ignored)
            {
                if (pat.EndsWith("*") && pat.Length > 1)
                {
                    string pref = pat.Substring(0, pat.Length - 1);
                    if (name.StartsWith(pref, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            return false;
        }
    }
}
