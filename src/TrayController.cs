using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace YamahaFlyout
{
    /// <summary>
    /// Ultra-lightweight WinForms ApplicationContext hosting only the tray icon at idle.
    /// The dual-card flyout UI is lazily initialized on first open, and ZERO timers poll in the background.
    /// </summary>
    internal sealed class TrayController : ApplicationContext
    {
        private readonly AppConfig _config;
        private readonly YamahaClient _client;
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _menu;
        private readonly Control _uiInvoker;

        private readonly ToolStripMenuItem _miPower;
        private readonly ToolStripMenuItem _miMute;
        private readonly ToolStripMenuItem _miAutoStart;

        private FlyoutController _flyout;
        private Timer _promoteTimer;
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

            // Hidden lightweight message-only handle for marshaling second-instance signals onto UI thread
            _uiInvoker = new Control();
            IntPtr dummy = _uiInvoker.Handle;

            _lastLightTaskbar = WindowsTheme.ReadSystemUsesLightTheme();

            _menu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                ShowCheckMargin = true,
                Padding = new Padding(2, 4, 2, 4),
                Font = new Font(WindowsTheme.UiFontName, 9.5f, FontStyle.Regular)
            };

            var miOpen = new ToolStripMenuItem("Otwórz sterowanie Yamaha");
            miOpen.Font = new Font(_menu.Font, FontStyle.Bold);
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
            _miAutoStart.Click += (s, e) => AppConfig.SetAutoStart(_miAutoStart.Checked, _exePath);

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
            _menu.Opened += (s, e) =>
            {
                if (_flyout != null) _flyout.SetMenuOpen(true);
                if (_menu.IsHandleCreated)
                {
                    int corner = NativeMethods.DWMWCP_ROUND;
                    NativeMethods.DwmSetWindowAttribute(_menu.Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
                }
            };
            _menu.Closed += (s, e) =>
            {
                if (_flyout != null) _flyout.SetMenuOpen(false);
            };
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

            // One-time taskbar pinning next to "^" (timer stops & disposes once done)
            if (!string.Equals(_config.LastPromotedExePath, _exePath, StringComparison.OrdinalIgnoreCase))
            {
                _promoteAttempts = 0;
                _promoteTimer = new Timer { Interval = 350 };
                _promoteTimer.Tick += OnPromoteTimerTick;
                _promoteTimer.Start();
            }

            var startup = StartupConnectAsync(showOnStart);
        }

        private FlyoutController EnsureFlyout()
        {
            if (_flyout == null)
            {
                _flyout = new FlyoutController(
                    _client,
                    _config,
                    () => { var ignored = DiscoverReceiverAsync(true); },
                    OnStateUpdated,
                    OpenMenuAtPoint);
                _flyout.ApplyExternalState(_lastState);
                _flyout.SetDiscovering(_isDiscovering);
            }
            return _flyout;
        }

        public void ShowFlyoutFromSecondInstance()
        {
            if (_disposed || !_uiInvoker.IsHandleCreated) return;
            try
            {
                _uiInvoker.BeginInvoke(new Action(() => ToggleFlyout(true)));
            }
            catch { }
        }

        private void OpenMenuAtPoint(Point screenPoint)
        {
            if (_flyout != null) _flyout.SetMenuOpen(true);
            _menu.Show(screenPoint, ToolStripDropDownDirection.AboveLeft);
        }

        private async Task StartupConnectAsync(bool showOnStart)
        {
            if (showOnStart)
            {
                EnsureFlyout().ShowFlyout();
            }

            if (!string.IsNullOrEmpty(_config.DeviceIp))
            {
                YamahaState st = await _client.FetchStateAsync(false);
                if (st.Connected)
                {
                    OnStateUpdated(st);
                    if (_flyout != null) _flyout.ApplyExternalState(st);
                    if (!showOnStart) NativeMethods.TrimMemory();
                    return;
                }
            }

            await DiscoverReceiverAsync(false);
            if (!showOnStart) NativeMethods.TrimMemory();
        }

        private async Task DiscoverReceiverAsync(bool notifyIfMissing)
        {
            if (_isDiscovering || _disposed) return;
            _isDiscovering = true;
            if (_flyout != null) _flyout.SetDiscovering(true);
            UpdateTrayTooltip();

            try
            {
                DiscoveredDevice found = await _client.DiscoverAsync(2600);
                if (found != null)
                {
                    _client.Configure(found.IpAddress, found.Protocol, found.ModelName);
                    _config.DeviceIp = found.IpAddress;
                    _config.DeviceName = found.ModelName;
                    _config.Protocol = found.Protocol;
                    _config.Save();

                    YamahaState st = await _client.FetchStateAsync(_flyout != null && _flyout.IsVisible);
                    OnStateUpdated(st);
                    if (_flyout != null) _flyout.ApplyExternalState(st);
                }
                else
                {
                    _lastState.Connected = false;
                    OnStateUpdated(_lastState);
                    if (_flyout != null) _flyout.ApplyExternalState(_lastState);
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
                if (_flyout != null) _flyout.SetDiscovering(false);
                UpdateTrayTooltip();
            }
        }

        private async Task QuickTogglePowerAsync()
        {
            if (!_lastState.Connected) return;
            await _client.SetPowerAsync(!_lastState.IsPoweredOn);
            await Task.Delay(320);
            YamahaState st = await _client.FetchStateAsync(false);
            OnStateUpdated(st);
            if (_flyout != null) _flyout.ApplyExternalState(st);
        }

        private async Task QuickToggleMuteAsync()
        {
            if (!_lastState.Connected || !_lastState.IsPoweredOn) return;
            await _client.SetMuteAsync(!_lastState.IsMuted);
            await Task.Delay(180);
            YamahaState st = await _client.FetchStateAsync(false);
            OnStateUpdated(st);
            if (_flyout != null) _flyout.ApplyExternalState(st);
        }

        private void OnTrayMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleFlyout(false);
            }
        }

        private void ToggleFlyout(bool forceOpen)
        {
            FlyoutController fly = EnsureFlyout();
            if (fly.IsVisible)
            {
                if (!forceOpen) fly.HideFlyout();
                return;
            }
            if (!forceOpen && fly.WasJustDeactivated()) return;
            fly.ShowFlyout();
        }

        private void OnStateUpdated(YamahaState state)
        {
            if (state == null || _disposed) return;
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

            if (iconChanged) UpdateTrayIconGraphic();
            UpdateTrayTooltip();
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_disposed || !_uiInvoker.IsHandleCreated) return;
            try
            {
                _uiInvoker.BeginInvoke(new Action(() =>
                {
                    bool light = WindowsTheme.ReadSystemUsesLightTheme();
                    if (light != _lastLightTaskbar)
                    {
                        _lastLightTaskbar = light;
                        UpdateTrayIconGraphic();
                        ApplyMenuTheme(!light);
                    }
                    if (_flyout != null) _flyout.RefreshSystemTheme();
                }));
            }
            catch { }
        }

        private void OnPromoteTimerTick(object sender, EventArgs e)
        {
            _promoteAttempts++;
            bool ok = NativeMethods.TryPromoteTrayIconToTaskbar(_exePath, "Yamaha");
            if (ok || _promoteAttempts >= 20)
            {
                _promoteTimer.Stop();
                _promoteTimer.Dispose();
                _promoteTimer = null;
                if (ok)
                {
                    _config.LastPromotedExePath = _exePath;
                    _config.Save();
                }
                NativeMethods.TrimMemory();
            }
        }

        private void ForcePromoteToTaskbar()
        {
            if (NativeMethods.TryPromoteTrayIconToTaskbar(_exePath, "Yamaha"))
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
            WindowsTheme theme = WindowsTheme.ReadCurrent();
            using (var dlg = new Form())
            {
                dlg.Text = "Adres IP amplitunera Yamaha";
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.StartPosition = FormStartPosition.CenterScreen;
                dlg.TopMost = true;
                dlg.ClientSize = new Size(340, 128);
                dlg.Font = new Font(WindowsTheme.UiFontName, 9.5f, FontStyle.Regular);
                dlg.BackColor = theme.IsDark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
                dlg.ForeColor = theme.IsDark ? Color.White : Color.FromArgb(26, 26, 26);

                dlg.HandleCreated += (s, e) =>
                {
                    int darkVal = theme.IsDark ? 1 : 0;
                    NativeMethods.DwmSetWindowAttribute(dlg.Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkVal, sizeof(int));
                };

                var lbl = new Label
                {
                    Text = "Wpisz lokalny adres IPv4 amplitunera (np. 192.168.1.50):",
                    Location = new Point(16, 14),
                    AutoSize = true
                };
                var box = new TextBox
                {
                    Text = _client.IpAddress ?? "",
                    Location = new Point(16, 40),
                    Width = 308,
                    BackColor = theme.IsDark ? Color.FromArgb(46, 46, 46) : Color.White,
                    ForeColor = dlg.ForeColor,
                    BorderStyle = BorderStyle.FixedSingle
                };

                var btnCancel = new Button
                {
                    Text = "Anuluj",
                    DialogResult = DialogResult.Cancel,
                    Location = new Point(156, 82),
                    Size = new Size(80, 30),
                    FlatStyle = FlatStyle.Flat
                };
                var btnOk = new Button
                {
                    Text = "Połącz",
                    Location = new Point(244, 82),
                    Size = new Size(80, 30),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = theme.Accent,
                    ForeColor = theme.TextOnAccent
                };
                btnOk.FlatAppearance.BorderSize = 0;
                btnCancel.FlatAppearance.BorderColor = theme.IsDark ? Color.FromArgb(72, 72, 72) : Color.FromArgb(200, 200, 200);

                btnOk.Click += (s, e) =>
                {
                    string entered = (box.Text ?? "").Trim();
                    if (!AppConfig.IsPrivateLanIpv4(entered))
                    {
                        MessageBox.Show(
                            "Dozwolone są wyłącznie lokalne adresy sieci LAN (192.168.x.x, 10.x.x.x, 172.16-31.x.x).",
                            "Yamaha Flyout",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        return;
                    }
                    dlg.DialogResult = DialogResult.OK;
                    dlg.Close();
                };

                dlg.AcceptButton = btnOk;
                dlg.CancelButton = btnCancel;
                dlg.Controls.Add(lbl);
                dlg.Controls.Add(box);
                dlg.Controls.Add(btnCancel);
                dlg.Controls.Add(btnOk);

                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    var ignored = ConnectManualIpAsync((box.Text ?? "").Trim());
                }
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

            YamahaState st = await _client.FetchStateAsync(_flyout != null && _flyout.IsVisible);
            OnStateUpdated(st);
            if (_flyout != null) _flyout.ApplyExternalState(st);
        }

        private void ApplyMenuTheme(bool isDark)
        {
            _menu.Renderer = new FluentMenuRenderer(isDark);
            _menu.BackColor = isDark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249);
            _menu.ForeColor = isDark ? Color.FromArgb(243, 243, 243) : Color.FromArgb(26, 26, 26);

            foreach (ToolStripItem item in _menu.Items)
            {
                item.ForeColor = _menu.ForeColor;
            }
        }

        private void ShutdownApplication()
        {
            Cleanup();
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Cleanup();
            base.Dispose(disposing);
        }

        private void Cleanup()
        {
            if (_disposed) return;
            _disposed = true;

            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            if (_promoteTimer != null)
            {
                _promoteTimer.Stop();
                _promoteTimer.Dispose();
                _promoteTimer = null;
            }
            if (_flyout != null)
            {
                _flyout.Dispose();
                _flyout = null;
            }
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
            _uiInvoker.Dispose();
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
                var rc = new Rectangle(4, 2, e.Item.Bounds.Width - 8, e.Item.Bounds.Height - 4);
                Color hover = _isDark ? Color.FromArgb(62, 62, 62) : Color.FromArgb(234, 234, 234);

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
            Color line = _isDark ? Color.FromArgb(68, 68, 68) : Color.FromArgb(224, 224, 224);
            int y = e.Item.Height / 2;
            using (var pen = new Pen(line, 1f))
            {
                e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled
                ? (_isDark ? Color.FromArgb(128, 128, 128) : Color.FromArgb(150, 150, 150))
                : (_isDark ? Color.FromArgb(245, 245, 245) : Color.FromArgb(24, 24, 24));
            base.OnRenderItemText(e);
        }

        private static GraphicsPath CreateRoundedRect(Rectangle r, int radius)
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

        public override Color ToolStripDropDownBackground
        {
            get { return _isDark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249); }
        }
        public override Color MenuBorder
        {
            get { return _isDark ? Color.FromArgb(72, 72, 72) : Color.FromArgb(214, 214, 214); }
        }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color ImageMarginGradientBegin { get { return ToolStripDropDownBackground; } }
        public override Color ImageMarginGradientMiddle { get { return ToolStripDropDownBackground; } }
        public override Color ImageMarginGradientEnd { get { return ToolStripDropDownBackground; } }
    }
}
