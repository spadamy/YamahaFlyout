using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace YamahaFlyout
{
    /// <summary>
    /// Native Windows 11 Quick-Settings-style dual-card acrylic flyout for Yamaha receivers:
    /// - Top floating Acrylic card: Windows 11 SMTC Media card (Yamaha source, track/artist, 64x64 album art, solid white Prev/Play-Pause/Next, optional seek bar)
    /// - Bottom floating Acrylic card: Windows 11 Quick Settings card (Power & Mute accent tiles, Fluent volume slider, dark footer strip with Settings gear)
    /// Strictly limited to Power, Play/Pause, Previous/Next/Seek, and Volume/Mute.
    /// </summary>
    internal sealed class FlyoutWindow : Window
    {
        private const double CardWidth = 360.0;
        private const double ScreenMargin = 12.0;
        private const double InterCardGap = 12.0;

        private readonly YamahaClient _client;
        private readonly AppConfig _config;
        private readonly Action _requestDiscovery;
        private readonly Action<YamahaState> _onStateUpdated;
        private readonly Action<System.Drawing.Point> _openSettingsMenu;

        private readonly MediaCardWindow _mediaCard;

        private WindowsTheme _theme;
        private YamahaState _state;

        private HwndSource _hwndSource;
        private DateTime _lastDeactivatedUtc = DateTime.MinValue;
        private bool _isClosingApp;
        private bool _suppressDismissForMenu;

        // Animation root (Bottom Quick Settings card)
        private Border _rootSurface;
        private TranslateTransform _slideTransform;

        // Bottom card: Quick Settings Tiles
        private FluentQuickTile _tilePower;
        private FluentQuickTile _tileMute;

        // Bottom card: Volume row
        private Border _volDivider;
        private FluentGlyphButton _btnMute;
        private FluentSliderControl _volumeSlider;
        private TextBlock _lblVolumeValue;

        // Bottom card: Footer strip (status + Gear button like Windows 11 Quick Settings)
        private Border _footerDivider;
        private Border _footerArea;
        private Border _footerLogoHost;
        private TextBlock _lblFooterStatus;
        private FluentGlyphButton _btnSettings;

        // Polling, album art cache & smooth drag throttling
        private readonly DispatcherTimer _openPollTimer;
        private readonly DispatcherTimer _dismissCheckTimer;
        private DateTime _suppressVolumeSyncUntilUtc = DateTime.MinValue;
        private DateTime _lastVolumeSendUtc = DateTime.MinValue;
        private int _pendingVolumeToSend = -1;
        private readonly DispatcherTimer _volumeThrottleTimer;
        private bool _pollInFlight;
        private bool _isDiscovering;

        private string _lastArtKey = "";
        private BitmapImage _cachedArt;

        public IntPtr Hwnd
        {
            get { return _hwndSource != null ? _hwndSource.Handle : IntPtr.Zero; }
        }

        public FlyoutWindow(
            YamahaClient client,
            AppConfig config,
            Action requestDiscovery,
            Action<YamahaState> onStateUpdated,
            Action<System.Drawing.Point> openSettingsMenu)
        {
            _client = client;
            _config = config;
            _requestDiscovery = requestDiscovery;
            _onStateUpdated = onStateUpdated;
            _openSettingsMenu = openSettingsMenu;
            _state = new YamahaState();
            _theme = WindowsTheme.ReadCurrent();

            Title = "Yamaha Flyout";
            Width = CardWidth;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            AllowsTransparency = false;
            Background = Brushes.Transparent;
            FontFamily = WindowsTheme.UiFont;
            UseLayoutRounding = true;

            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            _mediaCard = new MediaCardWindow(this);

            BuildUi();
            ApplyTheme(_theme);

            _openPollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1100) };
            _openPollTimer.Tick += async (s, e) => await RefreshStateAsync();

            _volumeThrottleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
            _volumeThrottleTimer.Tick += async (s, e) => await FlushPendingVolumeAsync();

            _dismissCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            _dismissCheckTimer.Tick += (s, e) =>
            {
                _dismissCheckTimer.Stop();
                CheckAndDismissIfNeitherActive();
            };

            Deactivated += (s, e) => ScheduleDismissCheck();
            PreviewKeyDown += OnSharedKeyDown;
            PreviewMouseWheel += OnSharedMouseWheel;
            Closing += (s, e) =>
            {
                if (!_isClosingApp)
                {
                    e.Cancel = true;
                    HideFlyout();
                }
            };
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

        public void PrepareShutdown()
        {
            _isClosingApp = true;
            _openPollTimer.Stop();
            _volumeThrottleTimer.Stop();
            _dismissCheckTimer.Stop();
            _mediaCard.PrepareShutdown();
            _mediaCard.Close();
        }

        public void SetDiscovering(bool discovering)
        {
            _isDiscovering = discovering;
            Dispatcher.BeginInvoke(new Action(UpdateUiFromState));
        }

        public void ApplyExternalState(YamahaState state)
        {
            if (state == null) return;
            _state = state;
            Dispatcher.BeginInvoke(new Action(UpdateUiFromState));
        }

        public void RefreshSystemTheme()
        {
            _theme = WindowsTheme.ReadCurrent();
            ApplyTheme(_theme);
            if (_hwndSource != null)
            {
                NativeMethods.ApplyWindows11FlyoutBackdrop(_hwndSource.Handle, _theme.IsDark);
            }
            _mediaCard.ApplyTheme(_theme);
            UpdateUiFromState();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwndSource = PresentationSource.FromVisual(this) as HwndSource;
            if (_hwndSource != null)
            {
                _hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
                _hwndSource.AddHook(WndProc);
                NativeMethods.HideFromAltTab(_hwndSource.Handle);
                NativeMethods.ApplyWindows11FlyoutBackdrop(_hwndSource.Handle, _theme.IsDark);
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_NCCALCSIZE && wParam != IntPtr.Zero)
            {
                handled = true;
                return IntPtr.Zero;
            }
            if (msg == NativeMethods.WM_DWMCOLORIZATIONCOLORCHANGED || msg == NativeMethods.WM_SETTINGCHANGE)
            {
                Dispatcher.BeginInvoke(new Action(RefreshSystemTheme));
            }
            return IntPtr.Zero;
        }

        private void BuildUi()
        {
            _slideTransform = new TranslateTransform(0, 0);

            _rootSurface = new Border
            {
                RenderTransform = _slideTransform,
                SnapsToDevicePixels = true
            };

            var mainStack = new StackPanel { Orientation = Orientation.Vertical };

            // 1. QUICK SETTINGS TILES ROW (Windows 11 accent tiles with captions below)
            var tilesGrid = new Grid
            {
                Margin = new Thickness(16, 16, 16, 14)
            };
            tilesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tilesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            tilesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _tilePower = new FluentQuickTile("\uE7E8", "Zasilanie");
            _tilePower.ToolTip = "Włącz / Przełącz w czuwanie (P)";
            _tilePower.Click += async (s, e) => await TogglePowerAsync();
            Grid.SetColumn(_tilePower, 0);

            _tileMute = new FluentQuickTile("\uE767", "Dźwięk");
            _tileMute.ToolTip = "Wycisz / Odcisz dźwięk (M)";
            _tileMute.Click += async (s, e) => await ToggleMuteAsync();
            Grid.SetColumn(_tileMute, 2);

            tilesGrid.Children.Add(_tilePower);
            tilesGrid.Children.Add(_tileMute);
            mainStack.Children.Add(tilesGrid);

            // 2. VOLUME SLIDER ROW (exact Windows 11 Quick Settings bottom slider)
            _volDivider = new Border { Height = 1 };
            mainStack.Children.Add(_volDivider);

            var volGrid = new Grid
            {
                Margin = new Thickness(12, 13, 16, 13)
            };
            volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _btnMute = new FluentGlyphButton("\uE994", 36, 34, 16, 6, false);
            _btnMute.ToolTip = "Wycisz / Odcisz (M)";
            _btnMute.Click += async (s, e) => await ToggleMuteAsync();
            Grid.SetColumn(_btnMute, 0);

            _volumeSlider = new FluentSliderControl(false)
            {
                Height = 32,
                Margin = new Thickness(6, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Minimum = 0,
                Maximum = 161,
                Value = 60
            };
            _volumeSlider.ValueDragging += OnVolumeSliderDragging;
            _volumeSlider.ValueCommitted += OnVolumeSliderCommitted;
            Grid.SetColumn(_volumeSlider, 1);

            _lblVolumeValue = new TextBlock
            {
                Text = "—",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                MinWidth = 54,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_lblVolumeValue, 2);

            volGrid.Children.Add(_btnMute);
            volGrid.Children.Add(_volumeSlider);
            volGrid.Children.Add(_lblVolumeValue);
            mainStack.Children.Add(volGrid);

            // 3. SIGNATURE WINDOWS 11 DARK FOOTER BAR (Model status + Settings gear)
            _footerDivider = new Border { Height = 1 };
            mainStack.Children.Add(_footerDivider);

            _footerArea = new Border
            {
                Padding = new Thickness(16, 6, 8, 6)
            };

            var footerGrid = new Grid();
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _footerLogoHost = new Border
            {
                Width = 16,
                Height = 16,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_footerLogoHost, 0);

            _lblFooterStatus = new TextBlock
            {
                Text = "Yamaha",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(_lblFooterStatus, 1);

            _btnSettings = new FluentGlyphButton("\uE713", 34, 30, 14, 6, false);
            _btnSettings.ToolTip = "Opcje i sieć";
            _btnSettings.Click += OnSettingsButtonClick;
            Grid.SetColumn(_btnSettings, 2);

            footerGrid.Children.Add(_footerLogoHost);
            footerGrid.Children.Add(_lblFooterStatus);
            footerGrid.Children.Add(_btnSettings);
            _footerArea.Child = footerGrid;
            mainStack.Children.Add(_footerArea);

            _rootSurface.Child = mainStack;
            Content = _rootSurface;
        }

        private void ApplyTheme(WindowsTheme theme)
        {
            _rootSurface.Background = theme.WindowTintBrush;

            _tilePower.ApplyTheme(theme);
            _tileMute.ApplyTheme(theme);

            _volDivider.Background = theme.DividerBrush;
            _btnMute.ApplyTheme(theme);
            _volumeSlider.ApplyTheme(theme);
            _lblVolumeValue.Foreground = theme.TextPrimaryBrush;

            _footerDivider.Background = theme.DividerBrush;
            _footerArea.Background = theme.FooterTintBrush;
            _footerLogoHost.Child = YamahaLogo.CreateWpfGlyph(15, theme.TextSecondaryBrush);
            _lblFooterStatus.Foreground = theme.TextSecondaryBrush;
            _btnSettings.ApplyTheme(theme);
        }

        public void ShowFlyout()
        {
            _theme = WindowsTheme.ReadCurrent();
            ApplyTheme(_theme);
            _mediaCard.ApplyTheme(_theme);

            _rootSurface.Opacity = 0;
            _mediaCard.PrepareSlideFadeIn();

            Show();
            _mediaCard.Show();
            UpdateLayout();
            _mediaCard.UpdateLayout();
            PositionBothCards();

            if (_hwndSource != null)
            {
                NativeMethods.ApplyWindows11FlyoutBackdrop(_hwndSource.Handle, _theme.IsDark);
                NativeMethods.SetForegroundWindow(_hwndSource.Handle);
            }
            _mediaCard.ApplyBackdrop(_theme.IsDark);
            Activate();
            Focus();

            // Synchronized Windows 11 slide-up + fade-in animation on content root (NEVER Window.Opacity, which breaks DWM Acrylic)
            AnimateSlideIn(_slideTransform, _rootSurface);
            _mediaCard.AnimateSlideIn();

            _openPollTimer.Start();
            var ignored = RefreshStateAsync();
        }

        public void HideFlyout()
        {
            _openPollTimer.Stop();
            _dismissCheckTimer.Stop();
            _mediaCard.StopHoldTimers();
            _lastDeactivatedUtc = DateTime.UtcNow;
            if (_mediaCard.IsVisible) _mediaCard.Hide();
            if (IsVisible) Hide();
        }

        internal static void AnimateSlideIn(TranslateTransform transform, UIElement contentRoot)
        {
            transform.Y = 16;
            var slideAnim = new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var fadeAnim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            transform.BeginAnimation(TranslateTransform.YProperty, slideAnim);
            contentRoot.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
        }

        internal void PositionBothCards()
        {
            System.Drawing.Rectangle workArea = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            double scaleX = 1.0;
            double scaleY = 1.0;

            PresentationSource source = PresentationSource.FromVisual(this);
            if (source != null && source.CompositionTarget != null)
            {
                scaleX = source.CompositionTarget.TransformFromDevice.M11;
                scaleY = source.CompositionTarget.TransformFromDevice.M22;
            }

            double workRightDip = workArea.Right * scaleX;
            double workBottomDip = workArea.Bottom * scaleY;
            double workLeftDip = workArea.Left * scaleX;
            double workTopDip = workArea.Top * scaleY;

            double bottomW = ActualWidth > 0 ? ActualWidth : CardWidth;
            double bottomH = ActualHeight > 0 ? ActualHeight : 210;

            double left = workRightDip - bottomW - ScreenMargin;
            double bottomTop = workBottomDip - bottomH - ScreenMargin;

            if (left < workLeftDip + ScreenMargin) left = workLeftDip + ScreenMargin;
            if (bottomTop < workTopDip + ScreenMargin) bottomTop = workTopDip + ScreenMargin;

            Left = left;
            Top = bottomTop;

            double mediaH = _mediaCard.ActualHeight > 0 ? _mediaCard.ActualHeight : 184;
            double mediaTop = bottomTop - mediaH - InterCardGap;
            if (mediaTop < workTopDip + ScreenMargin) mediaTop = workTopDip + ScreenMargin;

            _mediaCard.Left = left;
            _mediaCard.Top = mediaTop;
        }

        internal void ScheduleDismissCheck()
        {
            if (_suppressDismissForMenu) return;
            _dismissCheckTimer.Stop();
            _dismissCheckTimer.Start();
        }

        private void CheckAndDismissIfNeitherActive()
        {
            if (_suppressDismissForMenu) return;
            if (!IsVisible && !_mediaCard.IsVisible) return;

            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero && (fg == Hwnd || fg == _mediaCard.Hwnd))
            {
                return;
            }

            if (IsActive || _mediaCard.IsActive) return;

            HideFlyout();
        }

        private void OnSettingsButtonClick(object sender, RoutedEventArgs e)
        {
            if (_openSettingsMenu == null) return;
            Point pt = _btnSettings.PointToScreen(new Point(_btnSettings.ActualWidth, 0));
            _openSettingsMenu(new System.Drawing.Point((int)pt.X, (int)pt.Y));
        }

        private async Task RefreshStateAsync()
        {
            if (_pollInFlight) return;
            _pollInFlight = true;
            try
            {
                YamahaState next = await _client.FetchStateAsync(true);
                _state = next;
                UpdateUiFromState();
                if (_onStateUpdated != null) _onStateUpdated(next);
                var artTask = UpdateAlbumArtIfNeededAsync(next);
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
                    _lastArtKey = "";
                    _cachedArt = null;
                    _mediaCard.SetAlbumArt(null);
                }
                return;
            }

            string key = st.AlbumArtUrl + "|" + st.AlbumArtId.ToString(CultureInfo.InvariantCulture);
            if (string.Equals(_lastArtKey, key, StringComparison.Ordinal)) return;

            _lastArtKey = key;
            byte[] bytes = await _client.FetchAlbumArtAsync(st.AlbumArtUrl);
            if (bytes == null || bytes.Length == 0)
            {
                _cachedArt = null;
                _mediaCard.SetAlbumArt(null);
                return;
            }

            try
            {
                var bmp = new BitmapImage();
                using (var ms = new MemoryStream(bytes))
                {
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 128;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                }
                _cachedArt = bmp;
                _mediaCard.SetAlbumArt(bmp);
            }
            catch
            {
                _cachedArt = null;
                _mediaCard.SetAlbumArt(null);
            }
        }

        private void UpdateUiFromState()
        {
            bool connected = _state.Connected;
            bool powerOn = connected && _state.IsPoweredOn;

            string model = string.IsNullOrEmpty(_state.ModelName) ? "Yamaha" : _state.ModelName;
            string fullName = model.StartsWith("Yamaha", StringComparison.OrdinalIgnoreCase)
                ? model
                : "Yamaha " + model;

            // Update bottom card tiles
            _tilePower.IsEnabled = connected;
            _tilePower.IsAccentActive = powerOn;
            _tilePower.Caption = !connected ? "Rozłączony" : (powerOn ? "Włączony" : "Czuwanie");

            _tileMute.IsEnabled = powerOn;
            _tileMute.IsAccentActive = powerOn && _state.IsMuted;
            _tileMute.Glyph = (powerOn && _state.IsMuted) ? "\uE74F" : "\uE767";
            _tileMute.Caption = (powerOn && _state.IsMuted) ? "Wyciszony" : "Wycisz";

            // Footer status
            if (_isDiscovering && !connected)
            {
                _lblFooterStatus.Text = "Szukanie amplitunera w sieci...";
            }
            else if (!connected)
            {
                _lblFooterStatus.Text = "Brak połączenia";
            }
            else if (powerOn)
            {
                string inp = _state.FormatInputName();
                _lblFooterStatus.Text = string.IsNullOrEmpty(inp) ? (fullName + " • Włączony") : (fullName + " • " + inp);
            }
            else
            {
                _lblFooterStatus.Text = fullName + " • Czuwanie";
            }

            // Volume section
            int sliderMax = _state.MaxVolume > 0 ? _state.MaxVolume : 161;
            if (_config.SafeMaxVolume > 0 && _config.SafeMaxVolume < sliderMax)
            {
                sliderMax = _config.SafeMaxVolume;
            }

            _btnMute.IsEnabled = powerOn;
            _volumeSlider.IsEnabled = powerOn;
            _volumeSlider.IsMutedAppearance = !powerOn || _state.IsMuted;

            if (DateTime.UtcNow >= _suppressVolumeSyncUntilUtc && !_volumeSlider.IsDragging)
            {
                _volumeSlider.Maximum = sliderMax;
                int clamped = Math.Max(0, Math.Min(sliderMax, _state.Volume));
                _volumeSlider.Value = clamped;
                UpdateVolumeReadout(clamped, sliderMax, _state.IsMuted, powerOn);
            }

            // Update top floating Media card
            bool heightChanged = _mediaCard.UpdateFromState(_state, fullName, _isDiscovering, _cachedArt);
            if (heightChanged && IsVisible)
            {
                _mediaCard.UpdateLayout();
                PositionBothCards();
            }
        }

        private void UpdateVolumeReadout(int rawVolume, int maxVolume, bool muted, bool powerOn)
        {
            if (!powerOn)
            {
                _btnMute.Glyph = "\uE992";
                _lblVolumeValue.Text = "—";
                _lblVolumeValue.Foreground = _theme.TextMutedBrush;
                return;
            }

            _lblVolumeValue.Foreground = muted ? _theme.TextMutedBrush : _theme.TextPrimaryBrush;

            if (muted)
            {
                _btnMute.Glyph = "\uE74F";
                _lblVolumeValue.Text = "Wycisz.";
                return;
            }

            double pct = maxVolume > 0 ? (double)rawVolume / maxVolume : 0;
            if (rawVolume <= 0) _btnMute.Glyph = "\uE992";
            else if (pct < 0.34) _btnMute.Glyph = "\uE993";
            else if (pct < 0.67) _btnMute.Glyph = "\uE994";
            else _btnMute.Glyph = "\uE995";

            if (_state.IsDbVolume)
            {
                double db = (rawVolume * 0.5) - 80.5;
                _lblVolumeValue.Text = db.ToString("0.0", CultureInfo.InvariantCulture) + " dB";
            }
            else
            {
                _lblVolumeValue.Text = rawVolume.ToString(CultureInfo.InvariantCulture);
            }
        }

        internal void TriggerRediscover()
        {
            if (_requestDiscovery != null) _requestDiscovery();
        }

        internal async Task TogglePowerAsync()
        {
            if (!_state.Connected) return;
            bool target = !_state.IsPoweredOn;
            _state.IsPoweredOn = target;
            UpdateUiFromState();

            await _client.SetPowerAsync(target);
            await Task.Delay(350);
            await RefreshStateAsync();
        }

        internal async Task TogglePlayPauseAsync()
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            bool wasPlaying = _state.IsPlaying;
            _state.PlaybackStatus = wasPlaying ? "pause" : "play";
            UpdateUiFromState();

            await _client.SetPlaybackAsync("play_pause");
            await Task.Delay(300);
            await RefreshStateAsync();
        }

        internal async Task SendPlaybackCommandAsync(string cmd, bool refreshAfter)
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            await _client.SetPlaybackAsync(cmd);
            if (refreshAfter)
            {
                await Task.Delay(280);
                await RefreshStateAsync();
            }
        }

        internal async Task SeekToPositionAsync(int seconds)
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            await _client.SetPlayPositionAsync(seconds);
            await Task.Delay(200);
            await RefreshStateAsync();
        }

        internal async Task ToggleMuteAsync()
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            bool nextMute = !_state.IsMuted;
            _state.IsMuted = nextMute;
            UpdateUiFromState();

            await _client.SetMuteAsync(nextMute);
            await Task.Delay(180);
            await RefreshStateAsync();
        }

        private void OnVolumeSliderDragging(double val)
        {
            int vol = (int)Math.Round(val);
            _suppressVolumeSyncUntilUtc = DateTime.UtcNow.AddMilliseconds(700);
            _state.Volume = vol;
            if (_state.IsMuted && vol > 0)
            {
                _state.IsMuted = false;
                _volumeSlider.IsMutedAppearance = false;
            }
            UpdateVolumeReadout(vol, (int)_volumeSlider.Maximum, _state.IsMuted, _state.IsPoweredOn);

            _pendingVolumeToSend = vol;
            if ((DateTime.UtcNow - _lastVolumeSendUtc).TotalMilliseconds >= 70)
            {
                var ignored = FlushPendingVolumeAsync();
            }
            else if (!_volumeThrottleTimer.IsEnabled)
            {
                _volumeThrottleTimer.Start();
            }
        }

        private async void OnVolumeSliderCommitted(double val)
        {
            _volumeThrottleTimer.Stop();
            int vol = (int)Math.Round(val);
            _pendingVolumeToSend = -1;
            _suppressVolumeSyncUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
            _lastVolumeSendUtc = DateTime.UtcNow;

            _state.Volume = vol;
            UpdateVolumeReadout(vol, (int)_volumeSlider.Maximum, _state.IsMuted, _state.IsPoweredOn);

            await _client.SetVolumeAsync(vol);
            if (_state.IsMuted)
            {
                _state.IsMuted = false;
                await _client.SetMuteAsync(false);
            }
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

        private async Task NudgeVolumeAsync(int deltaSteps)
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            int max = (int)_volumeSlider.Maximum;
            int next = Math.Max(0, Math.Min(max, _state.Volume + deltaSteps));
            _suppressVolumeSyncUntilUtc = DateTime.UtcNow.AddMilliseconds(600);
            _state.Volume = next;
            _volumeSlider.Value = next;
            if (_state.IsMuted)
            {
                _state.IsMuted = false;
                _volumeSlider.IsMutedAppearance = false;
                await _client.SetMuteAsync(false);
            }
            UpdateVolumeReadout(next, max, false, true);
            await _client.SetVolumeAsync(next);
            if (_onStateUpdated != null) _onStateUpdated(_state);
        }

        internal async void OnSharedMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            int step = _state.IsDbVolume ? 2 : 1;
            int delta = e.Delta > 0 ? step : -step;
            e.Handled = true;
            await NudgeVolumeAsync(delta);
        }

        internal async void OnSharedKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                HideFlyout();
                return;
            }
            if (e.Key == Key.P)
            {
                e.Handled = true;
                await TogglePowerAsync();
                return;
            }
            if (e.Key == Key.M)
            {
                e.Handled = true;
                await ToggleMuteAsync();
                return;
            }
            if (e.Key == Key.Space)
            {
                e.Handled = true;
                await TogglePlayPauseAsync();
                return;
            }
            if (e.Key == Key.Left)
            {
                e.Handled = true;
                await SendPlaybackCommandAsync("previous", true);
                return;
            }
            if (e.Key == Key.Right)
            {
                e.Handled = true;
                await SendPlaybackCommandAsync("next", true);
                return;
            }
            if (e.Key == Key.Up)
            {
                e.Handled = true;
                await NudgeVolumeAsync(_state.IsDbVolume ? 2 : 1);
                return;
            }
            if (e.Key == Key.Down)
            {
                e.Handled = true;
                await NudgeVolumeAsync(_state.IsDbVolume ? -2 : -1);
                return;
            }
        }
    }

    /// <summary>
    /// Top floating Windows 11 SMTC-style Acrylic media card, positioned 12px above the Quick Settings card.
    /// </summary>
    internal sealed class MediaCardWindow : Window
    {
        private readonly FlyoutWindow _owner;
        private HwndSource _hwndSource;
        private bool _isClosingApp;
        private WindowsTheme _theme;

        private Border _rootSurface;
        private TranslateTransform _slideTransform;

        private Border _sourceLogoHost;
        private TextBlock _lblSourceName;
        private TextBlock _lblTrackTitle;
        private TextBlock _lblArtist;
        private TextBlock _lblRetryLink;

        private Border _artFrame;
        private System.Windows.Controls.Image _artImage;
        private Border _artPlaceholder;

        private Grid _seekPanel;
        private FluentSliderControl _seekSlider;
        private TextBlock _lblElapsed;
        private TextBlock _lblTotal;

        private FluentGlyphButton _btnPrev;
        private FluentGlyphButton _btnPlayPause;
        private FluentGlyphButton _btnNext;

        private readonly DispatcherTimer _holdTimer;
        private string _holdDirection;
        private bool _isFastSeeking;

        public IntPtr Hwnd
        {
            get { return _hwndSource != null ? _hwndSource.Handle : IntPtr.Zero; }
        }

        public MediaCardWindow(FlyoutWindow owner)
        {
            _owner = owner;
            _theme = WindowsTheme.ReadCurrent();

            Title = "Yamaha Media";
            Width = 360;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            AllowsTransparency = false;
            Background = Brushes.Transparent;
            FontFamily = WindowsTheme.UiFont;
            UseLayoutRounding = true;

            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            BuildUi();
            ApplyTheme(_theme);

            _holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _holdTimer.Tick += async (s, e) => await OnHoldTickAsync();

            Deactivated += (s, e) => _owner.ScheduleDismissCheck();
            PreviewKeyDown += (s, e) => _owner.OnSharedKeyDown(s, e);
            PreviewMouseWheel += (s, e) => _owner.OnSharedMouseWheel(s, e);
            Closing += (s, e) =>
            {
                if (!_isClosingApp)
                {
                    e.Cancel = true;
                    Hide();
                }
            };
        }

        public void PrepareShutdown()
        {
            _isClosingApp = true;
            _holdTimer.Stop();
        }

        public void StopHoldTimers()
        {
            _holdTimer.Stop();
            _holdDirection = null;
            _isFastSeeking = false;
        }

        public void PrepareSlideFadeIn()
        {
            _rootSurface.Opacity = 0;
        }

        public void AnimateSlideIn()
        {
            FlyoutWindow.AnimateSlideIn(_slideTransform, _rootSurface);
        }

        public void ApplyBackdrop(bool isDark)
        {
            if (_hwndSource != null)
            {
                NativeMethods.ApplyWindows11FlyoutBackdrop(_hwndSource.Handle, isDark);
            }
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwndSource = PresentationSource.FromVisual(this) as HwndSource;
            if (_hwndSource != null)
            {
                _hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
                _hwndSource.AddHook(WndProc);
                NativeMethods.HideFromAltTab(_hwndSource.Handle);
                NativeMethods.ApplyWindows11FlyoutBackdrop(_hwndSource.Handle, _theme.IsDark);
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_NCCALCSIZE && wParam != IntPtr.Zero)
            {
                handled = true;
                return IntPtr.Zero;
            }
            return IntPtr.Zero;
        }

        private void BuildUi()
        {
            _slideTransform = new TranslateTransform(0, 0);
            _rootSurface = new Border
            {
                RenderTransform = _slideTransform,
                Padding = new Thickness(16, 14, 16, 14),
                SnapsToDevicePixels = true
            };

            var stack = new StackPanel { Orientation = Orientation.Vertical };

            // Row 1: App/Source icon + Source title (just like Spotify header in Windows 11 SMTC)
            var topRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _sourceLogoHost = new Border
            {
                Width = 18,
                Height = 18,
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            _lblSourceName = new TextBlock
            {
                Text = "Yamaha",
                FontSize = 12.5,
                FontWeight = FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            topRow.Children.Add(_sourceLogoHost);
            topRow.Children.Add(_lblSourceName);
            stack.Children.Add(topRow);

            // Row 2: Track title & Artist on left, 64x64 rounded album art on right
            var midGrid = new Grid
            {
                Margin = new Thickness(0, 12, 0, 0)
            };
            midGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            midGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var textStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };

            _lblTrackTitle = new TextBlock
            {
                Text = "Odtwarzanie",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            var subRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            _lblArtist = new TextBlock
            {
                Text = "Zatrzymano",
                FontSize = 12.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _lblRetryLink = new TextBlock
            {
                Text = " • Szukaj ponownie",
                FontSize = 12.5,
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed
            };
            _lblRetryLink.MouseLeftButtonUp += (s, e) => _owner.TriggerRediscover();

            subRow.Children.Add(_lblArtist);
            subRow.Children.Add(_lblRetryLink);

            textStack.Children.Add(_lblTrackTitle);
            textStack.Children.Add(subRow);
            Grid.SetColumn(textStack, 0);

            // 64x64 rounded album art container
            _artFrame = new Border
            {
                Width = 64,
                Height = 64,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                VerticalAlignment = VerticalAlignment.Center
            };

            var artGrid = new Grid
            {
                Clip = new RectangleGeometry(new Rect(0, 0, 62, 62), 5, 5)
            };

            _artPlaceholder = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            _artImage = new System.Windows.Controls.Image
            {
                Stretch = Stretch.UniformToFill,
                Visibility = Visibility.Collapsed
            };
            RenderOptions.SetBitmapScalingMode(_artImage, BitmapScalingMode.HighQuality);

            artGrid.Children.Add(_artPlaceholder);
            artGrid.Children.Add(_artImage);
            _artFrame.Child = artGrid;
            Grid.SetColumn(_artFrame, 1);

            midGrid.Children.Add(textStack);
            midGrid.Children.Add(_artFrame);
            stack.Children.Add(midGrid);

            // Optional sleek seek bar (shown only when track duration is reported)
            _seekPanel = new Grid
            {
                Margin = new Thickness(0, 12, 0, 0),
                Visibility = Visibility.Collapsed
            };
            _seekPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _seekPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _seekSlider = new FluentSliderControl(true)
            {
                Height = 16,
                Minimum = 0,
                Maximum = 100,
                Value = 0
            };
            _seekSlider.ValueCommitted += async (val) => await _owner.SeekToPositionAsync((int)Math.Round(val));
            Grid.SetRow(_seekSlider, 0);

            var timeGrid = new Grid { Margin = new Thickness(0, 1, 0, 0) };
            _lblElapsed = new TextBlock { Text = "0:00", FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Left };
            _lblTotal = new TextBlock { Text = "0:00", FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right };
            timeGrid.Children.Add(_lblElapsed);
            timeGrid.Children.Add(_lblTotal);
            Grid.SetRow(timeGrid, 1);

            _seekPanel.Children.Add(_seekSlider);
            _seekPanel.Children.Add(timeGrid);
            stack.Children.Add(_seekPanel);

            // Row 3: Centered SOLID WHITE Segoe Fluent Icons transport controls (exact Windows 11 SMTC look!)
            var transportPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 14, 0, 0)
            };

            _btnPrev = new FluentGlyphButton("\uF8AC", 44, 38, 16, 6, false);
            _btnPrev.ToolTip = "Poprzedni utwór (przytrzymaj, aby cofać)";
            _btnPrev.PreviewMouseLeftButtonDown += (s, e) => BeginHold("rev");
            _btnPrev.PreviewMouseLeftButtonUp += async (s, e) => await EndHoldAsync("rev", "previous");
            _btnPrev.MouseLeave += async (s, e) => await CancelHoldIfActiveAsync();

            _btnPlayPause = new FluentGlyphButton("\uF5B0", 48, 38, 18, 6, false);
            _btnPlayPause.Margin = new Thickness(22, 0, 22, 0);
            _btnPlayPause.ToolTip = "Odtwórz / Pauza (Spacja)";
            _btnPlayPause.Click += async (s, e) => await _owner.TogglePlayPauseAsync();

            _btnNext = new FluentGlyphButton("\uF8AD", 44, 38, 16, 6, false);
            _btnNext.ToolTip = "Następny utwór (przytrzymaj, aby przewijać)";
            _btnNext.PreviewMouseLeftButtonDown += (s, e) => BeginHold("ffw");
            _btnNext.PreviewMouseLeftButtonUp += async (s, e) => await EndHoldAsync("ffw", "next");
            _btnNext.MouseLeave += async (s, e) => await CancelHoldIfActiveAsync();

            transportPanel.Children.Add(_btnPrev);
            transportPanel.Children.Add(_btnPlayPause);
            transportPanel.Children.Add(_btnNext);
            stack.Children.Add(transportPanel);

            _rootSurface.Child = stack;
            Content = _rootSurface;
        }

        public void ApplyTheme(WindowsTheme theme)
        {
            _theme = theme;
            _rootSurface.Background = theme.WindowTintBrush;

            _sourceLogoHost.Child = YamahaLogo.CreateWpfGlyph(17, theme.TextPrimaryBrush);
            _lblSourceName.Foreground = theme.TextPrimaryBrush;
            _lblTrackTitle.Foreground = theme.TextPrimaryBrush;
            _lblArtist.Foreground = theme.TextSecondaryBrush;
            _lblRetryLink.Foreground = theme.AccentBrush;

            _artFrame.Background = theme.CardSurfaceBrush;
            _artFrame.BorderBrush = theme.CardBorderBrush;
            _artPlaceholder.Child = YamahaLogo.CreateWpfGlyph(30, theme.TextMutedBrush);

            _lblElapsed.Foreground = theme.TextMutedBrush;
            _lblTotal.Foreground = theme.TextMutedBrush;
            _seekSlider.ApplyTheme(theme);

            _btnPrev.ApplyTheme(theme);
            _btnPlayPause.ApplyTheme(theme);
            _btnNext.ApplyTheme(theme);

            ApplyBackdrop(theme.IsDark);
        }

        public void SetAlbumArt(BitmapImage img)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (img != null)
                {
                    _artImage.Source = img;
                    _artImage.Visibility = Visibility.Visible;
                    _artPlaceholder.Visibility = Visibility.Collapsed;
                }
                else
                {
                    _artImage.Source = null;
                    _artImage.Visibility = Visibility.Collapsed;
                    _artPlaceholder.Visibility = Visibility.Visible;
                }
            }));
        }

        public bool UpdateFromState(YamahaState state, string fullName, bool isDiscovering, BitmapImage cachedArt)
        {
            bool connected = state.Connected;
            bool powerOn = connected && state.IsPoweredOn;
            string inp = state.FormatInputName();

            if (!connected)
            {
                _lblSourceName.Text = fullName;
                _lblTrackTitle.Text = isDiscovering ? "Szukanie w sieci..." : "Brak połączenia";
                _lblArtist.Text = isDiscovering ? "Wykrywanie amplitunera Yamaha" : "Sprawdź połączenie z siecią";
                _lblRetryLink.Visibility = isDiscovering ? Visibility.Collapsed : Visibility.Visible;
            }
            else if (!powerOn)
            {
                _lblSourceName.Text = fullName;
                _lblTrackTitle.Text = "Tryb czuwania";
                _lblArtist.Text = "Włącz amplituner poniżej";
                _lblRetryLink.Visibility = Visibility.Collapsed;
            }
            else
            {
                _lblRetryLink.Visibility = Visibility.Collapsed;
                _lblSourceName.Text = string.IsNullOrEmpty(inp) ? fullName : (fullName + " • " + inp);

                bool hasTrack = !string.IsNullOrEmpty(state.Track);
                bool hasArtist = !string.IsNullOrEmpty(state.Artist);

                if (hasTrack)
                {
                    _lblTrackTitle.Text = state.Track;
                    _lblArtist.Text = hasArtist ? state.Artist : FormatPlaybackStatusLabel(state.PlaybackStatus);
                }
                else
                {
                    _lblTrackTitle.Text = string.IsNullOrEmpty(inp) ? "Odtwarzanie" : inp;
                    _lblArtist.Text = FormatPlaybackStatusLabel(state.PlaybackStatus);
                }
            }

            if (!powerOn || cachedArt == null)
            {
                _artImage.Visibility = Visibility.Collapsed;
                _artPlaceholder.Visibility = Visibility.Visible;
            }

            bool showSeek = powerOn && state.CanSeek && state.TotalTimeSec > 0;
            bool visChanged = (_seekPanel.Visibility == Visibility.Visible) != showSeek;
            _seekPanel.Visibility = showSeek ? Visibility.Visible : Visibility.Collapsed;
            if (showSeek && !_seekSlider.IsDragging)
            {
                _seekSlider.Maximum = state.TotalTimeSec;
                _seekSlider.Value = Math.Max(0, Math.Min(state.TotalTimeSec, state.PlayTimeSec));
                _lblElapsed.Text = FormatTime(state.PlayTimeSec);
                _lblTotal.Text = FormatTime(state.TotalTimeSec);
            }

            _btnPrev.IsEnabled = powerOn;
            _btnPlayPause.IsEnabled = powerOn;
            _btnNext.IsEnabled = powerOn;
            _btnPlayPause.Glyph = state.IsPlaying ? "\uF8AE" : "\uF5B0"; // PauseSolid vs PlaySolid
            _btnPlayPause.ToolTip = state.IsPlaying ? "Pauza (Spacja)" : "Odtwórz (Spacja)";

            return visChanged;
        }

        private void BeginHold(string dir)
        {
            if (!_btnPrev.IsEnabled) return;
            _holdDirection = dir;
            _isFastSeeking = false;
            _holdTimer.Stop();
            _holdTimer.Start();
        }

        private async Task OnHoldTickAsync()
        {
            _holdTimer.Stop();
            if (string.IsNullOrEmpty(_holdDirection)) return;
            _isFastSeeking = true;
            string cmd = _holdDirection == "rev" ? "fast_reverse_start" : "fast_forward_start";
            await _owner.SendPlaybackCommandAsync(cmd, false);
        }

        private async Task EndHoldAsync(string dir, string shortCmd)
        {
            _holdTimer.Stop();
            if (_isFastSeeking)
            {
                _isFastSeeking = false;
                _holdDirection = null;
                string endCmd = dir == "rev" ? "fast_reverse_end" : "fast_forward_end";
                await _owner.SendPlaybackCommandAsync(endCmd, true);
            }
            else if (_holdDirection == dir)
            {
                _holdDirection = null;
                await _owner.SendPlaybackCommandAsync(shortCmd, true);
            }
        }

        private async Task CancelHoldIfActiveAsync()
        {
            _holdTimer.Stop();
            if (_isFastSeeking && !string.IsNullOrEmpty(_holdDirection))
            {
                string endCmd = _holdDirection == "rev" ? "fast_reverse_end" : "fast_forward_end";
                _isFastSeeking = false;
                _holdDirection = null;
                await _owner.SendPlaybackCommandAsync(endCmd, false);
            }
            else
            {
                _holdDirection = null;
            }
        }

        private static string FormatPlaybackStatusLabel(string status)
        {
            string s = (status ?? "").ToLowerInvariant();
            switch (s)
            {
                case "play": return "Odtwarzanie";
                case "pause": return "Wstrzymano";
                case "fast_reverse": return "Cofanie...";
                case "fast_forward": return "Przewijanie...";
                default: return "Zatrzymano";
            }
        }

        private static string FormatTime(int totalSeconds)
        {
            if (totalSeconds < 0) totalSeconds = 0;
            int mins = totalSeconds / 60;
            int secs = totalSeconds % 60;
            return mins.ToString(CultureInfo.InvariantCulture) + ":" + secs.ToString("00", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Authentic Windows 11 Quick Settings Toggle Tile:
    /// 48px-tall rounded tile with centered icon + centered caption label below.
    /// </summary>
    internal sealed class FluentQuickTile : StackPanel
    {
        private readonly Border _tileBox;
        private readonly TextBlock _icon;
        private readonly TextBlock _caption;

        private WindowsTheme _theme;
        private bool _isHover;
        private bool _isPressed;
        private bool _isAccentActive;

        public event RoutedEventHandler Click;

        public string Glyph
        {
            get { return _icon.Text; }
            set { _icon.Text = value; }
        }

        public string Caption
        {
            get { return _caption.Text; }
            set { _caption.Text = value; }
        }

        public bool IsAccentActive
        {
            get { return _isAccentActive; }
            set
            {
                if (_isAccentActive != value)
                {
                    _isAccentActive = value;
                    UpdateVisuals();
                }
            }
        }

        public FluentQuickTile(string glyph, string caption)
        {
            Orientation = Orientation.Vertical;
            Cursor = Cursors.Hand;

            _tileBox = new Border
            {
                Height = 48,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                SnapsToDevicePixels = true
            };

            _icon = new TextBlock
            {
                Text = glyph,
                FontFamily = WindowsTheme.IconFont,
                FontSize = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _tileBox.Child = _icon;

            _caption = new TextBlock
            {
                Text = caption,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            Children.Add(_tileBox);
            Children.Add(_caption);

            _tileBox.MouseEnter += (s, e) => { _isHover = true; UpdateVisuals(); };
            _tileBox.MouseLeave += (s, e) => { _isHover = false; _isPressed = false; UpdateVisuals(); };
            _tileBox.MouseLeftButtonDown += (s, e) =>
            {
                if (!IsEnabled) return;
                _isPressed = true;
                _tileBox.CaptureMouse();
                UpdateVisuals();
            };
            _tileBox.MouseLeftButtonUp += (s, e) =>
            {
                bool fire = _isPressed && _tileBox.IsMouseOver && IsEnabled;
                _isPressed = false;
                if (_tileBox.IsMouseCaptured) _tileBox.ReleaseMouseCapture();
                UpdateVisuals();
                if (fire && Click != null) Click(this, new RoutedEventArgs());
            };
            IsEnabledChanged += (s, e) => UpdateVisuals();
        }

        public void ApplyTheme(WindowsTheme theme)
        {
            _theme = theme;
            UpdateVisuals();
        }

        private void UpdateVisuals()
        {
            if (_theme == null) return;

            _caption.Foreground = IsEnabled ? _theme.TextPrimaryBrush : _theme.TextMutedBrush;

            if (!IsEnabled)
            {
                _tileBox.Background = _theme.ControlFillBrush;
                _tileBox.BorderBrush = _theme.ControlBorderBrush;
                _icon.Foreground = _theme.TextMutedBrush;
                _tileBox.Opacity = 0.48;
                return;
            }

            _tileBox.Opacity = 1.0;

            if (_isAccentActive)
            {
                _tileBox.Background = _isPressed ? _theme.AccentPressedBrush : (_isHover ? _theme.AccentHoverBrush : _theme.AccentBrush);
                _tileBox.BorderBrush = Brushes.Transparent;
                _icon.Foreground = _theme.TextOnAccentBrush;
            }
            else
            {
                _tileBox.Background = _isPressed ? _theme.ControlPressedBrush : (_isHover ? _theme.ControlHoverBrush : _theme.ControlFillBrush);
                _tileBox.BorderBrush = _theme.ControlBorderBrush;
                _icon.Foreground = _theme.TextPrimaryBrush;
            }
        }
    }

    /// <summary>
    /// Native Windows 11 Fluent icon button with subtle or filled surface + accent toggle state.
    /// </summary>
    internal sealed class FluentGlyphButton : Border
    {
        private readonly TextBlock _icon;
        private readonly bool _filledDefault;
        private WindowsTheme _theme;
        private bool _isHover;
        private bool _isPressed;
        private bool _isAccentActive;

        public event RoutedEventHandler Click;

        public string Glyph
        {
            get { return _icon.Text; }
            set { _icon.Text = value; }
        }

        public bool IsAccentActive
        {
            get { return _isAccentActive; }
            set
            {
                if (_isAccentActive != value)
                {
                    _isAccentActive = value;
                    UpdateVisuals();
                }
            }
        }

        public FluentGlyphButton(string glyph, double width, double height, double fontSize, double cornerRadius, bool filledDefault)
        {
            _filledDefault = filledDefault;
            Width = width;
            Height = height;
            CornerRadius = new CornerRadius(cornerRadius);
            BorderThickness = new Thickness(1);
            Cursor = Cursors.Hand;
            SnapsToDevicePixels = true;

            _icon = new TextBlock
            {
                Text = glyph,
                FontFamily = WindowsTheme.IconFont,
                FontSize = fontSize,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Child = _icon;

            MouseEnter += (s, e) => { _isHover = true; UpdateVisuals(); };
            MouseLeave += (s, e) => { _isHover = false; _isPressed = false; UpdateVisuals(); };
            MouseLeftButtonDown += (s, e) =>
            {
                if (!IsEnabled) return;
                _isPressed = true;
                CaptureMouse();
                UpdateVisuals();
            };
            MouseLeftButtonUp += (s, e) =>
            {
                bool fire = _isPressed && IsMouseOver && IsEnabled;
                _isPressed = false;
                if (IsMouseCaptured) ReleaseMouseCapture();
                UpdateVisuals();
                if (fire && Click != null)
                {
                    Click(this, new RoutedEventArgs());
                }
            };
            IsEnabledChanged += (s, e) => UpdateVisuals();
        }

        public void ApplyTheme(WindowsTheme theme)
        {
            _theme = theme;
            UpdateVisuals();
        }

        private void UpdateVisuals()
        {
            if (_theme == null) return;

            if (!IsEnabled)
            {
                Background = _filledDefault ? _theme.ControlFillBrush : Brushes.Transparent;
                BorderBrush = _filledDefault ? _theme.ControlBorderBrush : Brushes.Transparent;
                _icon.Foreground = _theme.TextMutedBrush;
                Opacity = 0.45;
                return;
            }

            Opacity = 1.0;

            if (_isAccentActive)
            {
                Background = _isPressed ? _theme.AccentPressedBrush : (_isHover ? _theme.AccentHoverBrush : _theme.AccentBrush);
                BorderBrush = Brushes.Transparent;
                _icon.Foreground = _theme.TextOnAccentBrush;
                return;
            }

            _icon.Foreground = _theme.TextPrimaryBrush;
            if (_filledDefault)
            {
                Background = _isPressed ? _theme.ControlPressedBrush : (_isHover ? _theme.ControlHoverBrush : _theme.ControlFillBrush);
                BorderBrush = _theme.ControlBorderBrush;
            }
            else
            {
                Background = _isPressed ? _theme.SubtlePressedBrush : (_isHover ? _theme.SubtleHoverBrush : Brushes.Transparent);
                BorderBrush = Brushes.Transparent;
            }
        }
    }

    /// <summary>
    /// Authentic WinUI 3 / Windows 11 Fluent Slider with 4px pill track, accent fill,
    /// and circular thumb whose inner accent dot smoothly expands on hover and shrinks on press.
    /// </summary>
    internal sealed class FluentSliderControl : Grid
    {
        private readonly bool _compactSeek;
        private readonly Border _trackBg;
        private readonly Border _trackFill;
        private readonly Border _thumbOuter;
        private readonly Ellipse _thumbInner;

        private WindowsTheme _theme;
        private double _minimum = 0;
        private double _maximum = 100;
        private double _value = 0;
        private bool _isHover;
        private bool _isDragging;
        private bool _isMutedAppearance;

        public event Action<double> ValueDragging;
        public event Action<double> ValueCommitted;

        public bool IsDragging { get { return _isDragging; } }

        public double Minimum
        {
            get { return _minimum; }
            set { _minimum = value; UpdateLayoutVisuals(); }
        }

        public double Maximum
        {
            get { return _maximum; }
            set { _maximum = value > _minimum ? value : _minimum + 1; UpdateLayoutVisuals(); }
        }

        public double Value
        {
            get { return _value; }
            set
            {
                double clamped = Math.Max(_minimum, Math.Min(_maximum, value));
                if (Math.Abs(_value - clamped) > 0.0001)
                {
                    _value = clamped;
                    UpdateLayoutVisuals();
                }
            }
        }

        public bool IsMutedAppearance
        {
            get { return _isMutedAppearance; }
            set
            {
                if (_isMutedAppearance != value)
                {
                    _isMutedAppearance = value;
                    UpdateColors();
                }
            }
        }

        public FluentSliderControl(bool compactSeek)
        {
            _compactSeek = compactSeek;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            ClipToBounds = false;

            double trackH = compactSeek ? 3 : 4;
            double thumbD = compactSeek ? 12 : 20;
            double innerD = compactSeek ? 6 : 10;

            _trackBg = new Border
            {
                Height = trackH,
                CornerRadius = new CornerRadius(trackH / 2.0),
                VerticalAlignment = VerticalAlignment.Center
            };

            _trackFill = new Border
            {
                Height = trackH,
                CornerRadius = new CornerRadius(trackH / 2.0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };

            _thumbInner = new Ellipse
            {
                Width = innerD,
                Height = innerD,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            _thumbOuter = new Border
            {
                Width = thumbD,
                Height = thumbD,
                CornerRadius = new CornerRadius(thumbD / 2.0),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = _thumbInner,
                Effect = new DropShadowEffect
                {
                    BlurRadius = 6,
                    ShadowDepth = 1,
                    Opacity = 0.32,
                    Color = Colors.Black
                }
            };

            if (compactSeek)
            {
                _thumbOuter.Opacity = 0;
            }

            Children.Add(_trackBg);
            Children.Add(_trackFill);
            Children.Add(_thumbOuter);

            SizeChanged += (s, e) => UpdateLayoutVisuals();
            IsEnabledChanged += (s, e) => { Opacity = IsEnabled ? 1.0 : 0.45; UpdateColors(); };

            MouseEnter += (s, e) =>
            {
                _isHover = true;
                AnimateThumbInner();
                if (_compactSeek) _thumbOuter.Opacity = 1;
            };
            MouseLeave += (s, e) =>
            {
                _isHover = false;
                if (!_isDragging)
                {
                    AnimateThumbInner();
                    if (_compactSeek) _thumbOuter.Opacity = 0;
                }
            };
            MouseLeftButtonDown += (s, e) =>
            {
                if (!IsEnabled) return;
                _isDragging = true;
                CaptureMouse();
                AnimateThumbInner();
                SetValueFromPoint(e.GetPosition(this).X, true);
            };
            MouseMove += (s, e) =>
            {
                if (_isDragging)
                {
                    SetValueFromPoint(e.GetPosition(this).X, true);
                }
            };
            MouseLeftButtonUp += (s, e) =>
            {
                if (!_isDragging) return;
                _isDragging = false;
                if (IsMouseCaptured) ReleaseMouseCapture();
                SetValueFromPoint(e.GetPosition(this).X, false);
                AnimateThumbInner();
                if (_compactSeek && !_isHover) _thumbOuter.Opacity = 0;
                if (ValueCommitted != null) ValueCommitted(_value);
            };
        }

        public void ApplyTheme(WindowsTheme theme)
        {
            _theme = theme;
            UpdateColors();
        }

        private void UpdateColors()
        {
            if (_theme == null) return;
            _trackBg.Background = _theme.SliderTrackBrush;
            Brush activeFill = _isMutedAppearance ? _theme.SliderMutedFillBrush : _theme.AccentBrush;
            _trackFill.Background = activeFill;
            _thumbInner.Fill = activeFill;
            _thumbOuter.Background = _theme.SliderThumbOuterBrush;
            _thumbOuter.BorderBrush = _theme.SliderThumbBorderBrush;
        }

        private void AnimateThumbInner()
        {
            double target;
            if (_compactSeek)
            {
                target = _isDragging ? 5 : (_isHover ? 7 : 6);
            }
            else
            {
                target = _isDragging ? 8 : (_isHover ? 13 : 10);
            }

            var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(110))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            _thumbInner.BeginAnimation(WidthProperty, anim);
            _thumbInner.BeginAnimation(HeightProperty, anim);
        }

        private void SetValueFromPoint(double x, bool isDragEvent)
        {
            double thumbD = _thumbOuter.Width;
            double usable = ActualWidth - thumbD;
            if (usable <= 1) return;

            double ratio = (x - thumbD / 2.0) / usable;
            if (ratio < 0) ratio = 0;
            if (ratio > 1) ratio = 1;

            double next = _minimum + ratio * (_maximum - _minimum);
            _value = next;
            UpdateLayoutVisuals();

            if (isDragEvent && ValueDragging != null)
            {
                ValueDragging(_value);
            }
        }

        private void UpdateLayoutVisuals()
        {
            if (ActualWidth <= 1) return;

            double thumbD = _thumbOuter.Width;
            double halfThumb = thumbD / 2.0;
            double usable = Math.Max(0, ActualWidth - thumbD);
            double ratio = (_maximum > _minimum) ? (_value - _minimum) / (_maximum - _minimum) : 0;
            if (ratio < 0) ratio = 0;
            if (ratio > 1) ratio = 1;

            double thumbLeft = ratio * usable;
            _trackBg.Margin = new Thickness(halfThumb, 0, halfThumb, 0);
            _trackFill.Margin = new Thickness(halfThumb, 0, 0, 0);
            _trackFill.Width = Math.Max(0, thumbLeft);
            _thumbOuter.Margin = new Thickness(thumbLeft, 0, 0, 0);
        }
    }
}
