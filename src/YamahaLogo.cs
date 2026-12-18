using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace YamahaFlyout
{
    /// <summary>
    /// Renders the Windows-11-style transparent-background letter "Y" logo:
    /// - Crisp DPI-aware monochrome system tray icon matching Windows 11 taskbar glyphs
    /// - Vector WPF FrameworkElement for the flyout cards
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
                g.Clear(System.Drawing.Color.Transparent);

                int alpha;
                if (!isConnected)
                    alpha = 120;
                else if (!isPoweredOn)
                    alpha = 150;
                else
                    alpha = 255;

                System.Drawing.Color fg = lightTaskbar
                    ? System.Drawing.Color.FromArgb(alpha, 26, 26, 26)
                    : System.Drawing.Color.FromArgb(alpha, 255, 255, 255);

                float cx = pixelSize / 2.0f;
                float cy = pixelSize / 2.0f;
                float scale = pixelSize * 0.90f;

                using (var yPath = CreateLetterYGdiPath(cx, cy, scale))
                using (var brush = new SolidBrush(fg))
                {
                    g.FillPath(brush, yPath);
                }

                // Subtle Windows-style mute slash when connected, ON, and muted
                if (isConnected && isPoweredOn && isMuted)
                {
                    float pad = pixelSize * 0.14f;
                    using (var cutPen = new System.Drawing.Pen(
                        lightTaskbar ? System.Drawing.Color.FromArgb(200, 238, 242, 248) : System.Drawing.Color.FromArgb(220, 24, 24, 24),
                        Math.Max(2.2f, pixelSize * 0.16f)))
                    {
                        cutPen.StartCap = LineCap.Round;
                        cutPen.EndCap = LineCap.Round;
                        g.DrawLine(cutPen, pad, pad, pixelSize - pad, pixelSize - pad);
                    }
                    using (var slashPen = new System.Drawing.Pen(fg, Math.Max(1.25f, pixelSize * 0.085f)))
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

        private static GraphicsPath CreateLetterYGdiPath(float cx, float cy, float scale)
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

            var path = new GraphicsPath();
            path.AddPolygon(pts);
            return path;
        }

        /// <summary>
        /// Builds a crisp transparent-background vector WPF letter "Y" glyph
        /// for display inside the flyout cards.
        /// </summary>
        public static FrameworkElement CreateWpfGlyph(double size, System.Windows.Media.Brush fillBrush)
        {
            var canvas = new Canvas
            {
                Width = size,
                Height = size,
                Background = System.Windows.Media.Brushes.Transparent,
                SnapsToDevicePixels = false
            };

            double cx = size / 2.0;
            double cy = size / 2.0;
            double scale = size * 0.90;

            double topY = cy - (scale * 0.43);
            double botY = cy + (scale * 0.44);
            double armOuterX = scale * 0.39;
            double armStrokeX = scale * 0.145;
            double stemHalfW = scale * 0.082;
            double vInnerY = cy - (scale * 0.035);
            double vOuterY = cy + (scale * 0.085);

            var poly = new Polygon
            {
                Fill = fillBrush,
                Points = new PointCollection
                {
                    new System.Windows.Point(cx - armOuterX, topY),
                    new System.Windows.Point(cx - armOuterX + armStrokeX, topY),
                    new System.Windows.Point(cx, vInnerY),
                    new System.Windows.Point(cx + armOuterX - armStrokeX, topY),
                    new System.Windows.Point(cx + armOuterX, topY),
                    new System.Windows.Point(cx + stemHalfW, vOuterY),
                    new System.Windows.Point(cx + stemHalfW, botY),
                    new System.Windows.Point(cx - stemHalfW, botY),
                    new System.Windows.Point(cx - stemHalfW, vOuterY)
                }
            };

            canvas.Children.Add(poly);
            return canvas;
        }
    }
}
