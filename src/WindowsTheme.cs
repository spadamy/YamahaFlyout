using System;
using System.Drawing;
using Microsoft.Win32;

namespace YamahaFlyout
{
    internal sealed class WindowsTheme
    {
        public bool IsDark { get; private set; }
        public bool IsTaskbarLight { get; private set; }

        public Color Accent { get; private set; }
        public Color AccentHover { get; private set; }
        public Color AccentPressed { get; private set; }
        public Color TextOnAccent { get; private set; }

        public Color FooterTint { get; private set; }
        public Color Divider { get; private set; }
        public Color CardSurface { get; private set; }
        public Color CardBorder { get; private set; }

        public Color TextPrimary { get; private set; }
        public Color TextSecondary { get; private set; }
        public Color TextMuted { get; private set; }

        public Color SubtleHover { get; private set; }
        public Color SubtlePressed { get; private set; }

        public Color ControlFill { get; private set; }
        public Color ControlHover { get; private set; }
        public Color ControlPressed { get; private set; }
        public Color ControlBorder { get; private set; }

        public Color SliderTrack { get; private set; }
        public Color SliderMutedFill { get; private set; }
        public Color SliderThumbOuter { get; private set; }
        public Color SliderThumbBorder { get; private set; }

        public static string UiFontName { get; private set; }
        public static string IconFontName { get; private set; }

        static WindowsTheme()
        {
            // Use static hinted Segoe UI (GDI/ClearType renders Segoe UI crisp; variable fonts lose weight hinting in GDI+)
            UiFontName = "Segoe UI";
            IconFontName = ResolveInstalledFont("Segoe Fluent Icons", "Segoe MDL2 Assets");
        }

        private static string ResolveInstalledFont(string preferred, string fallback)
        {
            try
            {
                using (var f = new Font(preferred, 10f))
                {
                    if (string.Equals(f.Name, preferred, StringComparison.OrdinalIgnoreCase))
                        return preferred;
                }
            }
            catch { }
            return fallback;
        }

        public static WindowsTheme ReadCurrent()
        {
            bool lightSystem = ReadSystemUsesLightTheme();
            var t = new WindowsTheme();
            t.IsTaskbarLight = lightSystem;
            t.IsDark = !lightSystem;

            Color accent;
            Color accentHover;
            Color accentPressed;
            ReadFluentAccentColors(t.IsDark, out accent, out accentHover, out accentPressed);

            t.Accent = accent;
            t.AccentHover = accentHover;
            t.AccentPressed = accentPressed;
            t.TextOnAccent = ComputeContrastingText(accent);

            if (t.IsDark)
            {
                t.FooterTint = Color.FromArgb(62, 4, 6, 10);
                t.Divider = Color.FromArgb(26, 255, 255, 255);
                t.CardSurface = Color.FromArgb(22, 255, 255, 255);
                t.CardBorder = Color.FromArgb(30, 255, 255, 255);

                t.TextPrimary = Color.FromArgb(255, 255, 255, 255);
                t.TextSecondary = Color.FromArgb(255, 206, 211, 218);
                t.TextMuted = Color.FromArgb(255, 148, 154, 162);

                t.SubtleHover = Color.FromArgb(28, 255, 255, 255);
                t.SubtlePressed = Color.FromArgb(18, 255, 255, 255);

                t.ControlFill = Color.FromArgb(22, 255, 255, 255);
                t.ControlHover = Color.FromArgb(36, 255, 255, 255);
                t.ControlPressed = Color.FromArgb(18, 255, 255, 255);
                t.ControlBorder = Color.FromArgb(32, 255, 255, 255);

                t.SliderTrack = Color.FromArgb(72, 255, 255, 255);
                t.SliderMutedFill = Color.FromArgb(118, 255, 255, 255);
                t.SliderThumbOuter = Color.FromArgb(255, 69, 72, 77);
                t.SliderThumbBorder = Color.FromArgb(56, 255, 255, 255);
            }
            else
            {
                t.FooterTint = Color.FromArgb(24, 0, 0, 0);
                t.Divider = Color.FromArgb(22, 0, 0, 0);
                t.CardSurface = Color.FromArgb(150, 255, 255, 255);
                t.CardBorder = Color.FromArgb(24, 0, 0, 0);

                t.TextPrimary = Color.FromArgb(255, 24, 24, 24);
                t.TextSecondary = Color.FromArgb(255, 92, 96, 104);
                t.TextMuted = Color.FromArgb(255, 128, 132, 140);

                t.SubtleHover = Color.FromArgb(16, 0, 0, 0);
                t.SubtlePressed = Color.FromArgb(10, 0, 0, 0);

                t.ControlFill = Color.FromArgb(175, 255, 255, 255);
                t.ControlHover = Color.FromArgb(225, 255, 255, 255);
                t.ControlPressed = Color.FromArgb(145, 255, 255, 255);
                t.ControlBorder = Color.FromArgb(26, 0, 0, 0);

                t.SliderTrack = Color.FromArgb(56, 0, 0, 0);
                t.SliderMutedFill = Color.FromArgb(100, 0, 0, 0);
                t.SliderThumbOuter = Color.FromArgb(255, 255, 255, 255);
                t.SliderThumbBorder = Color.FromArgb(44, 0, 0, 0);
            }

            return t;
        }

        public static bool ReadSystemUsesLightTheme()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object sys = key.GetValue("SystemUsesLightTheme");
                        if (sys is int) return ((int)sys) != 0;
                        object apps = key.GetValue("AppsUseLightTheme");
                        if (apps is int) return ((int)apps) != 0;
                    }
                }
            }
            catch { }
            return false;
        }

        private static void ReadFluentAccentColors(bool isDark, out Color primary, out Color hover, out Color pressed)
        {
            primary = isDark ? Color.FromArgb(255, 96, 205, 255) : Color.FromArgb(255, 0, 95, 184);
            hover = isDark ? Color.FromArgb(255, 120, 213, 255) : Color.FromArgb(255, 25, 111, 191);
            pressed = isDark ? Color.FromArgb(255, 76, 184, 232) : Color.FromArgb(255, 0, 78, 153);

            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
                {
                    if (key != null)
                    {
                        byte[] palette = key.GetValue("AccentPalette") as byte[];
                        if (palette != null && palette.Length >= 24)
                        {
                            if (isDark)
                            {
                                primary = Color.FromArgb(255, palette[4], palette[5], palette[6]);
                                hover = Blend(primary, Color.White, 0.12);
                                pressed = Color.FromArgb(255, palette[8], palette[9], palette[10]);
                            }
                            else
                            {
                                primary = Color.FromArgb(255, palette[12], palette[13], palette[14]);
                                hover = Blend(primary, Color.White, 0.10);
                                pressed = Color.FromArgb(255, palette[16], palette[17], palette[18]);
                            }
                            return;
                        }
                    }
                }

                using (var dwm = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
                {
                    if (dwm != null)
                    {
                        object val = dwm.GetValue("AccentColor");
                        if (val is int)
                        {
                            uint abgr = unchecked((uint)(int)val);
                            Color raw = Color.FromArgb(255, (byte)(abgr & 0xFF), (byte)((abgr >> 8) & 0xFF), (byte)((abgr >> 16) & 0xFF));
                            primary = isDark ? Blend(raw, Color.White, 0.32) : raw;
                            hover = Blend(primary, Color.White, 0.12);
                            pressed = Blend(primary, Color.Black, 0.12);
                        }
                    }
                }
            }
            catch { }
        }

        private static Color Blend(Color a, Color b, double amount)
        {
            int r = Math.Max(0, Math.Min(255, (int)Math.Round(a.R + (b.R - a.R) * amount)));
            int g = Math.Max(0, Math.Min(255, (int)Math.Round(a.G + (b.G - a.G) * amount)));
            int bl = Math.Max(0, Math.Min(255, (int)Math.Round(a.B + (b.B - a.B) * amount)));
            return Color.FromArgb(255, r, g, bl);
        }

        private static Color ComputeContrastingText(Color bg)
        {
            double luma = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255.0;
            return luma > 0.56 ? Color.FromArgb(255, 0, 0, 0) : Color.FromArgb(255, 255, 255, 255);
        }
    }
}
