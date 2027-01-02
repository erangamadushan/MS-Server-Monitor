using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace MSServerMonitor
{
    // IPv4 ranges use network byte order independently of the host architecture.
    public sealed class NetworkRange
    {
        public uint First { get; private set; }
        public uint Last { get; private set; }
        public long Count { get { return (long)Last - First + 1; } }

        public static bool TryParse(string cidr, out NetworkRange range)
        {
            range = null;
            string[] parts = (cidr ?? "").Trim().Split('/');
            IPAddress ip;
            int bits;
            if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out ip) ||
                ip.AddressFamily != AddressFamily.InterNetwork ||
                !int.TryParse(parts[1], out bits) || bits < 0 || bits > 32) return false;
            uint address = ToNumber(ip);
            uint mask = bits == 0 ? 0U : uint.MaxValue << (32 - bits);
            uint network = address & mask;
            uint broadcast = network | ~mask;
            // /31 point-to-point links and /32 hosts have usable endpoint addresses.
            range = new NetworkRange {
                First = bits < 31 ? network + 1 : network,
                Last = bits < 31 ? broadcast - 1 : broadcast
            };
            return true;
        }

        public static uint ToNumber(IPAddress ip)
        {
            byte[] b = ip.GetAddressBytes();
            if (b.Length != 4) throw new ArgumentException("IPv4 required");
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        public string AddressAt(long offset)
        {
            if (offset < 0 || offset >= Count) throw new ArgumentOutOfRangeException("offset");
            uint n = (uint)(First + offset);
            return new IPAddress(new byte[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n }).ToString();
        }

        public bool Contains(string address)
        {
            IPAddress ip;
            if (!IPAddress.TryParse(address, out ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
            uint n = ToNumber(ip);
            return n >= First && n <= Last;
        }
    }

    public static class DiagnosticLog
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, DateTime> Recent = new Dictionary<string, DateTime>();
        private static string _path;

        public static void Initialize(string directory)
        {
            lock (Gate) _path = Path.Combine(directory, "diagnostics.log");
        }

        // Exception messages can contain URLs, tokens or credentials. Log types and locations only.
        public static void Record(string location, Exception error)
        {
            if (error == null) return;
            lock (Gate)
            {
                if (string.IsNullOrEmpty(_path)) return;
                string key = location + ":" + error.GetType().FullName;
                DateTime last;
                if (Recent.TryGetValue(key, out last) && DateTime.UtcNow - last < TimeSpan.FromMinutes(5)) return;
                try
                {
                    if (File.Exists(_path) && new FileInfo(_path).Length > 1024 * 1024)
                    {
                        string previous = _path + ".1";
                        if (File.Exists(previous)) File.Delete(previous);
                        File.Move(_path, previous);
                    }
                    File.AppendAllText(_path, DateTime.UtcNow.ToString("o") + " " + key + Environment.NewLine);
                    Recent[key] = DateTime.UtcNow;
                }
                catch { }
            }
        }
    }
}
