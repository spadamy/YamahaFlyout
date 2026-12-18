using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace YamahaFlyout
{
    /// <summary>
    /// Renders the Windows-11-style Yamaha three crossed tuning forks logo:
    /// - Crisp DPI-aware monochrome system tray icon matching Windows 11 taskbar glyphs
    /// - Vector WPF FrameworkElement for the flyout header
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
                    alpha = 115;
                else if (!isPoweredOn)
                    alpha = 145;
                else
                    alpha = 255;

                System.Drawing.Color fg = lightTaskbar
                    ? System.Drawing.Color.FromArgb(alpha, 26, 26, 26)
                    : System.Drawing.Color.FromArgb(alpha, 255, 255, 255);

                float cx = pixelSize / 2.0f;
                float cy = pixelSize / 2.0f;
                float r = pixelSize * 0.425f;

                DrawForksGdi(g, cx, cy, r, fg);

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

        private static void DrawForksGdi(Graphics g, float cx, float cy, float radius, System.Drawing.Color color)
        {
            float ringW = Math.Max(1.25f, radius * 0.145f);
            using (var ringPen = new System.Drawing.Pen(color, ringW))
            {
                ringPen.LineJoin = LineJoin.Round;
                g.DrawEllipse(ringPen, cx - radius, cy - radius, radius * 2.0f, radius * 2.0f);
            }

            float tineW = Math.Max(1.05f, radius * 0.105f);
            using (var forkPen = new System.Drawing.Pen(color, tineW))
            {
                forkPen.StartCap = LineCap.Round;
                forkPen.EndCap = LineCap.Round;
                forkPen.LineJoin = LineJoin.Round;

                float halfGap = radius * 0.14f;
                float prongTipY = -radius * 0.87f;
                float yokeTopY = -radius * 0.36f;
                float yokeBottomY = -radius * 0.19f;
                float stemEndY = radius * 0.78f;

                float[] angles = { 0f, 120f, 240f };
                foreach (float angle in angles)
                {
                    GraphicsState state = g.Save();
                    g.TranslateTransform(cx, cy);
                    g.RotateTransform(angle);

                    using (var path = new GraphicsPath())
                    {
                        path.AddLine(-halfGap, prongTipY, -halfGap, yokeTopY);
                        path.AddBezier(-halfGap, yokeTopY, -halfGap, yokeBottomY, halfGap, yokeBottomY, halfGap, yokeTopY);
                        path.AddLine(halfGap, yokeTopY, halfGap, prongTipY);
                        g.DrawPath(forkPen, path);
                    }

                    g.DrawLine(forkPen, 0f, yokeBottomY + radius * 0.02f, 0f, stemEndY);
                    g.Restore(state);
                }
            }

            float hubR = tineW * 0.65f;
            using (var hubBrush = new SolidBrush(color))
            {
                g.FillEllipse(hubBrush, cx - hubR, cy - hubR, hubR * 2.0f, hubR * 2.0f);
            }
        }

        /// <summary>
        /// Builds a crisp vector WPF Canvas of the Windows-style Yamaha tuning forks icon
        /// for display inside the flyout header.
        /// </summary>
        public static FrameworkElement CreateWpfGlyph(double size, System.Windows.Media.Brush strokeBrush)
        {
            var canvas = new Canvas
            {
                Width = size,
                Height = size,
                SnapsToDevicePixels = false
            };

            double cx = size / 2.0;
            double cy = size / 2.0;
            double r = size * 0.43;
            double ringStroke = Math.Max(1.3, r * 0.145);
            double tineStroke = Math.Max(1.1, r * 0.105);

            var ring = new Ellipse
            {
                Width = r * 2.0,
                Height = r * 2.0,
                Stroke = strokeBrush,
                StrokeThickness = ringStroke
            };
            Canvas.SetLeft(ring, cx - r);
            Canvas.SetTop(ring, cy - r);
            canvas.Children.Add(ring);

            double halfGap = r * 0.135;
            double prongTipY = -r * 0.86;
            double yokeTopY = -r * 0.36;
            double yokeBottomY = -r * 0.19;
            double stemEndY = r * 0.77;

            double[] angles = { 0.0, 120.0, 240.0 };
            foreach (double angle in angles)
            {
                var fig = new PathFigure
                {
                    StartPoint = new System.Windows.Point(-halfGap, prongTipY),
                    IsClosed = false
                };
                fig.Segments.Add(new LineSegment(new System.Windows.Point(-halfGap, yokeTopY), true));
                fig.Segments.Add(new BezierSegment(
                    new System.Windows.Point(-halfGap, yokeBottomY),
                    new System.Windows.Point(halfGap, yokeBottomY),
                    new System.Windows.Point(halfGap, yokeTopY),
                    true));
                fig.Segments.Add(new LineSegment(new System.Windows.Point(halfGap, prongTipY), true));

                var stemFig = new PathFigure
                {
                    StartPoint = new System.Windows.Point(0, yokeBottomY + r * 0.02),
                    IsClosed = false
                };
                stemFig.Segments.Add(new LineSegment(new System.Windows.Point(0, stemEndY), true));

                var geom = new PathGeometry();
                geom.Figures.Add(fig);
                geom.Figures.Add(stemFig);

                var tg = new TransformGroup();
                tg.Children.Add(new RotateTransform(angle));
                tg.Children.Add(new TranslateTransform(cx, cy));
                geom.Transform = tg;

                var path = new System.Windows.Shapes.Path
                {
                    Data = geom,
                    Stroke = strokeBrush,
                    StrokeThickness = tineStroke,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                };
                canvas.Children.Add(path);
            }

            double hubR = tineStroke * 0.65;
            var hub = new Ellipse
            {
                Width = hubR * 2.0,
                Height = hubR * 2.0,
                Fill = strokeBrush
            };
            Canvas.SetLeft(hub, cx - hubR);
            Canvas.SetTop(hub, cy - hubR);
            canvas.Children.Add(hub);

            return canvas;
        }
    }
}
