using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PassionRemote
{
    internal static class Theme
    {
        public static bool IsDarkTheme = true;

        // Modern Carbon Graphite + Ice Cyan sleek tech theme for Host
        public static Color BgRoot = Color.FromArgb(9, 9, 11);           // #09090B Pure Carbon
        public static Color BgSurface = Color.FromArgb(17, 17, 20);      // #111114 Matte Graphite
        public static Color BgElevated = Color.FromArgb(26, 26, 31);     // #1A1A1F Zinc Elevated
        public static Color BgSelected = Color.FromArgb(20, 35, 52);     // #142334 Frosted Cobalt
        public static Color BgInput = Color.FromArgb(12, 12, 15);        // #0C0C0F
        public static Color Border = Color.FromArgb(40, 40, 48);         // #282830 Hairline Neutral
        public static Color BorderFocus = Color.FromArgb(56, 189, 248);  // #38BDF8 Ice Cyan

        public static Color TextPrimary = Color.FromArgb(250, 250, 250); // #FAFAFA Crisp White
        public static Color TextSecondary = Color.FromArgb(161, 161, 170); // #A1A1AA Zinc-400
        public static Color TextMuted = Color.FromArgb(113, 113, 122);   // #71717A Zinc-500

        public static Color Accent = Color.FromArgb(14, 165, 233);       // #0EA5E9 Tech Sky
        public static Color AccentHover = Color.FromArgb(56, 189, 248);  // #38BDF8 Ice Cyan
        public static Color Indigo = Color.FromArgb(6, 182, 212);        // #06B6D4 Cyan-500
        public static Color IndigoHover = Color.FromArgb(34, 211, 238);  // #22D3EE
        public static Color Success = Color.FromArgb(16, 185, 129);      // #10B981 Emerald
        public static Color Warning = Color.FromArgb(245, 158, 11);      // #F59E0B Amber
        public static Color Danger = Color.FromArgb(239, 68, 68);        // #EF4444 Crimson

        public static Color SecondaryBtnText = Color.FromArgb(244, 244, 245);
        public static Color DisabledBg = Color.FromArgb(28, 28, 34);

        public static void ApplyHostModernDark()
        {
            IsDarkTheme = true;
            BgRoot = Color.FromArgb(9, 9, 11);
            BgSurface = Color.FromArgb(17, 17, 20);
            BgElevated = Color.FromArgb(26, 26, 31);
            BgSelected = Color.FromArgb(20, 35, 52);
            BgInput = Color.FromArgb(12, 12, 15);
            Border = Color.FromArgb(40, 40, 48);
            BorderFocus = Color.FromArgb(56, 189, 248);

            TextPrimary = Color.FromArgb(250, 250, 250);
            TextSecondary = Color.FromArgb(161, 161, 170);
            TextMuted = Color.FromArgb(113, 113, 122);

            Accent = Color.FromArgb(14, 165, 233);
            AccentHover = Color.FromArgb(56, 189, 248);
            Indigo = Color.FromArgb(6, 182, 212);
            IndigoHover = Color.FromArgb(34, 211, 238);
            Success = Color.FromArgb(16, 185, 129);
            Warning = Color.FromArgb(245, 158, 11);
            Danger = Color.FromArgb(239, 68, 68);

            SecondaryBtnText = Color.FromArgb(244, 244, 245);
            DisabledBg = Color.FromArgb(28, 28, 34);
        }

        public static void ApplyHostDarkViolet()
        {
            ApplyHostModernDark();
        }

        public static void ApplyClientSoftGreen()
        {
            IsDarkTheme = false;
            BgRoot = Color.FromArgb(236, 253, 245);        // #ECFDF5 Soft Mint
            BgSurface = Color.FromArgb(255, 255, 255);     // #FFFFFF Crisp White Card
            BgElevated = Color.FromArgb(220, 252, 231);    // #DCFCE7 Gentle Sage Pill
            BgSelected = Color.FromArgb(209, 250, 229);    // #D1FAE5
            BgInput = Color.FromArgb(245, 253, 248);       // #F5FDF8
            Border = Color.FromArgb(167, 243, 208);        // #A7F3D0 Soft Mint Border
            BorderFocus = Color.FromArgb(16, 185, 129);    // #10B981 Emerald

            TextPrimary = Color.FromArgb(6, 78, 59);       // #064E3B Deep Forest
            TextSecondary = Color.FromArgb(38, 102, 82);   // #266652 Calm Leaf
            TextMuted = Color.FromArgb(100, 142, 126);     // #648E7E

            Accent = Color.FromArgb(16, 185, 129);         // #10B981 Emerald
            AccentHover = Color.FromArgb(5, 150, 105);     // #059669 Deep Mint
            Indigo = Color.FromArgb(13, 148, 136);         // #0D9488 Soft Teal
            IndigoHover = Color.FromArgb(15, 118, 110);
            Success = Color.FromArgb(22, 163, 74);         // #16A34A
            Warning = Color.FromArgb(180, 83, 9);          // #B45309 Warm Amber (readable on light bg)
            Danger = Color.FromArgb(220, 38, 38);          // #DC2626

            SecondaryBtnText = Color.FromArgb(6, 78, 59);
            DisabledBg = Color.FromArgb(226, 242, 234);
        }

        public static Font FontDisplay(float size)
        {
            try { return new Font("Bahnschrift", size, FontStyle.Bold); }
            catch { return new Font("Segoe UI", size, FontStyle.Bold); }
        }

        public static Font FontRegular(float size) { return new Font("Segoe UI", size, FontStyle.Regular); }
        public static Font FontBold(float size) { return new Font("Segoe UI", size, FontStyle.Bold); }
        public static Font FontSemiBold(float size) { return new Font("Segoe UI Semibold", size, FontStyle.Regular); }
        public static Font FontMono(float size) { return new Font("Consolas", size, FontStyle.Bold); }

        public static GraphicsPath CreateRoundRect(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0)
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

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public static Icon CreateAppIcon()
        {
            using (var bmp = new Bitmap(64, 64))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color c1 = IsDarkTheme ? Color.FromArgb(14, 165, 233) : Color.FromArgb(52, 211, 153);
                Color c2 = IsDarkTheme ? Color.FromArgb(24, 24, 27) : Color.FromArgb(16, 185, 129);
                Color dot = IsDarkTheme ? Color.FromArgb(56, 189, 248) : Color.FromArgb(236, 253, 245);

                using (var bgPath = CreateRoundRect(new Rectangle(2, 2, 60, 60), 16))
                using (var bgBrush = new LinearGradientBrush(new Rectangle(0, 0, 64, 64), c1, c2, 45f))
                {
                    g.FillPath(bgBrush, bgPath);
                }

                using (var pen = new Pen(Color.White, 3.5f))
                using (var screenPath = CreateRoundRect(new Rectangle(13, 15, 38, 25), 5))
                {
                    g.DrawPath(pen, screenPath);
                    g.DrawLine(pen, 26, 46, 38, 46);
                    g.DrawLine(pen, 32, 40, 32, 46);
                }

                using (var dotBrush = new SolidBrush(dot))
                {
                    g.FillEllipse(dotBrush, 27, 23, 10, 10);
                }

                IntPtr hIcon = bmp.GetHicon();
                Icon clone = (Icon)Icon.FromHandle(hIcon).Clone();
                DestroyIcon(hIcon);
                return clone;
            }
        }
    }

    internal class CardPanel : Panel
    {
        public int CornerRadius { get; set; }
        public Color FillColor { get; set; }
        public Color BorderColor { get; set; }

        public CardPanel()
        {
            CornerRadius = 12;
            FillColor = Theme.BgSurface;
            BorderColor = Theme.Border;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.CreateRoundRect(rect, CornerRadius))
            using (var fill = new SolidBrush(FillColor))
            using (var pen = new Pen(BorderColor, 1f))
            {
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(pen, path);
            }
        }
    }

    internal class RoundButton : Control
    {
        public Color NormalColor { get; set; }
        public Color HoverColor { get; set; }
        public Color BorderColor { get; set; }
        public int CornerRadius { get; set; }

        private bool _hover;
        private bool _pressed;

        public RoundButton()
        {
            NormalColor = Theme.Accent;
            HoverColor = Theme.AccentHover;
            BorderColor = Color.Transparent;
            CornerRadius = 8;
            ForeColor = Color.White;
            Font = Theme.FontSemiBold(9.2f);
            Cursor = Cursors.Hand;
            Size = new Size(110, 34);
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public static RoundButton CreateSecondary(string text, int width = 96, int height = 32)
        {
            return new RoundButton
            {
                Text = text,
                NormalColor = Theme.BgElevated,
                HoverColor = Theme.BgSelected,
                BorderColor = Theme.Border,
                ForeColor = Theme.SecondaryBtnText,
                Size = new Size(width, height)
            };
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Color bg = !Enabled ? Theme.DisabledBg : (_pressed ? NormalColor : (_hover ? HoverColor : NormalColor));
            Color fg = !Enabled ? Theme.TextMuted : ForeColor;

            using (var path = Theme.CreateRoundRect(rect, CornerRadius))
            using (var brush = new SolidBrush(bg))
            {
                e.Graphics.FillPath(brush, path);
                if (BorderColor != Color.Transparent)
                {
                    using (var pen = new Pen(BorderColor, 1f))
                        e.Graphics.DrawPath(pen, path);
                }
            }

            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using (var textBrush = new SolidBrush(fg))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                e.Graphics.DrawString(Text, Font, textBrush, new RectangleF(2, 0, Width - 4, Height), sf);
            }
        }
    }

    internal class ToggleSwitch : Control
    {
        private bool _checked;
        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                var h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public event EventHandler CheckedChanged;

        public ToggleSwitch()
        {
            Size = new Size(44, 24);
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Checked = !Checked;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var track = new Rectangle(1, 2, Width - 3, Height - 5);
            Color offColor = Theme.IsDarkTheme ? Color.FromArgb(52, 52, 62) : Color.FromArgb(182, 214, 198);
            Color trackColor = Checked ? Theme.Accent : offColor;
            using (var path = Theme.CreateRoundRect(track, track.Height / 2))
            using (var br = new SolidBrush(trackColor))
            {
                e.Graphics.FillPath(br, path);
            }

            int knobSize = track.Height - 4;
            int knobX = Checked ? (track.Right - knobSize - 2) : (track.Left + 2);
            int knobY = track.Top + 2;
            using (var br = new SolidBrush(Color.White))
            {
                e.Graphics.FillEllipse(br, knobX, knobY, knobSize, knobSize);
            }
        }
    }

    internal class PillDropdownItem
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public Color DotColor { get; set; }
        public object Tag { get; set; }

        public PillDropdownItem(string key, string label, Color? dot = null, object tag = null)
        {
            Key = key;
            Label = label;
            DotColor = dot ?? Theme.Accent;
            Tag = tag;
        }
    }

    internal class PillDropdown : Control
    {
        private readonly List<PillDropdownItem> _items = new List<PillDropdownItem>();
        private int _selectedIndex = -1;
        private bool _hover;
        private Form _popupForm;

        public string PrefixLabel { get; set; }
        public bool ShowSelectionInText { get; set; }
        public event Action<PillDropdownItem> SelectionChanged;

        public PillDropdownItem SelectedItem
        {
            get { return (_selectedIndex >= 0 && _selectedIndex < _items.Count) ? _items[_selectedIndex] : null; }
        }

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set
            {
                if (value >= -1 && value < _items.Count)
                {
                    _selectedIndex = value;
                    Invalidate();
                }
            }
        }

        public PillDropdown()
        {
            Size = new Size(150, 32);
            Font = Theme.FontSemiBold(8.8f);
            ForeColor = Theme.TextPrimary;
            Cursor = Cursors.Hand;
            ShowSelectionInText = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public void SetItems(IEnumerable<PillDropdownItem> items, int defaultIndex = 0)
        {
            _items.Clear();
            if (items != null) _items.AddRange(items);
            _selectedIndex = (_items.Count > 0 && defaultIndex >= 0 && defaultIndex < _items.Count) ? defaultIndex : (_items.Count > 0 ? 0 : -1);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (_items.Count == 0) return;
            ShowPopover();
        }

        private void ShowPopover()
        {
            if (_popupForm != null && !_popupForm.IsDisposed)
            {
                _popupForm.Close();
                _popupForm = null;
                return;
            }

            int itemH = 34;
            int pad = 6;
            int popW = Math.Max(Width + 24, 196);
            int popH = _items.Count * itemH + pad * 2;

            var popup = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                ShowInTaskbar = false,
                TopMost = true,
                BackColor = Theme.BgSurface,
                Size = new Size(popW, popH)
            };

            Point screenPt = PointToScreen(new Point(0, Height + 4));
            var screen = Screen.FromControl(this).WorkingArea;
            if (screenPt.X + popW > screen.Right) screenPt.X = screen.Right - popW - 8;
            if (screenPt.Y + popH > screen.Bottom) screenPt.Y = PointToScreen(new Point(0, -popH - 4)).Y;
            popup.Location = screenPt;

            popup.Paint += (s, pe) =>
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(Theme.Border, 1f))
                    pe.Graphics.DrawRectangle(pen, 0, 0, popup.Width - 1, popup.Height - 1);
            };

            for (int i = 0; i < _items.Count; i++)
            {
                int idx = i;
                var item = _items[i];
                var row = new Panel
                {
                    Bounds = new Rectangle(pad, pad + i * itemH, popW - pad * 2, itemH),
                    BackColor = Color.Transparent,
                    Cursor = Cursors.Hand
                };
                bool rowHover = false;
                row.MouseEnter += (s, e) => { rowHover = true; row.Invalidate(); };
                row.MouseLeave += (s, e) => { rowHover = false; row.Invalidate(); };
                row.Paint += (s, pe) =>
                {
                    pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    bool isSel = (idx == _selectedIndex && ShowSelectionInText);
                    if (rowHover || isSel)
                    {
                        using (var p = Theme.CreateRoundRect(new Rectangle(0, 1, row.Width - 1, row.Height - 3), 6))
                        using (var br = new SolidBrush(rowHover ? Theme.BgElevated : Theme.BgSelected))
                            pe.Graphics.FillPath(br, p);
                    }

                    using (var dotBr = new SolidBrush(item.DotColor))
                        pe.Graphics.FillEllipse(dotBr, 10, (row.Height - 8) / 2, 8, 8);

                    TextRenderer.DrawText(
                        pe.Graphics,
                        item.Label,
                        Theme.FontSemiBold(9f),
                        new Rectangle(26, 0, row.Width - 48, row.Height),
                        Theme.TextPrimary,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

                    if (isSel)
                    {
                        TextRenderer.DrawText(
                            pe.Graphics,
                            "✓",
                            Theme.FontBold(10f),
                            new Rectangle(row.Width - 24, 0, 20, row.Height),
                            Theme.AccentHover,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    }
                };
                row.Click += (s, e) =>
                {
                    _selectedIndex = idx;
                    Invalidate();
                    popup.Close();
                    var h = SelectionChanged;
                    if (h != null) h(item);
                };
                popup.Controls.Add(row);
            }

            popup.Deactivate += (s, e) => { try { popup.Close(); } catch { } };
            popup.FormClosed += (s, e) => { _popupForm = null; };
            _popupForm = popup;
            NativeMethods.ApplyDarkTitleBar(popup.Handle, true, Theme.IsDarkTheme);
            popup.Show();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.CreateRoundRect(rect, 8))
            using (var bg = new SolidBrush(_hover ? Theme.BgSelected : Theme.BgElevated))
            using (var pen = new Pen(_hover ? Theme.BorderFocus : Theme.Border, 1f))
            {
                e.Graphics.FillPath(bg, path);
                e.Graphics.DrawPath(pen, path);
            }

            var sel = SelectedItem;
            int textLeft = 10;
            if (sel != null && ShowSelectionInText)
            {
                using (var dotBr = new SolidBrush(sel.DotColor))
                    e.Graphics.FillEllipse(dotBr, 10, (Height - 8) / 2, 8, 8);
                textLeft = 24;
            }

            string display = ShowSelectionInText
                ? ((PrefixLabel != null ? PrefixLabel + ": " : "") + (sel != null ? sel.Label : Text))
                : (PrefixLabel ?? Text);

            TextRenderer.DrawText(
                e.Graphics,
                display,
                Font,
                new Rectangle(textLeft, 0, Width - textLeft - 20, Height),
                Theme.TextPrimary,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            TextRenderer.DrawText(
                e.Graphics,
                "▾",
                Theme.FontRegular(9f),
                new Rectangle(Width - 20, 0, 16, Height),
                Theme.TextSecondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    internal static class PinPromptDialog
    {
        public static string Show(IWin32Window owner, string peerName, string address, string hint)
        {
            using (var dlg = new Form())
            {
                dlg.Text = "Nhập mã PIN kết nối";
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.ClientSize = new Size(370, 185);
                dlg.BackColor = Theme.BgRoot;
                dlg.ForeColor = Theme.TextPrimary;
                NativeMethods.ApplyDarkTitleBar(dlg.Handle, true, Theme.IsDarkTheme);

                var lblTitle = new Label
                {
                    Text = "Kết nối tới " + (string.IsNullOrEmpty(peerName) ? address : peerName),
                    Font = Theme.FontDisplay(11.5f),
                    ForeColor = Theme.TextPrimary,
                    Location = new Point(20, 16),
                    Size = new Size(330, 24)
                };

                var lblHint = new Label
                {
                    Text = string.IsNullOrEmpty(hint) ? "Nhập mã PIN 6 số hoặc Pass Đặc Biệt:" : hint,
                    Font = Theme.FontRegular(9f),
                    ForeColor = Theme.TextSecondary,
                    Location = new Point(20, 44),
                    Size = new Size(330, 22)
                };

                var txtPin = new TextBox
                {
                    Location = new Point(20, 74),
                    Size = new Size(330, 32),
                    Font = Theme.FontMono(13f),
                    BackColor = Theme.BgInput,
                    ForeColor = Theme.TextPrimary,
                    BorderStyle = BorderStyle.FixedSingle,
                    TextAlign = HorizontalAlignment.Center
                };

                var btnCancel = RoundButton.CreateSecondary("Hủy", 92, 36);
                btnCancel.Location = new Point(150, 128);
                btnCancel.Click += (s, e) => { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };

                var btnOk = new RoundButton
                {
                    Text = "Xác nhận",
                    NormalColor = Theme.Accent,
                    HoverColor = Theme.AccentHover,
                    Location = new Point(252, 128),
                    Size = new Size(98, 36)
                };
                btnOk.Click += (s, e) => { dlg.DialogResult = DialogResult.OK; dlg.Close(); };

                txtPin.KeyDown += (s, e) =>
                {
                    if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; dlg.DialogResult = DialogResult.OK; dlg.Close(); }
                    else if (e.KeyCode == Keys.Escape) { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); }
                };

                dlg.Controls.AddRange(new Control[] { lblTitle, lblHint, txtPin, btnCancel, btnOk });
                dlg.Shown += (s, e) => txtPin.Focus();

                return dlg.ShowDialog(owner) == DialogResult.OK ? txtPin.Text.Trim() : null;
            }
        }
    }
}
