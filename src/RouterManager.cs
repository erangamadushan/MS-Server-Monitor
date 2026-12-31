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
            string prefix = GetSubnetPrefix(router);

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
                        if (string.IsNullOrEmpty(prefix) || ip.StartsWith(prefix + "."))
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
                            devices[ip] = selfDev;
                        }
                    }
                }
            }
            catch { }

            // 2. Parallel ARP + Ping sweep across /24 using 32 bounded worker threads + Join (zero EventWaitHandle race)
            if (!string.IsNullOrEmpty(prefix))
            {
                object sync = new object();
                int nextHost = 0;
                int workerCount = 32;
                Thread[] workers = new Thread[workerCount];

                for (int w = 0; w < workerCount; w++)
                {
                    workers[w] = new Thread(delegate()
                    {
                        while (true)
                        {
                            int hostNum = Interlocked.Increment(ref nextHost);
                            if (hostNum > 254) break;
                            try
                            {
                                string targetIp = prefix + "." + hostNum;
                                if (localIpToMac.ContainsKey(targetIp)) continue;

                                string mac = ArpResolve(targetIp);
                                long rtt = -1;
                                if (string.IsNullOrEmpty(mac))
                                {
                                    rtt = QuickPing(targetIp, 250);
                                    if (rtt >= 0) mac = ArpResolve(targetIp);
                                }
                                else
                                {
                                    rtt = QuickPing(targetIp, 250);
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

            // 3. Merge Router API data if MikroTik or Huawei
            if (router != null)
            {
                if (string.Equals(router.RouterType, "MikroTik", StringComparison.OrdinalIgnoreCase))
                    MergeMikroTikDevices(router, devices);
                else if (string.Equals(router.RouterType, "Huawei", StringComparison.OrdinalIgnoreCase))
                    MergeHuaweiDevices(router, devices);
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
            }

            List<LanDevice> list = new List<LanDevice>(devices.Values);
            list.Sort(delegate(LanDevice a, LanDevice b)
            {
                if (a.IsGateway != b.IsGateway) return a.IsGateway ? -1 : 1;
                if (a.IsLocalHost != b.IsLocalHost) return a.IsLocalHost ? -1 : 1;
                return CompareIp(a.IpAddress, b.IpAddress);
            });
            return list;
        }

        private static string GetSubnetPrefix(RouterProfile router)
        {
            if (router != null && !string.IsNullOrEmpty(router.SubnetCidr))
            {
                string[] parts = router.SubnetCidr.Split('/')[0].Split('.');
                if (parts.Length >= 3) return string.Format("{0}.{1}.{2}", parts[0], parts[1], parts[2]);
            }
            if (router != null && !string.IsNullOrEmpty(router.GatewayIp))
            {
                string[] parts = router.GatewayIp.Trim().Split('.');
                if (parts.Length == 4) return string.Format("{0}.{1}.{2}", parts[0], parts[1], parts[2]);
            }
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        string[] parts = ua.Address.ToString().Split('.');
                        if (parts.Length == 4) return string.Format("{0}.{1}.{2}", parts[0], parts[1], parts[2]);
                    }
                }
            }
            return "";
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
                IPHostEntry he = Dns.GetHostEntry(ip);
                if (he != null && !string.IsNullOrEmpty(he.HostName) && he.HostName != ip)
                    return he.HostName;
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
                    udp.Client.ReceiveTimeout = 140;
                    udp.Client.SendTimeout = 140;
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
                string baseUrl = "http://" + router.GatewayIp;

                string leasesJson = HttpGetWithAuth(baseUrl + "/rest/ip/dhcp-server/lease", auth);
                if (!string.IsNullOrEmpty(leasesJson))
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    object[] arr = js.DeserializeObject(leasesJson) as object[];
                    if (arr != null)
                    {
                        foreach (object item in arr)
                        {
                            Dictionary<string, object> d = item as Dictionary<string, object>;
                            if (d == null) continue;
                            string ip = d.ContainsKey("address") && d["address"] != null ? d["address"].ToString() : "";
                            string mac = d.ContainsKey("mac-address") && d["mac-address"] != null ? d["mac-address"].ToString().ToUpperInvariant() : "";
                            string host = d.ContainsKey("host-name") && d["host-name"] != null ? d["host-name"].ToString() : "";
                            string status = d.ContainsKey("status") && d["status"] != null ? d["status"].ToString() : "";
                            bool blocked = d.ContainsKey("blocked") && d["blocked"] != null && d["blocked"].ToString() == "true";

                            if (string.IsNullOrEmpty(ip)) continue;
                            LanDevice dev = devices.ContainsKey(ip) ? devices[ip] : new LanDevice { IpAddress = ip, LatencyMs = "-" };
                            if (!string.IsNullOrEmpty(mac)) dev.MacAddress = mac;
                            if (!string.IsNullOrEmpty(host)) dev.Hostname = host;
                            dev.Vendor = LookupVendor(dev.MacAddress);
                            dev.Source = "MikroTik DHCP";
                            dev.Status = blocked ? "Blocked" : (status == "bound" ? "Online" : status);
                            dev.IsBlocked = blocked;
                            if (!devices.ContainsKey(ip)) devices[ip] = dev;
                        }
                    }
                }
            }
            catch { }
        }

        private static void MergeHuaweiDevices(RouterProfile router, Dictionary<string, LanDevice> devices)
        {
            try
            {
                string baseUrl = "http://" + router.GatewayIp;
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
                    if (string.IsNullOrEmpty(ip)) continue;

                    LanDevice dev = devices.ContainsKey(ip) ? devices[ip] : new LanDevice { IpAddress = ip, LatencyMs = "-" };
                    if (!string.IsNullOrEmpty(mac)) dev.MacAddress = mac;
                    if (!string.IsNullOrEmpty(host)) dev.Hostname = host;
                    dev.Vendor = LookupVendor(dev.MacAddress);
                    dev.ConnectionType = string.Equals(iface, "Ethernet", StringComparison.OrdinalIgnoreCase) ? "LAN / Ethernet" : (string.IsNullOrEmpty(iface) ? "Wi-Fi / LAN" : iface);
                    dev.Source = "Router API";
                    if (string.IsNullOrEmpty(dev.Status)) dev.Status = "Online";
                    devices[ip] = dev;
                }
            }
            catch { }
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
                    HttpPostWithAuth("http://" + router.GatewayIp + "/rest/ip/firewall/filter/add", auth, body);
                    routerBlocked = true;
                }
                catch { }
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

            RunNetshFirewall(string.Format("advfirewall firewall delete rule name=\"MSMonitor-Block-{0}\"", dev.IpAddress));
            RunNetshFirewall(string.Format("advfirewall firewall delete rule name=\"MSMonitor-Block-{0}-Out\"", dev.IpAddress));

            if (cfg.LocalBlockedIps != null) cfg.LocalBlockedIps.Remove(dev.IpAddress);
            if (!string.IsNullOrEmpty(configPath)) ConfigManager.Save(configPath, cfg);

            message = string.Format("Unblocked {0} on local server firewall.", dev.IpAddress);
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

        private static string HttpGetCookies(string url, CookieContainer cookies, string reqToken)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 2500;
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
