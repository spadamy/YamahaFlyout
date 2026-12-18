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
            if (Theme != null)
            {
                NativeMethods.ApplyWindows11FlyoutBackdrop(Handle, Theme.IsDark);
            }
        }

        public void UpdateDpiScale()
        {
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
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                            if (Theme != null)
                            {
                                OnRenderCard(g, w, h);
                            }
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

            if (m.Msg == NativeMethods.WM_DWMCOLORIZATIONCOLORCHANGED || m.Msg == NativeMethods.WM_SETTINGCHANGE)
            {
                OnSystemThemeChanged();
            }

            base.WndProc(ref m);
        }

        protected virtual void OnSystemThemeChanged() { }

        protected abstract void OnRenderCard(Graphics g, int w, int h);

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

        protected static void DrawCenteredGlyph(Graphics g, string glyph, Font font, Color color, RectangleF rect)
        {
            using (var brush = new SolidBrush(color))
            using (var sf = new StringFormat(StringFormatFlags.NoClip))
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(glyph, font, brush, rect, sf);
            }
        }

        protected override void Dispose(bool disposing)
        {
            ReleaseSurfaceBuffer();
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Ultra-lightweight dual-card Windows 11 Quick Settings + Media Flyout controller.
    /// Zero WPF, zero GPU/DirectX, zero background timers while closed.
    /// </summary>
    internal sealed class FlyoutController : IDisposable
    {
        private readonly YamahaClient _client;
        private readonly AppConfig _config;
        private readonly Action _requestDiscovery;
        private readonly Action<YamahaState> _onStateUpdated;
        private readonly Action<Point> _openSettingsMenu;

        private readonly ControlCardForm _controlCard;
        private readonly MediaCardForm _mediaCard;

        private WindowsTheme _theme;
        private YamahaState _state;
        private bool _isDiscovering;
        private bool _suppressDismissForMenu;
        private DateTime _lastDeactivatedUtc = DateTime.MinValue;

        private readonly Timer _openPollTimer;
        private readonly Timer _dismissCheckTimer;
        private readonly Timer _volumeThrottleTimer;
        private readonly Timer _slideAnimTimer;

        private DateTime _suppressVolumeSyncUntilUtc = DateTime.MinValue;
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
            YamahaClient client,
            AppConfig config,
            Action requestDiscovery,
            Action<YamahaState> onStateUpdated,
            Action<Point> openSettingsMenu)
        {
            _client = client;
            _config = config;
            _requestDiscovery = requestDiscovery;
            _onStateUpdated = onStateUpdated;
            _openSettingsMenu = openSettingsMenu;
            _state = new YamahaState();
            _theme = WindowsTheme.ReadCurrent();

            _openPollTimer = new Timer { Interval = 1300 };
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

        public void ApplyExternalState(YamahaState state)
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
            NativeMethods.TrimMemory();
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

        private async Task RefreshStateAsync()
        {
            if (_pollInFlight || _disposed) return;
            _pollInFlight = true;
            try
            {
                YamahaState next = await _client.FetchStateAsync(true);
                if (_disposed) return;

                // Preserve user slider position during active drag / short lock window
                if (DateTime.UtcNow < _suppressVolumeSyncUntilUtc || _controlCard.IsSliderDragging)
                {
                    next.Volume = _state.Volume;
                    next.IsMuted = _state.IsMuted;
                }

                _state = next;
                RedrawBoth();
                if (_onStateUpdated != null) _onStateUpdated(next);

                if (IsVisible)
                {
                    var artTask = UpdateAlbumArtIfNeededAsync(next);
                }
            }
            finally
            {
                _pollInFlight = false;
            }
        }

        private async Task UpdateAlbumArtIfNeededAsync(YamahaState st)
        {
            if (st == null || !st.Connected || !st.IsPoweredOn || string.IsNullOrEmpty(st.AlbumArtUrl))
            {
                if (_lastArtKey != "")
                {
                    DisposeAlbumArt();
                    RedrawBoth();
                }
                return;
            }

            string key = st.AlbumArtUrl + "|" + st.AlbumArtId.ToString(CultureInfo.InvariantCulture);
            if (string.Equals(_lastArtKey, key, StringComparison.Ordinal)) return;
            _lastArtKey = key;

            byte[] bytes = await _client.FetchAlbumArtAsync(st.AlbumArtUrl);
            if (_disposed || !IsVisible) return;

            DisposeAlbumArtOnlyBitmap();
            if (bytes != null && bytes.Length > 0)
            {
                try
                {
                    using (var ms = new MemoryStream(bytes))
                    using (var raw = Image.FromStream(ms))
                    {
                        int sz = (int)Math.Round(64 * _mediaCard.CurrentDpiScale);
                        var scaled = new Bitmap(sz, sz, PixelFormat.Format32bppPArgb);
                        using (Graphics g = Graphics.FromImage(scaled))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.SmoothingMode = SmoothingMode.AntiAlias;
                            g.DrawImage(raw, 0, 0, sz, sz);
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

        internal YamahaState CurrentState { get { return _state; } }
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

        internal async Task TogglePowerAsync()
        {
            if (!_state.Connected) return;
            bool target = !_state.IsPoweredOn;
            _state.IsPoweredOn = target;
            RedrawBoth();

            await _client.SetPowerAsync(target);
            await Task.Delay(320);
            await RefreshStateAsync();
        }

        internal async Task TogglePlayPauseAsync()
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            _state.PlaybackStatus = _state.IsPlaying ? "pause" : "play";
            RedrawBoth();

            await _client.SetPlaybackAsync("play_pause");
            await Task.Delay(280);
            await RefreshStateAsync();
        }

        internal async Task SendPlaybackCommandAsync(string cmd, bool refreshAfter)
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            await _client.SetPlaybackAsync(cmd);
            if (refreshAfter)
            {
                await Task.Delay(260);
                await RefreshStateAsync();
            }
        }

        internal async Task SeekToPositionAsync(int seconds)
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            _state.PlayTimeSec = seconds;
            RedrawBoth();
            await _client.SetPlayPositionAsync(seconds);
            await Task.Delay(200);
            await RefreshStateAsync();
        }

        internal async Task ToggleMuteAsync()
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            bool nextMute = !_state.IsMuted;
            _state.IsMuted = nextMute;
            RedrawBoth();

            await _client.SetMuteAsync(nextMute);
            await Task.Delay(180);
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
            int step = _state.IsDbVolume ? 2 : 1;
            await NudgeVolumeAsync(delta > 0 ? step : -step);
        }

        internal async void HandleSharedKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.Handled = true; HideFlyout(); return; }
            if (e.KeyCode == Keys.P) { e.Handled = true; await TogglePowerAsync(); return; }
            if (e.KeyCode == Keys.M) { e.Handled = true; await ToggleMuteAsync(); return; }
            if (e.KeyCode == Keys.Space) { e.Handled = true; await TogglePlayPauseAsync(); return; }
            if (e.KeyCode == Keys.Left) { e.Handled = true; await SendPlaybackCommandAsync("previous", true); return; }
            if (e.KeyCode == Keys.Right) { e.Handled = true; await SendPlaybackCommandAsync("next", true); return; }
            if (e.KeyCode == Keys.Up) { e.Handled = true; await NudgeVolumeAsync(_state.IsDbVolume ? 2 : 1); return; }
            if (e.KeyCode == Keys.Down) { e.Handled = true; await NudgeVolumeAsync(_state.IsDbVolume ? -2 : -1); return; }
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

        private Font _fontSource;
        private Font _fontTitle;
        private Font _fontArtist;
        private Font _fontTime;
        private Font _fontIconSkip;
        private Font _fontIconPlay;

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
            _fontSource = new Font(WindowsTheme.UiFontName, 9.5f, FontStyle.Regular, GraphicsUnit.Point);
            _fontTitle = new Font(WindowsTheme.UiFontName, 11.2f, FontStyle.Bold, GraphicsUnit.Point);
            _fontArtist = new Font(WindowsTheme.UiFontName, 9.4f, FontStyle.Regular, GraphicsUnit.Point);
            _fontTime = new Font(WindowsTheme.UiFontName, 8.0f, FontStyle.Regular, GraphicsUnit.Point);
            _fontIconSkip = new Font(WindowsTheme.IconFontName, 12.0f, FontStyle.Regular, GraphicsUnit.Point);
            _fontIconPlay = new Font(WindowsTheme.IconFontName, 13.5f, FontStyle.Regular, GraphicsUnit.Point);
        }

        private void DisposeFonts()
        {
            if (_fontSource != null) _fontSource.Dispose();
            if (_fontTitle != null) _fontTitle.Dispose();
            if (_fontArtist != null) _fontArtist.Dispose();
            if (_fontTime != null) _fontTime.Dispose();
            if (_fontIconSkip != null) _fontIconSkip.Dispose();
            if (_fontIconPlay != null) _fontIconPlay.Dispose();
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

        public bool UpdateLayoutGeometry(YamahaState st, bool isDiscovering, Bitmap art)
        {
            bool powerOn = st.Connected && st.IsPoweredOn;
            bool showSeek = powerOn && st.CanSeek && st.TotalTimeSec > 0;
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

            _rcRetry = (!st.Connected && !isDiscovering)
                ? new RectangleF(Sf(16), Sf(72), Sf(250), Sf(24))
                : RectangleF.Empty;

            return changed;
        }

        protected override void OnSystemThemeChanged()
        {
            _ctrl.RefreshSystemTheme();
        }

        protected override void OnRenderCard(Graphics g, int w, int h)
        {
            YamahaState st = _ctrl.CurrentState;
            bool connected = st.Connected;
            bool powerOn = connected && st.IsPoweredOn;
            bool isDiscovering = _ctrl.IsDiscovering;
            Bitmap art = _ctrl.CachedArt;

            string model = string.IsNullOrEmpty(st.ModelName) ? "Yamaha" : st.ModelName;
            string fullName = model.StartsWith("Yamaha", StringComparison.OrdinalIgnoreCase) ? model : ("Yamaha " + model);
            string inp = st.FormatInputName();

            // Row 1: Transparent-background front-facing speaker logo + source title
            YamahaLogo.DrawFrontSpeaker(g, Sf(24), Sf(23), Sf(17), Theme.TextPrimary);

            string sourceText = (!connected || !powerOn || string.IsNullOrEmpty(inp))
                ? fullName
                : (fullName + " • " + inp);

            using (var srcBrush = new SolidBrush(Theme.TextPrimary))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(sourceText, _fontSource, srcBrush, new RectangleF(Sf(40), Sf(14), w - Sf(56), Sf(20)), sf);
            }

            // Row 2: Title + Artist on left, 64x64 rounded album art on right
            string titleText;
            string subText;
            if (!connected)
            {
                titleText = isDiscovering ? "Szukanie w sieci..." : "Brak połączenia";
                subText = isDiscovering ? "Wykrywanie amplitunera Yamaha" : "Kliknij, aby wyszukać ponownie";
            }
            else if (!powerOn)
            {
                titleText = "Tryb czuwania";
                subText = "Włącz amplituner poniżej";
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

            float artSize = Sf(64);
            float artX = w - Sf(16) - artSize;
            float artY = Sf(46);
            float textMaxW = artX - Sf(16) - Sf(14);

            using (var titleBrush = new SolidBrush(Theme.TextPrimary))
            using (var subBrush = new SolidBrush((!connected && !isDiscovering) ? Theme.Accent : Theme.TextSecondary))
            using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(titleText, _fontTitle, titleBrush, new RectangleF(Sf(16), Sf(54), textMaxW, Sf(24)), sf);
                g.DrawString(subText, _fontArtist, subBrush, new RectangleF(Sf(16), Sf(79), textMaxW, Sf(20)), sf);
            }

            // 64x64 rounded album art box
            var artRect = new RectangleF(artX, artY, artSize, artSize);
            if (powerOn && art != null)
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

            // Optional seek bar
            if (!_rcSeekHit.IsEmpty)
            {
                int total = Math.Max(1, st.TotalTimeSec);
                int cur = _isSeekDragging ? _seekDragSec : Math.Max(0, Math.Min(total, st.PlayTimeSec));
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

                using (var tb = new SolidBrush(Theme.TextMuted))
                {
                    g.DrawString(FormatTime(cur), _fontTime, tb, barX, Sf(133));
                    using (var rsf = new StringFormat { Alignment = StringAlignment.Far })
                    {
                        g.DrawString(FormatTime(total), _fontTime, tb, new RectangleF(barX, Sf(133), barW, Sf(16)), rsf);
                    }
                }
            }

            // Row 3: Centered solid white Segoe Fluent Icons transport buttons
            DrawTransportButton(g, _rcPrev, "\uF8AC", _fontIconSkip, 1, powerOn);
            DrawTransportButton(g, _rcPlay, st.IsPlaying ? "\uF8AE" : "\uF5B0", _fontIconPlay, 2, powerOn);
            DrawTransportButton(g, _rcNext, "\uF8AD", _fontIconSkip, 3, powerOn);
        }

        private void DrawTransportButton(Graphics g, RectangleF rect, string glyph, Font font, int id, bool enabled)
        {
            if (enabled && (_pressedId == id || _hoverId == id))
            {
                FillRounded(g, rect, Sf(6), _pressedId == id ? Theme.SubtlePressed : Theme.SubtleHover);
            }
            Color fg = enabled ? Theme.TextPrimary : Theme.TextMuted;
            DrawCenteredGlyph(g, glyph, font, fg, rect);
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
            return (int)Math.Round(ratio * Math.Max(1, _ctrl.CurrentState.TotalTimeSec));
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
                bool active = next == 5 || (_ctrl.CurrentState.Connected && _ctrl.CurrentState.IsPoweredOn && next != 0);
                Cursor = active ? Cursors.Hand : Cursors.Default;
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
                _isSeekDragging = true;
                _seekDragSec = PointToSeekSeconds(e.X);
                Capture = true;
            }
            else if ((id == 1 || id == 3) && _ctrl.CurrentState.Connected && _ctrl.CurrentState.IsPoweredOn)
            {
                _holdDir = id == 1 ? "rev" : "ffw";
                _isFastSeeking = false;
                _holdTimer.Stop();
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
            _holdTimer.Stop();
            if (string.IsNullOrEmpty(_holdDir)) return;
            _isFastSeeking = true;
            string cmd = _holdDir == "rev" ? "fast_reverse_start" : "fast_forward_start";
            await _ctrl.SendPlaybackCommandAsync(cmd, false);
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

        private Font _fontCaption;
        private Font _fontVolume;
        private Font _fontFooter;
        private Font _fontIconTile;
        private Font _fontIconVol;
        private Font _fontIconGear;

        private RectangleF _rcPowerTile;
        private RectangleF _rcMuteTile;
        private RectangleF _rcVolMuteBtn;
        private RectangleF _rcSliderHit;
        private RectangleF _rcGearBtn;

        private int _hoverId; // 0=none, 1=power, 2=muteTile, 3=volMute, 4=slider, 5=gear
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
            _fontCaption = new Font(WindowsTheme.UiFontName, 9.0f, FontStyle.Regular, GraphicsUnit.Point);
            _fontVolume = new Font(WindowsTheme.UiFontName, 9.4f, FontStyle.Bold, GraphicsUnit.Point);
            _fontFooter = new Font(WindowsTheme.UiFontName, 9.0f, FontStyle.Regular, GraphicsUnit.Point);
            _fontIconTile = new Font(WindowsTheme.IconFontName, 13.5f, FontStyle.Regular, GraphicsUnit.Point);
            _fontIconVol = new Font(WindowsTheme.IconFontName, 12.0f, FontStyle.Regular, GraphicsUnit.Point);
            _fontIconGear = new Font(WindowsTheme.IconFontName, 10.5f, FontStyle.Regular, GraphicsUnit.Point);
        }

        private void DisposeFonts()
        {
            if (_fontCaption != null) _fontCaption.Dispose();
            if (_fontVolume != null) _fontVolume.Dispose();
            if (_fontFooter != null) _fontFooter.Dispose();
            if (_fontIconTile != null) _fontIconTile.Dispose();
            if (_fontIconVol != null) _fontIconVol.Dispose();
            if (_fontIconGear != null) _fontIconGear.Dispose();
        }

        public void ApplyTheme(WindowsTheme theme)
        {
            Theme = theme;
            ApplyBackdrop(theme);
        }

        public void UpdateLayoutGeometry(YamahaState st, AppConfig cfg, bool isDiscovering)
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
        }

        protected override void OnSystemThemeChanged()
        {
            _ctrl.RefreshSystemTheme();
        }

        protected override void OnRenderCard(Graphics g, int w, int h)
        {
            YamahaState st = _ctrl.CurrentState;
            bool connected = st.Connected;
            bool powerOn = connected && st.IsPoweredOn;
            bool muted = powerOn && st.IsMuted;
            int maxVol = _ctrl.GetEffectiveMaxVolume();
            int curVol = Math.Max(0, Math.Min(maxVol, st.Volume));

            // 1. Quick Settings Tiles (Power + Mute)
            DrawQuickTile(g, _rcPowerTile, "\uE7E8",
                !connected ? "Rozłączony" : (powerOn ? "Włączony" : "Czuwanie"),
                powerOn, connected, 1);

            DrawQuickTile(g, _rcMuteTile, muted ? "\uE74F" : "\uE767",
                muted ? "Wyciszony" : "Wycisz",
                muted, powerOn, 2);

            // Divider 1
            float div1Y = Sf(102);
            using (var pen = new Pen(Theme.Divider, 1f))
            {
                g.DrawLine(pen, 0, div1Y, w, div1Y);
            }

            // 2. Volume row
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

            if (powerOn && (_pressedId == 3 || _hoverId == 3))
            {
                FillRounded(g, _rcVolMuteBtn, Sf(6), _pressedId == 3 ? Theme.SubtlePressed : Theme.SubtleHover);
            }
            DrawCenteredGlyph(g, speakerGlyph, _fontIconVol, powerOn ? Theme.TextPrimary : Theme.TextMuted, _rcVolMuteBtn);

            // WinUI 3 Fluent Volume Slider
            DrawVolumeSlider(g, _rcSliderHit, curVol, maxVol, powerOn, muted);

            // Volume dB readout
            string volText;
            if (!powerOn) volText = "—";
            else if (muted) volText = "Wycisz.";
            else if (st.IsDbVolume) volText = ((curVol * 0.5) - 80.5).ToString("0.0", CultureInfo.InvariantCulture) + " dB";
            else volText = curVol.ToString(CultureInfo.InvariantCulture);

            using (var vb = new SolidBrush((!powerOn || muted) ? Theme.TextMuted : Theme.TextPrimary))
            using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(volText, _fontVolume, vb, new RectangleF(w - Sf(84), Sf(116), Sf(68), Sf(34)), sf);
            }

            // 3. Darker Windows 11 Footer Strip
            float footerY = Sf(170);
            using (var fb = new SolidBrush(Theme.FooterTint))
            {
                g.FillRectangle(fb, 0, footerY, w, h - footerY);
            }
            using (var pen = new Pen(Theme.Divider, 1f))
            {
                g.DrawLine(pen, 0, footerY, w, footerY);
            }

            // Footer speaker logo + status text
            YamahaLogo.DrawFrontSpeaker(g, Sf(24), footerY + (h - footerY) / 2f, Sf(15), Theme.TextSecondary);

            string model = string.IsNullOrEmpty(st.ModelName) ? "Yamaha" : st.ModelName;
            string fullName = model.StartsWith("Yamaha", StringComparison.OrdinalIgnoreCase) ? model : ("Yamaha " + model);
            string inp = st.FormatInputName();
            string footerText;
            if (_ctrl.IsDiscovering && !connected) footerText = "Szukanie amplitunera...";
            else if (!connected) footerText = "Brak połączenia";
            else if (powerOn) footerText = string.IsNullOrEmpty(inp) ? (fullName + " • Włączony") : (fullName + " • " + inp);
            else footerText = fullName + " • Czuwanie";

            using (var tb = new SolidBrush(Theme.TextSecondary))
            using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(footerText, _fontFooter, tb, new RectangleF(Sf(38), footerY, w - Sf(84), h - footerY), sf);
            }

            // Settings Gear button
            if (_pressedId == 5 || _hoverId == 5)
            {
                FillRounded(g, _rcGearBtn, Sf(6), _pressedId == 5 ? Theme.SubtlePressed : Theme.SubtleHover);
            }
            DrawCenteredGlyph(g, "\uE713", _fontIconGear, Theme.TextPrimary, _rcGearBtn);
        }

        private void DrawQuickTile(Graphics g, RectangleF tileRect, string glyph, string caption, bool active, bool enabled, int id)
        {
            Color fill;
            Color border;
            Color iconFg;

            if (!enabled)
            {
                fill = Color.FromArgb(Math.Max(10, Theme.ControlFill.A / 2), Theme.ControlFill);
                border = Color.FromArgb(Math.Max(10, Theme.ControlBorder.A / 2), Theme.ControlBorder);
                iconFg = Theme.TextMuted;
            }
            else if (active)
            {
                fill = _pressedId == id ? Theme.AccentPressed : (_hoverId == id ? Theme.AccentHover : Theme.Accent);
                border = Color.Transparent;
                iconFg = Theme.TextOnAccent;
            }
            else
            {
                fill = _pressedId == id ? Theme.ControlPressed : (_hoverId == id ? Theme.ControlHover : Theme.ControlFill);
                border = Theme.ControlBorder;
                iconFg = Theme.TextPrimary;
            }

            FillAndStrokeRounded(g, tileRect, Sf(6), fill, border, 1f);
            DrawCenteredGlyph(g, glyph, _fontIconTile, iconFg, tileRect);

            var capRect = new RectangleF(tileRect.X, tileRect.Bottom + Sf(5), tileRect.Width, Sf(20));
            using (var cb = new SolidBrush(enabled ? Theme.TextPrimary : Theme.TextMuted))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(caption, _fontCaption, cb, capRect, sf);
            }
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

            // WinUI 3 thumb ring + dynamic inner dot
            float thumbX = trackX + fillW - halfThumb;
            float thumbY = hitRect.Y + (hitRect.Height - thumbD) / 2f;

            using (var shadow = new SolidBrush(Color.FromArgb(65, 0, 0, 0)))
            {
                g.FillEllipse(shadow, thumbX, thumbY + Sf(1), thumbD, thumbD);
            }
            using (var outer = new SolidBrush(Theme.SliderThumbOuter))
            using (var pen = new Pen(Theme.SliderThumbBorder, 1f))
            {
                g.FillEllipse(outer, thumbX, thumbY, thumbD, thumbD);
                g.DrawEllipse(pen, thumbX, thumbY, thumbD, thumbD);
            }

            float innerD = Sf(_isSliderDragging ? 8f : (_hoverId == 4 ? 12.5f : 10f));
            float innerX = thumbX + (thumbD - innerD) / 2f;
            float innerY = thumbY + (thumbD - innerD) / 2f;
            using (var inner = new SolidBrush(activeColor))
            {
                g.FillEllipse(inner, innerX, innerY, innerD, innerD);
            }
        }

        private int HitTest(Point pt)
        {
            if (_rcPowerTile.Contains(pt)) return 1;
            if (_rcMuteTile.Contains(pt)) return 2;
            if (_rcVolMuteBtn.Contains(pt)) return 3;
            if (_rcSliderHit.Contains(pt)) return 4;
            if (_rcGearBtn.Contains(pt)) return 5;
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
                bool clickable = (next == 5) || (next == 1 && _ctrl.CurrentState.Connected) || (powerOn && next != 0);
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
        }

        protected override void Dispose(bool disposing)
        {
            DisposeFonts();
            base.Dispose(disposing);
        }
    }
}
