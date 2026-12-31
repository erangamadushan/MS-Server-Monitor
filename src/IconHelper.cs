using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace SVGServerMonitor
{
    public static class IconHelper
    {
        public static Icon CreateStatusIcon(StatusLevel level)
        {
            Color accent;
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
            using (Bitmap bmp = DrawLogoBitmap(32, accent))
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

        public static Bitmap DrawLogoBitmap(int size, Color accent)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                float pad = size * 0.08f;
                float w = size - pad * 2f;
                float h = size - pad * 2f;

                using (GraphicsPath path = CreateRoundedRect(new RectangleF(pad, pad, w, h), size * 0.22f))
                {
                    using (LinearGradientBrush bg = new LinearGradientBrush(
                        new RectangleF(pad, pad, w, h),
                        Color.FromArgb(15, 23, 42),
                        Color.FromArgb(30, 41, 59),
                        45f))
                    {
                        g.FillPath(bg, path);
                    }
                    using (Pen borderPen = new Pen(accent, Math.Max(1.5f, size * 0.07f)))
                    {
                        g.DrawPath(borderPen, path);
                    }
                }

                // Pulse heartbeat line inside
                float midY = size * 0.54f;
                PointF[] pts = new PointF[]
                {
                    new PointF(size * 0.16f, midY),
                    new PointF(size * 0.34f, midY),
                    new PointF(size * 0.43f, size * 0.26f),
                    new PointF(size * 0.54f, size * 0.74f),
                    new PointF(size * 0.65f, size * 0.40f),
                    new PointF(size * 0.72f, midY),
                    new PointF(size * 0.84f, midY)
                };
                using (Pen pulsePen = new Pen(accent, Math.Max(1.8f, size * 0.085f)))
                {
                    pulsePen.LineJoin = LineJoin.Round;
                    pulsePen.StartCap = LineCap.Round;
                    pulsePen.EndCap = LineCap.Round;
                    g.DrawLines(pulsePen, pts);
                }
            }
            return bmp;
        }

        public static void SaveIcoFile(string path)
        {
            int[] sizes = new int[] { 16, 32, 48, 256 };
            byte[][] pngData = new byte[sizes.Length][];
            Color accent = Color.FromArgb(56, 189, 248);

            for (int i = 0; i < sizes.Length; i++)
            {
                using (Bitmap bmp = DrawLogoBitmap(sizes[i], accent))
                using (MemoryStream ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    pngData[i] = ms.ToArray();
                }
            }

            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0); // reserved
                bw.Write((ushort)1); // icon type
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
