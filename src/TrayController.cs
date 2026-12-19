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
    /// Supports any network-controllable audio device (Yamaha MusicCast/XML, Denon/Marantz,
    /// Sonos, Samsung/LG/Sony/WiiM/JBL/Bose/KEF UPnP MediaRenderers) with lazy UI & zero idle polling.
    /// </summary>
    internal sealed class TrayController : ApplicationContext
    {
        private readonly AppConfig _config;
        private readonly NetworkAudioClient _client;
        private readonly NotifyIcon _notifyIcon;
        private readonly Control _uiInvoker;

        private FlyoutController _flyout;
        private FluentContextMenu _contextMenu;
        private Timer _promoteTimer;
        private Timer _menuTrimTimer;
        private Timer _bgSyncTimer;
        private int _promoteAttempts;

        private Icon _currentIcon;
        private AudioState _lastState = new AudioState();
        private List<AudioDevice> _discoveredDevices = new List<AudioDevice>();
        private bool _lastLightTaskbar;
        private bool _isDiscovering;
        private bool _bgSyncInFlight;
        private DateTime _lastHoverRefreshUtc = DateTime.MinValue;
        private bool _disposed;

        private readonly string _exePath;

        public TrayController(bool showOnStart, bool showMenuOnStart)
        {
            _exePath = Process.GetCurrentProcess().MainModule.FileName;
            _config = AppConfig.Load();
            _client = new NetworkAudioClient();
            _client.ConfigureFromConfig(_config);

            if (!string.IsNullOrEmpty(_config.DeviceIp))
            {
                _discoveredDevices.Add(_client.ActiveDevice);
            }

            _uiInvoker = new Control();
            IntPtr dummy = _uiInvoker.Handle;

            _lastLightTaskbar = WindowsTheme.ReadSystemUsesLightTheme();
            _currentIcon = BuildTrayIcon(_lastLightTaskbar, true, false, true);

            _notifyIcon = new NotifyIcon
            {
                Icon = _currentIcon,
                Text = "Sterowanie audio w sieci",
                Visible = true
            };
            _notifyIcon.MouseUp += OnTrayMouseUp;
            _notifyIcon.MouseMove += OnTrayMouseMove;

            _bgSyncTimer = new Timer { Interval = 25000 };
            _bgSyncTimer.Tick += (s, e) =>
            {
                if (_disposed || _isDiscovering || _bgSyncInFlight) return;
                if (_flyout != null && _flyout.IsVisible) return;
                if (_contextMenu != null && _contextMenu.Visible) return;
                if (string.IsNullOrEmpty(_client.IpAddress)) return;
                var ignored = BackgroundRefreshTrayStateAsync();
            };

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
                    () => { var ignored = DiscoverDevicesAsync(true, false); },
                    OnStateUpdated,
                    OpenMenuAtPoint,
                    OpenInputMenuAtPoint);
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
                        ScheduleIdleTrim();
                    }
                };
            }
            return _contextMenu;
        }

        private void ScheduleIdleTrim()
        {
            if (_menuTrimTimer == null)
            {
                _menuTrimTimer = new Timer { Interval = 450 };
                _menuTrimTimer.Tick += (s, e) =>
                {
                    _menuTrimTimer.Stop();
                    if ((_flyout == null || !_flyout.IsVisible) && (_contextMenu == null || !_contextMenu.Visible))
                    {
                        NativeMethods.TrimMemory();
                    }
                };
            }
            _menuTrimTimer.Stop();
            _menuTrimTimer.Start();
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
            bool supportsPower = connected && _lastState.SupportsPower;
            bool muted = powerOn && _lastState.IsMuted;
            bool autoStart = AppConfig.IsAutoStartEnabled();
            AudioDevice active = _client.ActiveDevice;

            var list = new List<FluentMenuItem>();

            list.Add(new FluentMenuItem
            {
                Text = "Otwórz panel sterowania",
                UseAppLogo = true,
                OnClick = () => ToggleFlyout(true)
            });

            if (supportsPower)
            {
                list.Add(new FluentMenuItem
                {
                    Text = powerOn ? "Przełącz w czuwanie" : "Włącz urządzenie",
                    Glyph = "\uE7E8",
                    ShortcutText = "P",
                    IsEnabled = true,
                    IsAccentIcon = powerOn,
                    OnClick = () => { var ignored = QuickTogglePowerAsync(); }
                });
            }

            list.Add(new FluentMenuItem
            {
                Text = muted ? "Odcisz dźwięk" : "Wycisz dźwięk",
                Glyph = muted ? "\uE74F" : "\uE767",
                ShortcutText = "M",
                IsEnabled = powerOn,
                IsAccentIcon = muted,
                OnClick = () => { var ignored = QuickToggleMuteAsync(); }
            });

            // Discovered network audio devices switcher (when multiple devices exist or after discovery)
            if (_discoveredDevices.Count > 0)
            {
                list.Add(FluentMenuItem.Separator());
                int maxShow = Math.Min(6, _discoveredDevices.Count);
                for (int i = 0; i < maxShow; i++)
                {
                    AudioDevice dev = _discoveredDevices[i];
                    bool isCurrent = string.Equals(dev.UniqueKey, active.UniqueKey, StringComparison.OrdinalIgnoreCase);
                    AudioDevice captured = dev;
                    list.Add(new FluentMenuItem
                    {
                        Text = dev.DisplayName,
                        Glyph = isCurrent ? "\uE73E" : "\uE7F5",
                        ShortcutText = dev.ProtocolLabel,
                        IsAccentIcon = isCurrent,
                        OnClick = () => { var ignored = SelectDeviceAsync(captured); }
                    });
                }
            }

            list.Add(FluentMenuItem.Separator());

            list.Add(new FluentMenuItem
            {
                Text = "Wykryj urządzenia audio w sieci",
                Glyph = "\uE72C",
                OnClick = () => { var ignored = DiscoverDevicesAsync(true, true); }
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
            if (_menuTrimTimer != null) _menuTrimTimer.Stop();
            if (_flyout != null) _flyout.SetMenuOpen(true);
            EnsureContextMenu().ShowAt(screenPoint, BuildMenuItems());
        }

        private async void OpenInputMenuAtPoint(Point screenPoint)
        {
            if (_disposed || !_lastState.Connected || !_lastState.IsPoweredOn || !_lastState.SupportsInputSwitch) return;
            if (_menuTrimTimer != null) _menuTrimTimer.Stop();
            if (_flyout != null) _flyout.SetMenuOpen(true);

            List<AudioInputOption> inputs = _client.GetCachedInputs();
            if (inputs.Count == 0)
            {
                inputs = await _client.FetchInputsAsync(true);
                if (_disposed || _flyout == null || !_flyout.IsVisible)
                {
                    if (_flyout != null) _flyout.SetMenuOpen(false);
                    return;
                }
            }
            else
            {
                // Silently refresh cache if stale (> 90s) in background for next open
                var ignored = _client.FetchInputsAsync(false);
            }

            if (inputs.Count == 0)
            {
                if (_flyout != null) _flyout.SetMenuOpen(false);
                return;
            }

            int activeIndex;
            List<FluentMenuItem> items = BuildInputMenuItems(inputs, out activeIndex);
            EnsureContextMenu().ShowAt(screenPoint, items, 286, activeIndex);
        }

        private List<FluentMenuItem> BuildInputMenuItems(List<AudioInputOption> inputs, out int activeItemIndex)
        {
            var items = new List<FluentMenuItem>();
            activeItemIndex = -1;

            string currentId = (_lastState.ActiveInput ?? "").Trim();
            bool hasPhysical = false;
            bool separatorAdded = false;

            for (int i = 0; i < inputs.Count; i++)
            {
                AudioInputOption opt = inputs[i];
                if (!opt.IsStreaming) hasPhysical = true;
                if (opt.IsStreaming && hasPhysical && !separatorAdded)
                {
                    items.Add(FluentMenuItem.Separator());
                    separatorAdded = true;
                }

                bool isCurrent = string.Equals(opt.Id, currentId, StringComparison.OrdinalIgnoreCase);
                if (isCurrent) activeItemIndex = items.Count;

                AudioInputOption captured = opt;
                items.Add(new FluentMenuItem
                {
                    Text = opt.DefaultLabel,
                    ShortcutText = opt.CustomName ?? "",
                    Glyph = isCurrent ? "\uE73E" : GetInputCategoryGlyph(opt),
                    IsAccentIcon = isCurrent,
                    OnClick = () =>
                    {
                        if (_flyout != null)
                        {
                            _flyout.BringToForegroundAfterMenu();
                            var ignored = _flyout.SelectInputAsync(captured);
                        }
                    }
                });
            }

            return items;
        }

        private static string GetInputCategoryGlyph(AudioInputOption opt)
        {
            string id = (opt.Id ?? "").Trim().ToLowerInvariant();
            if (id.StartsWith("hdmi", StringComparison.Ordinal) || id == "tv" || id == "earc" || id == "arc" ||
                id == "bd" || id == "dvd" || id == "game" || id.StartsWith("game", StringComparison.Ordinal) ||
                id == "mplay" || id == "sat/cbl" || id == "cbl/sat")
            {
                return "\uE7F4"; // TVMonitor
            }
            if (id == "bluetooth" || id == "bt") return "\uE702"; // Bluetooth
            if (id == "usb") return "\uE88E"; // USB
            if (opt.IsStreaming) return "\uE774"; // Globe / Network streaming
            return "\uE7F5"; // Speakers / Audio input
        }

        private void OnTrayMouseMove(object sender, MouseEventArgs e)
        {
            if (_disposed || _isDiscovering || _bgSyncInFlight) return;
            if (_flyout != null && _flyout.IsVisible) return;
            if (string.IsNullOrEmpty(_client.IpAddress)) return;
            if ((DateTime.UtcNow - _lastHoverRefreshUtc).TotalSeconds < 4.0) return;

            _lastHoverRefreshUtc = DateTime.UtcNow;
            var ignored = BackgroundRefreshTrayStateAsync();
        }

        private async Task BackgroundRefreshTrayStateAsync()
        {
            if (_bgSyncInFlight || _disposed || _isDiscovering) return;
            _bgSyncInFlight = true;
            try
            {
                AudioState st = await _client.FetchStateAsync(false);
                if (_disposed) return;
                OnStateUpdated(st);
                if (_flyout != null && _flyout.IsVisible)
                {
                    _flyout.ApplyExternalState(st);
                }
                else if ((_contextMenu == null || !_contextMenu.Visible) && Environment.WorkingSet > 6L * 1024L * 1024L)
                {
                    ScheduleIdleTrim();
                }
            }
            catch { }
            finally
            {
                _bgSyncInFlight = false;
            }
        }

        private async Task StartupConnectAsync(bool showOnStart, bool showMenuOnStart)
        {
            if (showOnStart)
            {
                EnsureFlyout().ShowFlyout();
            }

            if (!string.IsNullOrEmpty(_config.DeviceIp))
            {
                AudioState st = await _client.FetchStateAsync(false);
                if (st.Connected)
                {
                    OnStateUpdated(st);
                    if (_flyout != null) _flyout.ApplyExternalState(st);
                    if (!_disposed && _bgSyncTimer != null) _bgSyncTimer.Start();
                    if (showMenuOnStart)
                    {
                        Rectangle work = Screen.PrimaryScreen.WorkingArea;
                        OpenMenuAtPoint(new Point(work.Right - 20, work.Bottom - 8));
                        return;
                    }
                    if (!showOnStart) ScheduleIdleTrim();
                    return;
                }
            }

            await DiscoverDevicesAsync(false, false);
            if (!_disposed && _bgSyncTimer != null) _bgSyncTimer.Start();
            if (showMenuOnStart)
            {
                Rectangle work = Screen.PrimaryScreen.WorkingArea;
                OpenMenuAtPoint(new Point(work.Right - 20, work.Bottom - 8));
                return;
            }
            if (!showOnStart) ScheduleIdleTrim();
        }

        private async Task DiscoverDevicesAsync(bool notifyUser, bool keepCurrentIfStillPresent)
        {
            if (_isDiscovering || _disposed) return;
            _isDiscovering = true;
            if (_flyout != null) _flyout.SetDiscovering(true);
            UpdateTrayTooltip();

            try
            {
                List<AudioDevice> found = await _client.DiscoverAllAsync(2200);
                if (found != null && found.Count > 0)
                {
                    _discoveredDevices = found;

                    AudioDevice current = _client.ActiveDevice;
                    AudioDevice chosen = null;

                    if (keepCurrentIfStillPresent && !string.IsNullOrEmpty(current.IpAddress))
                    {
                        for (int i = 0; i < found.Count; i++)
                        {
                            if (string.Equals(found[i].IpAddress, current.IpAddress, StringComparison.OrdinalIgnoreCase))
                            {
                                chosen = found[i];
                                break;
                            }
                        }
                    }

                    if (chosen == null) chosen = found[0];
                    await SelectDeviceAsync(chosen);

                    if (notifyUser && found.Count > 1)
                    {
                        _notifyIcon.ShowBalloonTip(
                            2500,
                            "Wykryto urządzenia audio",
                            "Znaleziono " + found.Count + " urządzeń w sieci (aktywne: " + chosen.DisplayName + "). Możesz je przełączać w menu opcji.",
                            ToolTipIcon.Info);
                    }
                }
                else
                {
                    _lastState.Connected = false;
                    OnStateUpdated(_lastState);
                    if (_flyout != null) _flyout.ApplyExternalState(_lastState);
                    if (notifyUser)
                    {
                        _notifyIcon.ShowBalloonTip(
                            3000,
                            "Sterowanie audio w sieci",
                            "Nie znaleziono żadnych sieciowych głośników ani amplitunerów. Możesz wpisać IP ręcznie w menu opcji.",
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

        private async Task SelectDeviceAsync(AudioDevice dev)
        {
            if (dev == null) return;
            _client.Configure(dev);

            _config.DeviceIp = dev.IpAddress;
            _config.DevicePort = dev.Port;
            _config.DeviceName = dev.DisplayName;
            _config.Protocol = dev.Protocol;
            _config.UpnpRenderControlUrl = dev.UpnpRenderControlUrl;
            _config.UpnpAvTransportUrl = dev.UpnpAvTransportUrl;
            _config.Save();

            MergeIntoDiscoveredList(dev);

            AudioState st = await _client.FetchStateAsync(_flyout != null && _flyout.IsVisible);
            OnStateUpdated(st);
            if (_flyout != null) _flyout.ApplyExternalState(st);
        }

        private void MergeIntoDiscoveredList(AudioDevice dev)
        {
            for (int i = 0; i < _discoveredDevices.Count; i++)
            {
                if (string.Equals(_discoveredDevices[i].IpAddress, dev.IpAddress, StringComparison.OrdinalIgnoreCase))
                {
                    _discoveredDevices[i] = dev;
                    return;
                }
            }
            _discoveredDevices.Insert(0, dev);
        }

        private async Task QuickTogglePowerAsync()
        {
            if (!_lastState.Connected || !_lastState.SupportsPower) return;
            await _client.SetPowerAsync(!_lastState.IsPoweredOn);
            await Task.Delay(350);
            AudioState st = await _client.FetchStateAsync(false);
            OnStateUpdated(st);
            if (_flyout != null) _flyout.ApplyExternalState(st);
        }

        private async Task QuickToggleMuteAsync()
        {
            if (!_lastState.Connected || !_lastState.IsPoweredOn) return;
            await _client.SetMuteAsync(!_lastState.IsMuted);
            await Task.Delay(200);
            AudioState st = await _client.FetchStateAsync(false);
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

        private void OnStateUpdated(AudioState state)
        {
            if (state == null || _disposed) return;
            bool iconChanged =
                _lastState.Connected != state.Connected ||
                _lastState.IsPoweredOn != state.IsPoweredOn ||
                _lastState.IsMuted != state.IsMuted;

            _lastState = state;

            if (state.Connected && !string.IsNullOrEmpty(state.DisplayName) && state.DisplayName != _config.DeviceName)
            {
                _config.DeviceName = state.DisplayName;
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
            bool ok = NativeMethods.TryPromoteTrayIconToTaskbar(_exePath, "Sterowanie");
            if (!ok) ok = NativeMethods.TryPromoteTrayIconToTaskbar(_exePath, "Yamaha");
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
                ScheduleIdleTrim();
            }
        }

        private void ForcePromoteToTaskbar()
        {
            if (NativeMethods.TryPromoteTrayIconToTaskbar(_exePath, ""))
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
                tip = "Audio w sieci • Szukanie...";
            }
            else if (!_lastState.Connected)
            {
                tip = "Audio w sieci • Brak połączenia";
            }
            else
            {
                string name = string.IsNullOrEmpty(_lastState.DisplayName) ? "Audio w sieci" : _lastState.DisplayName;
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
                dlg.Text = "Adres IP urządzenia audio";
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.StartPosition = FormStartPosition.CenterScreen;
                dlg.TopMost = true;
                dlg.ClientSize = new Size(360, 128);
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
                    Text = "Wpisz lokalne IP (lub IP:port, np. 192.168.1.50):",
                    Location = new Point(16, 14),
                    AutoSize = true
                };
                AudioDevice cur = _client.ActiveDevice;
                string initialText = string.IsNullOrEmpty(cur.IpAddress)
                    ? ""
                    : (cur.Port == 80 ? cur.IpAddress : (cur.IpAddress + ":" + cur.Port));

                var box = new TextBox
                {
                    Text = initialText,
                    Location = new Point(16, 40),
                    Width = 328,
                    BackColor = theme.IsDark ? Color.FromArgb(46, 46, 46) : Color.White,
                    ForeColor = dlg.ForeColor,
                    BorderStyle = BorderStyle.FixedSingle
                };

                var btnCancel = new Button
                {
                    Text = "Anuluj",
                    DialogResult = DialogResult.Cancel,
                    Location = new Point(176, 82),
                    Size = new Size(80, 30),
                    FlatStyle = FlatStyle.Flat
                };
                var btnOk = new Button
                {
                    Text = "Połącz",
                    Location = new Point(264, 82),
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
                    string ipPart = entered;
                    int colon = entered.IndexOf(':');
                    if (colon > 0) ipPart = entered.Substring(0, colon).Trim();

                    if (!AppConfig.IsPrivateLanIpv4(ipPart))
                    {
                        MessageBox.Show(
                            "Dozwolone są wyłącznie lokalne adresy sieci LAN (192.168.x.x, 10.x.x.x, 172.16-31.x.x).",
                            "Sterowanie audio w sieci",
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
                    var ignored = ConnectManualAddressAsync((box.Text ?? "").Trim());
                }
            }
        }

        private async Task ConnectManualAddressAsync(string ipOrHostPort)
        {
            AudioDevice probed = await _client.ProbeManualAsync(ipOrHostPort);
            if (probed != null)
            {
                await SelectDeviceAsync(probed);
            }
            else
            {
                _notifyIcon.ShowBalloonTip(
                    3000,
                    "Sterowanie audio w sieci",
                    "Nie udało się połączyć z urządzeniem audio pod adresem " + ipOrHostPort + ".",
                    ToolTipIcon.Warning);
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
            if (_promoteTimer != null) { _promoteTimer.Stop(); _promoteTimer.Dispose(); _promoteTimer = null; }
            if (_menuTrimTimer != null) { _menuTrimTimer.Stop(); _menuTrimTimer.Dispose(); _menuTrimTimer = null; }
            if (_bgSyncTimer != null) { _bgSyncTimer.Stop(); _bgSyncTimer.Dispose(); _bgSyncTimer = null; }
            if (_contextMenu != null) { _contextMenu.Dispose(); _contextMenu = null; }
            if (_flyout != null) { _flyout.Dispose(); _flyout = null; }
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _uiInvoker.Dispose();
            if (_currentIcon != null) _currentIcon.Dispose();
        }
    }
}
