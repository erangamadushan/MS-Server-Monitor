using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Web.Script.Serialization;
using MSServerMonitor;

internal static class MonitorTests
{
    private static int _count;
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAILED: " + name);
        _count++;
    }

    private static void Range(string cidr, string first, string last, long count)
    {
        NetworkRange range;
        Check(NetworkRange.TryParse(cidr, out range), "parse " + cidr);
        Check(range.Count == count && range.AddressAt(0) == first &&
            range.AddressAt(count - 1) == last, "bounds " + cidr);
        Check(range.Contains(first) && range.Contains(last), "contains " + cidr);
    }

    public static int Main()
    {
        try
        {
            Range("192.168.1.42/24", "192.168.1.1", "192.168.1.254", 254);
            Range("192.168.3.42/23", "192.168.2.1", "192.168.3.254", 510);
            Range("10.0.0.3/30", "10.0.0.1", "10.0.0.2", 2);
            Range("10.0.0.3/31", "10.0.0.2", "10.0.0.3", 2);
            Range("10.0.0.3/32", "10.0.0.3", "10.0.0.3", 1);
            NetworkRange range;
            Check(!NetworkRange.TryParse("::1/128", out range), "reject IPv6");
            Check(!NetworkRange.TryParse("10.0.0.1/33", out range), "reject bad prefix");
            bool rejected = false;
            try { RouterManager.ResolveRange(new RouterProfile { SubnetCidr = "10.0.0.0/8" }); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "reject oversized scan");
            RouterProfile router = new RouterProfile { GatewayIp = "192.168.1.1" };
            Check(RouterManager.RouterBaseUrl(router) == "https://192.168.1.1", "HTTPS default");
            router.AllowInsecureHttp = true;
            Check(RouterManager.RouterBaseUrl(router) == "http://192.168.1.1", "explicit HTTP opt-in");
            Check(ProbeRunner.IsValidCertificate(SslPolicyErrors.None), "valid certificate");
            Check(!ProbeRunner.IsValidCertificate(SslPolicyErrors.RemoteCertificateNameMismatch), "reject invalid certificate");
            Check(!ProbeRunner.IsValidCertificate(SslPolicyErrors.RemoteCertificateChainErrors), "reject invalid chain");
            string hash = new string('a', 64);
            Check(UpdateProgressDialog.FindChecksum(hash + "  MSServerMonitor.exe", "MSServerMonitor.exe") == hash.ToUpperInvariant(), "checksum match");
            Check(UpdateProgressDialog.FindChecksum(hash + "  other.exe", "MSServerMonitor.exe") == "", "checksum missing");
            string json = new JavaScriptSerializer().Serialize(new ServiceEntry { Name = "path\\", Notes = "quote \" test" });
            ServiceEntry restored = new JavaScriptSerializer().Deserialize<ServiceEntry>(JsonPrettyHelper.FormatJson(json));
            Check(restored.Name == "path\\" && restored.Notes == "quote \" test", "JSON escaped strings");
            string ed, dd;
            StatusLevel status;
            ProbeRunner.EvaluateExpiry(DateTime.Today.AddDays(3).ToString("yyyy-MM-dd"), 14, 5, out ed, out dd, out status);
            Check(status == StatusLevel.CRIT, "expiry threshold");
            Console.WriteLine("Passed " + _count + " checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
