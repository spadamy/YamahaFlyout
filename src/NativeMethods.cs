using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace YamahaFlyout
{
    internal static class NativeMethods
    {
        public const int SM_CXSMICON = 49;

        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        public const int WM_NCCALCSIZE = 0x0083;
        public const int WM_NCHITTEST = 0x0084;
        public const int WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;
        public const int WM_SETTINGCHANGE = 0x001A;
        public const int WM_DPICHANGED = 0x02E0;

        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWMWA_BORDER_COLOR = 34;
        public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

        public const int DWMWCP_ROUND = 2;

        // Windows 11 22H2+ Backdrop types
        public const int DWMSBT_MAINWINDOW = 2;      // Mica
        public const int DWMSBT_TRANSIENTWINDOW = 3; // Acrylic (used by Windows 11 Quick Settings / Volume flyout)
        public const int DWMSBT_TABBEDWINDOW = 4;    // Mica Alt

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS
        {
            public int Left;
            public int Right;
            public int Top;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public uint GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        public const int WCA_ACCENT_POLICY = 19;
        public const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
        private static extern IntPtr GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
        private static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        public static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
        {
            if (IntPtr.Size == 8) return GetWindowLongPtr64(hWnd, nIndex);
            return GetWindowLong32(hWnd, nIndex);
        }

        public static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        {
            if (IntPtr.Size == 8) return SetWindowLongPtr64(hWnd, nIndex, dwNewLong);
            return SetWindowLong32(hWnd, nIndex, dwNewLong);
        }

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

        [DllImport("dwmapi.dll")]
        public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

        [DllImport("user32.dll")]
        public static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

        public static int GetWindowsBuildNumber()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("CurrentBuildNumber");
                        int build;
                        if (val != null && int.TryParse(val.ToString(), out build))
                        {
                            return build;
                        }
                    }
                }
            }
            catch { }
            return Environment.OSVersion.Version.Build;
        }

        public static void ApplyWindows11FlyoutBackdrop(IntPtr hwnd, bool isDark)
        {
            if (hwnd == IntPtr.Zero) return;

            int build = GetWindowsBuildNumber();

            // Dark/Light titlebar & backdrop polarity
            int useDark = isDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, Marshal.SizeOf(typeof(int)));

            // Rounded 8px corners on Windows 11 (22000+)
            if (build >= 22000)
            {
                int corner = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, Marshal.SizeOf(typeof(int)));

                // Subtle native Fluent hairline border (COLORREF = 0x00BBGGRR)
                int borderColor = isDark ? 0x00454545 : 0x00D4D4D4;
                DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, Marshal.SizeOf(typeof(int)));
            }

            // Extend glass frame into entire client area so DWM Acrylic fills the window
            var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);

            if (build >= 22621)
            {
                // Official Windows 11 22H2+ Acrylic transient flyout backdrop
                int backdrop = DWMSBT_TRANSIENTWINDOW;
                DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, Marshal.SizeOf(typeof(int)));
            }
            else
            {
                // Fallback Acrylic blur for Windows 10 / Windows 11 21H2
                var accent = new AccentPolicy
                {
                    AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND,
                    AccentFlags = 2,
                    GradientColor = isDark ? 0xCC202020u : 0xCCF2F2F2u
                };
                int size = Marshal.SizeOf(accent);
                IntPtr ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(accent, ptr, false);
                    var data = new WindowCompositionAttributeData
                    {
                        Attribute = WCA_ACCENT_POLICY,
                        SizeOfData = size,
                        Data = ptr
                    };
                    SetWindowCompositionAttribute(hwnd, ref data);
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }
        }

        public static void HideFromAltTab(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            ex |= WS_EX_TOOLWINDOW;
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
        }

        /// <summary>
        /// Promotes this application's Windows 11 tray icon out of the "^" overflow menu
        /// directly onto the taskbar notification area (HKCU\Control Panel\NotifyIconSettings).
        /// Returns true if a matching Explorer entry was found and updated.
        /// </summary>
        public static bool TryPromoteTrayIconToTaskbar(string exePath, string tooltipPrefix)
        {
            if (string.IsNullOrEmpty(exePath)) return false;

            try
            {
                string normalizedExe = Path.GetFullPath(exePath);
                string exeFileName = Path.GetFileName(normalizedExe);

                using (var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings", true))
                {
                    if (root == null) return false;

                    string[] subNames = root.GetSubKeyNames();
                    bool promotedAny = false;

                    for (int i = 0; i < subNames.Length; i++)
                    {
                        using (var sub = root.OpenSubKey(subNames[i], true))
                        {
                            if (sub == null) continue;
                            string regPath = sub.GetValue("ExecutablePath") as string;
                            if (string.IsNullOrEmpty(regPath)) continue;

                            string expanded = ExpandKnownFolderPrefix(regPath);
                            bool exactMatch = string.Equals(expanded, normalizedExe, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(regPath, normalizedExe, StringComparison.OrdinalIgnoreCase);

                            bool fallbackMatch = false;
                            if (!exactMatch && regPath.EndsWith("\\" + exeFileName, StringComparison.OrdinalIgnoreCase))
                            {
                                string tip = sub.GetValue("InitialTooltip") as string;
                                if (!string.IsNullOrEmpty(tip) && !string.IsNullOrEmpty(tooltipPrefix)
                                    && tip.StartsWith(tooltipPrefix, StringComparison.OrdinalIgnoreCase))
                                {
                                    fallbackMatch = true;
                                }
                            }

                            if (exactMatch || fallbackMatch)
                            {
                                object cur = sub.GetValue("IsPromoted");
                                int curInt = (cur is int) ? (int)cur : -1;
                                if (curInt != 1)
                                {
                                    sub.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                                }
                                promotedAny = true;
                            }
                        }
                    }

                    return promotedAny;
                }
            }
            catch
            {
                return false;
            }
        }

        private static string ExpandKnownFolderPrefix(string path)
        {
            if (string.IsNullOrEmpty(path) || path[0] != '{') return path;
            int close = path.IndexOf('}');
            if (close <= 1) return path;

            string guidText = path.Substring(1, close - 1);
            Guid folderId;
            if (!Guid.TryParse(guidText, out folderId)) return path;

            IntPtr outPtr = IntPtr.Zero;
            try
            {
                if (SHGetKnownFolderPath(ref folderId, 0, IntPtr.Zero, out outPtr) == 0 && outPtr != IntPtr.Zero)
                {
                    string folderPath = Marshal.PtrToStringUni(outPtr);
                    if (!string.IsNullOrEmpty(folderPath))
                    {
                        string remainder = path.Substring(close + 1).TrimStart('\\');
                        return Path.GetFullPath(Path.Combine(folderPath, remainder));
                    }
                }
            }
            catch { }
            finally
            {
                if (outPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(outPtr);
            }

            return path;
        }
    }
}
