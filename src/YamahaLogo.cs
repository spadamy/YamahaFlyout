using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace YamahaFlyout
{
    /// <summary>
    /// Renders the Windows-11-style transparent-background letter "Y" logo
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

                DrawLetterY(g, pixelSize / 2.0f, pixelSize / 2.0f, pixelSize * 0.90f, fg);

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

        public static void DrawLetterY(Graphics g, float cx, float cy, float scale, Color color)
        {
            float topY = cy - (scale * 0.43f);
            float botY = cy + (scale * 0.44f);
            float armOuterX = scale * 0.39f;
            float armStrokeX = scale * 0.145f;
            float stemHalfW = scale * 0.082f;
            float vInnerY = cy - (scale * 0.035f);
            float vOuterY = cy + (scale * 0.085f);

            PointF[] pts = new PointF[]
            {
                new PointF(cx - armOuterX, topY),
                new PointF(cx - armOuterX + armStrokeX, topY),
                new PointF(cx, vInnerY),
                new PointF(cx + armOuterX - armStrokeX, topY),
                new PointF(cx + armOuterX, topY),
                new PointF(cx + stemHalfW, vOuterY),
                new PointF(cx + stemHalfW, botY),
                new PointF(cx - stemHalfW, botY),
                new PointF(cx - stemHalfW, vOuterY)
            };

            using (var brush = new SolidBrush(color))
            {
                g.FillPolygon(brush, pts);
            }
        }
    }
}
