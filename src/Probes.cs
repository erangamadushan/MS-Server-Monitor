using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.ServiceProcess;

namespace MSServerMonitor
{
    public static class ProbeRunner
    {
        public static void EvaluateExpiry(string expiryStr, int warnDays, int critDays,
            out string expiryDisplay, out string daysLeftDisplay, out StatusLevel expiryStatus)
        {
            expiryStatus = StatusLevel.OK;
            if (string.IsNullOrEmpty(expiryStr) || expiryStr.Trim().Length == 0)
            {
                expiryDisplay = "-";
                daysLeftDisplay = "-";
                return;
            }

            string trimmed = expiryStr.Trim();
            if (string.Equals(trimmed, "Perpetual", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "Unlimited", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "Never", StringComparison.OrdinalIgnoreCase))
            {
                expiryDisplay = "Perpetual";
                daysLeftDisplay = "Never";
                return;
            }

            DateTime dt;
            if (!DateTime.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out dt))
            {
                if (!DateTime.TryParse(trimmed, out dt))
                {
                    expiryDisplay = trimmed;
                    daysLeftDisplay = "?";
                    return;
                }
            }

            int days = (int)Math.Ceiling((dt.Date - DateTime.Today).TotalDays);
            expiryDisplay = dt.ToString("yyyy-MM-dd");
            daysLeftDisplay = string.Format("{0} d", days);

            if (days <= 0)
            {
                expiryStatus = StatusLevel.CRIT;
                daysLeftDisplay = days == 0 ? "TODAY" : string.Format("EXPIRED ({0}d)", Math.Abs(days));
            }
            else if (days <= critDays)
            {
                expiryStatus = StatusLevel.CRIT;
            }
            else if (days <= warnDays)
            {
                expiryStatus = StatusLevel.WARN;
            }
        }

        public static TrackedResult RunServiceProbe(ServiceEntry entry, MonitorConfig cfg, HashSet<int> listeningPorts)
        {
            TrackedResult res = new TrackedResult();
            res.Id = entry.Id;
            res.Category = string.IsNullOrEmpty(entry.Category) ? "Custom" : entry.Category;
            res.Name = entry.Name;
            res.Notes = entry.Notes ?? "";
            res.IsEditable = true;
            res.SourceEntry = entry;

            string ptype = (entry.ProbeType ?? "EXPIRY").Trim().ToUpperInvariant();
            string target = (entry.Target ?? "").Trim();
            res.TargetDisplay = entry.Port > 0 && !string.IsNullOrEmpty(target) && ptype == "TCP"
                ? string.Format("{0}:{1}", target, entry.Port)
                : (ptype == "PORT" && entry.Port > 0 ? string.Format("localhost:{0}", entry.Port) : (string.IsNullOrEmpty(target) ? "-" : target));

            StatusLevel probeLevel = StatusLevel.OK;
            string probeMsg = "Configured";

            try
            {
                if (ptype == "TCP")
                {
                    if (string.IsNullOrEmpty(target) || entry.Port <= 0)
                    {
                        probeLevel = StatusLevel.WARN;
                        probeMsg = "Missing host/port";
                    }
                    else
                    {
                        long ms;
                        string err;
                        if (TcpCheck(target, entry.Port, cfg.TcpTimeoutMs, out ms, out err))
                        {
                            probeLevel = StatusLevel.OK;
                            probeMsg = string.Format("ONLINE ({0} ms)", ms);
                        }
                        else
                        {
                            probeLevel = StatusLevel.CRIT;
                            probeMsg = string.Format("DOWN ({0})", err);
                        }
                    }
                }
                else if (ptype == "HTTP" || ptype == "HTTPS")
                {
                    string url = target;
                    if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                        !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        url = "https://" + url;
                    }
                    long ms;
                    int code;
                    DateTime? sslExpiry;
                    string err;
                    if (HttpCheck(url, cfg.HttpTimeoutMs, out code, out ms, out sslExpiry, out err))
                    {
                        probeLevel = code >= 400 ? StatusLevel.WARN : StatusLevel.OK;
                        probeMsg = string.Format("HTTP {0} ({1} ms)", code, ms);
                        if (sslExpiry.HasValue && string.IsNullOrEmpty(entry.ExpiryDate))
                        {
                            // Auto-surface remote TLS cert expiry if entry didn't set a manual expiry
                            entry.ExpiryDate = sslExpiry.Value.ToString("yyyy-MM-dd");
                        }
                    }
                    else
                    {
                        probeLevel = StatusLevel.CRIT;
                        probeMsg = string.Format("FAIL ({0})", err);
                    }
                }
                else if (ptype == "DNS")
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    IPAddress[] addrs = Dns.GetHostAddresses(target);
                    sw.Stop();
                    if (addrs != null && addrs.Length > 0)
                    {
                        probeLevel = StatusLevel.OK;
                        probeMsg = string.Format("OK -> {0} ({1} ms)", addrs[0], sw.ElapsedMilliseconds);
                    }
                    else
                    {
                        probeLevel = StatusLevel.CRIT;
                        probeMsg = "No DNS records";
                    }
                }
                else if (ptype == "PORT")
                {
                    if (entry.Port <= 0)
                    {
                        probeLevel = StatusLevel.WARN;
                        probeMsg = "Invalid port";
                    }
                    else if (listeningPorts.Contains(entry.Port))
                    {
                        probeLevel = StatusLevel.OK;
                        probeMsg = string.Format("Listening :{0}", entry.Port);
                    }
                    else
                    {
                        probeLevel = StatusLevel.CRIT;
                        probeMsg = string.Format("Port :{0} NOT listening", entry.Port);
                    }
                }
                else if (ptype == "SERVICE")
                {
                    using (ServiceController sc = new ServiceController(target))
                    {
                        ServiceControllerStatus st = sc.Status;
                        if (st == ServiceControllerStatus.Running)
                        {
                            probeLevel = StatusLevel.OK;
                            probeMsg = "Running";
                        }
                        else
                        {
                            probeLevel = StatusLevel.CRIT;
                            probeMsg = st.ToString();
                        }
                    }
                }
                else // EXPIRY / NONE
                {
                    probeLevel = StatusLevel.OK;
                    probeMsg = "Tracked";
                }
            }
            catch (Exception ex)
            {
                probeLevel = StatusLevel.CRIT;
                probeMsg = ex.Message;
            }

            string expDisp;
            string daysDisp;
            StatusLevel expLevel;
            EvaluateExpiry(entry.ExpiryDate, entry.WarnDays > 0 ? entry.WarnDays : 14,
                entry.CritDays > 0 ? entry.CritDays : 5, out expDisp, out daysDisp, out expLevel);

            res.ProbeStatus = probeMsg;
            res.ExpiryDisplay = expDisp;
            res.DaysLeftDisplay = daysDisp;
            res.Status = (StatusLevel)Math.Max((int)probeLevel, (int)expLevel);
            return res;
        }

        public static bool TcpCheck(string host, int port, int timeoutMs, out long elapsedMs, out string error)
        {
            elapsedMs = 0;
            error = "";
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                using (TcpClient client = new TcpClient())
                {
                    IAsyncResult ar = client.BeginConnect(host, port, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(timeoutMs, false);
                    if (!ok)
                    {
                        sw.Stop();
                        elapsedMs = sw.ElapsedMilliseconds;
                        error = "Timeout";
                        return false;
                    }
                    client.EndConnect(ar);
                    sw.Stop();
                    elapsedMs = sw.ElapsedMilliseconds;
                    return true;
                }
            }
            catch (Exception ex)
            {
                sw.Stop();
                elapsedMs = sw.ElapsedMilliseconds;
                error = ex.Message;
                return false;
            }
        }

        public static bool IsValidCertificate(System.Net.Security.SslPolicyErrors errors)
        {
            return errors == System.Net.Security.SslPolicyErrors.None;
        }

        public static bool HttpCheck(string url, int timeoutMs, out int statusCode, out long elapsedMs,
            out DateTime? sslExpiry, out string error)
        {
            statusCode = 0;
            elapsedMs = 0;
            sslExpiry = null;
            error = "";
            Stopwatch sw = Stopwatch.StartNew();

            DateTime? capturedExpiry = null;
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            }
            catch
            {
            }

            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.AllowAutoRedirect = true;
                req.UserAgent = "MSServerMonitor/1.0";
                req.ServerCertificateValidationCallback = delegate(object sender, X509Certificate cert, X509Chain chain, SslPolicyErrors sslErrors)
                {
                    if (cert != null)
                    {
                        try
                        {
                            X509Certificate2 c2 = new X509Certificate2(cert);
                            capturedExpiry = c2.NotAfter;
                        }
                        catch
                        {
                        }
                    }
                    return IsValidCertificate(sslErrors);
                };

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    sw.Stop();
                    elapsedMs = sw.ElapsedMilliseconds;
                    statusCode = (int)resp.StatusCode;
                    sslExpiry = capturedExpiry;
                    return true;
                }
            }
            catch (WebException wex)
            {
                sw.Stop();
                elapsedMs = sw.ElapsedMilliseconds;
                sslExpiry = capturedExpiry;
                HttpWebResponse resp = wex.Response as HttpWebResponse;
                if (resp != null)
                {
                    statusCode = (int)resp.StatusCode;
                    resp.Close();
                    return true;
                }
                error = wex.Message;
                return false;
            }
            catch (Exception ex)
            {
                sw.Stop();
                elapsedMs = sw.ElapsedMilliseconds;
                error = ex.Message;
                return false;
            }
        }

        public static HashSet<int> GetListeningTcpPorts()
        {
            HashSet<int> ports = new HashSet<int>();
            try
            {
                IPEndPoint[] endpoints = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                foreach (IPEndPoint ep in endpoints)
                {
                    ports.Add(ep.Port);
                }
            }
            catch
            {
            }
            return ports;
        }
    }
}
