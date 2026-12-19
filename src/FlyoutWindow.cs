using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace YamahaFlyout
{
    /// <summary>
    /// Base borderless frosted-glass Acrylic card rendered via a 32-bit premultiplied ARGB DIBSection.
    /// Zero WPF, zero DirectX, zero VRAM overhead; frees its offscreen DIB immediately when hidden.
    /// </summary>
    internal abstract class AcrylicCardForm : Form
    {
        private IntPtr _memDc;
        private IntPtr _hBitmap;
        private IntPtr _oldBitmap;
        private IntPtr _bitsPtr;
        private IntPtr _hTheme;
        private int _dibW;
        private int _dibH;

        protected WindowsTheme Theme;
        protected float DpiScale = 1.0f;

        protected AcrylicCardForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UpdateDpiScale();
            if (_hTheme != IntPtr.Zero)
            {
                NativeMethods.CloseThemeData(_hTheme);
                _hTheme = IntPtr.Zero;
            }
            _hTheme = NativeMethods.OpenThemeData(Handle, "Window");
            if (Theme != null)
            {
                NativeMethods.ApplyWindows11FlyoutBackdrop(Handle, Theme.IsDark);
            }
        }

        public void UpdateDpiScale()
        {
            if (IsHandleCreated)
            {
                float s = NativeMethods.GetWindowDpiScale(Handle);
                if (s >= 1.0f)
                {
                    DpiScale = s;
                    return;
                }
            }
            try
            {
                using (Graphics g = CreateGraphics())
                {
                    DpiScale = Math.Max(1.0f, g.DpiX / 96.0f);
                }
            }
            catch
            {
                DpiScale = 1.0f;
            }
        }

        protected int S(float logicalPx)
        {
            return (int)Math.Round(logicalPx * DpiScale);
        }

        protected float Sf(float logicalPx)
        {
            return logicalPx * DpiScale;
        }

        public void ApplyBackdrop(WindowsTheme theme)
        {
            Theme = theme;
            if (IsHandleCreated)
            {
                NativeMethods.ApplyWindows11FlyoutBackdrop(Handle, theme.IsDark);
            }
        }

        public void ReleaseSurfaceBuffer()
        {
            if (_memDc != IntPtr.Zero)
            {
                if (_oldBitmap != IntPtr.Zero)
                {
                    NativeMethods.SelectObject(_memDc, _oldBitmap);
                    _oldBitmap = IntPtr.Zero;
                }
                if (_hBitmap != IntPtr.Zero)
                {
                    NativeMethods.DeleteObject(_hBitmap);
                    _hBitmap = IntPtr.Zero;
                }
                NativeMethods.DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
            }
            _bitsPtr = IntPtr.Zero;
            _dibW = 0;
            _dibH = 0;
        }

        private bool EnsureSurfaceBuffer(int w, int h)
        {
            if (w <= 0 || h <= 0) return false;
            if (_memDc != IntPtr.Zero && _dibW == w && _dibH == h) return true;

            ReleaseSurfaceBuffer();

            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            try
            {
                _memDc = NativeMethods.CreateCompatibleDC(screenDc);
                var bmi = new NativeMethods.BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(NativeMethods.BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = w;
                bmi.bmiHeader.biHeight = -h; // top-down DIB
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = 0; // BI_RGB

                _hBitmap = NativeMethods.CreateDIBSection(screenDc, ref bmi, NativeMethods.DIB_RGB_COLORS, out _bitsPtr, IntPtr.Zero, 0);
                if (_hBitmap == IntPtr.Zero || _bitsPtr == IntPtr.Zero)
                {
                    ReleaseSurfaceBuffer();
                    return false;
                }
                _oldBitmap = NativeMethods.SelectObject(_memDc, _hBitmap);
                _dibW = w;
                _dibH = h;
                return true;
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_ERASEBKGND)
            {
                m.Result = new IntPtr(1);
                return;
            }

            if (m.Msg == NativeMethods.WM_PAINT)
            {
                NativeMethods.PAINTSTRUCT ps;
                IntPtr hdc = NativeMethods.BeginPaint(Handle, out ps);
                try
                {
                    int w = ClientSize.Width;
                    int h = ClientSize.Height;
                    if (w > 0 && h > 0 && EnsureSurfaceBuffer(w, h))
                    {
                        using (var bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, _bitsPtr))
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            // Alpha = 1 lets native Windows 11 frosted Acrylic shine through cleanly while keeping hit-testing active
                            g.Clear(Color.FromArgb(1, 0, 0, 0));
                            g.SmoothingMode = SmoothingMode.HighQuality;
                            g.CompositingQuality = CompositingQuality.HighQuality;
                            g.PixelOffsetMode = PixelOffsetMode.Default;
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

                            if (Theme != null)
                            {
                                OnRenderCard(g, w, h);
                            }
                        }

                        if (Theme != null && _hTheme != IntPtr.Zero)
                        {
                            OnRenderGlassText(_hTheme, _memDc, w, h);
                        }

                        NativeMethods.BitBlt(hdc, 0, 0, w, h, _memDc, 0, 0, NativeMethods.SRCCOPY);
                    }
                }
                finally
                {
                    NativeMethods.EndPaint(Handle, ref ps);
                }
                return;
            }

            if (m.Msg == NativeMethods.WM_DPICHANGED)
            {
                UpdateDpiScale();
                OnDpiScaleChanged();
            }

            if (m.Msg == NativeMethods.WM_DWMCOLORIZATIONCOLORCHANGED || m.Msg == NativeMethods.WM_SETTINGCHANGE)
            {
                OnSystemThemeChanged();
            }

            base.WndProc(ref m);
        }

        protected virtual void OnDpiScaleChanged() { }

        protected virtual void OnSystemThemeChanged() { }

        protected abstract void OnRenderCard(Graphics g, int w, int h);

        protected virtual void OnRenderGlassText(IntPtr hTheme, IntPtr memDc, int w, int h) { }

        protected static NativeMethods.RECT ToRect(RectangleF r)
        {
            return new NativeMethods.RECT(
                (int)Math.Round(r.Left),
                (int)Math.Round(r.Top),
                (int)Math.Round(r.Right),
                (int)Math.Round(r.Bottom));
        }

        protected static void DeleteFontSafe(ref IntPtr hFont)
        {
            if (hFont != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(hFont);
                hFont = IntPtr.Zero;
            }
        }

        protected static GraphicsPath MakeRoundedRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0.5f)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected static void FillRounded(Graphics g, RectangleF r, float radius, Color fill)
        {
            if (fill.A == 0) return;
            using (var path = MakeRoundedRect(r, radius))
            using (var brush = new SolidBrush(fill))
            {
                g.FillPath(brush, path);
            }
        }

        protected static void FillAndStrokeRounded(Graphics g, RectangleF r, float radius, Color fill, Color border, float borderW)
        {
            using (var path = MakeRoundedRect(r, radius))
            {
                if (fill.A > 0)
                {
                    using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                }
                if (border.A > 0 && borderW > 0)
                {
                    using (var pen = new Pen(border, borderW)) g.DrawPath(pen, path);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            ReleaseSurfaceBuffer();
            if (_hTheme != IntPtr.Zero)
            {
                NativeMethods.CloseThemeData(_hTheme);
                _hTheme = IntPtr.Zero;
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Ultra-lightweight dual-card Windows 11 Quick Settings + Media Flyout controller.
    /// Zero WPF, zero GPU/DirectX, zero background timers while closed.
    /// </summary>
    internal sealed class FlyoutController : IDisposable
    {
        private readonly NetworkAudioClient _client;
        private readonly AppConfig _config;
        private readonly Action _requestDiscovery;
        private readonly Action<AudioState> _onStateUpdated;
        private readonly Action<Point> _openSettingsMenu;
        private readonly Action<Point> _openInputMenu;
        private readonly WindowsMediaBridge _winMedia;

        private readonly ControlCardForm _controlCard;
        private readonly MediaCardForm _mediaCard;

        private WindowsTheme _theme;
        private AudioState _state;
        private WindowsMediaSnapshot _winSnap;
        private bool _isDiscovering;
        private bool _suppressDismissForMenu;
        private DateTime _lastDeactivatedUtc = DateTime.MinValue;

        private readonly Timer _openPollTimer;
        private readonly Timer _dismissCheckTimer;
        private readonly Timer _volumeThrottleTimer;
        private readonly Timer _slideAnimTimer;
        private readonly Timer _idleTrimTimer;

        private DateTime _suppressVolumeSyncUntilUtc = DateTime.MinValue;
        private DateTime _suppressPlaybackSyncUntilUtc = DateTime.MinValue;
        private bool _expectedIsPlaying;
        private bool _expectedWasWinMedia;
        private int _stateGeneration;
        private DateTime _lastVolumeSendUtc = DateTime.MinValue;
        private int _pendingVolumeToSend = -1;
        private bool _pollInFlight;

        // Slide-in animation state (pure Win32 position ease-out, zero GPU)
        private int _animTick;
        private int _targetControlTop;
        private int _targetMediaTop;

        // Album art cache (disposed when hidden to free RAM)
        private string _lastArtKey = "";
        private Bitmap _cachedArt;

        private bool _disposed;

        public bool IsVisible
        {
            get { return _controlCard.Visible || _mediaCard.Visible; }
        }

        public FlyoutController(
            NetworkAudioClient client,
            AppConfig config,
            Action requestDiscovery,
            Action<AudioState> onStateUpdated,
            Action<Point> openSettingsMenu,
            Action<Point> openInputMenu)
        {
            _client = client;
            _config = config;
            _requestDiscovery = requestDiscovery;
            _onStateUpdated = onStateUpdated;
            _openSettingsMenu = openSettingsMenu;
            _openInputMenu = openInputMenu;
            _winMedia = new WindowsMediaBridge();
            _state = new AudioState();
            _winSnap = new WindowsMediaSnapshot();
            _theme = WindowsTheme.ReadCurrent();

            _openPollTimer = new Timer { Interval = 1500 };
            _openPollTimer.Tick += async (s, e) => await RefreshStateAsync();

            _dismissCheckTimer = new Timer { Interval = 45 };
            _dismissCheckTimer.Tick += (s, e) =>
            {
                _dismissCheckTimer.Stop();
                CheckAndDismissIfNeitherActive();
            };

            _volumeThrottleTimer = new Timer { Interval = 65 };
            _volumeThrottleTimer.Tick += async (s, e) => await FlushPendingVolumeAsync();

            _slideAnimTimer = new Timer { Interval = 15 };
            _slideAnimTimer.Tick += OnSlideAnimTick;

            // Runs once 450ms after hiding so final WinForms focus/hide pages get trimmed cleanly
            _idleTrimTimer = new Timer { Interval = 450 };
            _idleTrimTimer.Tick += (s, e) =>
            {
                _idleTrimTimer.Stop();
                if (!IsVisible)
                {
                    _winMedia.ReleaseIdleResources();
                    NativeMethods.TrimMemory();
                }
            };

            _controlCard = new ControlCardForm(this);
            _mediaCard = new MediaCardForm(this);
            _controlCard.ApplyTheme(_theme);
            _mediaCard.ApplyTheme(_theme);
        }

        public bool WasJustDeactivated()
        {
            return (DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 280;
        }

        public void SetMenuOpen(bool open)
        {
            _suppressDismissForMenu = open;
            if (!open && IsVisible)
            {
                ScheduleDismissCheck();
            }
        }

        public void SetDiscovering(bool discovering)
        {
            _isDiscovering = discovering;
            RedrawBoth();
        }

        public void ApplyExternalState(AudioState state)
        {
            if (state == null) return;
            _state = state;
            RedrawBoth();
        }

        public void RefreshSystemTheme()
        {
            _theme = WindowsTheme.ReadCurrent();
            _controlCard.ApplyTheme(_theme);
            _mediaCard.ApplyTheme(_theme);
            RedrawBoth();
        }

        public void ShowFlyout()
        {
            if (_disposed) return;
            _idleTrimTimer.Stop();

            _theme = WindowsTheme.ReadCurrent();
            _controlCard.ApplyTheme(_theme);
            _mediaCard.ApplyTheme(_theme);

            _controlCard.UpdateLayoutGeometry(_state, _config, _isDiscovering);
            _mediaCard.UpdateLayoutGeometry(_state, _isDiscovering, _cachedArt);
            ComputeTargetPositions();

            int offsetPx = (int)Math.Round(16 * _controlCard.CurrentDpiScale);
            _controlCard.Location = new Point(_controlCard.Left, _targetControlTop + offsetPx);
            _mediaCard.Location = new Point(_mediaCard.Left, _targetMediaTop + offsetPx);

            _mediaCard.Show();
            _controlCard.Show();

            _mediaCard.ApplyBackdrop(_theme);
            _controlCard.ApplyBackdrop(_theme);

            NativeMethods.SetForegroundWindow(_controlCard.Handle);
            _controlCard.Activate();
            _controlCard.Focus();

            _animTick = 0;
            _slideAnimTimer.Start();

            _openPollTimer.Start();
            var ignored = RefreshStateAsync();
            var prefetch = PrefetchInputsAsync();
        }

        private async Task PrefetchInputsAsync()
        {
            if (_disposed) return;
            try
            {
                await _client.FetchInputsAsync(false);
                if (_disposed || !IsVisible) return;
                if (_state != null && _state.Connected && string.IsNullOrEmpty(_state.ActiveInputCustomName))
                {
                    string custom = _client.LookupCustomInputName(_state.ActiveInput);
                    if (!string.IsNullOrEmpty(custom))
                    {
                        _state.ActiveInputCustomName = custom;
                        RedrawBoth();
                    }
                }
            }
            catch { }
        }

        public void HideFlyout()
        {
            _openPollTimer.Stop();
            _dismissCheckTimer.Stop();
            _slideAnimTimer.Stop();
            _mediaCard.StopHoldTimers();
            _lastDeactivatedUtc = DateTime.UtcNow;

            if (_mediaCard.Visible) _mediaCard.Hide();
            if (_controlCard.Visible) _controlCard.Hide();

            // Release offscreen DIBs & cached album art immediately when hidden -> ultra-low idle RAM!
            _controlCard.ReleaseSurfaceBuffer();
            _mediaCard.ReleaseSurfaceBuffer();
            DisposeAlbumArt();
            _idleTrimTimer.Stop();
            _idleTrimTimer.Start();
        }

        private void OnSlideAnimTick(object sender, EventArgs e)
        {
            _animTick++;
            const int totalTicks = 9; // ~135ms smooth ease-out
            if (_animTick >= totalTicks)
            {
                _slideAnimTimer.Stop();
                _controlCard.Top = _targetControlTop;
                _mediaCard.Top = _targetMediaTop;
                return;
            }

            double t = (double)_animTick / totalTicks;
            double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
            int offsetPx = (int)Math.Round(16 * _controlCard.CurrentDpiScale * (1.0 - ease));
            _controlCard.Top = _targetControlTop + offsetPx;
            _mediaCard.Top = _targetMediaTop + offsetPx;
        }

        internal void ComputeTargetPositions()
        {
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            int margin = (int)Math.Round(12 * _controlCard.CurrentDpiScale);
            int gap = (int)Math.Round(12 * _controlCard.CurrentDpiScale);

            int left = work.Right - _controlCard.Width - margin;
            int bottomTop = work.Bottom - _controlCard.Height - margin;
            if (left < work.Left + margin) left = work.Left + margin;
            if (bottomTop < work.Top + margin) bottomTop = work.Top + margin;

            int mediaTop = bottomTop - _mediaCard.Height - gap;
            if (mediaTop < work.Top + margin) mediaTop = work.Top + margin;

            _targetControlTop = bottomTop;
            _targetMediaTop = mediaTop;
            _controlCard.Left = left;
            _mediaCard.Left = left;

            if (!_slideAnimTimer.Enabled)
            {
                _controlCard.Top = _targetControlTop;
                _mediaCard.Top = _targetMediaTop;
            }
        }

        internal void ScheduleDismissCheck()
        {
            if (_suppressDismissForMenu || _dismissCheckTimer == null) return;
            _dismissCheckTimer.Stop();
            _dismissCheckTimer.Start();
        }

        private void CheckAndDismissIfNeitherActive()
        {
            if (_suppressDismissForMenu || !IsVisible) return;

            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero &&
                ((_controlCard.IsHandleCreated && fg == _controlCard.Handle) ||
                 (_mediaCard.IsHandleCreated && fg == _mediaCard.Handle)))
            {
                return;
            }

            HideFlyout();
        }

        internal bool UseWindowsMediaSource()
        {
            if (_winSnap == null || !_winSnap.HasSession) return false;

            // If the network speaker/receiver itself is actively playing network/DLNA/MusicCast media,
            // prioritize its own metadata and transport controls.
            bool deviceOwnActive = _state.Connected && _state.IsPoweredOn && _state.IsOwnNetworkMediaInput() &&
                (!string.IsNullOrEmpty(_state.Track) || _state.IsPlaying ||
                 string.Equals(_state.PlaybackStatus, "pause", StringComparison.OrdinalIgnoreCase));

            return !deviceOwnActive;
        }

        private async Task RefreshStateAsync()
        {
            if (_pollInFlight || _disposed) return;
            _pollInFlight = true;
            int startGen = _stateGeneration;
            try
            {
                Task<AudioState> deviceTask = _client.FetchStateAsync(true);
                Task<WindowsMediaSnapshot> winTask = _winMedia.QueryAsync();
                await Task.WhenAll(deviceTask, winTask);

                if (_disposed) return;

                // Discard stale poll results if the user triggered a command while this request was in flight
                if (startGen != _stateGeneration) return;

                AudioState next = deviceTask.Result;
                WindowsMediaSnapshot winNext = winTask.Result ?? new WindowsMediaSnapshot();

                // Preserve user slider position during active drag / short lock window
                if (DateTime.UtcNow < _suppressVolumeSyncUntilUtc || _controlCard.IsSliderDragging)
                {
                    next.Volume = _state.Volume;
                    next.IsMuted = _state.IsMuted;
                }

                // Prevent Play/Pause icon from flickering back while Spotify/SMTC or Yamaha settles (400-1200ms)
                if (DateTime.UtcNow < _suppressPlaybackSyncUntilUtc)
                {
                    bool reportedMatchesExpected = _expectedWasWinMedia
                        ? (winNext.HasSession && winNext.IsPlaying == _expectedIsPlaying)
                        : (next.IsPlaying == _expectedIsPlaying);

                    if (reportedMatchesExpected)
                    {
                        _suppressPlaybackSyncUntilUtc = DateTime.MinValue;
                    }
                    else
                    {
                        string expectedStatus = _expectedIsPlaying ? "play" : "pause";
                        if (_expectedWasWinMedia && winNext.HasSession)
                        {
                            winNext.IsPlaying = _expectedIsPlaying;
                            winNext.PlaybackStatus = expectedStatus;
                            if (!_expectedIsPlaying) winNext.PositionSec = _winSnap.PositionSec;
                        }
                        else if (!_expectedWasWinMedia)
                        {
                            next.PlaybackStatus = expectedStatus;
                        }
                    }
                }

                _state = next;
                _winSnap = winNext;
                RedrawBoth();
                if (_onStateUpdated != null) _onStateUpdated(next);

                if (IsVisible)
                {
                    var artTask = UpdateAlbumArtIfNeededAsync();
                }
            }
            finally
            {
                _pollInFlight = false;
            }
        }

        private async Task UpdateAlbumArtIfNeededAsync()
        {
            bool useWin = UseWindowsMediaSource();
            string key = "";
            byte[] bytes = null;

            if (useWin)
            {
                key = _winSnap.ThumbnailKey ?? "";
                if (string.IsNullOrEmpty(key))
                {
                    if (_lastArtKey != "") { DisposeAlbumArt(); RedrawBoth(); }
                    return;
                }
                if (string.Equals(_lastArtKey, key, StringComparison.Ordinal)) return;
                _lastArtKey = key;
                bytes = await _winMedia.FetchThumbnailBytesAsync();
            }
            else
            {
                if (_state == null || !_state.Connected || !_state.IsPoweredOn || string.IsNullOrEmpty(_state.AlbumArtUrl))
                {
                    if (_lastArtKey != "") { DisposeAlbumArt(); RedrawBoth(); }
                    return;
                }
                key = "dev|" + (_state.IpAddress ?? "") + "|" + _state.AlbumArtUrl + "|" + _state.AlbumArtId.ToString(CultureInfo.InvariantCulture);
                if (string.Equals(_lastArtKey, key, StringComparison.Ordinal)) return;
                _lastArtKey = key;
                bytes = await _client.FetchAlbumArtAsync(_state.AlbumArtUrl);
            }

            if (_disposed || !IsVisible) return;

            DisposeAlbumArtOnlyBitmap();
            if (bytes != null && bytes.Length > 0)
            {
                try
                {
                    using (var ms = new MemoryStream(bytes))
                    using (var raw = Image.FromStream(ms))
                    using (var ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        int sz = (int)Math.Round(64 * _mediaCard.CurrentDpiScale);
                        var scaled = new Bitmap(sz, sz, PixelFormat.Format32bppPArgb);
                        using (Graphics g = Graphics.FromImage(scaled))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.SmoothingMode = SmoothingMode.HighQuality;
                            g.CompositingQuality = CompositingQuality.HighQuality;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                            // Center-crop (cover) with TileFlipXY so 16:9 YouTube thumbnails and square covers stay razor-sharp
                            int srcW = raw.Width;
                            int srcH = raw.Height;
                            int cropSize = Math.Min(srcW, srcH);
                            int cropX = (srcW - cropSize) / 2;
                            int cropY = (srcH - cropSize) / 2;
                            g.DrawImage(raw, new Rectangle(0, 0, sz, sz), cropX, cropY, cropSize, cropSize, GraphicsUnit.Pixel, ia);
                        }
                        _cachedArt = scaled;
                    }
                }
                catch { }
            }

            RedrawBoth();
        }

        private void DisposeAlbumArtOnlyBitmap()
        {
            if (_cachedArt != null)
            {
                _cachedArt.Dispose();
                _cachedArt = null;
            }
        }

        private void DisposeAlbumArt()
        {
            _lastArtKey = "";
            DisposeAlbumArtOnlyBitmap();
        }

        private void RedrawBoth()
        {
            if (_disposed || !IsVisible) return;
            bool mediaSizeChanged = _mediaCard.UpdateLayoutGeometry(_state, _isDiscovering, _cachedArt);
            _controlCard.UpdateLayoutGeometry(_state, _config, _isDiscovering);
            if (mediaSizeChanged)
            {
                ComputeTargetPositions();
            }
            _mediaCard.Invalidate();
            _controlCard.Invalidate();
        }

        internal AudioState CurrentState { get { return _state; } }
        internal WindowsMediaSnapshot CurrentWinMedia { get { return _winSnap; } }
        internal AppConfig Config { get { return _config; } }
        internal bool IsDiscovering { get { return _isDiscovering; } }
        internal Bitmap CachedArt { get { return _cachedArt; } }

        internal void TriggerRediscover()
        {
            if (_requestDiscovery != null) _requestDiscovery();
        }

        internal void OpenSettingsAt(Point screenPt)
        {
            if (_openSettingsMenu != null) _openSettingsMenu(screenPt);
        }

        internal void OpenInputMenuAt(Point screenPt)
        {
            if (_openInputMenu != null) _openInputMenu(screenPt);
        }

        internal void BringToForegroundAfterMenu()
        {
            if (_disposed || !_controlCard.Visible) return;
            try
            {
                NativeMethods.SetForegroundWindow(_controlCard.Handle);
                _controlCard.Activate();
                _controlCard.Focus();
            }
            catch { }
        }

        internal async Task SelectInputAsync(AudioInputOption opt)
        {
            if (opt == null || string.IsNullOrEmpty(opt.Id) || !_state.Connected || !_state.IsPoweredOn) return;
            _stateGeneration++;
            _state.ActiveInput = opt.Id;
            _state.ActiveInputCustomName = opt.CustomName ?? "";
            RedrawBoth();
            if (_onStateUpdated != null) _onStateUpdated(_state);

            await _client.SetInputAsync(opt.Id);
            await Task.Delay(350);
            await RefreshStateAsync();
        }

        internal async Task TogglePowerAsync()
        {
            if (!_state.Connected || !_state.SupportsPower) return;
            _stateGeneration++;
            bool target = !_state.IsPoweredOn;
            _state.IsPoweredOn = target;
            RedrawBoth();

            await _client.SetPowerAsync(target);
            await Task.Delay(350);
            await RefreshStateAsync();
        }

        internal async Task TogglePlayPauseAsync()
        {
            if (UseWindowsMediaSource())
            {
                _stateGeneration++;
                bool targetPlay = !_winSnap.IsPlaying;
                _expectedIsPlaying = targetPlay;
                _expectedWasWinMedia = true;
                _suppressPlaybackSyncUntilUtc = DateTime.UtcNow.AddMilliseconds(1600);

                _winSnap.IsPlaying = targetPlay;
                _winSnap.PlaybackStatus = targetPlay ? "play" : "pause";
                RedrawBoth();

                await _winMedia.SetPlayingAsync(targetPlay);
                await Task.Delay(450);
                await RefreshStateAsync();
                return;
            }

            if (!_state.Connected || !_state.IsPoweredOn) return;
            _stateGeneration++;
            bool targetYamahaPlay = !_state.IsPlaying;
            _expectedIsPlaying = targetYamahaPlay;
            _expectedWasWinMedia = false;
            _suppressPlaybackSyncUntilUtc = DateTime.UtcNow.AddMilliseconds(1600);

            _state.PlaybackStatus = targetYamahaPlay ? "play" : "pause";
            RedrawBoth();

            await _client.SetPlaybackAsync(targetYamahaPlay ? "play" : "pause");
            await Task.Delay(450);
            await RefreshStateAsync();
        }

        internal async Task SendPlaybackCommandAsync(string cmd, bool refreshAfter)
        {
            if (UseWindowsMediaSource())
            {
                _stateGeneration++;
                if (cmd == "previous") await _winMedia.SkipPreviousAsync();
                else if (cmd == "next") await _winMedia.SkipNextAsync();
                else if (cmd == "fast_reverse_start") await _winMedia.NudgeSecondsAsync(-5);
                else if (cmd == "fast_forward_start") await _winMedia.NudgeSecondsAsync(5);

                if (refreshAfter)
                {
                    await Task.Delay(320);
                    await RefreshStateAsync();
                }
                return;
            }

            if (!_state.Connected || !_state.IsPoweredOn) return;
            _stateGeneration++;
            await _client.SetPlaybackAsync(cmd);
            if (refreshAfter)
            {
                await Task.Delay(300);
                await RefreshStateAsync();
            }
        }

        internal async Task SeekToPositionAsync(int seconds)
        {
            if (UseWindowsMediaSource())
            {
                _stateGeneration++;
                _winSnap.PositionSec = seconds;
                RedrawBoth();
                await _winMedia.SeekSecondsAsync(seconds);
                await Task.Delay(250);
                await RefreshStateAsync();
                return;
            }

            if (!_state.Connected || !_state.IsPoweredOn) return;
            _stateGeneration++;
            _state.PlayTimeSec = seconds;
            RedrawBoth();
            await _client.SetPlayPositionAsync(seconds);
            await Task.Delay(250);
            await RefreshStateAsync();
        }

        internal async Task ToggleMuteAsync()
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            _stateGeneration++;
            bool nextMute = !_state.IsMuted;
            _state.IsMuted = nextMute;
            RedrawBoth();

            await _client.SetMuteAsync(nextMute);
            await Task.Delay(220);
            await RefreshStateAsync();
        }

        internal int GetEffectiveMaxVolume()
        {
            int max = _state.MaxVolume > 0 ? _state.MaxVolume : 161;
            if (_config.SafeMaxVolume > 0 && _config.SafeMaxVolume < max) max = _config.SafeMaxVolume;
            return max;
        }

        internal void OnVolumeDragging(int vol)
        {
            _suppressVolumeSyncUntilUtc = DateTime.UtcNow.AddMilliseconds(700);
            _state.Volume = vol;
            if (_state.IsMuted && vol > 0) _state.IsMuted = false;
            _controlCard.Invalidate();

            _pendingVolumeToSend = vol;
            if ((DateTime.UtcNow - _lastVolumeSendUtc).TotalMilliseconds >= 70)
            {
                var ignored = FlushPendingVolumeAsync();
            }
            else if (!_volumeThrottleTimer.Enabled)
            {
                _volumeThrottleTimer.Start();
            }
        }

        internal async void OnVolumeCommitted(int vol)
        {
            _volumeThrottleTimer.Stop();
            _pendingVolumeToSend = -1;
            _suppressVolumeSyncUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
            _lastVolumeSendUtc = DateTime.UtcNow;

            _state.Volume = vol;
            bool needUnmute = _state.IsMuted && vol > 0;
            if (needUnmute) _state.IsMuted = false;
            _controlCard.Invalidate();

            await _client.SetVolumeAsync(vol);
            if (needUnmute) await _client.SetMuteAsync(false);
            if (_onStateUpdated != null) _onStateUpdated(_state);
        }

        private async Task FlushPendingVolumeAsync()
        {
            _volumeThrottleTimer.Stop();
            int vol = _pendingVolumeToSend;
            if (vol < 0) return;
            _pendingVolumeToSend = -1;
            _lastVolumeSendUtc = DateTime.UtcNow;
            await _client.SetVolumeAsync(vol);
        }

        internal async Task NudgeVolumeAsync(int deltaSteps)
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            int max = GetEffectiveMaxVolume();
            int next = Math.Max(0, Math.Min(max, _state.Volume + deltaSteps));
            _suppressVolumeSyncUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
            _state.Volume = next;
            bool needUnmute = _state.IsMuted;
            if (needUnmute) _state.IsMuted = false;
            _controlCard.Invalidate();

            if (needUnmute) await _client.SetMuteAsync(false);
            await _client.SetVolumeAsync(next);
            if (_onStateUpdated != null) _onStateUpdated(_state);
        }

        internal async void HandleSharedMouseWheel(int delta)
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            int step = _state.IsDbVolume ? 2 : (_state.MaxVolume >= 90 ? 3 : 1);
            await NudgeVolumeAsync(delta > 0 ? step : -step);
        }

        internal async void HandleSharedKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.Handled = true; HideFlyout(); return; }
            if (e.KeyCode == Keys.P) { e.Handled = true; await TogglePowerAsync(); return; }
            if (e.KeyCode == Keys.M) { e.Handled = true; await ToggleMuteAsync(); return; }
            if (e.KeyCode == Keys.I && _state.Connected && _state.IsPoweredOn && _state.SupportsInputSwitch)
            {
                e.Handled = true;
                OpenInputMenuAt(_controlCard.GetInputButtonAnchorScreen());
                return;
            }
            if (e.KeyCode == Keys.Space) { e.Handled = true; await TogglePlayPauseAsync(); return; }
            if (e.KeyCode == Keys.Left) { e.Handled = true; await SendPlaybackCommandAsync("previous", true); return; }
            if (e.KeyCode == Keys.Right) { e.Handled = true; await SendPlaybackCommandAsync("next", true); return; }
            int volStep = _state.IsDbVolume ? 2 : (_state.MaxVolume >= 90 ? 3 : 1);
            if (e.KeyCode == Keys.Up) { e.Handled = true; await NudgeVolumeAsync(volStep); return; }
            if (e.KeyCode == Keys.Down) { e.Handled = true; await NudgeVolumeAsync(-volStep); return; }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _openPollTimer.Stop();
            _openPollTimer.Dispose();
            _dismissCheckTimer.Stop();
            _dismissCheckTimer.Dispose();
            _volumeThrottleTimer.Stop();
            _volumeThrottleTimer.Dispose();
            _slideAnimTimer.Stop();
            _slideAnimTimer.Dispose();
            _idleTrimTimer.Stop();
            _idleTrimTimer.Dispose();
            _winMedia.ReleaseIdleResources();
            DisposeAlbumArt();
            _mediaCard.Dispose();
            _controlCard.Dispose();
        }
    }

    /// <summary>
    /// Top floating Windows 11 SMTC Media Acrylic Card (zero WPF, 32-bit PARGB).
    /// </summary>
    internal sealed class MediaCardForm : AcrylicCardForm
    {
        private readonly FlyoutController _ctrl;

        private IntPtr _hfSource;
        private IntPtr _hfTitle;
        private IntPtr _hfArtist;
        private IntPtr _hfTime;
        private IntPtr _hfIconSkip;
        private IntPtr _hfIconPlay;

        private RectangleF _rcPrev;
        private RectangleF _rcPlay;
        private RectangleF _rcNext;
        private RectangleF _rcSeekHit;
        private RectangleF _rcRetry;

        private int _hoverId; // 0=none, 1=prev, 2=play, 3=next, 4=seek, 5=retry
        private int _pressedId;
        private bool _isSeekDragging;
        private int _seekDragSec;

        private readonly Timer _holdTimer;
        private string _holdDir;
        private bool _isFastSeeking;

        public float CurrentDpiScale { get { return DpiScale; } }

        public MediaCardForm(FlyoutController ctrl)
        {
            _ctrl = ctrl;
            UpdateDpiScale();
            CreateFonts();
            Size = new Size(S(360), S(182));

            _holdTimer = new Timer { Interval = 450 };
            _holdTimer.Tick += async (s, e) => await OnHoldTickAsync();

            Deactivate += (s, e) => _ctrl.ScheduleDismissCheck();
            KeyDown += (s, e) => _ctrl.HandleSharedKeyDown(e);
            MouseWheel += (s, e) => _ctrl.HandleSharedMouseWheel(e.Delta);
            MouseMove += OnCardMouseMove;
            MouseLeave += async (s, e) =>
            {
                _hoverId = 0;
                if (!_isSeekDragging) _pressedId = 0;
                Cursor = Cursors.Default;
                await CancelHoldIfActiveAsync();
                Invalidate();
            };
            MouseDown += OnCardMouseDown;
            MouseUp += OnCardMouseUp;
        }

        private void CreateFonts()
        {
            DisposeFonts();
            _hfSource = NativeMethods.CreateCrispFont(WindowsTheme.UiFontName, S(13), NativeMethods.FW_NORMAL);
            _hfTitle = NativeMethods.CreateCrispFont("Segoe UI Semibold", S(15), NativeMethods.FW_SEMIBOLD);
            _hfArtist = NativeMethods.CreateCrispFont(WindowsTheme.UiFontName, S(13), NativeMethods.FW_NORMAL);
            _hfTime = NativeMethods.CreateCrispFont(WindowsTheme.UiFontName, S(11), NativeMethods.FW_NORMAL);
            _hfIconSkip = NativeMethods.CreateCrispFont(WindowsTheme.IconFontName, S(16), NativeMethods.FW_NORMAL);
            _hfIconPlay = NativeMethods.CreateCrispFont(WindowsTheme.IconFontName, S(18), NativeMethods.FW_NORMAL);
        }

        private void DisposeFonts()
        {
            DeleteFontSafe(ref _hfSource);
            DeleteFontSafe(ref _hfTitle);
            DeleteFontSafe(ref _hfArtist);
            DeleteFontSafe(ref _hfTime);
            DeleteFontSafe(ref _hfIconSkip);
            DeleteFontSafe(ref _hfIconPlay);
        }

        public void ApplyTheme(WindowsTheme theme)
        {
            Theme = theme;
            ApplyBackdrop(theme);
        }

        public void StopHoldTimers()
        {
            _holdTimer.Stop();
            _holdDir = null;
            _isFastSeeking = false;
        }

        public bool UpdateLayoutGeometry(AudioState st, bool isDiscovering, Bitmap art)
        {
            bool useWin = _ctrl.UseWindowsMediaSource();
            WindowsMediaSnapshot wm = _ctrl.CurrentWinMedia;
            bool powerOn = st.Connected && st.IsPoweredOn;
            bool showSeek = useWin
                ? (wm.CanSeek && wm.DurationSec > 0)
                : (powerOn && st.CanSeek && st.TotalTimeSec > 0);
            int targetH = S(showSeek ? 214 : 182);
            int targetW = S(360);
            bool changed = (Width != targetW || Height != targetH);
            if (changed)
            {
                Size = new Size(targetW, targetH);
            }

            float transportY = Sf(showSeek ? 162 : 130);
            float btnH = Sf(38);
            float playW = Sf(48);
            float skipW = Sf(44);
            float gap = Sf(22);
            float totalW = skipW + gap + playW + gap + skipW;
            float startX = (targetW - totalW) / 2f;

            _rcPrev = new RectangleF(startX, transportY, skipW, btnH);
            _rcPlay = new RectangleF(startX + skipW + gap, transportY, playW, btnH);
            _rcNext = new RectangleF(startX + skipW + gap + playW + gap, transportY, skipW, btnH);

            _rcSeekHit = showSeek
                ? new RectangleF(Sf(16), Sf(118), targetW - Sf(32), Sf(24))
                : RectangleF.Empty;

            _rcRetry = (!st.Connected && !isDiscovering && !useWin)
                ? new RectangleF(Sf(16), Sf(72), Sf(250), Sf(24))
                : RectangleF.Empty;

            return changed;
        }

        protected override void OnDpiScaleChanged()
        {
            CreateFonts();
            Invalidate();
        }

        protected override void OnSystemThemeChanged()
        {
            _ctrl.RefreshSystemTheme();
        }

        protected override void OnRenderCard(Graphics g, int w, int h)
        {
            AudioState st = _ctrl.CurrentState;
            WindowsMediaSnapshot wm = _ctrl.CurrentWinMedia;
            bool useWin = _ctrl.UseWindowsMediaSource();
            bool mediaActive = useWin || (st.Connected && st.IsPoweredOn);
            Bitmap art = _ctrl.CachedArt;

            // Row 1: Front-facing speaker logo
            YamahaLogo.DrawFrontSpeaker(g, Sf(24), Sf(23), Sf(17), Theme.TextPrimary);

            // Row 2: 64x64 rounded album art box
            float artSize = Sf(64);
            float artX = w - Sf(16) - artSize;
            float artY = Sf(46);
            var artRect = new RectangleF(artX, artY, artSize, artSize);
            if (mediaActive && art != null)
            {
                using (var clipPath = MakeRoundedRect(artRect, Sf(6)))
                {
                    GraphicsState gs = g.Save();
                    g.SetClip(clipPath);
                    g.DrawImage(art, artRect);
                    g.Restore(gs);
                }
                FillAndStrokeRounded(g, artRect, Sf(6), Color.Transparent, Theme.CardBorder, 1f);
            }
            else
            {
                FillAndStrokeRounded(g, artRect, Sf(6), Theme.CardSurface, Theme.CardBorder, 1f);
                YamahaLogo.DrawFrontSpeaker(g, artX + artSize / 2f, artY + artSize / 2f, Sf(30), Theme.TextMuted);
            }

            // Optional seek bar track & knob
            if (!_rcSeekHit.IsEmpty)
            {
                int total = Math.Max(1, useWin ? wm.DurationSec : st.TotalTimeSec);
                int curPos = useWin ? wm.PositionSec : st.PlayTimeSec;
                int cur = _isSeekDragging ? _seekDragSec : Math.Max(0, Math.Min(total, curPos));
                float ratio = (float)cur / total;
                float barY = Sf(125);
                float barH = Sf(3);
                float barX = Sf(16);
                float barW = w - Sf(32);

                FillRounded(g, new RectangleF(barX, barY, barW, barH), barH / 2f, Theme.SliderTrack);
                if (ratio > 0)
                {
                    FillRounded(g, new RectangleF(barX, barY, barW * ratio, barH), barH / 2f, Theme.Accent);
                }
                if (_hoverId == 4 || _isSeekDragging)
                {
                    float d = Sf(11);
                    float tx = barX + barW * ratio - d / 2f;
                    float ty = barY + barH / 2f - d / 2f;
                    using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, tx, ty, d, d);
                }
            }

            // Row 3: Transport button hover highlights (glyphs rendered via ClearType DrawThemeTextEx below)
            DrawTransportHover(g, _rcPrev, 1, mediaActive);
            DrawTransportHover(g, _rcPlay, 2, mediaActive);
            DrawTransportHover(g, _rcNext, 3, mediaActive);
        }

        protected override void OnRenderGlassText(IntPtr hTheme, IntPtr memDc, int w, int h)
        {
            AudioState st = _ctrl.CurrentState;
            WindowsMediaSnapshot wm = _ctrl.CurrentWinMedia;
            bool useWin = _ctrl.UseWindowsMediaSource();
            bool connected = st.Connected;
            bool powerOn = connected && st.IsPoweredOn;
            bool mediaActive = useWin || powerOn;
            bool isDiscovering = _ctrl.IsDiscovering;

            string fullName = string.IsNullOrEmpty(st.DisplayName) ? "Audio sieciowe" : st.DisplayName;
            string inp = st.FormatInputName();

            string sourceText;
            if (useWin)
            {
                string app = string.IsNullOrEmpty(wm.AppDisplayName) ? "Windows" : wm.AppDisplayName;
                sourceText = connected ? (app + " • " + fullName) : app;
            }
            else
            {
                sourceText = (!connected || !powerOn || string.IsNullOrEmpty(inp) || inp == "UPnP Audio")
                    ? fullName
                    : (fullName + " • " + inp);
            }

            const uint leftFlags = NativeMethods.DT_LEFT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_END_ELLIPSIS | NativeMethods.DT_NOPREFIX;
            const uint centerGlyphFlags = NativeMethods.DT_CENTER | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_NOCLIP | NativeMethods.DT_NOPREFIX;

            NativeMethods.DrawGlassText(hTheme, memDc, _hfSource, sourceText, Theme.TextPrimary,
                new NativeMethods.RECT(S(40), S(12), w - S(16), S(34)), leftFlags);

            string titleText;
            string subText;
            if (useWin)
            {
                titleText = !string.IsNullOrEmpty(wm.Title) ? wm.Title : wm.AppDisplayName;
                subText = !string.IsNullOrEmpty(wm.Artist) ? wm.Artist : FormatPlaybackStatus(wm.PlaybackStatus);
            }
            else if (!connected)
            {
                titleText = isDiscovering ? "Szukanie w sieci..." : "Brak połączenia";
                subText = isDiscovering ? "Wykrywanie głośników i audio" : "Kliknij, aby wyszukać ponownie";
            }
            else if (!powerOn)
            {
                titleText = "Tryb czuwania";
                subText = "Włącz urządzenie poniżej";
            }
            else if (!string.IsNullOrEmpty(st.Track))
            {
                titleText = st.Track;
                subText = !string.IsNullOrEmpty(st.Artist) ? st.Artist : FormatPlaybackStatus(st.PlaybackStatus);
            }
            else
            {
                titleText = string.IsNullOrEmpty(inp) ? "Odtwarzanie" : inp;
                subText = FormatPlaybackStatus(st.PlaybackStatus);
            }

            int textRight = w - S(16) - S(64) - S(14);
            NativeMethods.DrawGlassText(hTheme, memDc, _hfTitle, titleText, Theme.TextPrimary,
                new NativeMethods.RECT(S(16), S(54), textRight, S(78)), leftFlags);
            NativeMethods.DrawGlassText(hTheme, memDc, _hfArtist, subText,
                (!useWin && !connected && !isDiscovering) ? Theme.Accent : Theme.TextSecondary,
                new NativeMethods.RECT(S(16), S(78), textRight, S(98)), leftFlags);

            if (!_rcSeekHit.IsEmpty)
            {
                int total = Math.Max(1, useWin ? wm.DurationSec : st.TotalTimeSec);
                int curPos = useWin ? wm.PositionSec : st.PlayTimeSec;
                int cur = _isSeekDragging ? _seekDragSec : Math.Max(0, Math.Min(total, curPos));
                NativeMethods.DrawGlassText(hTheme, memDc, _hfTime, FormatTime(cur), Theme.TextMuted,
                    new NativeMethods.RECT(S(16), S(132), w / 2, S(148)),
                    NativeMethods.DT_LEFT | NativeMethods.DT_SINGLELINE | NativeMethods.DT_NOPREFIX);
                NativeMethods.DrawGlassText(hTheme, memDc, _hfTime, FormatTime(total), Theme.TextMuted,
                    new NativeMethods.RECT(w / 2, S(132), w - S(16), S(148)),
                    NativeMethods.DT_RIGHT | NativeMethods.DT_SINGLELINE | NativeMethods.DT_NOPREFIX);
            }

            bool isPlaying = useWin ? wm.IsPlaying : st.IsPlaying;
            Color iconFg = mediaActive ? Theme.TextPrimary : Theme.TextMuted;
            NativeMethods.DrawGlassText(hTheme, memDc, _hfIconSkip, "\uF8AC", iconFg, ToRect(_rcPrev), centerGlyphFlags);
            NativeMethods.DrawGlassText(hTheme, memDc, _hfIconPlay, isPlaying ? "\uF8AE" : "\uF5B0", iconFg, ToRect(_rcPlay), centerGlyphFlags);
            NativeMethods.DrawGlassText(hTheme, memDc, _hfIconSkip, "\uF8AD", iconFg, ToRect(_rcNext), centerGlyphFlags);
        }

        private void DrawTransportHover(Graphics g, RectangleF rect, int id, bool enabled)
        {
            if (enabled && (_pressedId == id || _hoverId == id))
            {
                FillRounded(g, rect, Sf(6), _pressedId == id ? Theme.SubtlePressed : Theme.SubtleHover);
            }
        }

        private int HitTest(Point pt)
        {
            if (!_rcRetry.IsEmpty && _rcRetry.Contains(pt)) return 5;
            if (!_rcSeekHit.IsEmpty && _rcSeekHit.Contains(pt)) return 4;
            if (_rcPrev.Contains(pt)) return 1;
            if (_rcPlay.Contains(pt)) return 2;
            if (_rcNext.Contains(pt)) return 3;
            return 0;
        }

        private int PointToSeekSeconds(int x)
        {
            float barX = Sf(16);
            float barW = Math.Max(1f, Width - Sf(32));
            float ratio = Math.Max(0f, Math.Min(1f, (x - barX) / barW));
            int total = _ctrl.UseWindowsMediaSource()
                ? _ctrl.CurrentWinMedia.DurationSec
                : _ctrl.CurrentState.TotalTimeSec;
            return (int)Math.Round(ratio * Math.Max(1, total));
        }

        private bool IsMediaControlActive()
        {
            return _ctrl.UseWindowsMediaSource() || (_ctrl.CurrentState.Connected && _ctrl.CurrentState.IsPoweredOn);
        }

        private void OnCardMouseMove(object sender, MouseEventArgs e)
        {
            if (_isSeekDragging)
            {
                _seekDragSec = PointToSeekSeconds(e.X);
                Invalidate();
                return;
            }

            int next = HitTest(e.Location);
            if (next != _hoverId)
            {
                _hoverId = next;
                bool active = next == 5 || (IsMediaControlActive() && next != 0);
                Cursor = active ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        private void OnCardMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int id = HitTest(e.Location);
            _pressedId = id;

            if (id == 4 && IsMediaControlActive())
            {
                _isSeekDragging = true;
                _seekDragSec = PointToSeekSeconds(e.X);
                Capture = true;
            }
            else if ((id == 1 || id == 3) && IsMediaControlActive())
            {
                _holdDir = id == 1 ? "rev" : "ffw";
                _isFastSeeking = false;
                _holdTimer.Stop();
                _holdTimer.Interval = 450;
                _holdTimer.Start();
            }
            Invalidate();
        }

        private async void OnCardMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _holdTimer.Stop();

            if (_isSeekDragging)
            {
                _isSeekDragging = false;
                Capture = false;
                int sec = PointToSeekSeconds(e.X);
                _pressedId = 0;
                Invalidate();
                await _ctrl.SeekToPositionAsync(sec);
                return;
            }

            int hit = HitTest(e.Location);
            int wasPressed = _pressedId;
            _pressedId = 0;
            Invalidate();

            if (_isFastSeeking && !string.IsNullOrEmpty(_holdDir))
            {
                string endCmd = _holdDir == "rev" ? "fast_reverse_end" : "fast_forward_end";
                _isFastSeeking = false;
                _holdDir = null;
                await _ctrl.SendPlaybackCommandAsync(endCmd, true);
                return;
            }

            _holdDir = null;
            if (hit != wasPressed) return;

            if (hit == 5) { _ctrl.TriggerRediscover(); }
            else if (hit == 1) { await _ctrl.SendPlaybackCommandAsync("previous", true); }
            else if (hit == 2) { await _ctrl.TogglePlayPauseAsync(); }
            else if (hit == 3) { await _ctrl.SendPlaybackCommandAsync("next", true); }
        }

        private async Task OnHoldTickAsync()
        {
            if (string.IsNullOrEmpty(_holdDir))
            {
                _holdTimer.Stop();
                return;
            }
            _isFastSeeking = true;
            string cmd = _holdDir == "rev" ? "fast_reverse_start" : "fast_forward_start";
            if (_ctrl.UseWindowsMediaSource())
            {
                // Continuously scrub -5s / +5s while button is held on Spotify / YouTube / browsers
                _holdTimer.Interval = 350;
                await _ctrl.SendPlaybackCommandAsync(cmd, true);
            }
            else
            {
                _holdTimer.Stop();
                await _ctrl.SendPlaybackCommandAsync(cmd, false);
            }
        }

        private async Task CancelHoldIfActiveAsync()
        {
            _holdTimer.Stop();
            if (_isFastSeeking && !string.IsNullOrEmpty(_holdDir))
            {
                string endCmd = _holdDir == "rev" ? "fast_reverse_end" : "fast_forward_end";
                _isFastSeeking = false;
                _holdDir = null;
                await _ctrl.SendPlaybackCommandAsync(endCmd, false);
            }
            else
            {
                _holdDir = null;
            }
        }

        private static string FormatPlaybackStatus(string status)
        {
            switch ((status ?? "").ToLowerInvariant())
            {
                case "play": return "Odtwarzanie";
                case "pause": return "Wstrzymano";
                case "fast_reverse": return "Cofanie...";
                case "fast_forward": return "Przewijanie...";
                default: return "Zatrzymano";
            }
        }

        private static string FormatTime(int sec)
        {
            if (sec < 0) sec = 0;
            return (sec / 60).ToString(CultureInfo.InvariantCulture) + ":" + (sec % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        protected override void Dispose(bool disposing)
        {
            _holdTimer.Stop();
            _holdTimer.Dispose();
            DisposeFonts();
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Bottom floating Windows 11 Quick Settings Acrylic Card (zero WPF, 32-bit PARGB).
    /// </summary>
    internal sealed class ControlCardForm : AcrylicCardForm
    {
        private readonly FlyoutController _ctrl;

        private IntPtr _hfCaption;
        private IntPtr _hfVolume;
        private IntPtr _hfFooter;
        private IntPtr _hfIconTile;
        private IntPtr _hfIconVol;
        private IntPtr _hfIconGear;
        private IntPtr _hfIconChevron;

        private RectangleF _rcPowerTile;
        private RectangleF _rcMuteTile;
        private RectangleF _rcVolMuteBtn;
        private RectangleF _rcSliderHit;
        private RectangleF _rcGearBtn;
        private RectangleF _rcInputBtn;
        private RectangleF _rcFooterDeviceName;
        private RectangleF _rcFooterDot;
        private string _cachedInputBtnLabel = "";

        private int _hoverId; // 0=none, 1=power, 2=muteTile, 3=volMute, 4=slider, 5=gear, 6=inputBtn
        private int _pressedId;
        private bool _isSliderDragging;

        public float CurrentDpiScale { get { return DpiScale; } }
        public bool IsSliderDragging { get { return _isSliderDragging; } }

        public ControlCardForm(FlyoutController ctrl)
        {
            _ctrl = ctrl;
            UpdateDpiScale();
            CreateFonts();
            Size = new Size(S(360), S(214));

            Deactivate += (s, e) => _ctrl.ScheduleDismissCheck();
            KeyDown += (s, e) => _ctrl.HandleSharedKeyDown(e);
            MouseWheel += (s, e) => _ctrl.HandleSharedMouseWheel(e.Delta);
            MouseMove += OnCardMouseMove;
            MouseLeave += (s, e) =>
            {
                if (!_isSliderDragging)
                {
                    _hoverId = 0;
                    _pressedId = 0;
                    Cursor = Cursors.Default;
                    Invalidate();
                }
            };
            MouseDown += OnCardMouseDown;
            MouseUp += OnCardMouseUp;
        }

        private void CreateFonts()
        {
            DisposeFonts();
            _hfCaption = NativeMethods.CreateCrispFont(WindowsTheme.UiFontName, S(12), NativeMethods.FW_NORMAL);
            _hfVolume = NativeMethods.CreateCrispFont("Segoe UI Semibold", S(13), NativeMethods.FW_SEMIBOLD);
            _hfFooter = NativeMethods.CreateCrispFont(WindowsTheme.UiFontName, S(12), NativeMethods.FW_NORMAL);
            _hfIconTile = NativeMethods.CreateCrispFont(WindowsTheme.IconFontName, S(18), NativeMethods.FW_NORMAL);
            _hfIconVol = NativeMethods.CreateCrispFont(WindowsTheme.IconFontName, S(16), NativeMethods.FW_NORMAL);
            _hfIconGear = NativeMethods.CreateCrispFont(WindowsTheme.IconFontName, S(15), NativeMethods.FW_NORMAL);
            _hfIconChevron = NativeMethods.CreateCrispFont(WindowsTheme.IconFontName, S(10), NativeMethods.FW_NORMAL);
        }

        private void DisposeFonts()
        {
            DeleteFontSafe(ref _hfCaption);
            DeleteFontSafe(ref _hfVolume);
            DeleteFontSafe(ref _hfFooter);
            DeleteFontSafe(ref _hfIconTile);
            DeleteFontSafe(ref _hfIconVol);
            DeleteFontSafe(ref _hfIconGear);
            DeleteFontSafe(ref _hfIconChevron);
        }

        public void ApplyTheme(WindowsTheme theme)
        {
            Theme = theme;
            ApplyBackdrop(theme);
        }

        public void UpdateLayoutGeometry(AudioState st, AppConfig cfg, bool isDiscovering)
        {
            int w = S(360);
            int h = S(214);
            if (Width != w || Height != h) Size = new Size(w, h);

            float pad = Sf(16);
            float gutter = Sf(12);
            float tileW = (w - pad * 2f - gutter) / 2f;
            float tileH = Sf(48);

            _rcPowerTile = new RectangleF(pad, pad, tileW, tileH);
            _rcMuteTile = new RectangleF(pad + tileW + gutter, pad, tileW, tileH);

            float volRowY = Sf(116);
            _rcVolMuteBtn = new RectangleF(Sf(12), volRowY, Sf(36), Sf(34));
            _rcSliderHit = new RectangleF(Sf(54), volRowY, w - Sf(54) - Sf(86), Sf(34));
            _rcGearBtn = new RectangleF(w - Sf(42), Sf(176), Sf(34), Sf(30));

            UpdateFooterInputLayout(st, w, h);
        }

        private void UpdateFooterInputLayout(AudioState st, int w, int h)
        {
            int footerY = S(170);
            bool connected = st != null && st.Connected;
            bool powerOn = connected && st.IsPoweredOn;
            string shortInp = st != null ? st.FormatInputName() : "";
            bool showInputBtn = powerOn && st.SupportsInputSwitch &&
                !string.IsNullOrEmpty(shortInp) && shortInp != "UPnP Audio";

            if (!showInputBtn)
            {
                _rcInputBtn = RectangleF.Empty;
                _rcFooterDeviceName = RectangleF.Empty;
                _rcFooterDot = RectangleF.Empty;
                _cachedInputBtnLabel = "";
                return;
            }

            string fullName = string.IsNullOrEmpty(st.DisplayName) ? "Audio sieciowe" : st.DisplayName;
            int rawNameW = NativeMethods.MeasureTextWidth(_hfFooter, fullName);
            float nameW = Math.Min(Sf(124), Math.Max(Sf(24), rawNameW + Sf(2)));
            _rcFooterDeviceName = new RectangleF(Sf(38), footerY, nameW, h - footerY);
            _rcFooterDot = new RectangleF(_rcFooterDeviceName.Right, footerY, Sf(14), h - footerY);

            float btnLeft = _rcFooterDot.Right + Sf(2);
            float maxBtnRight = _rcGearBtn.Left - Sf(8);
            float maxBtnW = Math.Max(Sf(64), maxBtnRight - btnLeft);

            string fullInp = st.FormatInputDisplay(true);
            float chromeW = Sf(30); // left pad + gap + chevron + right pad
            int fullInpW = NativeMethods.MeasureTextWidth(_hfFooter, fullInp);
            string chosen = fullInp;
            int chosenW = fullInpW;

            if (fullInp != shortInp && (fullInpW + chromeW) > maxBtnW)
            {
                // Still show custom name with ellipsis if enough room, else fall back to canonical port name
                if (maxBtnW < Sf(116))
                {
                    chosen = shortInp;
                    chosenW = NativeMethods.MeasureTextWidth(_hfFooter, shortInp);
                }
            }

            _cachedInputBtnLabel = chosen;
            float btnW = Math.Min(maxBtnW, Math.Max(Sf(58), chosenW + chromeW));
            float btnH = Sf(26);
            float btnY = footerY + (h - footerY - btnH) / 2f;
            _rcInputBtn = new RectangleF(btnLeft, btnY, btnW, btnH);
        }

        internal Point GetInputButtonAnchorScreen()
        {
            if (!_rcInputBtn.IsEmpty)
            {
                return PointToScreen(new Point((int)_rcInputBtn.Left, (int)_rcInputBtn.Top));
            }
            return PointToScreen(new Point(S(96), S(178)));
        }

        protected override void OnDpiScaleChanged()
        {
            CreateFonts();
            Invalidate();
        }

        protected override void OnSystemThemeChanged()
        {
            _ctrl.RefreshSystemTheme();
        }

        protected override void OnRenderCard(Graphics g, int w, int h)
        {
            AudioState st = _ctrl.CurrentState;
            bool connected = st.Connected;
            bool powerOn = connected && st.IsPoweredOn;
            bool powerToggleable = connected && st.SupportsPower;
            bool muted = powerOn && st.IsMuted;
            int maxVol = _ctrl.GetEffectiveMaxVolume();
            int curVol = Math.Max(0, Math.Min(maxVol, st.Volume));

            // 1. Quick Settings Tiles backgrounds (icons & captions rendered crisp via ClearType DrawThemeTextEx)
            DrawQuickTileBg(g, _rcPowerTile, powerOn, powerToggleable, 1);
            DrawQuickTileBg(g, _rcMuteTile, muted, powerOn, 2);

            // Divider 1 (integer Y for crisp 1px line)
            int div1Y = S(102);
            using (var pen = new Pen(Theme.Divider, 1f))
            {
                g.DrawLine(pen, 0, div1Y, w, div1Y);
            }

            // 2. Volume Mute button hover + Fluent slider
            if (powerOn && (_pressedId == 3 || _hoverId == 3))
            {
                FillRounded(g, _rcVolMuteBtn, Sf(6), _pressedId == 3 ? Theme.SubtlePressed : Theme.SubtleHover);
            }
            DrawVolumeSlider(g, _rcSliderHit, curVol, maxVol, powerOn, muted);

            // 3. Darker Windows 11 Footer Strip
            int footerY = S(170);
            using (var fb = new SolidBrush(Theme.FooterTint))
            {
                g.FillRectangle(fb, 0, footerY, w, h - footerY);
            }
            using (var pen = new Pen(Theme.Divider, 1f))
            {
                g.DrawLine(pen, 0, footerY, w, footerY);
            }

            YamahaLogo.DrawFrontSpeaker(g, Sf(24), footerY + (h - footerY) / 2f, Sf(15), Theme.TextSecondary);

            UpdateFooterInputLayout(st, w, h);
            if (!_rcInputBtn.IsEmpty)
            {
                Color inpFill = _pressedId == 6 ? Theme.ControlPressed : (_hoverId == 6 ? Theme.ControlHover : Theme.ControlFill);
                FillAndStrokeRounded(g, _rcInputBtn, Sf(5), inpFill, Theme.ControlBorder, 1f);
            }

            if (_pressedId == 5 || _hoverId == 5)
            {
                FillRounded(g, _rcGearBtn, Sf(6), _pressedId == 5 ? Theme.SubtlePressed : Theme.SubtleHover);
            }
        }

        protected override void OnRenderGlassText(IntPtr hTheme, IntPtr memDc, int w, int h)
        {
            AudioState st = _ctrl.CurrentState;
            bool connected = st.Connected;
            bool powerOn = connected && st.IsPoweredOn;
            bool powerToggleable = connected && st.SupportsPower;
            bool muted = powerOn && st.IsMuted;
            int maxVol = _ctrl.GetEffectiveMaxVolume();
            int curVol = Math.Max(0, Math.Min(maxVol, st.Volume));

            const uint centerGlyph = NativeMethods.DT_CENTER | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_NOCLIP | NativeMethods.DT_NOPREFIX;
            const uint centerText = NativeMethods.DT_CENTER | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_END_ELLIPSIS | NativeMethods.DT_NOPREFIX;
            const uint leftText = NativeMethods.DT_LEFT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_END_ELLIPSIS | NativeMethods.DT_NOPREFIX;
            const uint rightText = NativeMethods.DT_RIGHT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_NOPREFIX;

            // Tile 1: Power icon & caption
            Color powerIconFg = !powerToggleable ? Theme.TextMuted : (powerOn ? Theme.TextOnAccent : Theme.TextPrimary);
            string powerCaption = !connected ? "Rozłączony"
                : (!st.SupportsPower ? "Aktywne" : (powerOn ? "Włączony" : "Czuwanie"));
            NativeMethods.DrawGlassText(hTheme, memDc, _hfIconTile, "\uE7E8", powerIconFg, ToRect(_rcPowerTile), centerGlyph);
            NativeMethods.DrawGlassText(hTheme, memDc, _hfCaption, powerCaption,
                powerToggleable ? Theme.TextPrimary : Theme.TextMuted,
                new NativeMethods.RECT((int)_rcPowerTile.Left, (int)(_rcPowerTile.Bottom + Sf(5)), (int)_rcPowerTile.Right, (int)(_rcPowerTile.Bottom + Sf(25))),
                centerText);

            // Tile 2: Mute icon & caption
            Color muteIconFg = !powerOn ? Theme.TextMuted : (muted ? Theme.TextOnAccent : Theme.TextPrimary);
            NativeMethods.DrawGlassText(hTheme, memDc, _hfIconTile, muted ? "\uE74F" : "\uE767", muteIconFg, ToRect(_rcMuteTile), centerGlyph);
            NativeMethods.DrawGlassText(hTheme, memDc, _hfCaption,
                muted ? "Wyciszony" : "Wycisz",
                powerOn ? Theme.TextPrimary : Theme.TextMuted,
                new NativeMethods.RECT((int)_rcMuteTile.Left, (int)(_rcMuteTile.Bottom + Sf(5)), (int)_rcMuteTile.Right, (int)(_rcMuteTile.Bottom + Sf(25))),
                centerText);

            // Volume speaker glyph
            string speakerGlyph;
            if (!powerOn) speakerGlyph = "\uE992";
            else if (muted) speakerGlyph = "\uE74F";
            else
            {
                double pct = maxVol > 0 ? (double)curVol / maxVol : 0;
                if (curVol <= 0) speakerGlyph = "\uE992";
                else if (pct < 0.34) speakerGlyph = "\uE993";
                else if (pct < 0.67) speakerGlyph = "\uE994";
                else speakerGlyph = "\uE995";
            }
            NativeMethods.DrawGlassText(hTheme, memDc, _hfIconVol, speakerGlyph,
                powerOn ? Theme.TextPrimary : Theme.TextMuted, ToRect(_rcVolMuteBtn), centerGlyph);

            // Volume readout (dB or % depending on device)
            string volText;
            if (!powerOn) volText = "—";
            else if (muted) volText = "Wycisz.";
            else volText = st.FormatVolumeForSlider(curVol);

            NativeMethods.DrawGlassText(hTheme, memDc, _hfVolume, volText,
                (!powerOn || muted) ? Theme.TextMuted : Theme.TextPrimary,
                new NativeMethods.RECT(w - S(84), S(116), w - S(16), S(150)), rightText);

            // Footer text + Input Switcher Button + Gear icon
            int footerY = S(170);
            string fullName = string.IsNullOrEmpty(st.DisplayName) ? "Audio sieciowe" : st.DisplayName;
            if (!_rcInputBtn.IsEmpty)
            {
                NativeMethods.DrawGlassText(hTheme, memDc, _hfFooter, fullName, Theme.TextSecondary,
                    ToRect(_rcFooterDeviceName), leftText);
                NativeMethods.DrawGlassText(hTheme, memDc, _hfFooter, "•", Theme.TextMuted,
                    ToRect(_rcFooterDot), centerGlyph);

                var labelRect = new NativeMethods.RECT(
                    (int)Math.Round(_rcInputBtn.Left + Sf(8)),
                    (int)Math.Round(_rcInputBtn.Top),
                    Math.Max((int)Math.Round(_rcInputBtn.Left + Sf(16)), (int)Math.Round(_rcInputBtn.Right - Sf(20))),
                    (int)Math.Round(_rcInputBtn.Bottom));
                NativeMethods.DrawGlassText(hTheme, memDc, _hfFooter, _cachedInputBtnLabel, Theme.TextPrimary,
                    labelRect, leftText);

                var chevRect = new NativeMethods.RECT(
                    (int)Math.Round(_rcInputBtn.Right - Sf(19)),
                    (int)Math.Round(_rcInputBtn.Top + Sf(1)),
                    (int)Math.Round(_rcInputBtn.Right - Sf(5)),
                    (int)Math.Round(_rcInputBtn.Bottom));
                NativeMethods.DrawGlassText(hTheme, memDc, _hfIconChevron, "\uE70D", Theme.TextSecondary,
                    chevRect, centerGlyph);
            }
            else
            {
                string inp = st.FormatInputName();
                string footerText;
                if (_ctrl.IsDiscovering && !connected) footerText = "Szukanie urządzeń audio...";
                else if (!connected) footerText = "Brak połączenia";
                else if (powerOn)
                {
                    footerText = (string.IsNullOrEmpty(inp) || inp == "UPnP Audio")
                        ? fullName
                        : (fullName + " • " + inp);
                }
                else footerText = fullName + " • Czuwanie";

                NativeMethods.DrawGlassText(hTheme, memDc, _hfFooter, footerText, Theme.TextSecondary,
                    new NativeMethods.RECT(S(38), footerY, w - S(46), h), leftText);
            }
            NativeMethods.DrawGlassText(hTheme, memDc, _hfIconGear, "\uE713", Theme.TextPrimary, ToRect(_rcGearBtn), centerGlyph);
        }

        private void DrawQuickTileBg(Graphics g, RectangleF tileRect, bool active, bool enabled, int id)
        {
            Color fill;
            Color border;
            if (!enabled)
            {
                fill = Color.FromArgb(Math.Max(10, Theme.ControlFill.A / 2), Theme.ControlFill);
                border = Color.FromArgb(Math.Max(10, Theme.ControlBorder.A / 2), Theme.ControlBorder);
            }
            else if (active)
            {
                fill = _pressedId == id ? Theme.AccentPressed : (_hoverId == id ? Theme.AccentHover : Theme.Accent);
                border = Color.Transparent;
            }
            else
            {
                fill = _pressedId == id ? Theme.ControlPressed : (_hoverId == id ? Theme.ControlHover : Theme.ControlFill);
                border = Theme.ControlBorder;
            }
            FillAndStrokeRounded(g, tileRect, Sf(6), fill, border, 1f);
        }

        private void DrawVolumeSlider(Graphics g, RectangleF hitRect, int value, int max, bool powerOn, bool muted)
        {
            float thumbD = Sf(20);
            float halfThumb = thumbD / 2f;
            float trackH = Sf(4);
            float trackX = hitRect.X + halfThumb;
            float trackW = Math.Max(1f, hitRect.Width - thumbD);
            float trackY = hitRect.Y + (hitRect.Height - trackH) / 2f;

            float ratio = max > 0 ? Math.Max(0f, Math.Min(1f, (float)value / max)) : 0f;
            float fillW = trackW * ratio;

            Color trackColor = powerOn ? Theme.SliderTrack : Color.FromArgb(36, Theme.SliderTrack);
            Color activeColor = (!powerOn || muted) ? Theme.SliderMutedFill : Theme.Accent;

            FillRounded(g, new RectangleF(trackX, trackY, trackW, trackH), trackH / 2f, trackColor);
            if (fillW > 0.5f)
            {
                FillRounded(g, new RectangleF(trackX, trackY, fillW, trackH), trackH / 2f, activeColor);
            }

            // 4x supersampled WinUI 3 circular slider thumb for silky-smooth edges at 96 DPI
            int boxSz = (int)Math.Ceiling(thumbD + Sf(4));
            int ss = 4;
            int hiSz = boxSz * ss;
            float thumbCenterX = trackX + fillW;
            float thumbCenterY = hitRect.Y + hitRect.Height / 2f;
            float innerD = Sf(_isSliderDragging ? 8f : (_hoverId == 4 ? 12.5f : 10f));

            using (var hiBmp = new Bitmap(hiSz, hiSz, PixelFormat.Format32bppPArgb))
            {
                using (var hg = Graphics.FromImage(hiBmp))
                {
                    hg.SmoothingMode = SmoothingMode.HighQuality;
                    hg.CompositingQuality = CompositingQuality.HighQuality;
                    hg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    hg.Clear(Color.Transparent);

                    float hc = hiSz / 2f;
                    float hThumbD = thumbD * ss;
                    float hInnerD = innerD * ss;

                    using (var shadow = new SolidBrush(Color.FromArgb(65, 0, 0, 0)))
                    {
                        hg.FillEllipse(shadow, hc - hThumbD / 2f, hc - hThumbD / 2f + Sf(1) * ss, hThumbD, hThumbD);
                    }
                    using (var outer = new SolidBrush(Theme.SliderThumbOuter))
                    using (var pen = new Pen(Theme.SliderThumbBorder, ss))
                    {
                        hg.FillEllipse(outer, hc - hThumbD / 2f, hc - hThumbD / 2f, hThumbD, hThumbD);
                        hg.DrawEllipse(pen, hc - hThumbD / 2f, hc - hThumbD / 2f, hThumbD, hThumbD);
                    }
                    using (var inner = new SolidBrush(activeColor))
                    {
                        hg.FillEllipse(inner, hc - hInnerD / 2f, hc - hInnerD / 2f, hInnerD, hInnerD);
                    }
                }

                GraphicsState gs = g.Save();
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    int dx = (int)Math.Round(thumbCenterX - boxSz / 2f);
                    int dy = (int)Math.Round(thumbCenterY - boxSz / 2f);
                    g.DrawImage(hiBmp, new Rectangle(dx, dy, boxSz, boxSz), 0, 0, hiSz, hiSz, GraphicsUnit.Pixel, ia);
                }
                g.Restore(gs);
            }
        }

        private int HitTest(Point pt)
        {
            if (_rcPowerTile.Contains(pt)) return 1;
            if (_rcMuteTile.Contains(pt)) return 2;
            if (_rcVolMuteBtn.Contains(pt)) return 3;
            if (_rcSliderHit.Contains(pt)) return 4;
            if (_rcGearBtn.Contains(pt)) return 5;
            if (!_rcInputBtn.IsEmpty && _rcInputBtn.Contains(pt)) return 6;
            return 0;
        }

        private int PointToVolume(int x)
        {
            float halfThumb = Sf(10);
            float usable = Math.Max(1f, _rcSliderHit.Width - Sf(20));
            float ratio = Math.Max(0f, Math.Min(1f, (x - (_rcSliderHit.X + halfThumb)) / usable));
            return (int)Math.Round(ratio * _ctrl.GetEffectiveMaxVolume());
        }

        private void OnCardMouseMove(object sender, MouseEventArgs e)
        {
            if (_isSliderDragging)
            {
                _ctrl.OnVolumeDragging(PointToVolume(e.X));
                return;
            }

            int next = HitTest(e.Location);
            if (next != _hoverId)
            {
                _hoverId = next;
                bool powerOn = _ctrl.CurrentState.Connected && _ctrl.CurrentState.IsPoweredOn;
                bool powerCanClick = _ctrl.CurrentState.Connected && _ctrl.CurrentState.SupportsPower;
                bool clickable = (next == 5) || (next == 6 && !_rcInputBtn.IsEmpty) || (next == 1 && powerCanClick) || (powerOn && next >= 2 && next <= 4);
                Cursor = clickable ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        private void OnCardMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int id = HitTest(e.Location);
            _pressedId = id;

            if (id == 4 && _ctrl.CurrentState.Connected && _ctrl.CurrentState.IsPoweredOn)
            {
                _isSliderDragging = true;
                Capture = true;
                _ctrl.OnVolumeDragging(PointToVolume(e.X));
            }
            Invalidate();
        }

        private async void OnCardMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;

            if (_isSliderDragging)
            {
                _isSliderDragging = false;
                Capture = false;
                _pressedId = 0;
                int finalVol = PointToVolume(e.X);
                _ctrl.OnVolumeCommitted(finalVol);
                Invalidate();
                return;
            }

            int hit = HitTest(e.Location);
            int wasPressed = _pressedId;
            _pressedId = 0;
            Invalidate();

            if (hit != wasPressed) return;

            if (hit == 1) { await _ctrl.TogglePowerAsync(); }
            else if (hit == 2 || hit == 3) { await _ctrl.ToggleMuteAsync(); }
            else if (hit == 5)
            {
                Point screenPt = PointToScreen(new Point((int)_rcGearBtn.Right, (int)_rcGearBtn.Top));
                _ctrl.OpenSettingsAt(screenPt);
            }
            else if (hit == 6 && !_rcInputBtn.IsEmpty)
            {
                _ctrl.OpenInputMenuAt(GetInputButtonAnchorScreen());
            }
        }

        protected override void Dispose(bool disposing)
        {
            DisposeFonts();
            base.Dispose(disposing);
        }
    }
}
