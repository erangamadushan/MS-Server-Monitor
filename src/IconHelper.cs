using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;

namespace MSServerMonitor
{
    public static class IconHelper
    {
        public static Bitmap LoadEmbeddedLogo(string fallbackPngPath)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("ms-logo.png"))
                {
                    if (s != null) return new Bitmap(s);
                }
            }
            catch { }

            if (!string.IsNullOrEmpty(fallbackPngPath) && File.Exists(fallbackPngPath))
            {
                try { return new Bitmap(fallbackPngPath); } catch { }
            }
            return null;
        }

        public static Icon CreateStatusIcon(StatusLevel level)
        {
            Color accent;
            bool showDot = true;
            switch (level)
            {
                case StatusLevel.CRIT:
                    accent = Color.FromArgb(239, 68, 68);
                    break;
                case StatusLevel.WARN:
                    accent = Color.FromArgb(245, 158, 11);
                    break;
                default:
                    accent = Color.FromArgb(16, 185, 129);
                    break;
            }
            using (Bitmap bmp = DrawLogoBitmap(32, accent, showDot, null))
            {
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        public static Bitmap DrawLogoBitmap(int size, Color statusColor, bool drawStatusDot, string fallbackPngPath)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                using (Bitmap logo = LoadEmbeddedLogo(fallbackPngPath))
                {
                    if (logo != null)
                    {
                        float pad = drawStatusDot ? size * 0.04f : size * 0.02f;
                        g.DrawImage(logo, new RectangleF(pad, pad, size - pad * 2f, size - pad * 2f));
                    }
                    else
                    {
                        float pad = size * 0.04f;
                        using (GraphicsPath path = CreateRoundedRect(new RectangleF(pad, pad, size - pad * 2f, size - pad * 2f), size * 0.22f))
                        using (SolidBrush bg = new SolidBrush(Color.FromArgb(13, 16, 22)))
                        using (Pen borderPen = new Pen(Color.FromArgb(55, 65, 81), Math.Max(1f, size * 0.04f)))
                        {
                            g.FillPath(bg, path);
                            g.DrawPath(borderPen, path);
                        }
                    }
                }

                if (drawStatusDot)
                {
                    float dotSize = Math.Max(7f, size * 0.30f);
                    float dx = size - dotSize - size * 0.02f;
                    float dy = size - dotSize - size * 0.02f;
                    using (SolidBrush ring = new SolidBrush(Color.FromArgb(13, 16, 22)))
                    using (SolidBrush dot = new SolidBrush(statusColor))
                    {
                        g.FillEllipse(ring, dx - 1.5f, dy - 1.5f, dotSize + 3f, dotSize + 3f);
                        g.FillEllipse(dot, dx, dy, dotSize, dotSize);
                    }
                }
            }
            return bmp;
        }

        public static void SaveIcoFile(string outIcoPath, string sourcePngPath)
        {
            int[] sizes = new int[] { 16, 32, 48, 256 };
            byte[][] pngData = new byte[sizes.Length][];
            Color accent = Color.FromArgb(249, 115, 22);

            for (int i = 0; i < sizes.Length; i++)
            {
                using (Bitmap bmp = DrawLogoBitmap(sizes[i], accent, false, sourcePngPath))
                using (MemoryStream ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    pngData[i] = ms.ToArray();
                }
            }

            using (FileStream fs = new FileStream(outIcoPath, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0);
                bw.Write((ushort)1);
                bw.Write((ushort)sizes.Length);

                int offset = 6 + (16 * sizes.Length);
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte dim = sizes[i] >= 256 ? (byte)0 : (byte)sizes[i];
                    bw.Write(dim);
                    bw.Write(dim);
                    bw.Write((byte)0);
                    bw.Write((byte)0);
                    bw.Write((ushort)1);
                    bw.Write((ushort)32);
                    bw.Write((uint)pngData[i].Length);
                    bw.Write((uint)offset);
                    offset += pngData[i].Length;
                }

                for (int i = 0; i < sizes.Length; i++)
                {
                    bw.Write(pngData[i]);
                }
            }
        }

        private static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);
    }
}
