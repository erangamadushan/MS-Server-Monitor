using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace MSServerMonitor
{
    public static class RouterManager
    {
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern int SendARP(uint DestIP, uint SrcIP, byte[] pMacAddr, ref int PhyAddrLen);

        private static readonly Dictionary<string, string> OuiVendors = BuildOuiTable();

        public static void EnsureDefaultRouters(MonitorConfig cfg, string configPath)
        {
            if (cfg.Routers == null) cfg.Routers = new List<RouterProfile>();
            if (cfg.Routers.Count > 0) return;

            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    string nl = (ni.Name + " " + ni.Description).ToLowerInvariant();
                    if (nl.Contains("radmin") || nl.Contains("vmware") || nl.Contains("virtualbox") ||
                        nl.Contains("tailscale") || nl.Contains("zerotier") || nl.Contains("hyper-v") ||
                        nl.Contains("tap-windows") || nl.Contains("vpn")) continue;
                    foreach (GatewayIPAddressInformation gw in ni.GetIPProperties().GatewayAddresses)
                    {
                        if (gw.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = gw.Address.ToString();
                        if (ip == "0.0.0.0") continue;

                        RouterProfile rp = new RouterProfile();
                        rp.Name = string.Format("Gateway ({0})", ni.Name);
                        rp.GatewayIp = ip;
                        rp.PortalUrl = "http://" + ip;
                        rp.RouterType = "Universal";
                        cfg.Routers.Add(rp);
                    }
                }
                if (cfg.Routers.Count > 0 && !string.IsNullOrEmpty(configPath))
                    ConfigManager.Save(configPath, cfg);
            }
            catch { }
        }

        public static List<LanDevice> ScanRouterNetwork(RouterProfile router, MonitorConfig cfg)
        {
            Dictionary<string, LanDevice> devices = new Dictionary<string, LanDevice>(StringComparer.OrdinalIgnoreCase);
            string gatewayIp = router != null ? (router.GatewayIp ?? "").Trim() : "";

            // 1. Add local machine NICs on this subnet
            Dictionary<string, string> localIpToMac = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            NetworkRange range = ResolveRange(router);

            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    string mac = FormatMac(ni.GetPhysicalAddress().GetAddressBytes());
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        localIpToMac[ip] = mac;
                        if (range.Contains(ip))
                        {
                            LanDevice selfDev = new LanDevice();
                            selfDev.IpAddress = ip;
                            selfDev.MacAddress = string.IsNullOrEmpty(mac) ? "-" : mac;
                            selfDev.Hostname = Environment.MachineName;
                            selfDev.Vendor = LookupVendor(selfDev.MacAddress);
                            selfDev.ConnectionType = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "This Host (Wi-Fi)" : "This Host (LAN)";
                            selfDev.LatencyMs = "0 ms";
                            selfDev.Status = "Online";
                            selfDev.Source = "Local NIC";
                            selfDev.IsLocalHost = true;
                            DataUsageSummary duSelf = DataUsageTracker.GetSummary();
                            selfDev.DownloadBytes = duSelf.TodayDownBytes;
                            selfDev.UploadBytes = duSelf.TodayUpBytes;
                            devices[ip] = selfDev;
                        }
                    }
                }
            }
            catch { }

            // 2. Parallel ARP + Ping sweep across /24 using 128 bounded worker threads
            if (range.Count > 0)
            {
                object sync = new object();
                int nextHost = 0;
                int workerCount = 128;
                Thread[] workers = new Thread[workerCount];

                for (int w = 0; w < workerCount; w++)
                {
                    workers[w] = new Thread(delegate()
                    {
                        while (true)
                        {
                            int hostNum = Interlocked.Increment(ref nextHost);
                            if (hostNum > range.Count) break;
                            try
                            {
                                string targetIp = range.AddressAt(hostNum - 1);
                                if (localIpToMac.ContainsKey(targetIp)) continue;

                                string mac = ArpResolve(targetIp);
                                long rtt = -1;
                                if (string.IsNullOrEmpty(mac))
                                {
                                    rtt = QuickPing(targetIp, 100);
                                    if (rtt >= 0) mac = ArpResolve(targetIp);
                                }
                                else
                                {
                                    rtt = QuickPing(targetIp, 100);
                                }

                                if (!string.IsNullOrEmpty(mac) || rtt >= 0 || string.Equals(targetIp, gatewayIp, StringComparison.OrdinalIgnoreCase))
                                {
                                    string hostName = ResolveHostnameFast(targetIp);
                                    bool isGw = string.Equals(targetIp, gatewayIp, StringComparison.OrdinalIgnoreCase);

                                    LanDevice d = new LanDevice();
                                    d.IpAddress = targetIp;
                                    d.MacAddress = string.IsNullOrEmpty(mac) ? "-" : mac;
                                    d.Hostname = string.IsNullOrEmpty(hostName) ? (isGw ? "Router / Gateway" : "-") : hostName;
                                    d.Vendor = LookupVendor(d.MacAddress);
                                    d.ConnectionType = isGw ? "Router / Gateway" : "LAN / Ethernet";
                                    d.LatencyMs = rtt >= 0 ? (rtt + " ms") : "ARP";
                                    d.Status = "Online";
                                    d.Source = "LAN ARP";
                                    d.IsGateway = isGw;

                                    lock (sync)
                                    {
                                        devices[targetIp] = d;
                                    }
                                }
                            }
                            catch { }
                        }
                    });
                    workers[w].IsBackground = true;
                    workers[w].Start();
                }

                for (int w = 0; w < workerCount; w++)
                {
                    try { workers[w].Join(); } catch { }
                }
            }

            // 3. Merge Router API data if MikroTik, HuaweiONT, Huawei, or OpenWrt
            if (router != null)
            {
                if (string.Equals(router.RouterType, "MikroTik", StringComparison.OrdinalIgnoreCase))
                    MergeMikroTikDevices(router, devices);
                else if (string.Equals(router.RouterType, "HuaweiONT", StringComparison.OrdinalIgnoreCase))
                    MergeHuaweiOntDevices(router, devices);
                else if (string.Equals(router.RouterType, "Huawei", StringComparison.OrdinalIgnoreCase))
                    MergeHuaweiDevices(router, devices);
                else if (string.Equals(router.RouterType, "OpenWrt", StringComparison.OrdinalIgnoreCase))
                    MergeOpenWrtDevices(router, devices);
            }

            // 4. Mark locally firewalled / blocked IPs
            HashSet<string> blockedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (cfg != null && cfg.LocalBlockedIps != null)
            {
                foreach (string bip in cfg.LocalBlockedIps) blockedSet.Add(bip);
            }
            foreach (LanDevice d in devices.Values)
            {
                if (blockedSet.Contains(d.IpAddress) || (!string.IsNullOrEmpty(d.MacAddress) && blockedSet.Contains(d.MacAddress)))
                {
                    d.IsBlocked = true;
                    d.Status = "Blocked";
                }
                if (cfg != null && cfg.DeviceAliases != null && !string.IsNullOrEmpty(d.MacAddress) &&
                    cfg.DeviceAliases.ContainsKey(d.MacAddress))
                {
                    string alias = cfg.DeviceAliases[d.MacAddress];
                    if (!string.IsNullOrEmpty(alias)) d.Hostname = alias;
                }
                if (string.IsNullOrWhiteSpace(d.Hostname)) d.Hostname = "-";
            }

            // 5. Fast parallel common TCP port scan on every discovered IP
            ScanDevicesCommonPorts(devices.Values, cfg);

            List<LanDevice> list = new List<LanDevice>(devices.Values);
            list.Sort(delegate(LanDevice a, LanDevice b)
            {
                if (a.IsGateway != b.IsGateway) return a.IsGateway ? -1 : 1;
                if (a.IsLocalHost != b.IsLocalHost) return a.IsLocalHost ? -1 : 1;
                return CompareIp(a.IpAddress, b.IpAddress);
            });
            return list;
        }

        public static NetworkRange ResolveRange(RouterProfile router)
        {
            string cidr = router == null ? "" : (router.SubnetCidr ?? "").Trim();
            if (string.IsNullOrEmpty(cidr))
            {
                IPAddress gateway;
                string gw = router == null ? "" : router.GatewayIp;
                if (!IPAddress.TryParse(gw, out gateway) || gateway.AddressFamily != AddressFamily.InterNetwork)
                    throw new ArgumentException("Enter a valid IPv4 gateway or subnet CIDR.");
                uint gatewayNumber = NetworkRange.ToNumber(gateway);
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (UnicastIPAddressInformation ua in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                        uint mask = NetworkRange.ToNumber(ua.IPv4Mask);
                        if ((NetworkRange.ToNumber(ua.Address) & mask) != (gatewayNumber & mask)) continue;
                        int bits = 0;
                        for (int i = 31; i >= 0 && (mask & (1U << i)) != 0; i--) bits++;
                        cidr = gw + "/" + bits;
                        break;
                    }
                    if (cidr.Length > 0) break;
                }
                if (string.IsNullOrEmpty(cidr)) cidr = gw + "/24";
            }
            NetworkRange range;
            if (!NetworkRange.TryParse(cidr, out range)) throw new ArgumentException("Invalid IPv4 subnet CIDR.");
            if (range.Count > 65536) throw new ArgumentException("Subnet exceeds the 65,536-address scan limit. Select a smaller CIDR.");
            return range;
        }

        public static string RouterBaseUrl(RouterProfile router)
        {
            IPAddress ip;
            if (router == null || !IPAddress.TryParse(router.GatewayIp, out ip) || ip.AddressFamily != AddressFamily.InterNetwork)
                throw new ArgumentException("A valid IPv4 router address is required.");
            return (router.AllowInsecureHttp ? "http://" : "https://") + ip;
        }

        private static string ArpResolve(string ip)
        {
            try
            {
                IPAddress addr;
                if (!IPAddress.TryParse(ip, out addr)) return "";
                byte[] bytes = addr.GetAddressBytes();
                uint destIp = BitConverter.ToUInt32(bytes, 0);
                byte[] mac = new byte[6];
                int len = mac.Length;
                int res = SendARP(destIp, 0, mac, ref len);
                if (res == 0 && len == 6) return FormatMac(mac);
            }
            catch { }
            return "";
        }

        private static long QuickPing(string ip, int timeoutMs)
        {
            try
            {
                using (Ping p = new Ping())
                {
                    PingReply rep = p.Send(ip, timeoutMs);
                    if (rep != null && rep.Status == IPStatus.Success) return rep.RoundtripTime;
                }
            }
            catch { }
            return -1;
        }

        private static string ResolveHostnameFast(string ip)
        {
            string nb = QueryNetBiosName(ip);
            if (!string.IsNullOrEmpty(nb)) return nb;
            try
            {
                IAsyncResult ar = Dns.BeginGetHostEntry(ip, null, null);
                if (ar.AsyncWaitHandle.WaitOne(140, false))
                {
                    IPHostEntry he = Dns.EndGetHostEntry(ar);
                    if (he != null && !string.IsNullOrEmpty(he.HostName) && he.HostName != ip)
                        return he.HostName;
                }
            }
            catch { }
            return "";
        }

        private static string QueryNetBiosName(string ip)
        {
            try
            {
                byte[] req = new byte[] {
                    0xA2, 0x48, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                    0x20, 0x43, 0x4B, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41,
                    0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41,
                    0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x41, 0x00, 0x00, 0x21,
                    0x00, 0x01
                };
                using (UdpClient udp = new UdpClient())
                {
                    udp.Client.ReceiveTimeout = 60;
                    udp.Client.SendTimeout = 60;
                    udp.Send(req, req.Length, ip, 137);
                    IPEndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                    byte[] resp = udp.Receive(ref ep);
                    if (resp != null && resp.Length > 57)
                    {
                        int numNames = resp[56];
                        if (numNames > 0 && resp.Length >= 57 + 18)
                        {
                            string name = Encoding.ASCII.GetString(resp, 57, 15).Trim();
                            if (!string.IsNullOrEmpty(name)) return name;
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private static void MergeMikroTikDevices(RouterProfile router, Dictionary<string, LanDevice> devices)
        {
            try
            {
                string pass = ConfigManager.UnprotectSecret(router.EncryptedPassword);
                string auth = Convert.ToBase64String(Encoding.ASCII.GetBytes((router.Username ?? "admin") + ":" + pass));
                string baseUrl = RouterBaseUrl(router);
                JavaScriptSerializer js = new JavaScriptSerializer();

                // 1. DHCP Leases
                string leasesJson = HttpGetWithAuth(baseUrl + "/rest/ip/dhcp-server/lease", auth);
                if (!string.IsNullOrEmpty(leasesJson))
                {
                    object[] arr = js.DeserializeObject(leasesJson) as object[];
                    if (arr != null)
                    {
                        foreach (object item in arr)
                        {
                            Dictionary<string, object> d = item as Dictionary<string, object>;
                            if (d == null) continue;
                            string ip = GetDictStr(d, "address");
                            string mac = GetDictStr(d, "mac-address").ToUpperInvariant();
                            string host = GetDictStr(d, "host-name");
                            string status = GetDictStr(d, "status");
                            bool blocked = GetDictStr(d, "blocked") == "true";

                            if (string.IsNullOrEmpty(ip)) continue;
                            LanDevice dev = devices.ContainsKey(ip) ? devices[ip] : new LanDevice { IpAddress = ip, LatencyMs = "-" };
                            if (!string.IsNullOrEmpty(mac)) dev.MacAddress = mac;
                            if (!string.IsNullOrEmpty(host)) dev.Hostname = host;
                            dev.Vendor = LookupVendor(dev.MacAddress);
                            dev.Source = "MikroTik";
                            dev.Status = blocked ? "Blocked" : (status == "bound" ? "Online" : status);
                            dev.IsBlocked = blocked;
                            devices[ip] = dev;
                        }
                    }
                }

                // 2. Kid Control per-device bytes & rate (bytes-down, bytes-up, rate-down, rate-up)
                try
                {
                    string kidJson = HttpGetWithAuth(baseUrl + "/rest/ip/kid-control/device", auth);
                    object[] kArr = js.DeserializeObject(kidJson) as object[];
                    if (kArr != null)
                    {
                        foreach (object item in kArr)
                        {
                            Dictionary<string, object> d = item as Dictionary<string, object>;
                            if (d == null) continue;
                            string mac = GetDictStr(d, "mac-address").ToUpperInvariant();
                            string ip = GetDictStr(d, "ip-address");
                            long bDown = ParseLong(GetDictStr(d, "bytes-down"));
                            long bUp = ParseLong(GetDictStr(d, "bytes-up"));
                            string rDown = GetDictStr(d, "rate-down");
                            string rUp = GetDictStr(d, "rate-up");
                            LanDevice target = FindByIpOrMac(devices, ip, mac);
                            if (target != null)
                            {
                                target.DownloadBytes = Math.Max(target.DownloadBytes, bDown);
                                target.UploadBytes = Math.Max(target.UploadBytes, bUp);
                                if (!string.IsNullOrEmpty(rDown) || !string.IsNullOrEmpty(rUp))
                                    target.LiveRate = string.Format("↓{0} ↑{1}", rDown, rUp);
                            }
                        }
                    }
                }
                catch (Exception error) { DiagnosticLog.Record("Router.MergeMikroTikDevices", error); }

                // 3. Simple Queues per-IP bytes (format "upload/download")
                try
                {
                    string qJson = HttpGetWithAuth(baseUrl + "/rest/queue/simple", auth);
                    object[] qArr = js.DeserializeObject(qJson) as object[];
                    if (qArr != null)
                    {
                        foreach (object item in qArr)
                        {
                            Dictionary<string, object> d = item as Dictionary<string, object>;
                            if (d == null) continue;
                            string targetStr = GetDictStr(d, "target").Split('/')[0].Trim();
                            string bytesStr = GetDictStr(d, "bytes");
                            string rateStr = GetDictStr(d, "rate");
                            LanDevice target = FindByIpOrMac(devices, targetStr, "");
                            if (target != null && bytesStr.Contains("/"))
                            {
                                string[] parts = bytesStr.Split('/');
                                long upB = ParseLong(parts[0]);
                                long dnB = parts.Length > 1 ? ParseLong(parts[1]) : 0;
                                if (dnB > target.DownloadBytes) target.DownloadBytes = dnB;
                                if (upB > target.UploadBytes) target.UploadBytes = upB;
                                if (string.IsNullOrEmpty(target.LiveRate) && !string.IsNullOrEmpty(rateStr))
                                    target.LiveRate = rateStr;
                            }
                        }
                    }
                }
                catch (Exception error) { DiagnosticLog.Record("Router.MergeMikroTikDevices", error); }

                // 4. Hotspot active users
                try
                {
                    string hsJson = HttpGetWithAuth(baseUrl + "/rest/ip/hotspot/active", auth);
                    object[] hArr = js.DeserializeObject(hsJson) as object[];
                    if (hArr != null)
                    {
                        foreach (object item in hArr)
                        {
                            Dictionary<string, object> d = item as Dictionary<string, object>;
                            if (d == null) continue;
                            string ip = GetDictStr(d, "address");
                            string mac = GetDictStr(d, "mac-address").ToUpperInvariant();
                            string user = GetDictStr(d, "user");
                            long bIn = ParseLong(GetDictStr(d, "bytes-in"));
                            long bOut = ParseLong(GetDictStr(d, "bytes-out"));
                            LanDevice target = FindByIpOrMac(devices, ip, mac);
                            if (target != null)
                            {
                                if (!string.IsNullOrEmpty(user)) target.Hostname = user;
                                target.DownloadBytes = Math.Max(target.DownloadBytes, bOut);
                                target.UploadBytes = Math.Max(target.UploadBytes, bIn);
                            }
                        }
                    }
                }
                catch (Exception error) { DiagnosticLog.Record("Router.MergeMikroTikDevices", error); }
            }
            catch (Exception error) { DiagnosticLog.Record("Router.MergeMikroTikDevices", error); }
        }

        private static void MergeHuaweiOntDevices(RouterProfile router, Dictionary<string, LanDevice> devices)
        {
            try
            {
                CookieContainer cookies = HuaweiOntLogin(router);
                if (cookies == null) return;

                string baseUrl = RouterBaseUrl(router);
                string devHtml = HttpGetCookies(baseUrl + "/html/bbsp/common/GetLanUserDevInfo.asp", cookies, null);
                if (!string.IsNullOrEmpty(devHtml))
                {
                    foreach (Match m in Regex.Matches(devHtml, @"new\s+USERDevice(?:New)?\s*\(([^)]+)\)", RegexOptions.IgnoreCase | RegexOptions.Singleline))
                    {
                        List<string> args = ParseJsStringArgs(m.Groups[1].Value);
                        if (args.Count < 10) continue;
                        string ip = UnescapeJsHex(args[1]);
                        string mac = UnescapeJsHex(args[2]).ToUpperInvariant();
                        string portId = UnescapeJsHex(args[3]);
                        string devType = UnescapeJsHex(args[5]);
                        string devStatus = UnescapeJsHex(args[6]);
                        string portType = UnescapeJsHex(args[7]);
                        string host = UnescapeJsHex(args[9]);
                        string alias = args.Count > 13 ? UnescapeJsHex(args[13]) : "";
                        if (host == "--") host = "";
                        if (alias == "--") alias = "";
                        if (devType == "--") devType = "";
                        string bestName = !string.IsNullOrEmpty(alias) ? alias : (!string.IsNullOrEmpty(host) ? host : devType);

                        if (string.IsNullOrEmpty(ip) || ip == "--") continue;
                        if (string.Equals(devStatus, "Offline", StringComparison.OrdinalIgnoreCase) && !devices.ContainsKey(ip)) continue;

                        LanDevice dev = devices.ContainsKey(ip)
                            ? devices[ip]
                            : new LanDevice { IpAddress = ip, LatencyMs = "Router" };
                        if (!string.IsNullOrEmpty(mac)) dev.MacAddress = mac;
                        if (!string.IsNullOrEmpty(bestName) && (string.IsNullOrEmpty(dev.Hostname) || dev.Hostname == "-"))
                            dev.Hostname = bestName;
                        dev.Vendor = LookupVendor(dev.MacAddress);

                        string pLabel = portType == "WIFI"
                            ? (portId == "SSID5" ? "Wi-Fi 5G" : (portId == "SSID1" ? "Wi-Fi 2.4G" : "Wi-Fi (" + portId + ")"))
                            : (string.IsNullOrEmpty(portId) || portId == "--" ? "LAN / Ethernet" : "ETH (" + portId + ")");
                        if (!dev.IsGateway && !dev.IsLocalHost) dev.ConnectionType = pLabel;
                        dev.Source = "Huawei ONT";
                        if (string.IsNullOrEmpty(dev.Status)) dev.Status = "Online";
                        devices[ip] = dev;
                    }
                }

                // Enrich Wi-Fi devices with exact RSSI and link rate (RxRate/TxRate Mbps)
                try
                {
                    string staHtml = HttpGetCookies(baseUrl + "/html/amp/wlaninfo/getassociateddeviceinfo.asp", cookies, null);
                    if (!string.IsNullOrEmpty(staHtml))
                    {
                        foreach (Match m in Regex.Matches(staHtml, @"new\s+stAssociatedDevice\s*\(([^)]+)\)", RegexOptions.IgnoreCase | RegexOptions.Singleline))
                        {
                            List<string> args = ParseJsStringArgs(m.Groups[1].Value);
                            if (args.Count < 15) continue;
                            string mac = UnescapeJsHex(args[1]).ToUpperInvariant();
                            string rxRate = UnescapeJsHex(args[3]);
                            string txRate = UnescapeJsHex(args[4]);
                            string rssi = UnescapeJsHex(args[5]);
                            string ip = UnescapeJsHex(args[13]);
                            string desc = UnescapeJsHex(args[14]);

                            LanDevice target = FindByIpOrMac(devices, ip, mac);
                            if (target != null)
                            {
                                if (!string.IsNullOrEmpty(desc) && (string.IsNullOrEmpty(target.Hostname) || target.Hostname == "-"))
                                    target.Hostname = desc;
                                if (!string.IsNullOrEmpty(rssi))
                                    target.ConnectionType = target.ConnectionType + " (" + rssi + " dBm)";
                                if (!string.IsNullOrEmpty(rxRate) && !string.IsNullOrEmpty(txRate))
                                    target.LatencyMs = string.Format("{0} ({1}/{2}M)", target.LatencyMs, rxRate, txRate);
                            }
                        }
                    }
                }
                catch (Exception error) { DiagnosticLog.Record("Router.MergeHuaweiOntDevices", error); }

                // Check router MAC filter list for already-blocked MACs
                try
                {
                    string mfHtml = HttpGetCookies(baseUrl + "/html/bbsp/macfilter/macfilter.asp", cookies, null);
                    if (!string.IsNullOrEmpty(mfHtml))
                    {
                        foreach (Match m in Regex.Matches(mfHtml, @"new\s+stMacFilter\s*\(([^)]+)\)", RegexOptions.IgnoreCase | RegexOptions.Singleline))
                        {
                            List<string> args = ParseJsStringArgs(m.Groups[1].Value);
                            if (args.Count < 2) continue;
                            string domain = UnescapeJsHex(args[0]);
                            string mac = UnescapeJsHex(args[1]).ToUpperInvariant();
                            LanDevice target = FindByIpOrMac(devices, "", mac);
                            if (target != null)
                            {
                                target.IsBlocked = true;
                                target.Status = "Blocked";
                                target.RouterRuleId = domain;
                            }
                        }
                    }
                }
                catch (Exception error) { DiagnosticLog.Record("Router.MergeHuaweiOntDevices", error); }
            }
            catch (Exception error) { DiagnosticLog.Record("Router.MergeHuaweiOntDevices", error); }
        }

        private static CookieContainer HuaweiOntLogin(RouterProfile router)
        {
            string pass = ConfigManager.UnprotectSecret(router.EncryptedPassword);
            string user = string.IsNullOrEmpty(router.Username) ? "telecomadmin" : router.Username;
            if (string.IsNullOrEmpty(pass)) return null;

            string baseUrl = RouterBaseUrl(router);
            CookieContainer cookies = new CookieContainer();
            cookies.Add(new Uri(baseUrl), new Cookie("Cookie", "body:Language:english:id=-1"));

            string rand = HttpPostCookies(baseUrl + "/asp/GetRandCount.asp", cookies, "");
            if (string.IsNullOrEmpty(rand)) return null;
            rand = rand.Trim().Trim('\uFEFF');

            string b64Pass = Convert.ToBase64String(Encoding.UTF8.GetBytes(pass));
            string form = string.Format("UserName={0}&PassWord={1}&Language=english&x.X_HW_Token={2}",
                Uri.EscapeDataString(user), Uri.EscapeDataString(b64Pass), Uri.EscapeDataString(rand));

            string resp = HttpPostCookies(baseUrl + "/login.cgi", cookies, form);
            if (resp != null && resp.IndexOf("login.asp", StringComparison.OrdinalIgnoreCase) >= 0 &&
                resp.IndexOf("DivErrPage", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return null;
            }
            return cookies;
        }

        private static void MergeOpenWrtDevices(RouterProfile router, Dictionary<string, LanDevice> devices)
        {
            try
            {
                string pass = ConfigManager.UnprotectSecret(router.EncryptedPassword);
                string user = string.IsNullOrEmpty(router.Username) ? "root" : router.Username;
                string baseUrl = RouterBaseUrl(router);
                JavaScriptSerializer js = new JavaScriptSerializer();

                string authBody = string.Format("{{\"id\":1,\"method\":\"login\",\"params\":[\"{0}\",\"{1}\"]}}", user, pass);
                string authResp = HttpPostJson(baseUrl + "/cgi-bin/luci/rpc/auth", authBody);
                Dictionary<string, object> ar = js.DeserializeObject(authResp) as Dictionary<string, object>;
                if (ar == null || !ar.ContainsKey("result") || ar["result"] == null) return;
                string token = ar["result"].ToString();

                string cmdBody = "{\"id\":2,\"method\":\"exec\",\"params\":[\"nlbwmon -c csv 2>/dev/null\"]}";
                string cmdResp = HttpPostJson(baseUrl + "/cgi-bin/luci/rpc/sys?auth=" + Uri.EscapeDataString(token), cmdBody);
                Dictionary<string, object> cr = js.DeserializeObject(cmdResp) as Dictionary<string, object>;
                if (cr != null && cr.ContainsKey("result") && cr["result"] != null)
                {
                    string csv = cr["result"].ToString();
                    string[] lines = csv.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string ln in lines)
                    {
                        if (ln.StartsWith("fam")) continue;
                        string[] cols = ln.Split('\t', ',');
                        if (cols.Length < 6) continue;
                        string mac = cols[1].Trim().ToUpperInvariant();
                        string ip = cols[2].Trim();
                        long rxB = ParseLong(cols[4]);
                        long txB = cols.Length > 6 ? ParseLong(cols[6]) : 0;
                        LanDevice target = FindByIpOrMac(devices, ip, mac);
                        if (target != null)
                        {
                            target.DownloadBytes += rxB;
                            target.UploadBytes += txB;
                            target.Source = "OpenWrt nlbwmon";
                        }
                    }
                }
            }
            catch (Exception error) { DiagnosticLog.Record("Router.MergeOpenWrtDevices", error); }
        }

        private static void MergeHuaweiDevices(RouterProfile router, Dictionary<string, LanDevice> devices)
        {
            try
            {
                string baseUrl = RouterBaseUrl(router);
                CookieContainer cookies = new CookieContainer();
                string sesXml = HttpGetCookies(baseUrl + "/api/webserver/SesTokInfo", cookies, null);
                if (string.IsNullOrEmpty(sesXml)) return;

                Match mTok = Regex.Match(sesXml, "<TokInfo>([^<]+)</TokInfo>");
                if (!mTok.Success) return;
                string tok = mTok.Groups[1].Value;

                string hostsXml = HttpGetCookies(baseUrl + "/api/wlan/host-list", cookies, tok);
                if (string.IsNullOrEmpty(hostsXml)) return;

                foreach (Match mh in Regex.Matches(hostsXml, "<Host>(.*?)</Host>", RegexOptions.Singleline))
                {
                    string block = mh.Groups[1].Value;
                    string ip = ExtractTag(block, "IpAddress");
                    string mac = ExtractTag(block, "MacAddress").ToUpperInvariant();
                    string host = ExtractTag(block, "HostName");
                    string iface = ExtractTag(block, "InterfaceType");
                    long rxB = ParseLong(ExtractTag(block, "RxBytes"));
                    long txB = ParseLong(ExtractTag(block, "TxBytes"));
                    if (string.IsNullOrEmpty(ip)) continue;

                    LanDevice dev = devices.ContainsKey(ip) ? devices[ip] : new LanDevice { IpAddress = ip, LatencyMs = "-" };
                    if (!string.IsNullOrEmpty(mac)) dev.MacAddress = mac;
                    if (!string.IsNullOrEmpty(host)) dev.Hostname = host;
                    if (rxB > 0) dev.DownloadBytes = rxB;
                    if (txB > 0) dev.UploadBytes = txB;
                    dev.Vendor = LookupVendor(dev.MacAddress);
                    dev.ConnectionType = string.Equals(iface, "Ethernet", StringComparison.OrdinalIgnoreCase) ? "LAN / Ethernet" : (string.IsNullOrEmpty(iface) ? "Wi-Fi / LAN" : iface);
                    dev.Source = "Huawei HiLink";
                    if (string.IsNullOrEmpty(dev.Status)) dev.Status = "Online";
                    devices[ip] = dev;
                }
            }
            catch (Exception error) { DiagnosticLog.Record("Router.MergeHuaweiDevices", error); }
        }

        public static bool BlockDevice(RouterProfile router, LanDevice dev, MonitorConfig cfg, string configPath, out string message)
        {
            message = "";
            if (dev == null || string.IsNullOrEmpty(dev.IpAddress))
            {
                message = "No device selected.";
                return false;
            }
            if (dev.IsGateway || dev.IsLocalHost)
            {
                message = "Cannot block the gateway or this host.";
                return false;
            }

            bool routerBlocked = false;
            if (router != null && string.Equals(router.RouterType, "MikroTik", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(dev.MacAddress) && dev.MacAddress != "-")
            {
                try
                {
                    string pass = ConfigManager.UnprotectSecret(router.EncryptedPassword);
                    string auth = Convert.ToBase64String(Encoding.ASCII.GetBytes((router.Username ?? "admin") + ":" + pass));
                    string body = string.Format("{{\"chain\":\"forward\",\"src-mac-address\":\"{0}\",\"action\":\"drop\",\"comment\":\"MSMonitor-Block\"}}", dev.MacAddress);
                    HttpPostWithAuth(RouterBaseUrl(router) + "/rest/ip/firewall/filter/add", auth, body);
                    routerBlocked = true;
                }
                catch (Exception error) { DiagnosticLog.Record("Router.BlockDevice", error); }
            }
            else if (router != null && string.Equals(router.RouterType, "HuaweiONT", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(dev.MacAddress) && dev.MacAddress != "-")
            {
                try
                {
                    CookieContainer cookies = HuaweiOntLogin(router);
                    if (cookies != null)
                    {
                        string baseUrl = RouterBaseUrl(router);
                        string mfHtml = HttpGetCookies(baseUrl + "/html/bbsp/macfilter/macfilter.asp", cookies, null);
                        Match mTok = Regex.Match(mfHtml ?? "", "id=\"onttoken\"[^>]*value=\"([^\"]+)\"", RegexOptions.IgnoreCase);
                        if (mTok.Success)
                        {
                            string form = string.Format("x.SourceMACAddress={0}&x.Enabled=1&x.X_HW_Token={1}",
                                Uri.EscapeDataString(dev.MacAddress), Uri.EscapeDataString(mTok.Groups[1].Value));
                            HttpPostCookies(baseUrl + "/html/bbsp/macfilter/add.cgi?x=InternetGatewayDevice.X_HW_Security.MacFilter&RequestFile=html/bbsp/macfilter/macfilter.asp", cookies, form);
                            routerBlocked = true;
                        }
                    }
                }
                catch (Exception error) { DiagnosticLog.Record("Router.BlockDevice", error); }
            }

            // Always apply Windows Defender Firewall host block so traffic to/from this server is blocked immediately
            bool fwOk = RunNetshFirewall(string.Format("advfirewall firewall add rule name=\"MSMonitor-Block-{0}\" dir=in action=block remoteip={0}", dev.IpAddress)) &&
                        RunNetshFirewall(string.Format("advfirewall firewall add rule name=\"MSMonitor-Block-{0}-Out\" dir=out action=block remoteip={0}", dev.IpAddress));

            if (cfg.LocalBlockedIps == null) cfg.LocalBlockedIps = new List<string>();
            if (!cfg.LocalBlockedIps.Contains(dev.IpAddress)) cfg.LocalBlockedIps.Add(dev.IpAddress);
            if (!string.IsNullOrEmpty(configPath)) ConfigManager.Save(configPath, cfg);

            if (routerBlocked)
                message = string.Format("Blocked {0} ({1}) on MikroTik router and local server firewall.", dev.IpAddress, dev.MacAddress);
            else if (fwOk)
                message = string.Format("Blocked {0} on this server's firewall. MAC ({1}) copied if you also want to add it to your router MAC filter.", dev.IpAddress, dev.MacAddress);
            else
                message = "Firewall rule failed (run as Administrator for local block).";

            return routerBlocked || fwOk;
        }

        public static bool UnblockDevice(RouterProfile router, LanDevice dev, MonitorConfig cfg, string configPath, out string message)
        {
            message = "";
            if (dev == null || string.IsNullOrEmpty(dev.IpAddress)) return false;

            if (router != null && string.Equals(router.RouterType, "HuaweiONT", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(dev.RouterRuleId))
            {
                try
                {
                    CookieContainer cookies = HuaweiOntLogin(router);
                    if (cookies != null)
                    {
                        string baseUrl = RouterBaseUrl(router);
                        string mfHtml = HttpGetCookies(baseUrl + "/html/bbsp/macfilter/macfilter.asp", cookies, null);
                        Match mTok = Regex.Match(mfHtml ?? "", "id=\"onttoken\"[^>]*value=\"([^\"]+)\"", RegexOptions.IgnoreCase);
                        if (mTok.Success)
                        {
                            string form = string.Format("{0}=&x.X_HW_Token={1}",
                                Uri.EscapeDataString(dev.RouterRuleId), Uri.EscapeDataString(mTok.Groups[1].Value));
                            HttpPostCookies(baseUrl + "/html/bbsp/macfilter/del.cgi?RequestFile=html/bbsp/macfilter/macfilter.asp", cookies, form);
                        }
                    }
                }
                catch (Exception error) { DiagnosticLog.Record("Router.UnblockDevice", error); }
            }

            RunNetshFirewall(string.Format("advfirewall firewall delete rule name=\"MSMonitor-Block-{0}\"", dev.IpAddress));
            RunNetshFirewall(string.Format("advfirewall firewall delete rule name=\"MSMonitor-Block-{0}-Out\"", dev.IpAddress));

            if (cfg.LocalBlockedIps != null) cfg.LocalBlockedIps.Remove(dev.IpAddress);
            if (!string.IsNullOrEmpty(configPath)) ConfigManager.Save(configPath, cfg);

            message = string.Format("Unblocked {0}.", dev.IpAddress);
            return true;
        }

        public static bool SendWakeOnLan(string macAddress)
        {
            if (string.IsNullOrEmpty(macAddress)) return false;
            string hex = macAddress.Replace(":", "").Replace("-", "").Trim();
            if (hex.Length != 12) return false;

            byte[] macBytes = new byte[6];
            for (int i = 0; i < 6; i++)
                macBytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);

            byte[] packet = new byte[6 + 16 * 6];
            for (int i = 0; i < 6; i++) packet[i] = 0xFF;
            for (int i = 1; i <= 16; i++)
                Buffer.BlockCopy(macBytes, 0, packet, i * 6, 6);

            using (UdpClient client = new UdpClient())
            {
                client.EnableBroadcast = true;
                client.Send(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, 9));
            }
            return true;
        }

        private static bool RunNetshFirewall(string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("netsh.exe", args);
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                using (Process p = Process.Start(psi))
                {
                    return p.WaitForExit(4000) && p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        private static string HttpGetWithAuth(string url, string basicBase64)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 3000;
            req.Headers["Authorization"] = "Basic " + basicBase64;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (System.IO.StreamReader sr = new System.IO.StreamReader(resp.GetResponseStream()))
                return sr.ReadToEnd();
        }

        private static void HttpPostWithAuth(string url, string basicBase64, string jsonBody)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.Timeout = 3000;
            req.ContentType = "application/json";
            req.Headers["Authorization"] = "Basic " + basicBase64;
            byte[] data = Encoding.UTF8.GetBytes(jsonBody);
            using (System.IO.Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) { }
        }

        private static string GetDictStr(Dictionary<string, object> d, string key)
        {
            return d != null && d.ContainsKey(key) && d[key] != null ? d[key].ToString() : "";
        }

        private static long ParseLong(string s)
        {
            long v;
            return long.TryParse((s ?? "").Trim(), out v) ? v : 0;
        }

        private static LanDevice FindByIpOrMac(Dictionary<string, LanDevice> devices, string ip, string mac)
        {
            if (!string.IsNullOrEmpty(ip) && devices.ContainsKey(ip)) return devices[ip];
            if (!string.IsNullOrEmpty(mac))
            {
                foreach (LanDevice d in devices.Values)
                {
                    if (string.Equals(d.MacAddress, mac, StringComparison.OrdinalIgnoreCase)) return d;
                }
            }
            return null;
        }

        private static List<string> ParseJsStringArgs(string raw)
        {
            List<string> list = new List<string>();
            foreach (Match m in Regex.Matches(raw ?? "", "\"([^\"]*)\""))
                list.Add(m.Groups[1].Value);
            return list;
        }

        private static string UnescapeJsHex(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return Regex.Replace(s, @"\\x([0-9a-fA-F]{2})", delegate(Match m)
            {
                int val = Convert.ToInt32(m.Groups[1].Value, 16);
                return ((char)val).ToString();
            });
        }

        private static string HttpPostCookies(string url, CookieContainer cookies, string formBody)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.Timeout = 6000;
            req.ReadWriteTimeout = 6000;
            req.ServicePoint.Expect100Continue = false;
            req.CookieContainer = cookies;
            req.ContentType = "application/x-www-form-urlencoded";
            byte[] data = Encoding.UTF8.GetBytes(formBody ?? "");
            req.ContentLength = data.Length;
            if (data.Length > 0)
            {
                using (System.IO.Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            }
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (System.IO.StreamReader sr = new System.IO.StreamReader(resp.GetResponseStream()))
                return sr.ReadToEnd();
        }

        private static string HttpPostJson(string url, string jsonBody)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.Timeout = 6000;
            req.ReadWriteTimeout = 6000;
            req.ServicePoint.Expect100Continue = false;
            req.ContentType = "application/json";
            byte[] data = Encoding.UTF8.GetBytes(jsonBody ?? "");
            req.ContentLength = data.Length;
            using (System.IO.Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (System.IO.StreamReader sr = new System.IO.StreamReader(resp.GetResponseStream()))
                return sr.ReadToEnd();
        }

        private static string HttpGetCookies(string url, CookieContainer cookies, string reqToken)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 6000;
            req.ReadWriteTimeout = 6000;
            req.CookieContainer = cookies;
            if (!string.IsNullOrEmpty(reqToken)) req.Headers["__RequestVerificationToken"] = reqToken;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (System.IO.StreamReader sr = new System.IO.StreamReader(resp.GetResponseStream()))
                return sr.ReadToEnd();
        }

        private static string ExtractTag(string xml, string tag)
        {
            Match m = Regex.Match(xml, "<" + tag + ">([^<]*)</" + tag + ">", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        private static string FormatMac(byte[] bytes)
        {
            if (bytes == null || bytes.Length != 6) return "";
            return string.Format("{0:X2}:{1:X2}:{2:X2}:{3:X2}:{4:X2}:{5:X2}",
                bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5]);
        }

        private static int CompareIp(string a, string b)
        {
            IPAddress ipa, ipb;
            if (IPAddress.TryParse(a, out ipa) && IPAddress.TryParse(b, out ipb))
            {
                byte[] ba = ipa.GetAddressBytes();
                byte[] bb = ipb.GetAddressBytes();
                for (int i = 0; i < Math.Min(ba.Length, bb.Length); i++)
                {
                    if (ba[i] != bb[i]) return ba[i].CompareTo(bb[i]);
                }
            }
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        public static string LookupVendor(string mac)
        {
            if (string.IsNullOrEmpty(mac) || mac.Length < 8) return "-";
            string prefix = mac.Substring(0, 8).ToUpperInvariant();
            string v;
            if (OuiVendors.TryGetValue(prefix, out v)) return v;
            // Check locally administered random MAC (2nd hex char is 2, 6, A, E)
            char c2 = char.ToUpperInvariant(prefix[1]);
            if (c2 == '2' || c2 == '6' || c2 == 'A' || c2 == 'E') return "Private / Randomized MAC";
            return "-";
        }

        public delegate bool PortScanCancelCheck();
        public delegate void PortScanProgressHandler(int scanned, int total, int newlyFoundPort);

        public static readonly int[] CommonPorts = new int[] {
            21, 22, 23, 25, 53, 80, 81, 88, 110, 111, 135, 139, 143, 161, 389,
            443, 445, 465, 554, 587, 631, 636, 993, 995, 1433, 1521, 1723, 1883,
            2049, 3000, 3306, 3389, 3390, 4443, 5000, 5060, 5357, 5432, 5800, 5900,
            6379, 7000, 8000, 8080, 8081, 8291, 8443, 8888, 9000, 9090, 9100, 27017
        };

        private static void ScanDevicesCommonPorts(IEnumerable<LanDevice> targets, MonitorConfig cfg)
        {
            List<LanDevice> list = new List<LanDevice>();
            foreach (LanDevice d in targets)
            {
                if (d != null && !string.IsNullOrEmpty(d.IpAddress)) list.Add(d);
            }
            if (list.Count == 0) return;

            HashSet<int> portSet = new HashSet<int>(CommonPorts);
            if (cfg != null && cfg.Services != null)
            {
                foreach (ServiceEntry se in cfg.Services)
                {
                    if (se != null && se.Port > 0 && se.Port <= 65535) portSet.Add(se.Port);
                }
            }
            int[] ports = new int[portSet.Count];
            portSet.CopyTo(ports);
            Array.Sort(ports);

            int idx = -1;
            int workerCount = Math.Min(16, list.Count);
            Thread[] workers = new Thread[workerCount];
            for (int w = 0; w < workerCount; w++)
            {
                workers[w] = new Thread(delegate()
                {
                    while (true)
                    {
                        int i = Interlocked.Increment(ref idx);
                        if (i >= list.Count) break;
                        LanDevice dev = list[i];
                        try
                        {
                            List<int> open = ScanPortListBatch(dev.IpAddress, ports, 170, null, null);
                            dev.OpenPorts = open;
                            dev.OpenPortsSummary = FormatOpenPortsSummary(open);
                        }
                        catch { }
                    }
                });
                workers[w].IsBackground = true;
                workers[w].Start();
            }
            for (int w = 0; w < workerCount; w++)
            {
                try { workers[w].Join(); } catch { }
            }
        }

        public static List<int> ScanTcpPortRange(string ip, int startPort, int endPort, int timeoutMs,
            PortScanCancelCheck isCancelled, PortScanProgressHandler onProgress)
        {
            List<int> allOpen = new List<int>();
            IPAddress addr;
            if (!IPAddress.TryParse((ip ?? "").Trim(), out addr)) return allOpen;

            if (startPort < 1) startPort = 1;
            if (endPort > 65535) endPort = 65535;
            if (endPort < startPort) return allOpen;

            int totalPorts = (endPort - startPort) + 1;
            const int batchSize = 64;
            int totalBatches = (totalPorts + batchSize - 1) / batchSize;
            int nextBatch = -1;
            int scannedCount = 0;
            object sync = new object();

            int workerCount = totalPorts <= 256 ? 2 : 12;
            Thread[] workers = new Thread[workerCount];
            for (int w = 0; w < workerCount; w++)
            {
                workers[w] = new Thread(delegate()
                {
                    while (true)
                    {
                        if (isCancelled != null && isCancelled()) break;
                        int b = Interlocked.Increment(ref nextBatch);
                        if (b >= totalBatches) break;

                        int bStart = startPort + (b * batchSize);
                        int bEnd = Math.Min(endPort, bStart + batchSize - 1);
                        int count = (bEnd - bStart) + 1;
                        int[] batchPorts = new int[count];
                        for (int k = 0; k < count; k++) batchPorts[k] = bStart + k;

                        List<int> found = ScanPortListBatch(ip, batchPorts, timeoutMs, isCancelled, delegate(int p)
                        {
                            lock (sync)
                            {
                                allOpen.Add(p);
                            }
                            if (onProgress != null) onProgress(Thread.VolatileRead(ref scannedCount), totalPorts, p);
                        });

                        int nowScanned = Interlocked.Add(ref scannedCount, count);
                        if (onProgress != null) onProgress(nowScanned, totalPorts, -1);
                    }
                });
                workers[w].IsBackground = true;
                workers[w].Start();
            }

            for (int w = 0; w < workerCount; w++)
            {
                try { workers[w].Join(); } catch { }
            }

            allOpen.Sort();
            return allOpen;
        }

        public static List<int> ScanCommonPortsForIp(string ip, int timeoutMs, PortScanCancelCheck isCancelled)
        {
            List<int> open = ScanPortListBatch(ip, CommonPorts, timeoutMs, isCancelled, null);
            open.Sort();
            return open;
        }

        private static List<int> ScanPortListBatch(string ip, int[] ports, int timeoutMs,
            PortScanCancelCheck isCancelled, Action<int> onOpenPort)
        {
            List<int> openPorts = new List<int>();
            IPAddress addr;
            if (!IPAddress.TryParse((ip ?? "").Trim(), out addr) || ports == null || ports.Length == 0)
                return openPorts;

            const int chunkSize = 64;
            for (int offset = 0; offset < ports.Length; offset += chunkSize)
            {
                if (isCancelled != null && isCancelled()) break;
                int len = Math.Min(chunkSize, ports.Length - offset);
                Dictionary<Socket, int> pending = new Dictionary<Socket, int>(len);

                try
                {
                    for (int i = 0; i < len; i++)
                    {
                        int port = ports[offset + i];
                        if (port <= 0 || port > 65535) continue;
                        Socket sock = null;
                        try
                        {
                            sock = new Socket(addr.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                            sock.Blocking = false;
                            try
                            {
                                sock.Connect(new IPEndPoint(addr, port));
                                openPorts.Add(port);
                                if (onOpenPort != null) onOpenPort(port);
                                sock.Close();
                            }
                            catch (SocketException sex)
                            {
                                if (sex.SocketErrorCode == SocketError.WouldBlock ||
                                    sex.SocketErrorCode == SocketError.InProgress)
                                {
                                    pending[sock] = port;
                                }
                                else
                                {
                                    sock.Close();
                                }
                            }
                        }
                        catch
                        {
                            if (sock != null) try { sock.Close(); } catch { }
                        }
                    }

                    Stopwatch sw = Stopwatch.StartNew();
                    while (pending.Count > 0 && sw.ElapsedMilliseconds < timeoutMs)
                    {
                        if (isCancelled != null && isCancelled()) break;
                        List<Socket> writeList = new List<Socket>(pending.Keys);
                        List<Socket> errorList = new List<Socket>(pending.Keys);
                        int remMs = Math.Max(1, timeoutMs - (int)sw.ElapsedMilliseconds);
                        int waitMicros = Math.Min(remMs, 25) * 1000;
                        try
                        {
                            Socket.Select(null, writeList, errorList, waitMicros);
                        }
                        catch { break; }

                        for (int i = 0; i < writeList.Count; i++)
                        {
                            Socket s = writeList[i];
                            int port;
                            if (!pending.TryGetValue(s, out port)) continue;
                            pending.Remove(s);
                            try
                            {
                                object errObj = s.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Error);
                                int err = (errObj is int) ? (int)errObj : 1;
                                if (err == 0)
                                {
                                    openPorts.Add(port);
                                    if (onOpenPort != null) onOpenPort(port);
                                }
                            }
                            catch { }
                            try { s.Close(); } catch { }
                        }

                        for (int i = 0; i < errorList.Count; i++)
                        {
                            Socket s = errorList[i];
                            if (pending.ContainsKey(s))
                            {
                                pending.Remove(s);
                                try { s.Close(); } catch { }
                            }
                        }
                    }
                }
                finally
                {
                    foreach (Socket s in pending.Keys)
                    {
                        try { s.Close(); } catch { }
                    }
                    pending.Clear();
                }
            }
            return openPorts;
        }

        public static string FormatOpenPortsSummary(List<int> openPorts)
        {
            if (openPorts == null || openPorts.Count == 0) return "-";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < openPorts.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(openPorts[i]);
            }
            return sb.ToString();
        }

        public static string FormatOpenPortsTooltip(List<int> openPorts)
        {
            if (openPorts == null || openPorts.Count == 0) return "No common open ports detected (right-click to run 1-65535 full scan)";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < openPorts.Count; i++)
            {
                if (i > 0) sb.AppendLine();
                int p = openPorts[i];
                sb.Append(string.Format("Port {0}/TCP - {1}", p, GetPortServiceName(p)));
            }
            return sb.ToString();
        }

        public static string GetPortServiceName(int port)
        {
            switch (port)
            {
                case 20: return "FTP-Data";
                case 21: return "FTP";
                case 22: return "SSH";
                case 23: return "Telnet";
                case 25: return "SMTP";
                case 53: return "DNS";
                case 67:
                case 68: return "DHCP";
                case 69: return "TFTP";
                case 80: return "HTTP";
                case 81: return "HTTP-Alt";
                case 88: return "Kerberos";
                case 110: return "POP3";
                case 111: return "RPCBind";
                case 123: return "NTP";
                case 135: return "MS-RPC";
                case 137:
                case 138:
                case 139: return "NetBIOS";
                case 143: return "IMAP";
                case 161: return "SNMP";
                case 389: return "LDAP";
                case 443: return "HTTPS";
                case 445: return "SMB / File Share";
                case 465: return "SMTPS";
                case 500: return "IKE / IPsec";
                case 514: return "Syslog";
                case 554: return "RTSP (Camera)";
                case 587: return "SMTP Submission";
                case 631: return "IPP (Printer)";
                case 636: return "LDAPS";
                case 993: return "IMAPS";
                case 995: return "POP3S";
                case 1433: return "MSSQL";
                case 1521: return "Oracle DB";
                case 1723: return "PPTP VPN";
                case 1883: return "MQTT";
                case 2049: return "NFS";
                case 3000: return "Web / Grafana";
                case 3268: return "AD Global Catalog";
                case 3306: return "MySQL / MariaDB";
                case 3389: return "RDP (Remote Desktop)";
                case 3390: return "RDP-Alt";
                case 4443: return "HTTPS-Alt";
                case 5000: return "UPnP / Synology / Web";
                case 5060: return "SIP (VoIP)";
                case 5357: return "Windows WSD";
                case 5432: return "PostgreSQL";
                case 5800: return "VNC HTTP";
                case 5900: return "VNC";
                case 5985: return "WinRM HTTP";
                case 5986: return "WinRM HTTPS";
                case 6379: return "Redis";
                case 7000: return "FRP / Control";
                case 8000: return "HTTP-8000";
                case 8080: return "HTTP-Proxy / Web";
                case 8081: return "HTTP-8081";
                case 8291: return "MikroTik Winbox";
                case 8443: return "HTTPS-8443";
                case 8888: return "Web UI";
                case 9000: return "Portainer / FastCGI";
                case 9090: return "Web Console";
                case 9100: return "RAW Printer (JetDirect)";
                case 27017: return "MongoDB";
                default: return port < 1024 ? "System / Custom" : "Registered / Ephemeral";
            }
        }

        private static Dictionary<string, string> BuildOuiTable()
        {
            Dictionary<string, string> m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            m["00:50:56"] = "VMware"; m["00:0C:29"] = "VMware"; m["00:05:69"] = "VMware";
            m["08:00:27"] = "VirtualBox"; m["00:15:5D"] = "Microsoft Hyper-V";
            m["00:1C:42"] = "Parallels"; m["52:54:00"] = "QEMU / KVM";
            m["D8:CB:8A"] = "MSI"; m["18:C0:4D"] = "Gigabyte"; m["04:D4:C4"] = "ASUS";
            m["00:21:70"] = "Dell"; m["B8:CA:3A"] = "Dell"; m["D4:BE:D9"] = "Dell"; m["18:66:DA"] = "Dell";
            m["3C:D9:2B"] = "HP / HPE"; m["9C:8E:99"] = "HP / HPE"; m["D4:C9:EF"] = "HP / HPE"; m["2C:44:FD"] = "HP / HPE";
            m["00:1A:4B"] = "HPE"; m["E4:11:5B"] = "HPE"; m["48:DF:37"] = "HP / HPE";
            m["54:EE:75"] = "Lenovo"; m["C8:5B:76"] = "Lenovo"; m["98:FA:9B"] = "Lenovo";
            m["00:1B:21"] = "Intel"; m["A4:C4:94"] = "Intel"; m["F8:63:3F"] = "Intel"; m["8C:EC:4B"] = "Dell / Intel";
            m["00:E0:4C"] = "Realtek"; m["52:54:0A"] = "Realtek"; m["00:13:3B"] = "Speed Dragon / Realtek";
            m["50:C7:BF"] = "TP-Link"; m["B0:BE:76"] = "TP-Link"; m["C0:06:C3"] = "TP-Link"; m["98:DA:C4"] = "TP-Link";
            m["48:A9:8A"] = "MikroTik"; m["D4:CA:6D"] = "MikroTik"; m["CC:2D:E0"] = "MikroTik"; m["6C:3B:6B"] = "MikroTik";
            m["74:AC:B9"] = "Ubiquiti"; m["FC:EC:DA"] = "Ubiquiti"; m["80:2A:A8"] = "Ubiquiti"; m["24:A4:3C"] = "Ubiquiti";
            m["00:1D:AA"] = "DrayTek"; m["00:E0:FC"] = "Huawei"; m["48:46:FB"] = "Huawei"; m["AC:85:3D"] = "Huawei";
            m["D4:6E:0E"] = "TP-Link"; m["C4:E9:84"] = "TP-Link"; m["B8:27:EB"] = "Raspberry Pi"; m["DC:A6:32"] = "Raspberry Pi";
            m["28:CD:C1"] = "Raspberry Pi"; m["24:0A:C4"] = "Espressif IoT"; m["30:AE:A4"] = "Espressif IoT";
            m["F0:18:98"] = "Apple"; m["3C:22:FB"] = "Apple"; m["A4:83:E7"] = "Apple"; m["28:6A:BA"] = "Apple";
            m["CC:4B:73"] = "Samsung"; m["8C:77:12"] = "Samsung"; m["34:23:BA"] = "Samsung"; m["50:32:75"] = "Samsung";
            m["64:CC:2E"] = "Xiaomi"; m["78:11:DC"] = "Xiaomi"; m["F0:B4:29"] = "Xiaomi";
            m["00:17:88"] = "Philips Hue"; m["BC:32:5F"] = "Hikvision"; m["C0:56:E3"] = "Hikvision";
            return m;
        }
    }
}
