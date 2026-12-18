using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace YamahaFlyout
{
    internal sealed class FluentMenuItem
    {
        public bool IsSeparator { get; set; }
        public string Text { get; set; }
        public string Glyph { get; set; }
        public bool UseAppLogo { get; set; }
        public string ShortcutText { get; set; }
        public bool IsEnabled { get; set; }
        public bool IsAccentIcon { get; set; }
        public Action OnClick { get; set; }

        public FluentMenuItem()
        {
            IsEnabled = true;
            Text = "";
            Glyph = "";
            ShortcutText = "";
        }

        public static FluentMenuItem Separator()
        {
            return new FluentMenuItem { IsSeparator = true, IsEnabled = false };
        }
    }

    /// <summary>
    /// Native Windows 11 frosted-glass Acrylic context menu rendered via 32-bit PARGB DIBSection.
    /// Zero WPF, zero GPU/DirectX; frees its offscreen buffer immediately upon closing.
    /// </summary>
    internal sealed class FluentContextMenu : AcrylicCardForm
    {
        private readonly List<FluentMenuItem> _items = new List<FluentMenuItem>();
        private readonly List<RectangleF> _itemRects = new List<RectangleF>();

        private IntPtr _hfText;
        private IntPtr _hfShortcut;
        private IntPtr _hfIcon;

        private int _hoverIndex = -1;
        private int _pressedIndex = -1;

        public event Action MenuClosed;

        public FluentContextMenu()
        {
            UpdateDpiScale();
            CreateFonts();

            Deactivate += (s, e) => CloseMenu();
            KeyDown += OnMenuKeyDown;
            MouseMove += OnMenuMouseMove;
            MouseLeave += (s, e) =>
            {
                if (_hoverIndex != -1)
                {
                    _hoverIndex = -1;
                    _pressedIndex = -1;
                    Cursor = Cursors.Default;
                    Invalidate();
                }
            };
            MouseDown += OnMenuMouseDown;
            MouseUp += OnMenuMouseUp;
        }

        private void CreateFonts()
        {
            DisposeFonts();
            _hfText = NativeMethods.CreateCrispFont(WindowsTheme.UiFontName, S(13), NativeMethods.FW_NORMAL);
            _hfShortcut = NativeMethods.CreateCrispFont(WindowsTheme.UiFontName, S(12), NativeMethods.FW_NORMAL);
            _hfIcon = NativeMethods.CreateCrispFont(WindowsTheme.IconFontName, S(15), NativeMethods.FW_NORMAL);
        }

        private void DisposeFonts()
        {
            DeleteFontSafe(ref _hfText);
            DeleteFontSafe(ref _hfShortcut);
            DeleteFontSafe(ref _hfIcon);
        }

        public void ShowAt(Point anchorScreen, IList<FluentMenuItem> items)
        {
            Theme = WindowsTheme.ReadCurrent();
            UpdateDpiScale();

            _items.Clear();
            _itemRects.Clear();
            for (int i = 0; i < items.Count; i++) _items.Add(items[i]);

            _hoverIndex = -1;
            _pressedIndex = -1;

            int menuW = S(304);
            float y = Sf(6);
            float rowH = Sf(34);
            float sepH = Sf(9);
            float padX = Sf(5);

            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].IsSeparator)
                {
                    _itemRects.Add(new RectangleF(0, y, menuW, sepH));
                    y += sepH;
                }
                else
                {
                    _itemRects.Add(new RectangleF(padX, y, menuW - padX * 2f, rowH));
                    y += rowH;
                }
            }

            int menuH = (int)Math.Ceiling(y + Sf(6));
            Size = new Size(menuW, menuH);

            // Position cleanly above/near anchor while clamping within current monitor bounds
            Screen scr = Screen.FromPoint(anchorScreen);
            Rectangle bounds = scr.WorkingArea;
            int margin = S(8);

            int x = anchorScreen.X;
            int top = anchorScreen.Y - menuH - S(6);

            if (x + menuW > bounds.Right - margin) x = anchorScreen.X - menuW;
            if (x + menuW > bounds.Right - margin) x = bounds.Right - menuW - margin;
            if (x < bounds.Left + margin) x = bounds.Left + margin;

            if (top < bounds.Top + margin) top = anchorScreen.Y + S(6);
            if (top + menuH > bounds.Bottom - margin) top = bounds.Bottom - menuH - margin;
            if (top < bounds.Top + margin) top = bounds.Top + margin;

            Location = new Point(x, top);

            Show();
            ApplyBackdrop(Theme);
            NativeMethods.SetForegroundWindow(Handle);
            Activate();
            Focus();
            Invalidate();
        }

        public void CloseMenu()
        {
            if (!Visible) return;
            _hoverIndex = -1;
            _pressedIndex = -1;
            Hide();
            ReleaseSurfaceBuffer();
            if (MenuClosed != null) MenuClosed();
        }

        protected override void OnDpiScaleChanged()
        {
            CreateFonts();
            Invalidate();
        }

        protected override void OnRenderCard(Graphics g, int w, int h)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                FluentMenuItem item = _items[i];
                RectangleF rc = _itemRects[i];

                if (item.IsSeparator)
                {
                    int ly = (int)Math.Round(rc.Y + rc.Height / 2f);
                    using (var pen = new Pen(Theme.Divider, 1f))
                    {
                        g.DrawLine(pen, 0, ly, w, ly);
                    }
                    continue;
                }

                if (item.IsEnabled && (_pressedIndex == i || _hoverIndex == i))
                {
                    Color bg = _pressedIndex == i ? Theme.SubtlePressed : Theme.SubtleHover;
                    FillRounded(g, rc, Sf(5), bg);
                }

                if (item.UseAppLogo)
                {
                    Color iconColor = !item.IsEnabled ? Theme.TextMuted : (item.IsAccentIcon ? Theme.Accent : Theme.TextPrimary);
                    YamahaLogo.DrawFrontSpeaker(g, rc.X + Sf(20), rc.Y + rc.Height / 2f, Sf(16f), iconColor);
                }
            }
        }

        protected override void OnRenderGlassText(IntPtr hTheme, IntPtr memDc, int w, int h)
        {
            const uint centerGlyph = NativeMethods.DT_CENTER | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_NOCLIP | NativeMethods.DT_NOPREFIX;
            const uint leftText = NativeMethods.DT_LEFT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_END_ELLIPSIS | NativeMethods.DT_NOPREFIX;
            const uint rightText = NativeMethods.DT_RIGHT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_NOPREFIX;

            for (int i = 0; i < _items.Count; i++)
            {
                FluentMenuItem item = _items[i];
                if (item.IsSeparator) continue;
                RectangleF rc = _itemRects[i];

                Color iconColor = !item.IsEnabled ? Theme.TextMuted : (item.IsAccentIcon ? Theme.Accent : Theme.TextPrimary);
                if (!item.UseAppLogo && !string.IsNullOrEmpty(item.Glyph))
                {
                    var iconRect = new NativeMethods.RECT((int)(rc.X + Sf(8)), (int)rc.Y, (int)(rc.X + Sf(32)), (int)rc.Bottom);
                    NativeMethods.DrawGlassText(hTheme, memDc, _hfIcon, item.Glyph, iconColor, iconRect, centerGlyph);
                }

                Color textColor = item.IsEnabled ? Theme.TextPrimary : Theme.TextMuted;
                int textX = (int)(rc.X + Sf(41));
                int scLen = string.IsNullOrEmpty(item.ShortcutText) ? 0 : item.ShortcutText.Length;
                int rightReserve = scLen == 0 ? S(12) : (scLen <= 2 ? S(36) : S(86));
                var textRect = new NativeMethods.RECT(textX, (int)rc.Y, Math.Max(textX + 10, (int)rc.Right - rightReserve), (int)rc.Bottom);
                NativeMethods.DrawGlassText(hTheme, memDc, _hfText, item.Text, textColor, textRect, leftText);

                if (scLen > 0)
                {
                    int scLeft = (int)(rc.Right - (scLen <= 2 ? Sf(38) : Sf(86)));
                    var scRect = new NativeMethods.RECT(scLeft, (int)rc.Y, (int)(rc.Right - Sf(12)), (int)rc.Bottom);
                    NativeMethods.DrawGlassText(hTheme, memDc, _hfShortcut, item.ShortcutText, Theme.TextMuted, scRect, rightText);
                }
            }
        }

        private int HitTestItem(Point pt)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].IsSeparator || !_items[i].IsEnabled) continue;
                if (_itemRects[i].Contains(pt)) return i;
            }
            return -1;
        }

        private void OnMenuMouseMove(object sender, MouseEventArgs e)
        {
            int idx = HitTestItem(e.Location);
            if (idx != _hoverIndex)
            {
                _hoverIndex = idx;
                Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        private void OnMenuMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _pressedIndex = HitTestItem(e.Location);
            Invalidate();
        }

        private void OnMenuMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            int idx = HitTestItem(e.Location);
            int was = _pressedIndex;
            _pressedIndex = -1;
            if (idx >= 0 && idx == was)
            {
                Action action = _items[idx].OnClick;
                CloseMenu();
                if (action != null) action();
            }
            else
            {
                Invalidate();
            }
        }

        private void OnMenuKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                CloseMenu();
                return;
            }
            if (e.KeyCode == Keys.Down)
            {
                e.Handled = true;
                MoveSelection(1);
                return;
            }
            if (e.KeyCode == Keys.Up)
            {
                e.Handled = true;
                MoveSelection(-1);
                return;
            }
            if (e.KeyCode == Keys.Enter && _hoverIndex >= 0 && _hoverIndex < _items.Count && _items[_hoverIndex].IsEnabled)
            {
                e.Handled = true;
                Action action = _items[_hoverIndex].OnClick;
                CloseMenu();
                if (action != null) action();
            }
        }

        private void MoveSelection(int dir)
        {
            if (_items.Count == 0) return;
            int start = _hoverIndex;
            for (int step = 0; step < _items.Count; step++)
            {
                int next = (start + dir * (step + 1) + _items.Count * 2) % _items.Count;
                if (!_items[next].IsSeparator && _items[next].IsEnabled)
                {
                    _hoverIndex = next;
                    Invalidate();
                    return;
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            DisposeFonts();
            base.Dispose(disposing);
        }
    }
}
