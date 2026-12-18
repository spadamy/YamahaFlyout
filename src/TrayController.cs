using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace YamahaFlyout
{
    internal sealed class TrayController : IDisposable
    {
        private readonly AppConfig _config;
        private readonly YamahaClient _client;
        private readonly FlyoutWindow _flyout;
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _menu;

        private readonly ToolStripMenuItem _miPower;
        private readonly ToolStripMenuItem _miMute;
        private readonly ToolStripMenuItem _miAutoStart;

        private readonly DispatcherTimer _bgPollTimer;
        private readonly DispatcherTimer _promoteTimer;
        private int _promoteAttempts;

        private Icon _currentIcon;
        private YamahaState _lastState = new YamahaState();
        private bool _lastLightTaskbar;
        private bool _isDiscovering;
        private bool _disposed;

        private readonly string _exePath;

        public TrayController(bool showOnStart)
        {
            _exePath = Process.GetCurrentProcess().MainModule.FileName;
            _config = AppConfig.Load();
            _client = new YamahaClient();
            _client.Configure(_config.DeviceIp, _config.Protocol, _config.DeviceName);

            _flyout = new FlyoutWindow(
                _client,
                _config,
                () => { var ignored = DiscoverReceiverAsync(true); },
                OnStateUpdated,
                OpenMenuAtPoint);

            _lastLightTaskbar = WindowsTheme.ReadSystemUsesLightTheme();

            // Build Windows-11-themed tray context menu
            _menu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                ShowCheckMargin = true,
                Padding = new Padding(2, 4, 2, 4),
                Font = new Font("Segoe UI", 9.5f, System.Drawing.FontStyle.Regular)
            };
            _menu.Opened += (s, e) =>
            {
                _flyout.SetMenuOpen(true);
                if (_menu.IsHandleCreated)
                {
                    int corner = NativeMethods.DWMWCP_ROUND;
                    NativeMethods.DwmSetWindowAttribute(_menu.Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
                }
            };
            _menu.Closed += (s, e) =>
            {
                _flyout.SetMenuOpen(false);
            };

            var miOpen = new ToolStripMenuItem("Otwórz sterowanie Yamaha");
            miOpen.Font = new Font(_menu.Font, System.Drawing.FontStyle.Bold);
            miOpen.Click += (s, e) => ToggleFlyout(true);

            _miPower = new ToolStripMenuItem("Włącz / Czuwanie");
            _miPower.Click += async (s, e) => await QuickTogglePowerAsync();

            _miMute = new ToolStripMenuItem("Wycisz / Odcisz");
            _miMute.Click += async (s, e) => await QuickToggleMuteAsync();

            var miDiscover = new ToolStripMenuItem("Wykryj amplituner w sieci");
            miDiscover.Click += (s, e) => { var ignored = DiscoverReceiverAsync(true); };

            var miSetIp = new ToolStripMenuItem("Ustaw adres IP ręcznie...");
            miSetIp.Click += (s, e) => ShowManualIpDialog();

            var miPin = new ToolStripMenuItem("Przypnij ikonę obok strzałki");
            miPin.Click += (s, e) => ForcePromoteToTaskbar();

            _miAutoStart = new ToolStripMenuItem("Uruchamiaj z systemem Windows")
            {
                CheckOnClick = true,
                Checked = AppConfig.IsAutoStartEnabled()
            };
            _miAutoStart.Click += (s, e) =>
            {
                AppConfig.SetAutoStart(_miAutoStart.Checked, _exePath);
            };

            var miExit = new ToolStripMenuItem("Zakończ");
            miExit.Click += (s, e) => ShutdownApplication();

            _menu.Items.Add(miOpen);
            _menu.Items.Add(_miPower);
            _menu.Items.Add(_miMute);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(miDiscover);
            _menu.Items.Add(miSetIp);
            _menu.Items.Add(miPin);
            _menu.Items.Add(_miAutoStart);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(miExit);

            ApplyMenuTheme(!_lastLightTaskbar);
            _menu.Opening += (s, e) =>
            {
                bool light = WindowsTheme.ReadSystemUsesLightTheme();
                ApplyMenuTheme(!light);
                _miAutoStart.Checked = AppConfig.IsAutoStartEnabled();
                _miPower.Enabled = _lastState.Connected;
                _miPower.Text = _lastState.IsPoweredOn ? "Przełącz w czuwanie" : "Włącz amplituner";
                _miMute.Enabled = _lastState.Connected && _lastState.IsPoweredOn;
                _miMute.Text = _lastState.IsMuted ? "Odcisz dźwięk" : "Wycisz dźwięk";
            };

            // Start with crisp full-brightness icon so Windows 11 NotifyIconSettings IconSnapshot looks sharp
            _currentIcon = BuildTrayIcon(_lastLightTaskbar, true, false, true);

            _notifyIcon = new NotifyIcon
            {
                Icon = _currentIcon,
                Text = "Yamaha Flyout",
                ContextMenuStrip = _menu,
                Visible = true
            };

            _notifyIcon.MouseUp += OnTrayMouseUp;

            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            // Automatically pin tray icon next to "^" on first run (or if executable path changed)
            _promoteTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _promoteTimer.Tick += OnPromoteTimerTick;
            if (!string.Equals(_config.LastPromotedExePath, _exePath, StringComparison.OrdinalIgnoreCase))
            {
                _promoteAttempts = 0;
                _promoteTimer.Start();
            }

            // Lightweight background sync while flyout is closed
            _bgPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _bgPollTimer.Tick += async (s, e) =>
            {
                if (!_flyout.IsVisible)
                {
                    await PollBackgroundAsync();
                }
            };
            _bgPollTimer.Start();

            // Startup connect or auto-discover
            var startup = StartupConnectAsync(showOnStart);
        }

        public void ShowFlyoutFromSecondInstance()
        {
            System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() => ToggleFlyout(true)));
        }

        private void OpenMenuAtPoint(System.Drawing.Point screenPoint)
        {
            _flyout.SetMenuOpen(true);
            _menu.Show(screenPoint, ToolStripDropDownDirection.AboveLeft);
        }

        private async Task StartupConnectAsync(bool showOnStart)
        {
            if (showOnStart)
            {
                _flyout.ShowFlyout();
            }

            if (!string.IsNullOrEmpty(_config.DeviceIp))
            {
                YamahaState st = await _client.FetchStateAsync(false);
                if (st.Connected)
                {
                    OnStateUpdated(st);
                    _flyout.ApplyExternalState(st);
                    return;
                }
            }

            // Saved IP missing or changed (DHCP) -> auto-discover via SSDP
            await DiscoverReceiverAsync(false);
        }

        private async Task DiscoverReceiverAsync(bool notifyIfMissing)
        {
            if (_isDiscovering) return;
            _isDiscovering = true;
            _flyout.SetDiscovering(true);
            UpdateTrayTooltip();

            try
            {
                DiscoveredDevice found = await _client.DiscoverAsync(2800);
                if (found != null)
                {
                    _client.Configure(found.IpAddress, found.Protocol, found.ModelName);
                    _config.DeviceIp = found.IpAddress;
                    _config.DeviceName = found.ModelName;
                    _config.Protocol = found.Protocol;
                    _config.Save();

                    YamahaState st = await _client.FetchStateAsync(true);
                    OnStateUpdated(st);
                    _flyout.ApplyExternalState(st);
                }
                else
                {
                    _lastState.Connected = false;
                    OnStateUpdated(_lastState);
                    _flyout.ApplyExternalState(_lastState);
                    if (notifyIfMissing)
                    {
                        _notifyIcon.ShowBalloonTip(
                            3000,
                            "Yamaha Flyout",
                            "Nie znaleziono amplitunera Yamaha w sieci lokalnej. Możesz ustawić IP ręcznie z menu ikony.",
                            ToolTipIcon.Info);
                    }
                }
            }
            finally
            {
                _isDiscovering = false;
                _flyout.SetDiscovering(false);
                UpdateTrayTooltip();
            }
        }

        private async Task PollBackgroundAsync()
        {
            if (_isDiscovering || string.IsNullOrEmpty(_client.IpAddress)) return;
            YamahaState st = await _client.FetchStateAsync(false);
            OnStateUpdated(st);
            _flyout.ApplyExternalState(st);
        }

        private async Task QuickTogglePowerAsync()
        {
            if (!_lastState.Connected) return;
            await _client.SetPowerAsync(!_lastState.IsPoweredOn);
            await Task.Delay(350);
            await PollBackgroundAsync();
        }

        private async Task QuickToggleMuteAsync()
        {
            if (!_lastState.Connected || !_lastState.IsPoweredOn) return;
            await _client.SetMuteAsync(!_lastState.IsMuted);
            await Task.Delay(200);
            await PollBackgroundAsync();
        }

        private void OnTrayMouseUp(object sender, System.Windows.Forms.MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleFlyout(false);
            }
        }

        private void ToggleFlyout(bool forceOpen)
        {
            if (_flyout.IsVisible)
            {
                if (!forceOpen) _flyout.HideFlyout();
                return;
            }

            if (!forceOpen && _flyout.WasJustDeactivated())
            {
                return;
            }

            _flyout.ShowFlyout();
        }

        private void OnStateUpdated(YamahaState state)
        {
            if (state == null) return;
            bool iconChanged =
                _lastState.Connected != state.Connected ||
                _lastState.IsPoweredOn != state.IsPoweredOn ||
                _lastState.IsMuted != state.IsMuted;

            _lastState = state;

            if (state.Connected && !string.IsNullOrEmpty(state.ModelName) && state.ModelName != _config.DeviceName)
            {
                _config.DeviceName = state.ModelName;
                _config.Save();
            }

            if (iconChanged)
            {
                UpdateTrayIconGraphic();
            }
            UpdateTrayTooltip();
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() =>
            {
                bool light = WindowsTheme.ReadSystemUsesLightTheme();
                if (light != _lastLightTaskbar)
                {
                    _lastLightTaskbar = light;
                    UpdateTrayIconGraphic();
                    ApplyMenuTheme(!light);
                }
                _flyout.RefreshSystemTheme();
            }));
        }

        private void OnPromoteTimerTick(object sender, EventArgs e)
        {
            _promoteAttempts++;
            bool ok = NativeMethods.TryPromoteTrayIconToTaskbar(_exePath, "Yamaha");
            if (ok)
            {
                _promoteTimer.Stop();
                _config.LastPromotedExePath = _exePath;
                _config.Save();
            }
            else if (_promoteAttempts >= 20)
            {
                _promoteTimer.Stop();
            }
        }

        private void ForcePromoteToTaskbar()
        {
            bool ok = NativeMethods.TryPromoteTrayIconToTaskbar(_exePath, "Yamaha");
            if (ok)
            {
                _config.LastPromotedExePath = _exePath;
                _config.Save();
            }
        }

        private void UpdateTrayIconGraphic()
        {
            if (_disposed) return;
            Icon next = BuildTrayIcon(_lastLightTaskbar, _lastState.IsPoweredOn, _lastState.IsMuted, _lastState.Connected);
            Icon prev = _currentIcon;
            _currentIcon = next;
            _notifyIcon.Icon = next;
            if (prev != null) prev.Dispose();
        }

        private static Icon BuildTrayIcon(bool lightTaskbar, bool isPoweredOn, bool isMuted, bool isConnected)
        {
            int size = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSMICON);
            if (size < 16) size = 16;
            return YamahaLogo.CreateTrayIcon(size, lightTaskbar, isPoweredOn, isMuted, isConnected);
        }

        private void UpdateTrayTooltip()
        {
            if (_disposed) return;
            string tip;
            if (_isDiscovering && !_lastState.Connected)
            {
                tip = "Yamaha Flyout • Szukanie...";
            }
            else if (!_lastState.Connected)
            {
                tip = "Yamaha Flyout • Brak połączenia";
            }
            else
            {
                string model = string.IsNullOrEmpty(_lastState.ModelName) ? "Yamaha" : _lastState.ModelName;
                string name = model.StartsWith("Yamaha", StringComparison.OrdinalIgnoreCase) ? model : ("Yamaha " + model);
                tip = _lastState.IsPoweredOn
                    ? (name + " • " + _lastState.FormatVolumeDisplay())
                    : (name + " • Czuwanie");
            }

            if (tip.Length > 63) tip = tip.Substring(0, 63);
            _notifyIcon.Text = tip;
        }

        private void ShowManualIpDialog()
        {
            var theme = WindowsTheme.ReadCurrent();
            var dlg = new Window
            {
                Title = "Adres IP amplitunera Yamaha",
                Width = 340,
                Height = 165,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.SingleBorderWindow,
                Topmost = true,
                FontFamily = WindowsTheme.UiFont,
                Background = theme.IsDark
                    ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x20, 0x20, 0x20))
                    : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF3, 0xF3, 0xF3))
            };

            dlg.SourceInitialized += (s, e) =>
            {
                var src = PresentationSource.FromVisual(dlg) as HwndSource;
                if (src != null)
                {
                    int darkVal = theme.IsDark ? 1 : 0;
                    NativeMethods.DwmSetWindowAttribute(src.Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkVal, sizeof(int));
                }
            };

            var stack = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
            var lbl = new TextBlock
            {
                Text = "Wpisz lokalny adres IPv4 amplitunera (np. 192.168.1.50):",
                Foreground = theme.TextPrimaryBrush,
                FontSize = 12.5,
                Margin = new Thickness(0, 0, 0, 8)
            };
            var box = new System.Windows.Controls.TextBox
            {
                Text = _client.IpAddress ?? "",
                FontSize = 13,
                Padding = new Thickness(8, 5, 8, 5),
                Background = theme.IsDark
                    ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2D, 0x2D, 0x2D))
                    : System.Windows.Media.Brushes.White,
                Foreground = theme.TextPrimaryBrush,
                CaretBrush = theme.TextPrimaryBrush,
                BorderBrush = theme.ControlBorderBrush
            };

            var btnRow = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                Margin = new Thickness(0, 14, 0, 0)
            };

            var btnCancel = new System.Windows.Controls.Button
            {
                Content = "Anuluj",
                Width = 84,
                Height = 30,
                Margin = new Thickness(0, 0, 8, 0),
                IsCancel = true
            };
            var btnOk = new System.Windows.Controls.Button
            {
                Content = "Połącz",
                Width = 84,
                Height = 30,
                IsDefault = true
            };
            btnOk.Click += (s, e) =>
            {
                string entered = (box.Text ?? "").Trim();
                if (!AppConfig.IsPrivateLanIpv4(entered))
                {
                    System.Windows.MessageBox.Show(
                        "Dozwolone są wyłącznie lokalne adresy sieci LAN (192.168.x.x, 10.x.x.x, 172.16-31.x.x).",
                        "Yamaha Flyout",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }
                dlg.DialogResult = true;
                dlg.Close();
            };

            btnRow.Children.Add(btnCancel);
            btnRow.Children.Add(btnOk);
            stack.Children.Add(lbl);
            stack.Children.Add(box);
            stack.Children.Add(btnRow);
            dlg.Content = stack;

            box.SelectAll();
            box.Focus();

            if (dlg.ShowDialog() == true)
            {
                string ip = (box.Text ?? "").Trim();
                var ignored = ConnectManualIpAsync(ip);
            }
        }

        private async Task ConnectManualIpAsync(string ip)
        {
            DiscoveredDevice probed = await _client.ProbeAsync(ip);
            string proto = probed != null ? probed.Protocol : "musiccast";
            string model = probed != null ? probed.ModelName : "";

            _client.Configure(ip, proto, model);
            _config.DeviceIp = ip;
            _config.Protocol = proto;
            if (!string.IsNullOrEmpty(model)) _config.DeviceName = model;
            _config.Save();

            YamahaState st = await _client.FetchStateAsync(true);
            OnStateUpdated(st);
            _flyout.ApplyExternalState(st);
        }

        private void ApplyMenuTheme(bool isDark)
        {
            _menu.Renderer = new FluentMenuRenderer(isDark);
            _menu.BackColor = isDark ? System.Drawing.Color.FromArgb(44, 44, 44) : System.Drawing.Color.FromArgb(249, 249, 249);
            _menu.ForeColor = isDark ? System.Drawing.Color.FromArgb(243, 243, 243) : System.Drawing.Color.FromArgb(26, 26, 26);

            foreach (ToolStripItem item in _menu.Items)
            {
                item.ForeColor = _menu.ForeColor;
            }
        }

        private void ShutdownApplication()
        {
            Dispose();
            System.Windows.Application.Current.Shutdown();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _bgPollTimer.Stop();
            _promoteTimer.Stop();
            _flyout.PrepareShutdown();
            _flyout.Close();

            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
            if (_currentIcon != null) _currentIcon.Dispose();
        }
    }

    internal sealed class FluentMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly bool _isDark;

        public FluentMenuRenderer(bool isDark)
            : base(new FluentMenuColorTable(isDark))
        {
            _isDark = isDark;
            RoundedEdges = false;
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Enabled) return;
            if (e.Item.Selected)
            {
                var rc = new System.Drawing.Rectangle(4, 2, e.Item.Bounds.Width - 8, e.Item.Bounds.Height - 4);
                System.Drawing.Color hover = _isDark
                    ? System.Drawing.Color.FromArgb(62, 62, 62)
                    : System.Drawing.Color.FromArgb(234, 234, 234);

                using (var path = CreateRoundedRect(rc, 4))
                using (var brush = new SolidBrush(hover))
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.FillPath(brush, path);
                }
            }
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            System.Drawing.Color line = _isDark
                ? System.Drawing.Color.FromArgb(68, 68, 68)
                : System.Drawing.Color.FromArgb(224, 224, 224);
            int y = e.Item.Height / 2;
            using (var pen = new System.Drawing.Pen(line, 1f))
            {
                e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled
                ? (_isDark ? System.Drawing.Color.FromArgb(128, 128, 128) : System.Drawing.Color.FromArgb(150, 150, 150))
                : (_isDark ? System.Drawing.Color.FromArgb(245, 245, 245) : System.Drawing.Color.FromArgb(24, 24, 24));
            base.OnRenderItemText(e);
        }

        private static GraphicsPath CreateRoundedRect(System.Drawing.Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class FluentMenuColorTable : ProfessionalColorTable
    {
        private readonly bool _isDark;
        public FluentMenuColorTable(bool isDark) { _isDark = isDark; }

        public override System.Drawing.Color ToolStripDropDownBackground
        {
            get { return _isDark ? System.Drawing.Color.FromArgb(44, 44, 44) : System.Drawing.Color.FromArgb(249, 249, 249); }
        }
        public override System.Drawing.Color MenuBorder
        {
            get { return _isDark ? System.Drawing.Color.FromArgb(72, 72, 72) : System.Drawing.Color.FromArgb(214, 214, 214); }
        }
        public override System.Drawing.Color MenuItemBorder
        {
            get { return System.Drawing.Color.Transparent; }
        }
        public override System.Drawing.Color ImageMarginGradientBegin { get { return ToolStripDropDownBackground; } }
        public override System.Drawing.Color ImageMarginGradientMiddle { get { return ToolStripDropDownBackground; } }
        public override System.Drawing.Color ImageMarginGradientEnd { get { return ToolStripDropDownBackground; } }
    }
}
