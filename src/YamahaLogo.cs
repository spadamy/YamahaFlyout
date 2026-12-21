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

            // Exact pixel-snapped 1px renderer at 16x16 so straight edges match native Windows 11 tray icons (Ethernet/Volume)
            if (pixelSize == 16)
            {
                using (var finalBmp = new Bitmap(16, 16, PixelFormat.Format32bppArgb))
                {
                    Color fg = lightTaskbar
                        ? Color.FromArgb(255, 26, 26, 26)
                        : Color.FromArgb(255, 255, 255, 255);
                    RenderSpeaker16PxCrisp(finalBmp, fg);

                    if (isConnected && isPoweredOn && isMuted)
                    {
                        using (var g = Graphics.FromImage(finalBmp))
                        {
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            using (var cutPen = new Pen(
                                lightTaskbar ? Color.FromArgb(200, 238, 242, 248) : Color.FromArgb(220, 24, 24, 24),
                                2.4f))
                            {
                                cutPen.StartCap = LineCap.Round;
                                cutPen.EndCap = LineCap.Round;
                                g.DrawLine(cutPen, 1.5f, 1.5f, 14.0f, 14.0f);
                            }
                            using (var slashPen = new Pen(fg, 1.0f))
                            {
                                slashPen.StartCap = LineCap.Round;
                                slashPen.EndCap = LineCap.Round;
                                g.DrawLine(slashPen, 1.5f, 1.5f, 14.0f, 14.0f);
                            }
                        }
                    }

                    return NativeMethods.CreateIconFromBitmap(finalBmp);
                }
            }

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

                    // Always keep full native taskbar brightness (pure white on dark taskbar, crisp dark on light taskbar)
                    Color fg = lightTaskbar
                        ? Color.FromArgb(255, 26, 26, 26)
                        : Color.FromArgb(255, 255, 255, 255);

                    DrawFrontSpeakerRaw(hg, hiSize / 2.0f, hiSize / 2.0f, hiSize * 0.94f, fg, pixelSize <= 24);

                    if (isConnected && isPoweredOn && isMuted)
                    {
                        float pad = hiSize * 0.14f;
                        using (var cutPen = new Pen(
                            lightTaskbar ? Color.FromArgb(200, 238, 242, 248) : Color.FromArgb(220, 24, 24, 24),
                            Math.Max(2.0f * ss, hiSize * 0.14f)))
                        {
                            cutPen.StartCap = LineCap.Round;
                            cutPen.EndCap = LineCap.Round;
                            hg.DrawLine(cutPen, pad, pad, hiSize - pad, hiSize - pad);
                        }
                        using (var slashPen = new Pen(fg, Math.Max(1.0f * ss, hiSize * 0.0625f)))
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

                return NativeMethods.CreateIconFromBitmap(finalBmp);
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

        private static void RenderSpeaker16PxCrisp(Bitmap bmp, Color fg)
        {
            const int x0 = 2, x1 = 12, y0 = 0, y1 = 15;
            Color corner = Color.FromArgb(160, fg.R, fg.G, fg.B);

            // Exact 1px horizontal and vertical cabinet edges (matches Windows 11 Ethernet/Volume tray icons)
            for (int x = x0 + 1; x <= x1 - 1; x++)
            {
                bmp.SetPixel(x, y0, fg);
                bmp.SetPixel(x, y1, fg);
            }
            for (int y = y0 + 1; y <= y1 - 1; y++)
            {
                bmp.SetPixel(x0, y, fg);
                bmp.SetPixel(x1, y, fg);
            }
            bmp.SetPixel(x0, y0, corner);
            bmp.SetPixel(x1, y0, corner);
            bmp.SetPixel(x0, y1, corner);
            bmp.SetPixel(x1, y1, corner);

            // Crisp 1px radial-AA lower woofer ring centered cleanly on pixel (7, 10)
            const float cx = 7.5f;
            const float wfY = 10.5f;
            const float wfR = 3.0f;
            const float wfHalfStroke = 0.485f; // ~0.97px stroke so cardinal pixels stay near-solid 255 without thickening
            for (int py = y0 + 1; py <= y1 - 1; py++)
            {
                for (int px = x0 + 1; px <= x1 - 1; px++)
                {
                    double dx = (px + 0.5) - cx;
                    double dy = (py + 0.5) - wfY;
                    double dist = Math.Sqrt(dx * dx + dy * dy);
                    double cov = (wfHalfStroke + 0.5) - Math.Abs(dist - wfR);
                    if (cov > 0.02)
                    {
                        if (cov > 1.0) cov = 1.0;
                        int a = (int)Math.Round(cov * 255.0);
                        Color cur = bmp.GetPixel(px, py);
                        if (a > cur.A)
                        {
                            bmp.SetPixel(px, py, Color.FromArgb(a, fg.R, fg.G, fg.B));
                        }
                    }
                }
            }

            // Crisp single-pixel tweeter (7, 3) and woofer center dust-cap (7, 10)
            bmp.SetPixel(7, 3, fg);
            bmp.SetPixel(7, 10, fg);
        }

        private static void DrawFrontSpeakerRaw(Graphics g, float cx, float cy, float scale, Color color, bool smallDotTweeter)
        {
            float cabW = scale * 0.68f;
            float cabH = scale * 0.90f;
            float x = cx - (cabW / 2.0f);
            float y = cy - (cabH / 2.0f);
            float corner = Math.Max(1.6f, scale * 0.11f);
            // Match Windows 11 Segoe Fluent Icons 1/16 stroke weight (~1px at 16px)
            float stroke = Math.Max(1.0f, scale * 0.0625f);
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
            float twR = scale * 0.075f;
            if (smallDotTweeter)
            {
                float dotR = Math.Max(1.2f, scale * 0.056f);
                using (var b = new SolidBrush(color))
                {
                    g.FillEllipse(b, cx - dotR, twY - dotR, dotR * 2f, dotR * 2f);
                }
            }
            else
            {
                using (var twPen = new Pen(color, Math.Max(1.0f, stroke * 0.92f)))
                {
                    g.DrawEllipse(twPen, cx - twR, twY - twR, twR * 2f, twR * 2f);
                }
            }

            // Lower woofer ring + center dust-cap dot
            float wfY = y + (cabH * 0.675f);
            float wfR = scale * 0.185f;
            using (var wfPen = new Pen(color, Math.Max(1.0f, stroke * 0.95f)))
            {
                g.DrawEllipse(wfPen, cx - wfR, wfY - wfR, wfR * 2f, wfR * 2f);
            }

            float capR = Math.Max(1.0f, scale * 0.048f);
            using (var capBrush = new SolidBrush(color))
            {
                g.FillEllipse(capBrush, cx - capR, wfY - capR, capR * 2f, capR * 2f);
            }
        }
    }
}
