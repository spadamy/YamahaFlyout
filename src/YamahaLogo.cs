using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace YamahaFlyout
{
    /// <summary>
    /// Renders the Windows-11-style transparent-background front-facing speaker icon
    /// using 4x supersampled GDI+ downsampling for ultra-crisp subpixel edges at every DPI.
    /// </summary>
    internal static class YamahaLogo
    {
        public static Icon CreateTrayIcon(int pixelSize, bool lightTaskbar, bool isPoweredOn, bool isMuted, bool isConnected)
        {
            if (pixelSize < 16) pixelSize = 16;
            if (pixelSize > 64) pixelSize = 64;

            int ss = 4;
            int hiSize = pixelSize * ss;

            using (var hiBmp = new Bitmap(hiSize, hiSize, PixelFormat.Format32bppPArgb))
            using (var finalBmp = new Bitmap(pixelSize, pixelSize, PixelFormat.Format32bppArgb))
            {
                using (var hg = Graphics.FromImage(hiBmp))
                {
                    hg.SmoothingMode = SmoothingMode.HighQuality;
                    hg.CompositingQuality = CompositingQuality.HighQuality;
                    hg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    hg.Clear(Color.Transparent);

                    int alpha;
                    if (!isConnected) alpha = 120;
                    else if (!isPoweredOn) alpha = 150;
                    else alpha = 255;

                    Color fg = lightTaskbar
                        ? Color.FromArgb(alpha, 26, 26, 26)
                        : Color.FromArgb(alpha, 255, 255, 255);

                    DrawFrontSpeakerRaw(hg, hiSize / 2.0f, hiSize / 2.0f, hiSize * 0.94f, fg, pixelSize <= 24);

                    if (isConnected && isPoweredOn && isMuted)
                    {
                        float pad = hiSize * 0.14f;
                        using (var cutPen = new Pen(
                            lightTaskbar ? Color.FromArgb(200, 238, 242, 248) : Color.FromArgb(220, 24, 24, 24),
                            Math.Max(2.2f * ss, hiSize * 0.16f)))
                        {
                            cutPen.StartCap = LineCap.Round;
                            cutPen.EndCap = LineCap.Round;
                            hg.DrawLine(cutPen, pad, pad, hiSize - pad, hiSize - pad);
                        }
                        using (var slashPen = new Pen(fg, Math.Max(1.35f * ss, hiSize * 0.088f)))
                        {
                            slashPen.StartCap = LineCap.Round;
                            slashPen.EndCap = LineCap.Round;
                            hg.DrawLine(slashPen, pad, pad, hiSize - pad, hiSize - pad);
                        }
                    }
                }

                using (var fgG = Graphics.FromImage(finalBmp))
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    fgG.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    fgG.CompositingQuality = CompositingQuality.HighQuality;
                    fgG.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    fgG.Clear(Color.Transparent);
                    fgG.DrawImage(hiBmp, new Rectangle(0, 0, pixelSize, pixelSize), 0, 0, hiSize, hiSize, GraphicsUnit.Pixel, ia);
                }

                IntPtr hIcon = finalBmp.GetHicon();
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

        /// <summary>
        /// Draws a 4x supersampled front-facing speaker centered at (cx, cy) with zero jagged pixels.
        /// </summary>
        public static void DrawFrontSpeaker(Graphics g, float cx, float cy, float scale, Color color)
        {
            int dstSize = Math.Max(12, (int)Math.Ceiling(scale + 2f));
            int ss = 4;
            int hiSize = dstSize * ss;

            using (var hiBmp = new Bitmap(hiSize, hiSize, PixelFormat.Format32bppPArgb))
            {
                using (var hg = Graphics.FromImage(hiBmp))
                {
                    hg.SmoothingMode = SmoothingMode.HighQuality;
                    hg.CompositingQuality = CompositingQuality.HighQuality;
                    hg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    hg.Clear(Color.Transparent);
                    DrawFrontSpeakerRaw(hg, hiSize / 2.0f, hiSize / 2.0f, scale * ss, color, scale <= 24f);
                }

                GraphicsState state = g.Save();
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    int x = (int)Math.Round(cx - dstSize / 2.0f);
                    int y = (int)Math.Round(cy - dstSize / 2.0f);
                    g.DrawImage(hiBmp, new Rectangle(x, y, dstSize, dstSize), 0, 0, hiSize, hiSize, GraphicsUnit.Pixel, ia);
                }
                g.Restore(state);
            }
        }

        private static void DrawFrontSpeakerRaw(Graphics g, float cx, float cy, float scale, Color color, bool smallDotTweeter)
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
            if (smallDotTweeter)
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
