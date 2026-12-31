using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace SVGServerMonitor
{
    public static class ConfigManager
    {
        public static string GetDataDirectory(bool portableMode)
        {
            if (portableMode)
            {
                return AppDomain.CurrentDomain.BaseDirectory;
            }

            string programData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "SVG Server Monitor");
            try
            {
                if (!Directory.Exists(programData))
                    Directory.CreateDirectory(programData);
                string probeFile = Path.Combine(programData, ".write_test");
                File.WriteAllText(probeFile, "ok");
                File.Delete(probeFile);
                return programData;
            }
            catch
            {
                string localData = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SVG Server Monitor");
                if (!Directory.Exists(localData))
                    Directory.CreateDirectory(localData);
                return localData;
            }
        }

        public static string GetConfigPath(bool portableMode)
        {
            return Path.Combine(GetDataDirectory(portableMode), "config.json");
        }

        public static MonitorConfig Load(string configPath)
        {
            MonitorConfig cfg = new MonitorConfig();
            if (File.Exists(configPath))
            {
                try
                {
                    string raw = File.ReadAllText(configPath);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    MonitorConfig loaded = js.Deserialize<MonitorConfig>(raw);
                    if (loaded != null)
                    {
                        if (loaded.RefreshIntervalSeconds <= 0) loaded.RefreshIntervalSeconds = 60;
                        if (loaded.TcpTimeoutMs <= 0) loaded.TcpTimeoutMs = 3000;
                        if (loaded.HttpTimeoutMs <= 0) loaded.HttpTimeoutMs = 6000;
                        if (loaded.DiskWarnPercentFree <= 0) loaded.DiskWarnPercentFree = 15;
                        if (loaded.DiskCritPercentFree <= 0) loaded.DiskCritPercentFree = 8;
                        if (loaded.CertWarnDays <= 0) loaded.CertWarnDays = 14;
                        if (loaded.CertCritDays <= 0) loaded.CertCritDays = 5;
                        if (loaded.IgnoredAutoServices == null) loaded.IgnoredAutoServices = cfg.IgnoredAutoServices;
                        if (loaded.Services == null) loaded.Services = new List<ServiceEntry>();
                        return loaded;
                    }
                }
                catch
                {
                }
            }

            // First-run migration: if legacy SVG-SERVER config exists, import custom entries
            TryImportLegacySvgConfig(cfg);
            Save(configPath, cfg);
            return cfg;
        }

        public static void Save(string configPath, MonitorConfig cfg)
        {
            try
            {
                string dir = Path.GetDirectoryName(configPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = int.MaxValue;
                string raw = js.Serialize(cfg);
                string pretty = JsonPrettyHelper.FormatJson(raw);
                File.WriteAllText(configPath, pretty);
            }
            catch
            {
            }
        }

        private static void TryImportLegacySvgConfig(MonitorConfig cfg)
        {
            string legacyPath = @"C:\Scripts\ServiceMonitor\services-config.json";
            if (!File.Exists(legacyPath)) return;

            try
            {
                string raw = File.ReadAllText(legacyPath);
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> root = js.DeserializeObject(raw) as Dictionary<string, object>;
                if (root == null) return;

                object servicesObj = null;
                if (root.ContainsKey("Services")) servicesObj = root["Services"];
                else if (root.ContainsKey("services")) servicesObj = root["services"];

                object[] items = servicesObj as object[];
                if (items == null) return;

                foreach (object itemObj in items)
                {
                    Dictionary<string, object> dict = itemObj as Dictionary<string, object>;
                    if (dict == null) continue;

                    ServiceEntry entry = new ServiceEntry();
                    entry.Id = GetStr(dict, "Id", entry.Id);
                    entry.Name = GetStr(dict, "Name", "");
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    entry.Category = GetStr(dict, "Category", "Imported");
                    entry.ProbeType = GetStr(dict, "ProbeType", "NONE").ToUpperInvariant();
                    if (entry.ProbeType == "NONE" || entry.ProbeType == "") entry.ProbeType = "EXPIRY";
                    entry.Target = GetStr(dict, "Target", "");
                    entry.Port = GetInt(dict, "Port", 0);
                    entry.ExpiryDate = GetStr(dict, "ExpiryDate", "");
                    entry.WarnDays = GetInt(dict, "WarnDays", 14);
                    entry.CritDays = GetInt(dict, "CritDays", 5);
                    entry.CycleDays = GetInt(dict, "CycleDays", 30);
                    entry.Notes = GetStr(dict, "Notes", "");
                    entry.Enabled = true;

                    cfg.Services.Add(entry);
                }
            }
            catch
            {
            }
        }

        private static string GetStr(Dictionary<string, object> d, string key, string def)
        {
            if (d.ContainsKey(key) && d[key] != null) return d[key].ToString();
            return def;
        }

        private static int GetInt(Dictionary<string, object> d, string key, int def)
        {
            if (d.ContainsKey(key) && d[key] != null)
            {
                int v;
                if (int.TryParse(d[key].ToString(), out v)) return v;
            }
            return def;
        }
    }
}
