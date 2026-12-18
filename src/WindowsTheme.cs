using System;
using System.Windows.Media;
using Microsoft.Win32;

namespace YamahaFlyout
{
    internal sealed class WindowsTheme
    {
        public bool IsDark { get; private set; }
        public bool IsTaskbarLight { get; private set; }

        public Color AccentColor { get; private set; }
        public Color AccentHoverColor { get; private set; }
        public Color AccentPressedColor { get; private set; }
        public Color TextOnAccentColor { get; private set; }

        public SolidColorBrush WindowTintBrush { get; private set; }
        public SolidColorBrush FooterTintBrush { get; private set; }
        public SolidColorBrush DividerBrush { get; private set; }
        public SolidColorBrush CardSurfaceBrush { get; private set; }
        public SolidColorBrush CardBorderBrush { get; private set; }

        public SolidColorBrush TextPrimaryBrush { get; private set; }
        public SolidColorBrush TextSecondaryBrush { get; private set; }
        public SolidColorBrush TextMutedBrush { get; private set; }

        public SolidColorBrush SubtleHoverBrush { get; private set; }
        public SolidColorBrush SubtlePressedBrush { get; private set; }

        public SolidColorBrush ControlFillBrush { get; private set; }
        public SolidColorBrush ControlHoverBrush { get; private set; }
        public SolidColorBrush ControlPressedBrush { get; private set; }
        public SolidColorBrush ControlBorderBrush { get; private set; }

        public SolidColorBrush AccentBrush { get; private set; }
        public SolidColorBrush AccentHoverBrush { get; private set; }
        public SolidColorBrush AccentPressedBrush { get; private set; }
        public SolidColorBrush TextOnAccentBrush { get; private set; }

        public SolidColorBrush SliderTrackBrush { get; private set; }
        public SolidColorBrush SliderMutedFillBrush { get; private set; }
        public SolidColorBrush SliderThumbOuterBrush { get; private set; }
        public SolidColorBrush SliderThumbBorderBrush { get; private set; }

        public static FontFamily UiFont { get; private set; }
        public static FontFamily IconFont { get; private set; }

        static WindowsTheme()
        {
            UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI Variable Display, Segoe UI");
            IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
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

            t.AccentColor = accent;
            t.AccentHoverColor = accentHover;
            t.AccentPressedColor = accentPressed;
            t.TextOnAccentColor = ComputeContrastingText(accent);

            t.AccentBrush = MakeBrush(accent);
            t.AccentHoverBrush = MakeBrush(accentHover);
            t.AccentPressedBrush = MakeBrush(accentPressed);
            t.TextOnAccentBrush = MakeBrush(t.TextOnAccentColor);

            if (t.IsDark)
            {
                // Deep dark Windows 11 Quick Settings Acrylic slate tint (matches native ShellExperienceHost)
                t.WindowTintBrush = MakeBrush(Color.FromArgb(0x96, 0x1D, 0x22, 0x28));
                t.FooterTintBrush = MakeBrush(Color.FromArgb(0x52, 0x0C, 0x10, 0x14));
                t.DividerBrush = MakeBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF));
                t.CardSurfaceBrush = MakeBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
                t.CardBorderBrush = MakeBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));

                t.TextPrimaryBrush = MakeBrush(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
                t.TextSecondaryBrush = MakeBrush(Color.FromArgb(0xC2, 0xFF, 0xFF, 0xFF));
                t.TextMutedBrush = MakeBrush(Color.FromArgb(0x78, 0xFF, 0xFF, 0xFF));

                t.SubtleHoverBrush = MakeBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
                t.SubtlePressedBrush = MakeBrush(Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF));

                t.ControlFillBrush = MakeBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
                t.ControlHoverBrush = MakeBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
                t.ControlPressedBrush = MakeBrush(Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF));
                t.ControlBorderBrush = MakeBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));

                t.SliderTrackBrush = MakeBrush(Color.FromArgb(0x42, 0xFF, 0xFF, 0xFF));
                t.SliderMutedFillBrush = MakeBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF));
                t.SliderThumbOuterBrush = MakeBrush(Color.FromArgb(0xFF, 0x45, 0x48, 0x4D));
                t.SliderThumbBorderBrush = MakeBrush(Color.FromArgb(0x32, 0xFF, 0xFF, 0xFF));
            }
            else
            {
                t.WindowTintBrush = MakeBrush(Color.FromArgb(0x9A, 0xF3, 0xF5, 0xF8));
                t.FooterTintBrush = MakeBrush(Color.FromArgb(0x16, 0x00, 0x00, 0x00));
                t.DividerBrush = MakeBrush(Color.FromArgb(0x14, 0x00, 0x00, 0x00));
                t.CardSurfaceBrush = MakeBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
                t.CardBorderBrush = MakeBrush(Color.FromArgb(0x16, 0x00, 0x00, 0x00));

                t.TextPrimaryBrush = MakeBrush(Color.FromArgb(0xE4, 0x00, 0x00, 0x00));
                t.TextSecondaryBrush = MakeBrush(Color.FromArgb(0x9E, 0x00, 0x00, 0x00));
                t.TextMutedBrush = MakeBrush(Color.FromArgb(0x64, 0x00, 0x00, 0x00));

                t.SubtleHoverBrush = MakeBrush(Color.FromArgb(0x0E, 0x00, 0x00, 0x00));
                t.SubtlePressedBrush = MakeBrush(Color.FromArgb(0x08, 0x00, 0x00, 0x00));

                t.ControlFillBrush = MakeBrush(Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
                t.ControlHoverBrush = MakeBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));
                t.ControlPressedBrush = MakeBrush(Color.FromArgb(0x96, 0xFF, 0xFF, 0xFF));
                t.ControlBorderBrush = MakeBrush(Color.FromArgb(0x18, 0x00, 0x00, 0x00));

                t.SliderTrackBrush = MakeBrush(Color.FromArgb(0x36, 0x00, 0x00, 0x00));
                t.SliderMutedFillBrush = MakeBrush(Color.FromArgb(0x62, 0x00, 0x00, 0x00));
                t.SliderThumbOuterBrush = MakeBrush(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));
                t.SliderThumbBorderBrush = MakeBrush(Color.FromArgb(0x28, 0x00, 0x00, 0x00));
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
            // Defaults matching Windows 11 Fluent Blue
            primary = isDark ? Color.FromRgb(0x60, 0xCD, 0xFF) : Color.FromRgb(0x00, 0x5F, 0xB8);
            hover = isDark ? Color.FromRgb(0x78, 0xD5, 0xFF) : Color.FromRgb(0x19, 0x6F, 0xBF);
            pressed = isDark ? Color.FromRgb(0x4C, 0xB8, 0xE8) : Color.FromRgb(0x00, 0x4E, 0x99);

            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
                {
                    if (key != null)
                    {
                        byte[] palette = key.GetValue("AccentPalette") as byte[];
                        if (palette != null && palette.Length >= 24)
                        {
                            // Windows 11 AccentPalette layout (4 bytes each: R, G, B, A):
                            // 0=Light3, 1=Light2 (Dark mode primary), 2=Light1, 3=Base (Light mode primary), 4=Dark1
                            if (isDark)
                            {
                                primary = Color.FromRgb(palette[4], palette[5], palette[6]);     // Light2
                                hover = Blend(primary, Colors.White, 0.12);
                                pressed = Color.FromRgb(palette[8], palette[9], palette[10]);    // Light1
                            }
                            else
                            {
                                primary = Color.FromRgb(palette[12], palette[13], palette[14]);  // Base
                                hover = Blend(primary, Colors.White, 0.10);
                                pressed = Color.FromRgb(palette[16], palette[17], palette[18]);  // Dark1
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
                            byte r = (byte)(abgr & 0xFF);
                            byte g = (byte)((abgr >> 8) & 0xFF);
                            byte b = (byte)((abgr >> 16) & 0xFF);
                            Color raw = Color.FromRgb(r, g, b);
                            primary = isDark ? Blend(raw, Colors.White, 0.32) : raw;
                            hover = Blend(primary, Colors.White, 0.12);
                            pressed = Blend(primary, Colors.Black, 0.12);
                        }
                    }
                }
            }
            catch { }
        }

        private static Color Blend(Color a, Color b, double amount)
        {
            byte r = (byte)Math.Max(0, Math.Min(255, Math.Round(a.R + (b.R - a.R) * amount)));
            byte g = (byte)Math.Max(0, Math.Min(255, Math.Round(a.G + (b.G - a.G) * amount)));
            byte bl = (byte)Math.Max(0, Math.Min(255, Math.Round(a.B + (b.B - a.B) * amount)));
            return Color.FromRgb(r, g, bl);
        }

        private static Color ComputeContrastingText(Color bg)
        {
            double luma = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255.0;
            return luma > 0.56 ? Color.FromRgb(0x00, 0x00, 0x00) : Color.FromRgb(0xFF, 0xFF, 0xFF);
        }

        private static SolidColorBrush MakeBrush(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }
}
