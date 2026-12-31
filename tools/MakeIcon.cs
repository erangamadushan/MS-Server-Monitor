using System;

namespace MSServerMonitor
{
    internal static class MakeIcon
    {
        private static void Main(string[] args)
        {
            string outIco = args.Length > 0 ? args[0] : "MSServerMonitor.ico";
            string srcPng = args.Length > 1 ? args[1] : "ms-logo.png";
            IconHelper.SaveIcoFile(outIco, srcPng);
            Console.WriteLine("Generated icon: " + outIco);
        }
    }
}
