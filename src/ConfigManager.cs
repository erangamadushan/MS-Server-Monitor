using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace MSServerMonitor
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
                "MS Server Monitor");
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
                    "MS Server Monitor");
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
                        if (string.IsNullOrEmpty(loaded.AcronisDcUrl)) loaded.AcronisDcUrl = "https://in01-cloud.acronis.com";
                        if (loaded.AcronisClientId == null) loaded.AcronisClientId = "";
                        if (loaded.AcronisEncryptedSecret == null) loaded.AcronisEncryptedSecret = "";
                        if (loaded.AcronisQuotaGb <= 0) loaded.AcronisQuotaGb = 120;
                        if (loaded.IgnoredAutoServices == null) loaded.IgnoredAutoServices = cfg.IgnoredAutoServices;
                        if (loaded.Services == null) loaded.Services = new List<ServiceEntry>();
                        if (loaded.Routers == null) loaded.Routers = new List<RouterProfile>();
                        if (loaded.LocalBlockedIps == null) loaded.LocalBlockedIps = new List<string>();
                        if (loaded.DeviceAliases == null) loaded.DeviceAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        return loaded;
                    }
                }
                catch (Exception ex)
                {
                    DiagnosticLog.Record("Config.Load", ex);
                    // Preserve an unreadable configuration before creating defaults.
                    try { File.Copy(configPath, configPath + ".invalid-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"), false); }
                    catch (Exception backupError) { DiagnosticLog.Record("Config.Backup", backupError); return cfg; }
                }
            }

            // First-run migration: if legacy ServiceMonitor config exists, import custom entries
            TryImportLegacyConfig(cfg);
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
                string temp = configPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, pretty);
                    if (File.Exists(configPath)) File.Replace(temp, configPath, null);
                    else File.Move(temp, configPath);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            catch (Exception ex) { DiagnosticLog.Record("Config.Save", ex); }
        }

        private static void TryImportLegacyConfig(MonitorConfig cfg)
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

        public static string ProtectSecret(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(plain);
                byte[] enc = ProtectedData.Protect(data, null, DataProtectionScope.LocalMachine);
                return "DPAPI:" + Convert.ToBase64String(enc);
            }
            catch
            {
                try
                {
                    byte[] data = Encoding.UTF8.GetBytes(plain);
                    byte[] enc = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
                    return "DPAPIU:" + Convert.ToBase64String(enc);
                }
                catch { return ""; }
            }
        }

        public static string UnprotectSecret(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return "";
            try
            {
                if (stored.StartsWith("DPAPI:"))
                {
                    byte[] enc = Convert.FromBase64String(stored.Substring(6));
                    return Encoding.UTF8.GetString(ProtectedData.Unprotect(enc, null, DataProtectionScope.LocalMachine));
                }
                if (stored.StartsWith("DPAPIU:"))
                {
                    byte[] enc = Convert.FromBase64String(stored.Substring(7));
                    return Encoding.UTF8.GetString(ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser));
                }
                return stored;
            }
            catch { return ""; }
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
