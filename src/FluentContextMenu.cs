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

        private Font _fontText;
        private Font _fontShortcut;
        private Font _fontIcon;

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
            _fontText = new Font(WindowsTheme.UiFontName, 9.6f, FontStyle.Regular, GraphicsUnit.Point);
            _fontShortcut = new Font(WindowsTheme.UiFontName, 8.8f, FontStyle.Regular, GraphicsUnit.Point);
            _fontIcon = new Font(WindowsTheme.IconFontName, 11.2f, FontStyle.Regular, GraphicsUnit.Point);
        }

        private void DisposeFonts()
        {
            if (_fontText != null) _fontText.Dispose();
            if (_fontShortcut != null) _fontShortcut.Dispose();
            if (_fontIcon != null) _fontIcon.Dispose();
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

            int menuW = S(282);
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

        protected override void OnRenderCard(Graphics g, int w, int h)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                FluentMenuItem item = _items[i];
                RectangleF rc = _itemRects[i];

                if (item.IsSeparator)
                {
                    float ly = rc.Y + rc.Height / 2f;
                    using (var pen = new Pen(Theme.Divider, 1f))
                    {
                        g.DrawLine(pen, 0, ly, w, ly);
                    }
                    continue;
                }

                // Rounded Windows 11 hover/pressed pill
                if (item.IsEnabled && (_pressedIndex == i || _hoverIndex == i))
                {
                    Color bg = _pressedIndex == i ? Theme.SubtlePressed : Theme.SubtleHover;
                    FillRounded(g, rc, Sf(5), bg);
                }

                // Left 16px Fluent icon slot (matches Windows 11 context menu spacing)
                Color iconColor;
                if (!item.IsEnabled) iconColor = Theme.TextMuted;
                else if (item.IsAccentIcon) iconColor = Theme.Accent;
                else iconColor = Theme.TextPrimary;

                if (item.UseAppLogo)
                {
                    YamahaLogo.DrawFrontSpeaker(g, rc.X + Sf(20), rc.Y + rc.Height / 2f, Sf(16f), iconColor);
                }
                else if (!string.IsNullOrEmpty(item.Glyph))
                {
                    var iconRect = new RectangleF(rc.X + Sf(8), rc.Y, Sf(24), rc.Height);
                    DrawCenteredGlyph(g, item.Glyph, _fontIcon, iconColor, iconRect);
                }

                // Label text
                Color textColor = item.IsEnabled ? Theme.TextPrimary : Theme.TextMuted;
                float textX = rc.X + Sf(41);
                float rightReserve = string.IsNullOrEmpty(item.ShortcutText) ? Sf(12) : Sf(48);
                var textRect = new RectangleF(textX, rc.Y, Math.Max(10f, rc.Right - textX - rightReserve), rc.Height);

                using (var tb = new SolidBrush(textColor))
                using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                {
                    g.DrawString(item.Text, _fontText, tb, textRect, sf);
                }

                // Optional right-aligned shortcut hint (like "Ctrl+Z" in Windows 11 menu)
                if (!string.IsNullOrEmpty(item.ShortcutText))
                {
                    var scRect = new RectangleF(rc.Right - Sf(50), rc.Y, Sf(38), rc.Height);
                    using (var sb = new SolidBrush(Theme.TextMuted))
                    using (var rsf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                    {
                        g.DrawString(item.ShortcutText, _fontShortcut, sb, scRect, rsf);
                    }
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
