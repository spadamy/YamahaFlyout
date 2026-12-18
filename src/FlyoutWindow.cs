using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace YamahaFlyout
{
    /// <summary>
    /// Native Windows 11 Quick-Settings-style acrylic flyout for Yamaha receivers.
    /// Strictly focused on: Power, Play/Pause, Previous/Next/Seek, and Volume/Mute.
    /// </summary>
    internal sealed class FlyoutWindow : Window
    {
        private readonly YamahaClient _client;
        private readonly AppConfig _config;
        private readonly Action _requestDiscovery;
        private readonly Action<YamahaState> _onStateUpdated;

        private WindowsTheme _theme;
        private YamahaState _state;

        private HwndSource _hwndSource;
        private DateTime _lastDeactivatedUtc = DateTime.MinValue;
        private bool _isClosingApp;

        // Animation root
        private Border _rootSurface;
        private TranslateTransform _slideTransform;

        // Header elements
        private Border _logoHost;
        private TextBlock _lblDeviceName;
        private TextBlock _lblStatus;
        private FluentGlyphButton _btnPower;

        // Media card elements
        private Border _mediaCard;
        private TextBlock _lblTrackTitle;
        private TextBlock _lblTrackSubtitle;
        private Grid _seekPanel;
        private TextBlock _lblElapsed;
        private TextBlock _lblTotal;
        private FluentSliderControl _seekSlider;
        private FluentGlyphButton _btnPrev;
        private FluentGlyphButton _btnPlayPause;
        private FluentGlyphButton _btnNext;

        // Rewind / Fast-forward hold support
        private DispatcherTimer _holdTimer;
        private string _holdDirection; // "rev" or "ffw"
        private bool _isFastSeeking;

        // Volume footer elements
        private Border _footerDivider;
        private Border _footerArea;
        private FluentGlyphButton _btnMute;
        private FluentSliderControl _volumeSlider;
        private TextBlock _lblVolumeValue;

        // Offline retry link (only visible when disconnected)
        private TextBlock _lblRetryLink;

        // Polling & smooth drag throttling
        private readonly DispatcherTimer _openPollTimer;
        private DateTime _suppressVolumeSyncUntilUtc = DateTime.MinValue;
        private DateTime _lastVolumeSendUtc = DateTime.MinValue;
        private int _pendingVolumeToSend = -1;
        private readonly DispatcherTimer _volumeThrottleTimer;
        private bool _pollInFlight;
        private bool _isDiscovering;

        public FlyoutWindow(
            YamahaClient client,
            AppConfig config,
            Action requestDiscovery,
            Action<YamahaState> onStateUpdated)
        {
            _client = client;
            _config = config;
            _requestDiscovery = requestDiscovery;
            _onStateUpdated = onStateUpdated;
            _state = new YamahaState();
            _theme = WindowsTheme.ReadCurrent();

            Title = "Yamaha Flyout";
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

            _openPollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1100) };
            _openPollTimer.Tick += async (s, e) => await RefreshStateAsync();

            _volumeThrottleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
            _volumeThrottleTimer.Tick += async (s, e) => await FlushPendingVolumeAsync();

            _holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _holdTimer.Tick += async (s, e) => await OnHoldTimerTickAsync();

            Deactivated += OnWindowDeactivated;
            PreviewKeyDown += OnFlyoutKeyDown;
            PreviewMouseWheel += OnFlyoutMouseWheel;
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

        public void PrepareShutdown()
        {
            _isClosingApp = true;
            _openPollTimer.Stop();
            _volumeThrottleTimer.Stop();
            _holdTimer.Stop();
        }

        public void SetDiscovering(bool discovering)
        {
            _isDiscovering = discovering;
            Dispatcher.BeginInvoke(new Action(() => UpdateUiFromState()));
        }

        public void ApplyExternalState(YamahaState state)
        {
            if (state == null) return;
            _state = state;
            Dispatcher.BeginInvoke(new Action(() => UpdateUiFromState()));
        }

        public void RefreshSystemTheme()
        {
            _theme = WindowsTheme.ReadCurrent();
            ApplyTheme(_theme);
            if (_hwndSource != null)
            {
                NativeMethods.ApplyWindows11FlyoutBackdrop(_hwndSource.Handle, _theme.IsDark);
            }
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

            var mainStack = new StackPanel
            {
                Orientation = Orientation.Vertical
            };

            // 1. HEADER ROW (Logo + Model/Status + Power button)
            var headerGrid = new Grid
            {
                Margin = new Thickness(16, 14, 14, 10)
            };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _logoHost = new Border
            {
                Width = 26,
                Height = 26,
                Margin = new Thickness(0, 0, 11, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_logoHost, 0);

            var titleStack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };

            _lblDeviceName = new TextBlock
            {
                Text = "Yamaha",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            var statusRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 0) };
            _lblStatus = new TextBlock
            {
                Text = "Łączenie...",
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _lblRetryLink = new TextBlock
            {
                Text = " • Szukaj ponownie",
                FontSize = 11.5,
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed
            };
            _lblRetryLink.MouseLeftButtonUp += (s, e) =>
            {
                if (_requestDiscovery != null) _requestDiscovery();
            };

            statusRow.Children.Add(_lblStatus);
            statusRow.Children.Add(_lblRetryLink);

            titleStack.Children.Add(_lblDeviceName);
            titleStack.Children.Add(statusRow);
            Grid.SetColumn(titleStack, 1);

            _btnPower = new FluentGlyphButton("\uE7E8", 44, 32, 14, 6, true);
            _btnPower.ToolTip = "Włącz / Czuwanie (P)";
            _btnPower.Click += async (s, e) => await TogglePowerAsync();
            Grid.SetColumn(_btnPower, 2);

            headerGrid.Children.Add(_logoHost);
            headerGrid.Children.Add(titleStack);
            headerGrid.Children.Add(_btnPower);
            mainStack.Children.Add(headerGrid);

            // 2. MEDIA CONTROLS CARD (Play/Pause + Prev/Next + Seek)
            _mediaCard = new Border
            {
                Margin = new Thickness(12, 2, 12, 12),
                Padding = new Thickness(14, 12, 14, 12),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1)
            };

            var mediaStack = new StackPanel { Orientation = Orientation.Vertical };

            _lblTrackTitle = new TextBlock
            {
                Text = "Odtwarzanie",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _lblTrackSubtitle = new TextBlock
            {
                Text = "Sterowanie multimediami Yamaha",
                FontSize = 11.5,
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            mediaStack.Children.Add(_lblTrackTitle);
            mediaStack.Children.Add(_lblTrackSubtitle);

            // Sleek seek bar (shown only when track duration is reported by receiver)
            _seekPanel = new Grid
            {
                Margin = new Thickness(0, 10, 0, 2),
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
            _seekSlider.ValueCommitted += async (val) =>
            {
                int sec = (int)Math.Round(val);
                await _client.SetPlayPositionAsync(sec);
                await Task.Delay(200);
                await RefreshStateAsync();
            };
            Grid.SetRow(_seekSlider, 0);

            var timeGrid = new Grid { Margin = new Thickness(0, 1, 0, 0) };
            _lblElapsed = new TextBlock { Text = "0:00", FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Left };
            _lblTotal = new TextBlock { Text = "0:00", FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right };
            timeGrid.Children.Add(_lblElapsed);
            timeGrid.Children.Add(_lblTotal);
            Grid.SetRow(timeGrid, 1);

            _seekPanel.Children.Add(_seekSlider);
            _seekPanel.Children.Add(timeGrid);
            mediaStack.Children.Add(_seekPanel);

            // Centered transport controls (Previous / Play-Pause / Next)
            var transportPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 11, 0, 0)
            };

            _btnPrev = new FluentGlyphButton("\uE892", 42, 36, 15, 6, false);
            _btnPrev.ToolTip = "Poprzedni utwór (przytrzymaj, aby cofać)";
            _btnPrev.PreviewMouseLeftButtonDown += (s, e) => BeginHoldSeek("rev");
            _btnPrev.PreviewMouseLeftButtonUp += async (s, e) => await EndHoldSeekAsync("rev", "previous");
            _btnPrev.MouseLeave += async (s, e) => await CancelHoldSeekIfActiveAsync();

            _btnPlayPause = new FluentGlyphButton("\uE768", 52, 36, 16, 6, true);
            _btnPlayPause.Margin = new Thickness(10, 0, 10, 0);
            _btnPlayPause.ToolTip = "Odtwórz / Pauza (Spacja)";
            _btnPlayPause.Click += async (s, e) => await TogglePlayPauseAsync();

            _btnNext = new FluentGlyphButton("\uE893", 42, 36, 15, 6, false);
            _btnNext.ToolTip = "Następny utwór (przytrzymaj, aby przewijać)";
            _btnNext.PreviewMouseLeftButtonDown += (s, e) => BeginHoldSeek("ffw");
            _btnNext.PreviewMouseLeftButtonUp += async (s, e) => await EndHoldSeekAsync("ffw", "next");
            _btnNext.MouseLeave += async (s, e) => await CancelHoldSeekIfActiveAsync();

            transportPanel.Children.Add(_btnPrev);
            transportPanel.Children.Add(_btnPlayPause);
            transportPanel.Children.Add(_btnNext);
            mediaStack.Children.Add(transportPanel);

            _mediaCard.Child = mediaStack;
            mainStack.Children.Add(_mediaCard);

            // 3. BOTTOM VOLUME FOOTER (Windows 11 Quick Settings signature bottom strip)
            _footerDivider = new Border { Height = 1 };
            mainStack.Children.Add(_footerDivider);

            _footerArea = new Border
            {
                Padding = new Thickness(12, 11, 16, 13)
            };

            var volGrid = new Grid();
            volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _btnMute = new FluentGlyphButton("\uE994", 36, 36, 16, 6, false);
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
            _footerArea.Child = volGrid;
            mainStack.Children.Add(_footerArea);

            _rootSurface.Child = mainStack;
            Content = _rootSurface;
        }

        private void ApplyTheme(WindowsTheme theme)
        {
            _rootSurface.Background = theme.WindowTintBrush;

            _logoHost.Child = YamahaLogo.CreateWpfGlyph(24, theme.TextPrimaryBrush);
            _lblDeviceName.Foreground = theme.TextPrimaryBrush;
            _lblStatus.Foreground = theme.TextSecondaryBrush;
            _lblRetryLink.Foreground = theme.AccentBrush;

            _mediaCard.Background = theme.CardSurfaceBrush;
            _mediaCard.BorderBrush = theme.CardBorderBrush;
            _lblTrackTitle.Foreground = theme.TextPrimaryBrush;
            _lblTrackSubtitle.Foreground = theme.TextSecondaryBrush;
            _lblElapsed.Foreground = theme.TextMutedBrush;
            _lblTotal.Foreground = theme.TextMutedBrush;

            _footerDivider.Background = theme.DividerBrush;
            _footerArea.Background = theme.FooterTintBrush;
            _lblVolumeValue.Foreground = theme.TextPrimaryBrush;

            _btnPower.ApplyTheme(theme);
            _btnPrev.ApplyTheme(theme);
            _btnPlayPause.ApplyTheme(theme);
            _btnNext.ApplyTheme(theme);
            _btnMute.ApplyTheme(theme);
            _volumeSlider.ApplyTheme(theme);
            _seekSlider.ApplyTheme(theme);
        }

        public void ShowFlyout()
        {
            // Re-read system theme in case user changed Dark/Light or Accent color
            _theme = WindowsTheme.ReadCurrent();
            ApplyTheme(_theme);

            Opacity = 0;
            Show();
            UpdateLayout();
            PositionAboveTaskbar();

            if (_hwndSource != null)
            {
                NativeMethods.ApplyWindows11FlyoutBackdrop(_hwndSource.Handle, _theme.IsDark);
                NativeMethods.SetForegroundWindow(_hwndSource.Handle);
            }
            Activate();
            Focus();

            // Authentic Windows 11 slide-up + fade-in animation
            _slideTransform.Y = 16;
            var slideAnim = new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var fadeAnim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            _slideTransform.BeginAnimation(TranslateTransform.YProperty, slideAnim);
            BeginAnimation(OpacityProperty, fadeAnim);

            _openPollTimer.Start();
            var ignored = RefreshStateAsync();
        }

        public void HideFlyout()
        {
            _openPollTimer.Stop();
            _holdTimer.Stop();
            _lastDeactivatedUtc = DateTime.UtcNow;
            Hide();
        }

        private void PositionAboveTaskbar()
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

            double w = ActualWidth > 0 ? ActualWidth : Width;
            double h = ActualHeight > 0 ? ActualHeight : 230;

            const double margin = 12.0;
            double left = workRightDip - w - margin;
            double top = workBottomDip - h - margin;

            if (left < workLeftDip + margin) left = workLeftDip + margin;
            if (top < workTopDip + margin) top = workTopDip + margin;

            Left = left;
            Top = top;
        }

        private void OnWindowDeactivated(object sender, EventArgs e)
        {
            if (IsVisible)
            {
                HideFlyout();
            }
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
            }
            finally
            {
                _pollInFlight = false;
            }
        }

        private void UpdateUiFromState()
        {
            bool connected = _state.Connected;
            bool powerOn = connected && _state.IsPoweredOn;

            string model = string.IsNullOrEmpty(_state.ModelName) ? "Yamaha" : _state.ModelName;
            _lblDeviceName.Text = model.StartsWith("Yamaha", StringComparison.OrdinalIgnoreCase)
                ? model
                : "Yamaha " + model;

            if (_isDiscovering && !connected)
            {
                _lblStatus.Text = "Szukanie amplitunera w sieci...";
                _lblRetryLink.Visibility = Visibility.Collapsed;
            }
            else if (!connected)
            {
                _lblStatus.Text = string.IsNullOrEmpty(_client.IpAddress)
                    ? "Nie znaleziono w sieci"
                    : "Brak połączenia (" + _client.IpAddress + ")";
                _lblRetryLink.Visibility = Visibility.Visible;
            }
            else if (powerOn)
            {
                string inp = _state.FormatInputName();
                _lblStatus.Text = string.IsNullOrEmpty(inp) ? "Włączony" : ("Włączony • " + inp);
                _lblRetryLink.Visibility = Visibility.Collapsed;
            }
            else
            {
                _lblStatus.Text = "Czuwanie";
                _lblRetryLink.Visibility = Visibility.Collapsed;
            }

            // Power button state
            _btnPower.IsEnabled = connected;
            _btnPower.IsAccentActive = powerOn;
            _btnPower.ToolTip = powerOn ? "Przełącz w czuwanie (P)" : "Włącz amplituner (P)";

            // Media card state
            bool hasTrack = !string.IsNullOrEmpty(_state.Track);
            bool hasArtist = !string.IsNullOrEmpty(_state.Artist);

            if (!connected)
            {
                _lblTrackTitle.Text = "Brak połączenia";
                _lblTrackSubtitle.Text = "Sprawdź, czy amplituner jest w tej samej sieci LAN/Wi-Fi";
            }
            else if (!powerOn)
            {
                _lblTrackTitle.Text = "Tryb czuwania";
                _lblTrackSubtitle.Text = "Kliknij przycisk zasilania, aby uruchomić";
            }
            else if (hasTrack)
            {
                _lblTrackTitle.Text = _state.Track;
                _lblTrackSubtitle.Text = hasArtist ? _state.Artist : FormatPlaybackStatusLabel(_state.PlaybackStatus);
            }
            else
            {
                string src = _state.FormatInputName();
                _lblTrackTitle.Text = string.IsNullOrEmpty(src) ? "Odtwarzanie" : src;
                _lblTrackSubtitle.Text = FormatPlaybackStatusLabel(_state.PlaybackStatus);
            }

            // Seek bar visibility
            bool showSeek = powerOn && _state.CanSeek && _state.TotalTimeSec > 0;
            bool seekVisChanged = (_seekPanel.Visibility == Visibility.Visible) != showSeek;
            _seekPanel.Visibility = showSeek ? Visibility.Visible : Visibility.Collapsed;
            if (showSeek && !_seekSlider.IsDragging)
            {
                _seekSlider.Maximum = _state.TotalTimeSec;
                _seekSlider.Value = Math.Max(0, Math.Min(_state.TotalTimeSec, _state.PlayTimeSec));
                _lblElapsed.Text = FormatTime(_state.PlayTimeSec);
                _lblTotal.Text = FormatTime(_state.TotalTimeSec);
            }

            // Transport buttons
            _btnPrev.IsEnabled = powerOn;
            _btnPlayPause.IsEnabled = powerOn;
            _btnNext.IsEnabled = powerOn;
            _btnPlayPause.Glyph = _state.IsPlaying ? "\uE769" : "\uE768"; // Pause vs Play
            _btnPlayPause.ToolTip = _state.IsPlaying ? "Pauza (Spacja)" : "Odtwórz (Spacja)";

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

            if (seekVisChanged && IsVisible)
            {
                UpdateLayout();
                PositionAboveTaskbar();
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
                _btnMute.Glyph = "\uE74F"; // Volume Mute
                _lblVolumeValue.Text = "Wycisz.";
                return;
            }

            double pct = maxVolume > 0 ? (double)rawVolume / maxVolume : 0;
            if (rawVolume <= 0) _btnMute.Glyph = "\uE992";      // Volume 0
            else if (pct < 0.34) _btnMute.Glyph = "\uE993";     // Volume 1
            else if (pct < 0.67) _btnMute.Glyph = "\uE994";     // Volume 2
            else _btnMute.Glyph = "\uE995";                     // Volume 3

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

        private async Task TogglePowerAsync()
        {
            if (!_state.Connected) return;
            bool target = !_state.IsPoweredOn;
            _state.IsPoweredOn = target;
            UpdateUiFromState();

            await _client.SetPowerAsync(target);
            await Task.Delay(350);
            await RefreshStateAsync();
        }

        private async Task TogglePlayPauseAsync()
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            bool wasPlaying = _state.IsPlaying;
            _state.PlaybackStatus = wasPlaying ? "pause" : "play";
            UpdateUiFromState();

            await _client.SetPlaybackAsync("play_pause");
            await Task.Delay(300);
            await RefreshStateAsync();
        }

        private void BeginHoldSeek(string dir)
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            _holdDirection = dir;
            _isFastSeeking = false;
            _holdTimer.Stop();
            _holdTimer.Start();
        }

        private async Task OnHoldTimerTickAsync()
        {
            _holdTimer.Stop();
            if (string.IsNullOrEmpty(_holdDirection)) return;
            _isFastSeeking = true;
            string cmd = _holdDirection == "rev" ? "fast_reverse_start" : "fast_forward_start";
            await _client.SetPlaybackAsync(cmd);
        }

        private async Task EndHoldSeekAsync(string dir, string shortClickCmd)
        {
            _holdTimer.Stop();
            if (!_state.Connected || !_state.IsPoweredOn)
            {
                _holdDirection = null;
                _isFastSeeking = false;
                return;
            }

            if (_isFastSeeking)
            {
                _isFastSeeking = false;
                _holdDirection = null;
                string endCmd = dir == "rev" ? "fast_reverse_end" : "fast_forward_end";
                await _client.SetPlaybackAsync(endCmd);
            }
            else if (_holdDirection == dir)
            {
                _holdDirection = null;
                await _client.SetPlaybackAsync(shortClickCmd);
            }

            await Task.Delay(300);
            await RefreshStateAsync();
        }

        private async Task CancelHoldSeekIfActiveAsync()
        {
            _holdTimer.Stop();
            if (_isFastSeeking && !string.IsNullOrEmpty(_holdDirection))
            {
                string endCmd = _holdDirection == "rev" ? "fast_reverse_end" : "fast_forward_end";
                _isFastSeeking = false;
                _holdDirection = null;
                await _client.SetPlaybackAsync(endCmd);
            }
            else
            {
                _holdDirection = null;
            }
        }

        private async Task ToggleMuteAsync()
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

        private async void OnFlyoutMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!_state.Connected || !_state.IsPoweredOn) return;
            int step = _state.IsDbVolume ? 2 : 1; // 2 = 1.0 dB on 0.5 dB receivers
            int delta = e.Delta > 0 ? step : -step;
            e.Handled = true;
            await NudgeVolumeAsync(delta);
        }

        private async void OnFlyoutKeyDown(object sender, KeyEventArgs e)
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
                await _client.SetPlaybackAsync("previous");
                await Task.Delay(250);
                await RefreshStateAsync();
                return;
            }
            if (e.Key == Key.Right)
            {
                e.Handled = true;
                await _client.SetPlaybackAsync("next");
                await Task.Delay(250);
                await RefreshStateAsync();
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
                Opacity = 0.48;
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
            Background = Brushes.Transparent; // hit-test entire row height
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
                    Opacity = 0.30,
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
