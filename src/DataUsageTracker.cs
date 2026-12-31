using System;
using System.Collections.Generic;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Web.Script.Serialization;

namespace MSServerMonitor
{
    public class DailyUsageRecord
    {
        public string Date { get; set; } // yyyy-MM-dd
        public long DownloadBytes { get; set; }
        public long UploadBytes { get; set; }
        public double PeakMbps { get; set; }
    }

    public class UsageStore
    {
        public Dictionary<string, long> LastRawRx { get; set; }
        public Dictionary<string, long> LastRawTx { get; set; }
        public List<DailyUsageRecord> DailyHistory { get; set; }

        public UsageStore()
        {
            LastRawRx = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            LastRawTx = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            DailyHistory = new List<DailyUsageRecord>();
        }
    }

    public class AdapterUsageRow
    {
        public string Name { get; set; }
        public string Status { get; set; }
        public string IpAddress { get; set; }
        public string LinkSpeed { get; set; }
        public double DownMbps { get; set; }
        public double UpMbps { get; set; }
        public long SessionDownBytes { get; set; }
        public long SessionUpBytes { get; set; }
    }

    public class DataUsageSummary
    {
        public long TodayDownBytes { get; set; }
        public long TodayUpBytes { get; set; }
        public long MonthDownBytes { get; set; }
        public long MonthUpBytes { get; set; }
        public long SessionDownBytes { get; set; }
        public long SessionUpBytes { get; set; }
        public double LiveDownMbps { get; set; }
        public double LiveUpMbps { get; set; }
        public List<AdapterUsageRow> Adapters { get; set; }
        public List<DailyUsageRecord> History { get; set; }

        public DataUsageSummary()
        {
            Adapters = new List<AdapterUsageRow>();
            History = new List<DailyUsageRecord>();
        }
    }

    public static class DataUsageTracker
    {
        private static readonly object _lock = new object();
        private static UsageStore _store;
        private static string _usagePath;
        private static DateTime _lastSampleTime = DateTime.MinValue;
        private static DateTime _lastSaveTime = DateTime.MinValue;

        private static Dictionary<string, long> _sessionRx = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, long> _sessionTx = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, double> _liveDownMbps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, double> _liveUpMbps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        private static List<AdapterUsageRow> _lastAdapters = new List<AdapterUsageRow>();

        public static void Initialize(string dataDir)
        {
            lock (_lock)
            {
                _usagePath = Path.Combine(dataDir, "usage.json");
                _store = LoadStore(_usagePath);
            }
        }

        private static UsageStore LoadStore(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                try
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    js.MaxJsonLength = int.MaxValue;
                    UsageStore loaded = js.Deserialize<UsageStore>(File.ReadAllText(path));
                    if (loaded != null)
                    {
                        if (loaded.LastRawRx == null) loaded.LastRawRx = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                        if (loaded.LastRawTx == null) loaded.LastRawTx = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                        if (loaded.DailyHistory == null) loaded.DailyHistory = new List<DailyUsageRecord>();
                        return loaded;
                    }
                }
                catch { }
            }
            return new UsageStore();
        }

        public static void SaveNow()
        {
            lock (_lock)
            {
                if (_store == null || string.IsNullOrEmpty(_usagePath)) return;
                try
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    js.MaxJsonLength = int.MaxValue;
                    File.WriteAllText(_usagePath, JsonPrettyHelper.FormatJson(js.Serialize(_store)));
                    _lastSaveTime = DateTime.UtcNow;
                }
                catch { }
            }
        }

        public static DataUsageSummary Sample(HostSummary host)
        {
            lock (_lock)
            {
                if (_store == null) _store = new UsageStore();

                DateTime nowUtc = DateTime.UtcNow;
                double elapsedSec = _lastSampleTime != DateTime.MinValue ? (nowUtc - _lastSampleTime).TotalSeconds : 0;
                _lastSampleTime = nowUtc;

                string todayKey = DateTime.Today.ToString("yyyy-MM-dd");
                DailyUsageRecord todayRec = GetOrCreateDaily(_store, todayKey);

                double totalDownMbps = 0;
                double totalUpMbps = 0;
                List<AdapterUsageRow> adapters = new List<AdapterUsageRow>();

                try
                {
                    foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                            ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                        string descLow = (ni.Name + " " + ni.Description).ToLowerInvariant();
                        if (descLow.Contains("vmware") || descLow.Contains("virtualbox") ||
                            descLow.Contains("hyper-v") || descLow.Contains("bluetooth") ||
                            descLow.Contains("wi-fi direct")) continue;

                        IPInterfaceStatistics stats = ni.GetIPStatistics();
                        long rx = stats.BytesReceived;
                        long tx = stats.BytesSent;
                        string key = ni.Id;

                        long prevRx = _store.LastRawRx.ContainsKey(key) ? _store.LastRawRx[key] : rx;
                        long prevTx = _store.LastRawTx.ContainsKey(key) ? _store.LastRawTx[key] : tx;

                        long dRx = rx >= prevRx ? (rx - prevRx) : rx;
                        long dTx = tx >= prevTx ? (tx - prevTx) : tx;

                        _store.LastRawRx[key] = rx;
                        _store.LastRawTx[key] = tx;

                        if (!_sessionRx.ContainsKey(key)) _sessionRx[key] = 0;
                        if (!_sessionTx.ContainsKey(key)) _sessionTx[key] = 0;
                        _sessionRx[key] += dRx;
                        _sessionTx[key] += dTx;

                        todayRec.DownloadBytes += dRx;
                        todayRec.UploadBytes += dTx;

                        double downMbps = (elapsedSec > 0.2) ? (dRx * 8.0 / elapsedSec / 1000000.0) : 0;
                        double upMbps = (elapsedSec > 0.2) ? (dTx * 8.0 / elapsedSec / 1000000.0) : 0;
                        _liveDownMbps[key] = downMbps;
                        _liveUpMbps[key] = upMbps;

                        if (ni.OperationalStatus == OperationalStatus.Up)
                        {
                            totalDownMbps += downMbps;
                            totalUpMbps += upMbps;
                        }

                        string ipStr = "-";
                        foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                        {
                            if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                            {
                                ipStr = ua.Address.ToString();
                                break;
                            }
                        }

                        adapters.Add(new AdapterUsageRow
                        {
                            Name = ni.Name,
                            Status = ni.OperationalStatus == OperationalStatus.Up ? "Up" : "Down",
                            IpAddress = ipStr,
                            LinkSpeed = ni.Speed > 0 ? ((ni.Speed / 1000000L) + " Mbps") : "-",
                            DownMbps = Math.Round(downMbps, 2),
                            UpMbps = Math.Round(upMbps, 2),
                            SessionDownBytes = _sessionRx[key],
                            SessionUpBytes = _sessionTx[key]
                        });
                    }
                }
                catch { }

                double combinedMbps = totalDownMbps + totalUpMbps;
                if (combinedMbps > todayRec.PeakMbps) todayRec.PeakMbps = Math.Round(combinedMbps, 2);

                if (host != null)
                {
                    host.NetDownMbps = Math.Round(totalDownMbps, 2);
                    host.NetUpMbps = Math.Round(totalUpMbps, 2);
                    host.NetMbps = Math.Round(combinedMbps, 2);
                }

                _lastAdapters = adapters;

                if (_lastSaveTime == DateTime.MinValue || (nowUtc - _lastSaveTime).TotalSeconds >= 30)
                {
                    SaveNow();
                }

                return BuildSummaryLocked();
            }
        }

        public static DataUsageSummary GetSummary()
        {
            lock (_lock)
            {
                if (_store == null) _store = new UsageStore();
                return BuildSummaryLocked();
            }
        }

        public static void ResetToday()
        {
            lock (_lock)
            {
                if (_store == null) return;
                string todayKey = DateTime.Today.ToString("yyyy-MM-dd");
                DailyUsageRecord rec = GetOrCreateDaily(_store, todayKey);
                rec.DownloadBytes = 0;
                rec.UploadBytes = 0;
                rec.PeakMbps = 0;
                SaveNow();
            }
        }

        private static DataUsageSummary BuildSummaryLocked()
        {
            DataUsageSummary sum = new DataUsageSummary();
            string todayKey = DateTime.Today.ToString("yyyy-MM-dd");
            string monthPrefix = DateTime.Today.ToString("yyyy-MM-");

            foreach (DailyUsageRecord r in _store.DailyHistory)
            {
                if (r.Date == todayKey)
                {
                    sum.TodayDownBytes = r.DownloadBytes;
                    sum.TodayUpBytes = r.UploadBytes;
                }
                if (r.Date != null && r.Date.StartsWith(monthPrefix))
                {
                    sum.MonthDownBytes += r.DownloadBytes;
                    sum.MonthUpBytes += r.UploadBytes;
                }
            }

            foreach (long v in _sessionRx.Values) sum.SessionDownBytes += v;
            foreach (long v in _sessionTx.Values) sum.SessionUpBytes += v;

            foreach (AdapterUsageRow a in _lastAdapters)
            {
                if (a.Status == "Up")
                {
                    sum.LiveDownMbps += a.DownMbps;
                    sum.LiveUpMbps += a.UpMbps;
                }
            }
            sum.LiveDownMbps = Math.Round(sum.LiveDownMbps, 2);
            sum.LiveUpMbps = Math.Round(sum.LiveUpMbps, 2);
            sum.Adapters = new List<AdapterUsageRow>(_lastAdapters);

            List<DailyUsageRecord> hist = new List<DailyUsageRecord>(_store.DailyHistory);
            hist.Sort(delegate(DailyUsageRecord a, DailyUsageRecord b) { return string.Compare(b.Date, a.Date, StringComparison.Ordinal); });
            sum.History = hist;
            return sum;
        }

        private static DailyUsageRecord GetOrCreateDaily(UsageStore store, string dateKey)
        {
            foreach (DailyUsageRecord r in store.DailyHistory)
            {
                if (r.Date == dateKey) return r;
            }
            DailyUsageRecord created = new DailyUsageRecord { Date = dateKey };
            store.DailyHistory.Add(created);
            if (store.DailyHistory.Count > 60)
            {
                store.DailyHistory.Sort(delegate(DailyUsageRecord a, DailyUsageRecord b) { return string.Compare(a.Date, b.Date, StringComparison.Ordinal); });
                while (store.DailyHistory.Count > 60) store.DailyHistory.RemoveAt(0);
            }
            return created;
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) bytes = 0;
            double b = bytes;
            if (b >= 1073741824.0) return string.Format("{0:F2} GB", b / 1073741824.0);
            if (b >= 1048576.0) return string.Format("{0:F1} MB", b / 1048576.0);
            if (b >= 1024.0) return string.Format("{0:F0} KB", b / 1024.0);
            return string.Format("{0} B", bytes);
        }
    }
}
