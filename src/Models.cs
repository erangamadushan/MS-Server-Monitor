using System;
using System.Collections.Generic;
using System.Text;

namespace MSServerMonitor
{
    public static class AppInfo
    {
        public const string Version = "2.9.5";
        public const string RepoSlug = "erangamadushan/MS-Server-Monitor";
    }

    public enum StatusLevel
    {
        OK = 0,
        INFO = 1,
        WARN = 2,
        CRIT = 3
    }

    public class ServiceEntry
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string ProbeType { get; set; } // TCP, HTTP, DNS, PORT, SERVICE, EXPIRY
        public string Target { get; set; }
        public int Port { get; set; }
        public string ExpiryDate { get; set; } // yyyy-MM-dd or "Perpetual" or ""
        public int WarnDays { get; set; }
        public int CritDays { get; set; }
        public int CycleDays { get; set; }
        public string Notes { get; set; }
        public bool Enabled { get; set; }
        public bool AutoDiscovered { get; set; }

        public ServiceEntry()
        {
            Id = Guid.NewGuid().ToString("N").Substring(0, 8);
            Category = "Custom";
            ProbeType = "TCP";
            WarnDays = 14;
            CritDays = 5;
            CycleDays = 30;
            Enabled = true;
            Notes = "";
            ExpiryDate = "";
            Target = "";
        }

        public ServiceEntry Clone()
        {
            return new ServiceEntry
            {
                Id = this.Id,
                Name = this.Name,
                Category = this.Category,
                ProbeType = this.ProbeType,
                Target = this.Target,
                Port = this.Port,
                ExpiryDate = this.ExpiryDate,
                WarnDays = this.WarnDays,
                CritDays = this.CritDays,
                CycleDays = this.CycleDays,
                Notes = this.Notes,
                Enabled = this.Enabled,
                AutoDiscovered = this.AutoDiscovered
            };
        }
    }

    public class MonitorConfig
    {
        public int RefreshIntervalSeconds { get; set; }
        public bool EnableTrayNotifications { get; set; }
        public bool MinimizeToTrayOnClose { get; set; }
        public int TcpTimeoutMs { get; set; }
        public int HttpTimeoutMs { get; set; }
        public int DiskWarnPercentFree { get; set; }
        public int DiskCritPercentFree { get; set; }
        public int CertWarnDays { get; set; }
        public int CertCritDays { get; set; }
        public double MonthlyDataCapGb { get; set; }
        public string AcronisDcUrl { get; set; }
        public string AcronisClientId { get; set; }
        public string AcronisEncryptedSecret { get; set; }
        public double AcronisQuotaGb { get; set; }
        public List<string> IgnoredAutoServices { get; set; }
        public List<ServiceEntry> Services { get; set; }
        public List<RouterProfile> Routers { get; set; }
        public List<string> LocalBlockedIps { get; set; }
        public Dictionary<string, string> DeviceAliases { get; set; }

        public MonitorConfig()
        {
            RefreshIntervalSeconds = 60;
            EnableTrayNotifications = true;
            MinimizeToTrayOnClose = true;
            TcpTimeoutMs = 3000;
            HttpTimeoutMs = 6000;
            DiskWarnPercentFree = 15;
            DiskCritPercentFree = 8;
            CertWarnDays = 14;
            CertCritDays = 5;
            AcronisDcUrl = "https://in01-cloud.acronis.com";
            AcronisClientId = "";
            AcronisEncryptedSecret = "";
            AcronisQuotaGb = 120;
            IgnoredAutoServices = new List<string>
            {
                "sppsvc", "MapsBroker", "gpsvc", "WbioSrvc", "CDPSvc", "CDPUserSvc",
                "ClipSVC", "RemoteRegistry", "SysMain", "ShellHWDetection", "TrustedInstaller",
                "DoSvc", "UsoSvc", "WaaSMedicSvc", "BITS", "wuauserv", "edgeupdate*",
                "gupdate*", "GoogleUpdater*", "ClickToRunSvc",
                "dbupdate*", "clr_optimization*", "tiledatamodelsvc", "OneSyncSvc",
                "WpnUserService", "cbdhsvc", "wisvc", "dmwappushservice", "diagnosticshub.standardcollector.service"
            };
            Services = new List<ServiceEntry>();
            Routers = new List<RouterProfile>();
            LocalBlockedIps = new List<string>();
            DeviceAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public class RouterProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string GatewayIp { get; set; }
        public string PortalUrl { get; set; }
        public string RouterType { get; set; } // Universal, MikroTik, Huawei, WebPortal
        public string Username { get; set; }
        public string EncryptedPassword { get; set; }
        public bool AllowInsecureHttp { get; set; }
        public string SubnetCidr { get; set; } // Optional e.g. 192.168.1.0/24

        public RouterProfile()
        {
            Id = Guid.NewGuid().ToString("N").Substring(0, 8);
            Name = "Default Router";
            RouterType = "Universal";
            Username = "admin";
            EncryptedPassword = "";
            SubnetCidr = "";
        }

        public RouterProfile Clone()
        {
            return new RouterProfile
            {
                Id = this.Id,
                Name = this.Name,
                GatewayIp = this.GatewayIp,
                PortalUrl = this.PortalUrl,
                RouterType = this.RouterType,
                Username = this.Username,
                EncryptedPassword = this.EncryptedPassword,
                AllowInsecureHttp = this.AllowInsecureHttp,
                SubnetCidr = this.SubnetCidr
            };
        }
    }

    public class LanDevice
    {
        public string IpAddress { get; set; }
        public string MacAddress { get; set; }
        public string Hostname { get; set; }
        public string Vendor { get; set; }
        public string ConnectionType { get; set; } // Gateway, This Host, LAN / Ethernet, Wi-Fi
        public string LatencyMs { get; set; }
        public string Status { get; set; } // Online, Blocked, Offline
        public string Source { get; set; } // ARP, Router API, DHCP
        public bool IsBlocked { get; set; }
        public bool IsGateway { get; set; }
        public bool IsLocalHost { get; set; }
        public string RouterRuleId { get; set; }
        public long DownloadBytes { get; set; }
        public long UploadBytes { get; set; }
        public string LiveRate { get; set; }
        public List<int> OpenPorts { get; set; }
        public string OpenPortsSummary { get; set; }

        public LanDevice()
        {
            OpenPorts = new List<int>();
            OpenPortsSummary = "-";
        }
    }

    public class TrackedResult
    {
        public string Id { get; set; }
        public StatusLevel Status { get; set; }
        public string Category { get; set; }
        public string Name { get; set; }
        public string TargetDisplay { get; set; }
        public string ProbeStatus { get; set; }
        public string ExpiryDisplay { get; set; }
        public string DaysLeftDisplay { get; set; }
        public string Notes { get; set; }
        public bool IsEditable { get; set; }
        public ServiceEntry SourceEntry { get; set; }
    }

    public class InfraResult
    {
        public StatusLevel Status { get; set; }
        public string Component { get; set; }
        public string Summary { get; set; }
        public string Details { get; set; }
    }

    public class HostSummary
    {
        public string Hostname { get; set; }
        public string DomainOrWorkgroup { get; set; }
        public string OsName { get; set; }
        public string Uptime { get; set; }
        public string CpuUsage { get; set; }
        public double CpuPercent { get; set; }
        public string RamUsage { get; set; }
        public double RamPercent { get; set; }
        public double DiskPercent { get; set; }
        public double DiskIoPercent { get; set; }
        public double NetMbps { get; set; }
        public double NetDownMbps { get; set; }
        public double NetUpMbps { get; set; }
        public double InternetLatencyMs { get; set; }
        public string LocalIps { get; set; }
        public string ActiveWan { get; set; }
    }

    public class TelemetrySample
    {
        public DateTime Time { get; set; }
        public double CpuPercent { get; set; }
        public double RamPercent { get; set; }
        public double DiskPercent { get; set; }
        public double LatencyMs { get; set; }
        public double NetMbps { get; set; }
    }

    public class ActivityLogEntry
    {
        public DateTime Time { get; set; }
        public StatusLevel Level { get; set; }
        public string Source { get; set; }
        public string Message { get; set; }
    }

    public class MonitorSnapshot
    {
        public DateTime Timestamp { get; set; }
        public HostSummary Host { get; set; }
        public List<TrackedResult> Tracked { get; set; }
        public List<InfraResult> Infra { get; set; }
        public int OkCount { get; set; }
        public int WarnCount { get; set; }
        public int CritCount { get; set; }
        public int InfoCount { get; set; }

        public MonitorSnapshot()
        {
            Timestamp = DateTime.Now;
            Host = new HostSummary();
            Tracked = new List<TrackedResult>();
            Infra = new List<InfraResult>();
        }
    }

    public static class JsonPrettyHelper
    {
        public static string FormatJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return "{}";
            StringBuilder sb = new StringBuilder();
            bool inQuotes = false;
            int indent = 0;
            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (ch == '"' && !IsEscaped(json, i))
                {
                    inQuotes = !inQuotes;
                    sb.Append(ch);
                    continue;
                }
                if (inQuotes)
                {
                    sb.Append(ch);
                    continue;
                }
                if (ch == '{' || ch == '[')
                {
                    sb.Append(ch);
                    sb.AppendLine();
                    indent++;
                    AppendIndent(sb, indent);
                }
                else if (ch == '}' || ch == ']')
                {
                    sb.AppendLine();
                    indent = Math.Max(0, indent - 1);
                    AppendIndent(sb, indent);
                    sb.Append(ch);
                }
                else if (ch == ',')
                {
                    sb.Append(ch);
                    sb.AppendLine();
                    AppendIndent(sb, indent);
                }
                else if (ch == ':')
                {
                    sb.Append(": ");
                }
                else if (!char.IsWhiteSpace(ch))
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }

        private static bool IsEscaped(string text, int index)
        {
            int slashes = 0;
            for (int i = index - 1; i >= 0 && text[i] == '\\'; i--) slashes++;
            return (slashes % 2) != 0;
        }

        private static void AppendIndent(StringBuilder sb, int indent)
        {
            for (int i = 0; i < indent; i++)
                sb.Append("  ");
        }
    }
}
