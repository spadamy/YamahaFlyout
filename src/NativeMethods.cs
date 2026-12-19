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
        public const int WM_DPICHANGED = 0x02E0;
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

        // DrawThemeTextEx / DrawText flags for crisp ClearType text on DWM Acrylic glass
        public const uint DTT_TEXTCOLOR = 0x00000001;
        public const uint DTT_COMPOSITED = 0x00002000;

        public const uint DT_LEFT = 0x00000000;
        public const uint DT_CENTER = 0x00000001;
        public const uint DT_RIGHT = 0x00000002;
        public const uint DT_VCENTER = 0x00000004;
        public const uint DT_SINGLELINE = 0x00000020;
        public const uint DT_NOCLIP = 0x00000100;
        public const uint DT_NOPREFIX = 0x00000800;
        public const uint DT_END_ELLIPSIS = 0x00008000;

        public const int FW_NORMAL = 400;
        public const int FW_SEMIBOLD = 600;
        public const int CLEARTYPE_QUALITY = 5;
        public const int CLEARTYPE_NATURAL_QUALITY = 6;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public RECT(int left, int top, int right, int bottom)
            {
                Left = left;
                Top = top;
                Right = right;
                Bottom = bottom;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DTTOPTS
        {
            public int dwSize;
            public uint dwFlags;
            public uint crText;
            public uint crBorder;
            public uint crShadow;
            public int iTextShadowType;
            public int ptShadowOffsetX;
            public int ptShadowOffsetY;
            public int iBorderSize;
            public int iFontPropId;
            public int iColorPropId;
            public int iStateId;
            public bool fApplyOverlay;
            public int iGlowSize;
            public IntPtr pfnDrawTextCallback;
            public IntPtr lParam;
        }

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
        public struct SIZE
        {
            public int cx;
            public int cy;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ICONINFO
        {
            public bool fIcon;
            public int xHotspot;
            public int yHotspot;
            public IntPtr hbmMask;
            public IntPtr hbmColor;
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

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        public static void EnablePerMonitorV2Dpi()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
                SetProcessDpiAwarenessContext(new IntPtr(-4));
            }
            catch { }
        }

        public static float GetWindowDpiScale(IntPtr hwnd)
        {
            try
            {
                if (hwnd != IntPtr.Zero)
                {
                    uint dpi = GetDpiForWindow(hwnd);
                    if (dpi >= 96 && dpi <= 480) return dpi / 96.0f;
                }
            }
            catch { }
            return 1.0f;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint cPlanes, uint cBitsPerPel, IntPtr lpvBits);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetTextExtentPoint32W(IntPtr hdc, string lpString, int c, out SIZE lpSize);

        /// <summary>
        /// Converts a 32bpp straight-ARGB Bitmap to a Win32 Icon without GDI+ GetHicon()
        /// premultiplying RGB (which causes Windows 11 Taskbar to double-premultiply alpha and dim icons).
        /// </summary>
        public static System.Drawing.Icon CreateIconFromBitmap(System.Drawing.Bitmap bmp)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            var bmi = new BITMAPINFO();
            bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.bmiHeader.biWidth = w;
            bmi.bmiHeader.biHeight = -h; // top-down DIB
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = 0; // BI_RGB

            IntPtr bits;
            IntPtr hColor = CreateDIBSection(IntPtr.Zero, ref bmi, DIB_RGB_COLORS, out bits, IntPtr.Zero, 0);
            if (hColor == IntPtr.Zero || bits == IntPtr.Zero)
            {
                IntPtr fallback = bmp.GetHicon();
                try
                {
                    using (var temp = System.Drawing.Icon.FromHandle(fallback))
                    {
                        return (System.Drawing.Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(fallback);
                }
            }

            IntPtr hMask = IntPtr.Zero;
            IntPtr hIcon = IntPtr.Zero;
            try
            {
                var rect = new System.Drawing.Rectangle(0, 0, w, h);
                var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                try
                {
                    int rowBytes = w * 4;
                    byte[] buf = new byte[rowBytes * h];
                    if (data.Stride == rowBytes)
                    {
                        Marshal.Copy(data.Scan0, buf, 0, buf.Length);
                    }
                    else
                    {
                        for (int y = 0; y < h; y++)
                        {
                            Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), buf, y * rowBytes, rowBytes);
                        }
                    }
                    Marshal.Copy(buf, 0, bits, buf.Length);
                }
                finally
                {
                    bmp.UnlockBits(data);
                }

                hMask = CreateBitmap(w, h, 1, 1, IntPtr.Zero);
                var ii = new ICONINFO
                {
                    fIcon = true,
                    xHotspot = 0,
                    yHotspot = 0,
                    hbmColor = hColor,
                    hbmMask = hMask
                };
                hIcon = CreateIconIndirect(ref ii);
                if (hIcon == IntPtr.Zero) return null;

                using (var temp = System.Drawing.Icon.FromHandle(hIcon))
                {
                    return (System.Drawing.Icon)temp.Clone();
                }
            }
            finally
            {
                if (hIcon != IntPtr.Zero) DestroyIcon(hIcon);
                if (hMask != IntPtr.Zero) DeleteObject(hMask);
                DeleteObject(hColor);
            }
        }

        public static int MeasureTextWidth(IntPtr hFont, string text)
        {
            if (hFont == IntPtr.Zero || string.IsNullOrEmpty(text)) return 0;
            IntPtr hdc = GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero) return 0;
            IntPtr oldFont = SelectObject(hdc, hFont);
            try
            {
                SIZE sz;
                if (GetTextExtentPoint32W(hdc, text, text.Length, out sz))
                {
                    return sz.cx;
                }
                return 0;
            }
            finally
            {
                if (oldFont != IntPtr.Zero) SelectObject(hdc, oldFont);
                ReleaseDC(IntPtr.Zero, hdc);
            }
        }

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
        public static extern int SaveDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RestoreDC(IntPtr hdc, int nSavedDC);

        [DllImport("gdi32.dll")]
        public static extern int IntersectClipRect(IntPtr hdc, int left, int top, int right, int bottom);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight, IntPtr hdcSrc, int nXSrc, int nYSrc, uint dwRop);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateFontW(
            int nHeight,
            int nWidth,
            int nEscapement,
            int nOrientation,
            int fnWeight,
            uint fdwItalic,
            uint fdwUnderline,
            uint fdwStrikeOut,
            uint fdwCharSet,
            uint fdwOutputPrecision,
            uint fdwClipPrecision,
            uint fdwQuality,
            uint fdwPitchAndFamily,
            string lpszFace);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr OpenThemeData(IntPtr hwnd, string pszClassList);

        [DllImport("uxtheme.dll")]
        public static extern int CloseThemeData(IntPtr hTheme);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int DrawThemeTextEx(
            IntPtr hTheme,
            IntPtr hdc,
            int iPartId,
            int iStateId,
            string pszText,
            int iCharCount,
            uint dwFlags,
            ref RECT pRect,
            ref DTTOPTS pOptions);

        public static IntPtr CreateCrispFont(string faceName, int pixelHeight, int weight)
        {
            return CreateFontW(
                -pixelHeight, 0, 0, 0, weight,
                0, 0, 0, 1 /* DEFAULT_CHARSET */, 0, 0,
                CLEARTYPE_NATURAL_QUALITY, 0, faceName);
        }

        public static void DrawGlassText(IntPtr hTheme, IntPtr memDc, IntPtr hFont, string text, System.Drawing.Color color, RECT rect, uint flags)
        {
            if (hTheme == IntPtr.Zero || memDc == IntPtr.Zero || hFont == IntPtr.Zero || string.IsNullOrEmpty(text)) return;

            IntPtr oldFont = SelectObject(memDc, hFont);
            try
            {
                var opts = new DTTOPTS
                {
                    dwSize = Marshal.SizeOf(typeof(DTTOPTS)),
                    dwFlags = DTT_COMPOSITED | DTT_TEXTCOLOR,
                    crText = (uint)(color.R | (color.G << 8) | (color.B << 16))
                };
                DrawThemeTextEx(hTheme, memDc, 0, 0, text, -1, flags, ref rect, ref opts);
            }
            finally
            {
                if (oldFont != IntPtr.Zero) SelectObject(memDc, oldFont);
            }
        }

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
