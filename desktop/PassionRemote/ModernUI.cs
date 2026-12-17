using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PassionRemote
{
    internal static class Theme
    {
        public static bool IsDarkTheme = true;
        public static string CurrentMode = "System";
        public static string CurrentSeason = "Christmas"; // "Default", "Christmas", "Tet", "Valentine"

        // AnyViewer V6.0.1 Dark Palette (Default)
        public static Color BgSidebar = Color.FromArgb(18, 19, 22);      // #121316 Slim left icon rail
        public static Color BgSubNav = Color.FromArgb(24, 26, 31);       // #181A1F Secondary sub-nav
        public static Color BgRoot = Color.FromArgb(30, 32, 37);         // #1E2025 Matte Charcoal canvas
        public static Color BgSurface = Color.FromArgb(36, 39, 46);      // #24272E Card surface
        public static Color BgElevated = Color.FromArgb(44, 48, 57);     // #2C3039 Button / Hover
        public static Color BgSelected = Color.FromArgb(37, 44, 61);     // #252C3D Active item tint
        public static Color BgInput = Color.FromArgb(45, 48, 56);        // #2D3038 Input field
        public static Color Border = Color.FromArgb(54, 58, 68);         // #363A44 Hairline border
        public static Color BorderFocus = Color.FromArgb(47, 107, 255);  // #2F6BFF Royal Blue focus

        public static Color TextPrimary = Color.FromArgb(243, 244, 246); // #F3F4F6 Crisp light text
        public static Color TextSecondary = Color.FromArgb(156, 163, 175); // #9CA3AF
        public static Color TextMuted = Color.FromArgb(107, 114, 128);   // #6B7280

        public static Color Accent = Color.FromArgb(47, 107, 255);       // #2F6BFF AnyViewer Royal Blue
        public static Color AccentHover = Color.FromArgb(77, 130, 255);  // #4D82FF
        public static Color Indigo = Color.FromArgb(59, 130, 246);       // #3B82F6
        public static Color IndigoHover = Color.FromArgb(96, 165, 250);  // #60A5FA
        public static Color Success = Color.FromArgb(34, 197, 94);       // #22C55E
        public static Color Warning = Color.FromArgb(245, 158, 11);      // #F59E0B
        public static Color Danger = Color.FromArgb(239, 68, 68);        // #EF4444

        public static Color SecondaryBtnText = Color.FromArgb(235, 238, 245);
        public static Color DisabledBg = Color.FromArgb(42, 46, 56);

        public static bool IsWindowsSystemLight()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val != null) return Convert.ToInt32(val) == 1;
                    }
                }
            }
            catch { }
            return false;
        }

        public static void ApplyThemeMode(string mode, string season = null)
        {
            string norm = string.IsNullOrWhiteSpace(mode) ? "System" : mode.Trim();
            CurrentMode = norm;
            if (!string.IsNullOrWhiteSpace(season))
                CurrentSeason = season.Trim();

            bool useLight;
            if (string.Equals(norm, "Light", StringComparison.OrdinalIgnoreCase))
                useLight = true;
            else if (string.Equals(norm, "Dark", StringComparison.OrdinalIgnoreCase))
                useLight = false;
            else
                useLight = IsWindowsSystemLight();

            if (useLight) ApplyAnyViewerLight();
            else ApplyAnyViewerDark();

            ApplySeasonalAccentOverlay(CurrentSeason, !useLight);
        }

        private static void ApplySeasonalAccentOverlay(string season, bool dark)
        {
            if (string.Equals(season, "Christmas", StringComparison.OrdinalIgnoreCase))
            {
                // Phong cách Giáng sinh: Đỏ Noel ấm + nền thông đêm / tuyết băng tinh tế
                Accent = dark ? Color.FromArgb(225, 29, 72) : Color.FromArgb(204, 24, 62);
                AccentHover = dark ? Color.FromArgb(244, 63, 94) : Color.FromArgb(175, 20, 54);
                BorderFocus = Accent;
                Indigo = Color.FromArgb(22, 163, 74);
                IndigoHover = Color.FromArgb(34, 197, 94);
                if (dark)
                {
                    BgSidebar = Color.FromArgb(14, 21, 20);
                    BgSubNav = Color.FromArgb(20, 27, 26);
                    BgRoot = Color.FromArgb(24, 32, 31);
                    BgSurface = Color.FromArgb(31, 41, 40);
                    BgElevated = Color.FromArgb(40, 52, 50);
                    BgSelected = Color.FromArgb(58, 28, 36);
                    BgInput = Color.FromArgb(35, 45, 44);
                    Border = Color.FromArgb(52, 68, 64);
                }
                else
                {
                    BgSidebar = Color.FromArgb(244, 248, 247);
                    BgSubNav = Color.FromArgb(248, 251, 250);
                    BgSelected = Color.FromArgb(254, 232, 237);
                    Border = Color.FromArgb(218, 230, 226);
                }
            }
            else if (string.Equals(season, "Tet", StringComparison.OrdinalIgnoreCase))
            {
                // Phong cách Tết Nguyên Đán: Đỏ Son rực rỡ + Vàng Kim Hoàng Gia
                Accent = dark ? Color.FromArgb(220, 38, 38) : Color.FromArgb(196, 28, 28);
                AccentHover = dark ? Color.FromArgb(239, 68, 68) : Color.FromArgb(168, 20, 20);
                BorderFocus = Color.FromArgb(245, 158, 11);
                Indigo = Color.FromArgb(217, 119, 6);
                IndigoHover = Color.FromArgb(245, 158, 11);
                if (dark)
                {
                    BgSidebar = Color.FromArgb(26, 14, 15);
                    BgSubNav = Color.FromArgb(34, 19, 20);
                    BgRoot = Color.FromArgb(40, 22, 23);
                    BgSurface = Color.FromArgb(50, 28, 29);
                    BgElevated = Color.FromArgb(62, 35, 36);
                    BgSelected = Color.FromArgb(74, 34, 28);
                    BgInput = Color.FromArgb(52, 30, 31);
                    Border = Color.FromArgb(84, 48, 42);
                }
                else
                {
                    BgSidebar = Color.FromArgb(254, 246, 238);
                    BgSubNav = Color.FromArgb(255, 250, 244);
                    BgRoot = Color.FromArgb(255, 253, 250);
                    BgSelected = Color.FromArgb(254, 236, 226);
                    Border = Color.FromArgb(240, 214, 196);
                }
            }
            else if (string.Equals(season, "Valentine", StringComparison.OrdinalIgnoreCase))
            {
                // Phong cách Valentine 14/2: Hồng Rose ngọt ngào + Tím đêm / Hồng phấn
                Accent = dark ? Color.FromArgb(236, 72, 153) : Color.FromArgb(219, 39, 119);
                AccentHover = dark ? Color.FromArgb(244, 114, 182) : Color.FromArgb(190, 24, 93);
                BorderFocus = Accent;
                Indigo = Color.FromArgb(244, 63, 94);
                IndigoHover = Color.FromArgb(251, 113, 133);
                if (dark)
                {
                    BgSidebar = Color.FromArgb(24, 15, 24);
                    BgSubNav = Color.FromArgb(31, 20, 32);
                    BgRoot = Color.FromArgb(36, 24, 38);
                    BgSurface = Color.FromArgb(46, 31, 49);
                    BgElevated = Color.FromArgb(58, 39, 62);
                    BgSelected = Color.FromArgb(72, 34, 60);
                    BgInput = Color.FromArgb(48, 33, 52);
                    Border = Color.FromArgb(78, 50, 82);
                }
                else
                {
                    BgSidebar = Color.FromArgb(253, 242, 248);
                    BgSubNav = Color.FromArgb(255, 247, 251);
                    BgRoot = Color.FromArgb(255, 252, 254);
                    BgSelected = Color.FromArgb(252, 231, 243);
                    Border = Color.FromArgb(242, 208, 228);
                }
            }
        }

        public static void ApplyAnyViewerDark()
        {
            IsDarkTheme = true;
            BgSidebar = Color.FromArgb(18, 19, 22);       // #121316
            BgSubNav = Color.FromArgb(24, 26, 31);        // #181A1F
            BgRoot = Color.FromArgb(30, 32, 37);          // #1E2025
            BgSurface = Color.FromArgb(36, 39, 46);       // #24272E
            BgElevated = Color.FromArgb(44, 48, 57);      // #2C3039
            BgSelected = Color.FromArgb(37, 45, 66);      // #252D42
            BgInput = Color.FromArgb(45, 48, 56);         // #2D3038
            Border = Color.FromArgb(56, 61, 72);          // #383D48
            BorderFocus = Color.FromArgb(59, 118, 255);   // #3B76FF

            TextPrimary = Color.FromArgb(243, 244, 246);  // #F3F4F6
            TextSecondary = Color.FromArgb(160, 168, 182);// #A0A8B6
            TextMuted = Color.FromArgb(110, 118, 134);    // #6E7686

            Accent = Color.FromArgb(47, 107, 255);        // #2F6BFF
            AccentHover = Color.FromArgb(77, 130, 255);   // #4D82FF
            Indigo = Color.FromArgb(59, 130, 246);
            IndigoHover = Color.FromArgb(96, 165, 250);
            Success = Color.FromArgb(34, 197, 94);
            Warning = Color.FromArgb(245, 158, 11);
            Danger = Color.FromArgb(239, 68, 68);

            SecondaryBtnText = Color.FromArgb(235, 239, 248);
            DisabledBg = Color.FromArgb(44, 49, 62);
        }

        public static void ApplyAnyViewerLight()
        {
            IsDarkTheme = false;
            BgSidebar = Color.FromArgb(238, 242, 248);    // #EEF2F8
            BgSubNav = Color.FromArgb(245, 247, 251);     // #F5F7FB
            BgRoot = Color.FromArgb(255, 255, 255);       // #FFFFFF
            BgSurface = Color.FromArgb(248, 250, 252);    // #F8FAFC
            BgElevated = Color.FromArgb(239, 243, 249);   // #EFF3F9
            BgSelected = Color.FromArgb(228, 238, 254);   // #E4EEFE
            BgInput = Color.FromArgb(255, 255, 255);      // #FFFFFF
            Border = Color.FromArgb(216, 224, 236);       // #D8E0EC
            BorderFocus = Color.FromArgb(37, 99, 235);    // #2563EB

            TextPrimary = Color.FromArgb(17, 24, 39);     // #111827
            TextSecondary = Color.FromArgb(75, 85, 99);   // #4B5563
            TextMuted = Color.FromArgb(132, 144, 162);    // #8490A2

            Accent = Color.FromArgb(37, 99, 235);         // #2563EB
            AccentHover = Color.FromArgb(29, 78, 216);    // #1D4ED8
            Indigo = Color.FromArgb(37, 99, 235);
            IndigoHover = Color.FromArgb(59, 130, 246);
            Success = Color.FromArgb(22, 163, 74);
            Warning = Color.FromArgb(202, 108, 12);
            Danger = Color.FromArgb(220, 38, 38);

            SecondaryBtnText = Color.FromArgb(31, 41, 55);
            DisabledBg = Color.FromArgb(228, 234, 244);
        }

        public static void ApplyHostModernDark() { ApplyAnyViewerDark(); }
        public static void ApplyHostDarkViolet() { ApplyAnyViewerDark(); }
        public static void ApplyClientSoftGreen() { ApplyThemeMode(CurrentMode); }

        public static Font FontDisplay(float size)
        {
            return new Font("Segoe UI Semibold", size, FontStyle.Bold);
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
            try
            {
                Icon assoc = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (assoc != null) return assoc;
            }
            catch { }

            using (var bmp = new Bitmap(64, 64))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                VectorIconRenderer.DrawPassionStarAppIcon(g, new RectangleF(0, 0, 64, 64), AppRoleState.IsCompiledAsHost);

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
            CornerRadius = 10;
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
            CornerRadius = 6;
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

        public static RoundButton CreateOutlineBlue(string text, int width = 80, int height = 30)
        {
            return new RoundButton
            {
                Text = text,
                NormalColor = Color.Transparent,
                HoverColor = Theme.BgSelected,
                BorderColor = Theme.Accent,
                ForeColor = Theme.Accent,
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
            {
                if (bg != Color.Transparent)
                {
                    using (var brush = new SolidBrush(bg))
                        e.Graphics.FillPath(brush, path);
                }
                if (BorderColor != Color.Transparent)
                {
                    using (var pen = new Pen(!Enabled ? Theme.Border : BorderColor, 1f))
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

    internal class ModernRadioButton : Control
    {
        private bool _checked;
        private bool _hover;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                if (_checked && Parent != null)
                {
                    foreach (Control c in Parent.Controls)
                    {
                        var rb = c as ModernRadioButton;
                        if (rb != null && rb != this && rb.GroupTag == GroupTag)
                            rb.Checked = false;
                    }
                }
                Invalidate();
                var h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public string GroupTag { get; set; }
        public event EventHandler CheckedChanged;

        public ModernRadioButton()
        {
            Size = new Size(220, 26);
            Font = Theme.FontRegular(9.5f);
            ForeColor = Theme.TextPrimary;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { base.OnClick(e); Checked = true; }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int rSize = 16;
            int ry = (Height - rSize) / 2;
            var outer = new Rectangle(2, ry, rSize, rSize);

            Color ringColor = _checked ? Theme.Accent : (_hover ? Theme.AccentHover : Theme.TextMuted);
            using (var pen = new Pen(ringColor, 1.8f))
                e.Graphics.DrawEllipse(pen, outer);

            if (_checked)
            {
                using (var br = new SolidBrush(Theme.Accent))
                    e.Graphics.FillEllipse(br, outer.X + 4, outer.Y + 4, rSize - 8, rSize - 8);
            }

            TextRenderer.DrawText(
                e.Graphics,
                Text,
                Font,
                new Rectangle(26, 0, Math.Max(10, Width - 28), Height),
                Theme.TextPrimary,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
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
            Size = new Size(42, 22);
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
            Color offColor = Theme.IsDarkTheme ? Color.FromArgb(64, 70, 84) : Color.FromArgb(203, 213, 225);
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
        public bool ShowDot { get; set; }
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
            Font = Theme.FontRegular(9f);
            ForeColor = Theme.TextPrimary;
            Cursor = Cursors.Hand;
            ShowSelectionInText = true;
            ShowDot = true;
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
            int pad = 5;
            int popW = Math.Max(Width, 186);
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

            Point screenPt = PointToScreen(new Point(0, Height + 3));
            var screen = Screen.FromControl(this).WorkingArea;
            if (screenPt.X + popW > screen.Right) screenPt.X = screen.Right - popW - 8;
            if (screenPt.Y + popH > screen.Bottom) screenPt.Y = PointToScreen(new Point(0, -popH - 3)).Y;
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
                        using (var p = Theme.CreateRoundRect(new Rectangle(0, 1, row.Width - 1, row.Height - 3), 5))
                        using (var br = new SolidBrush(rowHover ? Theme.BgElevated : Theme.BgSelected))
                            pe.Graphics.FillPath(br, p);
                    }

                    int tx = 10;
                    if (ShowDot)
                    {
                        using (var dotBr = new SolidBrush(item.DotColor))
                            pe.Graphics.FillEllipse(dotBr, 10, (row.Height - 8) / 2, 8, 8);
                        tx = 24;
                    }

                    TextRenderer.DrawText(
                        pe.Graphics,
                        item.Label,
                        isSel ? Theme.FontSemiBold(9f) : Theme.FontRegular(9f),
                        new Rectangle(tx, 0, row.Width - tx - 24, row.Height),
                        Theme.TextPrimary,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

                    if (isSel)
                    {
                        TextRenderer.DrawText(
                            pe.Graphics,
                            "✓",
                            Theme.FontBold(9.5f),
                            new Rectangle(row.Width - 24, 0, 20, row.Height),
                            Theme.Accent,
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
            using (var path = Theme.CreateRoundRect(rect, 6))
            using (var bg = new SolidBrush(_hover ? Theme.BgElevated : Theme.BgInput))
            using (var pen = new Pen(_hover ? Theme.BorderFocus : Theme.Border, 1f))
            {
                e.Graphics.FillPath(bg, path);
                e.Graphics.DrawPath(pen, path);
            }

            var sel = SelectedItem;
            int textLeft = 10;
            if (sel != null && ShowSelectionInText && ShowDot)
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
                new Rectangle(textLeft, 0, Width - textLeft - 24, Height),
                Theme.TextPrimary,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            TextRenderer.DrawText(
                e.Graphics,
                "▾",
                Theme.FontRegular(9f),
                new Rectangle(Width - 22, 0, 18, Height),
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
                dlg.Text = "Nhập mã bảo mật";
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.ClientSize = new Size(390, 192);
                dlg.BackColor = Theme.BgRoot;
                dlg.ForeColor = Theme.TextPrimary;
                NativeMethods.ApplyDarkTitleBar(dlg.Handle, true, Theme.IsDarkTheme);

                var lblTitle = new Label
                {
                    Text = "Kết nối tới " + (string.IsNullOrEmpty(peerName) ? address : peerName),
                    Font = Theme.FontBold(11f),
                    ForeColor = Theme.TextPrimary,
                    Location = new Point(22, 18),
                    Size = new Size(346, 24)
                };

                var lblHint = new Label
                {
                    Text = string.IsNullOrEmpty(hint) ? "Nhập mã bảo mật tạm thời (PIN) hoặc mã bảo mật cố định:" : hint,
                    Font = Theme.FontRegular(8.8f),
                    ForeColor = Theme.TextSecondary,
                    Location = new Point(22, 46),
                    Size = new Size(346, 24)
                };

                var txtPin = new TextBox
                {
                    Location = new Point(22, 78),
                    Size = new Size(346, 30),
                    Font = Theme.FontMono(12f),
                    BackColor = Theme.BgInput,
                    ForeColor = Theme.TextPrimary,
                    BorderStyle = BorderStyle.FixedSingle,
                    TextAlign = HorizontalAlignment.Center
                };

                var btnCancel = RoundButton.CreateSecondary("Hủy", 92, 34);
                btnCancel.Location = new Point(172, 136);
                btnCancel.Click += (s, e) => { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };

                var btnOk = new RoundButton
                {
                    Text = "OK",
                    NormalColor = Theme.Accent,
                    HoverColor = Theme.AccentHover,
                    Location = new Point(272, 136),
                    Size = new Size(96, 34)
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
