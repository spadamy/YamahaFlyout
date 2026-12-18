using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace YamahaFlyout
{
    /// <summary>
    /// Ultra-lightweight WinForms ApplicationContext hosting only the tray icon at idle.
    /// Both the dual-card flyout UI and the Windows 11 Acrylic context menu are lazily created on demand.
    /// </summary>
    internal sealed class TrayController : ApplicationContext
    {
        private readonly AppConfig _config;
        private readonly YamahaClient _client;
        private readonly NotifyIcon _notifyIcon;
        private readonly Control _uiInvoker;

        private FlyoutController _flyout;
        private FluentContextMenu _contextMenu;
        private Timer _promoteTimer;
        private int _promoteAttempts;

        private Icon _currentIcon;
        private YamahaState _lastState = new YamahaState();
        private bool _lastLightTaskbar;
        private bool _isDiscovering;
        private bool _disposed;

        private readonly string _exePath;

        public TrayController(bool showOnStart, bool showMenuOnStart)
        {
            _exePath = Process.GetCurrentProcess().MainModule.FileName;
            _config = AppConfig.Load();
            _client = new YamahaClient();
            _client.Configure(_config.DeviceIp, _config.Protocol, _config.DeviceName);

            _uiInvoker = new Control();
            IntPtr dummy = _uiInvoker.Handle;

            _lastLightTaskbar = WindowsTheme.ReadSystemUsesLightTheme();
            _currentIcon = BuildTrayIcon(_lastLightTaskbar, true, false, true);

            _notifyIcon = new NotifyIcon
            {
                Icon = _currentIcon,
                Text = "Yamaha Flyout",
                Visible = true
            };
            _notifyIcon.MouseUp += OnTrayMouseUp;

            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            if (!string.Equals(_config.LastPromotedExePath, _exePath, StringComparison.OrdinalIgnoreCase))
            {
                _promoteAttempts = 0;
                _promoteTimer = new Timer { Interval = 350 };
                _promoteTimer.Tick += OnPromoteTimerTick;
                _promoteTimer.Start();
            }

            var startup = StartupConnectAsync(showOnStart, showMenuOnStart);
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

        private FluentContextMenu EnsureContextMenu()
        {
            if (_contextMenu == null)
            {
                _contextMenu = new FluentContextMenu();
                _contextMenu.MenuClosed += () =>
                {
                    if (_flyout != null) _flyout.SetMenuOpen(false);
                    if (_flyout == null || !_flyout.IsVisible)
                    {
                        NativeMethods.TrimMemory();
                    }
                };
            }
            return _contextMenu;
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

        private List<FluentMenuItem> BuildMenuItems()
        {
            bool connected = _lastState.Connected;
            bool powerOn = connected && _lastState.IsPoweredOn;
            bool muted = powerOn && _lastState.IsMuted;
            bool autoStart = AppConfig.IsAutoStartEnabled();

            var list = new List<FluentMenuItem>();

            list.Add(new FluentMenuItem
            {
                Text = "Otwórz sterowanie Yamaha",
                UseAppLogo = true,
                OnClick = () => ToggleFlyout(true)
            });

            list.Add(new FluentMenuItem
            {
                Text = powerOn ? "Przełącz w czuwanie" : "Włącz amplituner",
                Glyph = "\uE7E8",
                ShortcutText = "P",
                IsEnabled = connected,
                IsAccentIcon = powerOn,
                OnClick = () => { var ignored = QuickTogglePowerAsync(); }
            });

            list.Add(new FluentMenuItem
            {
                Text = muted ? "Odcisz dźwięk" : "Wycisz dźwięk",
                Glyph = muted ? "\uE74F" : "\uE767",
                ShortcutText = "M",
                IsEnabled = powerOn,
                IsAccentIcon = muted,
                OnClick = () => { var ignored = QuickToggleMuteAsync(); }
            });

            list.Add(FluentMenuItem.Separator());

            list.Add(new FluentMenuItem
            {
                Text = "Wykryj amplituner w sieci",
                Glyph = "\uE72C",
                OnClick = () => { var ignored = DiscoverReceiverAsync(true); }
            });

            list.Add(new FluentMenuItem
            {
                Text = "Ustaw adres IP ręcznie...",
                Glyph = "\uE839",
                OnClick = () => ShowManualIpDialog()
            });

            list.Add(new FluentMenuItem
            {
                Text = "Przypnij ikonę obok strzałki",
                Glyph = "\uE718",
                OnClick = () => ForcePromoteToTaskbar()
            });

            list.Add(new FluentMenuItem
            {
                Text = "Uruchamiaj z systemem Windows",
                Glyph = autoStart ? "\uE73E" : "\uE739",
                IsAccentIcon = autoStart,
                OnClick = () => AppConfig.SetAutoStart(!autoStart, _exePath)
            });

            list.Add(FluentMenuItem.Separator());

            list.Add(new FluentMenuItem
            {
                Text = "Zakończ",
                Glyph = "\uE8BB",
                OnClick = () => ShutdownApplication()
            });

            return list;
        }

        private void OpenMenuAtPoint(Point screenPoint)
        {
            if (_flyout != null) _flyout.SetMenuOpen(true);
            EnsureContextMenu().ShowAt(screenPoint, BuildMenuItems());
        }

        private async Task StartupConnectAsync(bool showOnStart, bool showMenuOnStart)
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
                    if (showMenuOnStart)
                    {
                        Rectangle work = Screen.PrimaryScreen.WorkingArea;
                        OpenMenuAtPoint(new Point(work.Right - 20, work.Bottom - 8));
                        return;
                    }
                    if (!showOnStart) NativeMethods.TrimMemory();
                    return;
                }
            }

            await DiscoverReceiverAsync(false);
            if (showMenuOnStart)
            {
                Rectangle work = Screen.PrimaryScreen.WorkingArea;
                OpenMenuAtPoint(new Point(work.Right - 20, work.Bottom - 8));
                return;
            }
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
                if (_contextMenu != null && _contextMenu.Visible) _contextMenu.CloseMenu();
                ToggleFlyout(false);
            }
            else if (e.Button == MouseButtons.Right)
            {
                if (_flyout != null && _flyout.IsVisible) _flyout.HideFlyout();
                OpenMenuAtPoint(Cursor.Position);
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
            if (_contextMenu != null)
            {
                _contextMenu.Dispose();
                _contextMenu = null;
            }
            if (_flyout != null)
            {
                _flyout.Dispose();
                _flyout = null;
            }
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _uiInvoker.Dispose();
            if (_currentIcon != null) _currentIcon.Dispose();
        }
    }
}
