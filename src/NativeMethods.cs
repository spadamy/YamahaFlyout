using System;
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

        public const int WM_PAINT = 0x000F;
        public const int WM_ERASEBKGND = 0x0014;
        public const int WM_NCCALCSIZE = 0x0083;
        public const int WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;
        public const int WM_SETTINGCHANGE = 0x001A;

        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWMWA_BORDER_COLOR = 34;

        public const int DWMWCP_ROUND = 2;

        public const int WCA_ACCENT_POLICY = 19;
        public const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

        public const uint SRCCOPY = 0x00CC0020;
        public const uint DIB_RGB_COLORS = 0;

        [StructLayout(LayoutKind.Sequential)]
        public struct MARGINS
        {
            public int Left;
            public int Right;
            public int Top;
            public int Bottom;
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

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public bool fErase;
            public int rcPaintLeft;
            public int rcPaintTop;
            public int rcPaintRight;
            public int rcPaintBottom;
            public bool fRestore;
            public bool fIncUpdate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] rgbReserved;
        }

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
        public static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT lpPaint);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight, IntPtr hdcSrc, int nXSrc, int nYSrc, uint dwRop);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

        [DllImport("dwmapi.dll")]
        public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

        [DllImport("user32.dll")]
        public static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimumWorkingSetSize, IntPtr maximumWorkingSetSize);

        [DllImport("psapi.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        public static void TrimMemory()
        {
            try
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                IntPtr proc = GetCurrentProcess();
                SetProcessWorkingSetSize(proc, new IntPtr(-1), new IntPtr(-1));
                EmptyWorkingSet(proc);
            }
            catch { }
        }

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
                        if (val != null && int.TryParse(val.ToString(), out build)) return build;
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

            int useDark = isDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, Marshal.SizeOf(typeof(int)));

            if (build >= 22000)
            {
                int corner = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, Marshal.SizeOf(typeof(int)));

                int borderColor = isDark ? 0x00484B50 : 0x00D0D4DA;
                DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, Marshal.SizeOf(typeof(int)));
            }

            var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);

            var accent = new AccentPolicy
            {
                AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND,
                AccentFlags = 2,
                GradientColor = isDark ? 0x7E26201Bu : 0x8EF8F5F3u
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
