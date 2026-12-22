using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

class IconGen
{
    static GraphicsPath RoundedRect(RectangleF bounds, float radius)
    {
        float d = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    static byte[] RenderPng(int size)
    {
        using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.Clear(Color.Transparent);

            float pad = size * 0.04f;
            float rectSize = size - pad * 2f;
            float radius = size * 0.23f;
            var bgRect = new RectangleF(pad, pad, rectSize, rectSize);

            // Dark slate rounded square backdrop (Windows 11 Fluent style)
            using (var bgPath = RoundedRect(bgRect, radius))
            using (var bgBrush = new LinearGradientBrush(
                new PointF(0, pad),
                new PointF(0, size - pad),
                Color.FromArgb(255, 38, 43, 54),
                Color.FromArgb(255, 22, 25, 32)))
            {
                g.FillPath(bgBrush, bgPath);

                // Subtle soft radial glow behind the sun
                using (var glowPath = new GraphicsPath())
                {
                    float glowR = size * 0.44f;
                    glowPath.AddEllipse(size / 2f - glowR, size / 2f - glowR, glowR * 2f, glowR * 2f);
                    using (var pgb = new PathGradientBrush(glowPath))
                    {
                        pgb.CenterColor = Color.FromArgb(72, 96, 205, 255);
                        pgb.SurroundColors = new Color[] { Color.FromArgb(0, 96, 205, 255) };
                        g.SetClip(bgPath);
                        g.FillPath(pgb, glowPath);
                        g.ResetClip();
                    }
                }

                // Subtle inner rim border
                float borderW = Math.Max(1f, size * 0.025f);
                using (var borderPen = new Pen(Color.FromArgb(95, 130, 175, 220), borderW))
                {
                    g.DrawPath(borderPen, bgPath);
                }
            }

            float cx = size / 2f;
            float cy = size / 2f;

            // 8 warm golden rays
            float rayInner = size * 0.245f;
            float rayOuter = size * 0.355f;
            float rayW = Math.Max(1.3f, size * 0.068f);
            using (var rayPen = new Pen(Color.FromArgb(255, 255, 209, 102), rayW))
            {
                rayPen.StartCap = LineCap.Round;
                rayPen.EndCap = LineCap.Round;
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4.0;
                    float x1 = cx + (float)(Math.Cos(a) * rayInner);
                    float y1 = cy + (float)(Math.Sin(a) * rayInner);
                    float x2 = cx + (float)(Math.Cos(a) * rayOuter);
                    float y2 = cy + (float)(Math.Sin(a) * rayOuter);
                    g.DrawLine(rayPen, x1, y1, x2, y2);
                }
            }

            // Center HDR sun core (cyan-to-sky gradient with crisp white specular arc)
            float coreR = size * 0.175f;
            var coreRect = new RectangleF(cx - coreR, cy - coreR, coreR * 2f, coreR * 2f);
            using (var coreBrush = new LinearGradientBrush(
                new PointF(cx - coreR, cy - coreR),
                new PointF(cx + coreR, cy + coreR),
                Color.FromArgb(255, 128, 225, 255),
                Color.FromArgb(255, 42, 168, 240)))
            {
                g.FillEllipse(coreBrush, coreRect);
            }

            // Half-moon bright side / brightness contrast feel
            if (size >= 32)
            {
                using (var specPen = new Pen(Color.FromArgb(140, 255, 255, 255), Math.Max(1f, size * 0.025f)))
                {
                    specPen.StartCap = LineCap.Round;
                    specPen.EndCap = LineCap.Round;
                    g.DrawArc(specPen,
                        cx - coreR * 0.72f, cy - coreR * 0.72f,
                        coreR * 1.44f, coreR * 1.44f,
                        205, 80);
                }
            }

            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    static void Main(string[] args)
    {
        string outPath = args[0];
        int[] sizes = new int[] { 16, 24, 32, 48, 64, 128, 256 };
        var pngList = new List<byte[]>();
        foreach (int s in sizes)
        {
            pngList.Add(RenderPng(s));
        }

        using (var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
        using (var bw = new BinaryWriter(fs))
        {
            // ICONDIR header
            bw.Write((ushort)0); // reserved
            bw.Write((ushort)1); // type = icon
            bw.Write((ushort)sizes.Length);

            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i];
                byte[] data = pngList[i];
                bw.Write((byte)(s >= 256 ? 0 : s)); // width
                bw.Write((byte)(s >= 256 ? 0 : s)); // height
                bw.Write((byte)0);                  // color count
                bw.Write((byte)0);                  // reserved
                bw.Write((ushort)1);                // planes
                bw.Write((ushort)32);               // bit count
                bw.Write((uint)data.Length);        // size in bytes
                bw.Write((uint)offset);             // offset
                offset += data.Length;
            }

            foreach (byte[] data in pngList)
            {
                bw.Write(data);
            }
        }

        Console.WriteLine("Generated icon: " + outPath);
    }
}
