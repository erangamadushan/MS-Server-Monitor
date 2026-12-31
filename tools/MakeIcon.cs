using System;

namespace SVGServerMonitor
{
    internal static class MakeIcon
    {
        private static void Main(string[] args)
        {
            string outPath = args.Length > 0 ? args[0] : "SVGServerMonitor.ico";
            IconHelper.SaveIcoFile(outPath);
            Console.WriteLine("Generated icon: " + outPath);
        }
    }
}
