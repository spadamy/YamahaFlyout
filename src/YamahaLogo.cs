using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace YamahaFlyout
{
    /// <summary>
    /// Renders the Windows-11-style transparent-background front-facing speaker icon
    /// using pure GDI+ (zero WPF / zero DirectX).
    /// </summary>
    internal static class YamahaLogo
    {
        public static Icon CreateTrayIcon(int pixelSize, bool lightTaskbar, bool isPoweredOn, bool isMuted, bool isConnected)
        {
            if (pixelSize < 16) pixelSize = 16;
            if (pixelSize > 64) pixelSize = 64;

            using (var bmp = new Bitmap(pixelSize, pixelSize, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                int alpha;
                if (!isConnected) alpha = 120;
                else if (!isPoweredOn) alpha = 150;
                else alpha = 255;

                Color fg = lightTaskbar
                    ? Color.FromArgb(alpha, 26, 26, 26)
                    : Color.FromArgb(alpha, 255, 255, 255);

                DrawFrontSpeaker(g, pixelSize / 2.0f, pixelSize / 2.0f, pixelSize * 0.94f, fg);

                if (isConnected && isPoweredOn && isMuted)
                {
                    float pad = pixelSize * 0.14f;
                    using (var cutPen = new Pen(
                        lightTaskbar ? Color.FromArgb(200, 238, 242, 248) : Color.FromArgb(220, 24, 24, 24),
                        Math.Max(2.2f, pixelSize * 0.16f)))
                    {
                        cutPen.StartCap = LineCap.Round;
                        cutPen.EndCap = LineCap.Round;
                        g.DrawLine(cutPen, pad, pad, pixelSize - pad, pixelSize - pad);
                    }
                    using (var slashPen = new Pen(fg, Math.Max(1.25f, pixelSize * 0.085f)))
                    {
                        slashPen.StartCap = LineCap.Round;
                        slashPen.EndCap = LineCap.Round;
                        g.DrawLine(slashPen, pad, pad, pixelSize - pad, pixelSize - pad);
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (var temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
            }
        }

        public static void DrawFrontSpeaker(Graphics g, float cx, float cy, float scale, Color color)
        {
            float cabW = scale * 0.68f;
            float cabH = scale * 0.90f;
            float x = cx - (cabW / 2.0f);
            float y = cy - (cabH / 2.0f);
            float corner = Math.Max(2.0f, scale * 0.125f);
            float stroke = Math.Max(1.85f, scale * 0.105f);
            float d = corner * 2.0f;

            using (var cabPath = new GraphicsPath())
            {
                cabPath.AddArc(x, y, d, d, 180, 90);
                cabPath.AddArc(x + cabW - d, y, d, d, 270, 90);
                cabPath.AddArc(x + cabW - d, y + cabH - d, d, d, 0, 90);
                cabPath.AddArc(x, y + cabH - d, d, d, 90, 90);
                cabPath.CloseFigure();

                using (var pen = new Pen(color, stroke))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, cabPath);
                }
            }

            // Upper tweeter
            float twY = y + (cabH * 0.24f);
            float twR = scale * 0.082f;
            if (scale <= 24f)
            {
                float dotR = Math.Max(1.55f, scale * 0.092f);
                using (var b = new SolidBrush(color))
                {
                    g.FillEllipse(b, cx - dotR, twY - dotR, dotR * 2f, dotR * 2f);
                }
            }
            else
            {
                using (var twPen = new Pen(color, Math.Max(1.65f, stroke * 0.72f)))
                {
                    g.DrawEllipse(twPen, cx - twR, twY - twR, twR * 2f, twR * 2f);
                }
            }

            // Lower woofer ring + center dust-cap dot
            float wfY = y + (cabH * 0.675f);
            float wfR = scale * 0.172f;
            using (var wfPen = new Pen(color, Math.Max(1.65f, stroke * 0.78f)))
            {
                g.DrawEllipse(wfPen, cx - wfR, wfY - wfR, wfR * 2f, wfR * 2f);
            }

            float capR = Math.Max(1.25f, scale * 0.058f);
            using (var capBrush = new SolidBrush(color))
            {
                g.FillEllipse(capBrush, cx - capR, wfY - capR, capR * 2f, capR * 2f);
            }
        }
    }
}
