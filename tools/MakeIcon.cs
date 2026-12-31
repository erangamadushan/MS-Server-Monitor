using System;

namespace MSServerMonitor
{
    internal static class MakeIcon
    {
        private static void Main(string[] args)
        {
            string outPath = args.Length > 0 ? args[0] : "MSServerMonitor.ico";
            IconHelper.SaveIcoFile(outPath);
            Console.WriteLine("Generated icon: " + outPath);
        }
    }
}
