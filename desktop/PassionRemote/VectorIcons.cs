using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PassionRemote
{
    internal enum VectorIconKind
    {
        NavConnect,
        NavDevices,
        NavMc,
        NavAssistant,
        NavMonitor,
        NavMessages,
        NavSettings,
        WinGrid,
        AdminPin,
        OneClickControl,
        ViewScreen,
        FileTransfer,
        QuickMessage,
        ClipboardSync,
        Properties,
        SnapshotCamera,
        Lock,
        Power,
        EditPencil
    }

    internal static class VectorIconRenderer
    {
        public static void Draw(Graphics g, VectorIconKind kind, RectangleF bounds, Color color)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = bounds.X;
            float y = bounds.Y;
            float w = bounds.Width;
            float h = bounds.Height;
            float stroke = Math.Max(1.6f, Math.Min(w, h) / 13f);

            using (var pen = new Pen(color, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(color))
            {
                switch (kind)
                {
                    case VectorIconKind.NavConnect:
                        // Clean lightning/bridge arrow icon
                        g.DrawLine(pen, x + w * 0.25f, y + h * 0.80f, x + w * 0.44f, y + h * 0.20f);
                        g.DrawLine(pen, x + w * 0.75f, y + h * 0.80f, x + w * 0.56f, y + h * 0.20f);
                        g.DrawLine(pen, x + w * 0.34f, y + h * 0.58f, x + w * 0.66f, y + h * 0.58f);
                        break;

                    case VectorIconKind.NavDevices:
                        // Monitor + companion device (matches reference Devices tab icon)
                        using (var p = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.08f, y + h * 0.16f, w * 0.68f, h * 0.50f)), 3))
                            g.DrawPath(pen, p);
                        g.DrawLine(pen, x + w * 0.26f, y + h * 0.80f, x + w * 0.58f, y + h * 0.80f);
                        g.DrawLine(pen, x + w * 0.42f, y + h * 0.66f, x + w * 0.42f, y + h * 0.80f);
                        using (var p2 = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.66f, y + h * 0.42f, w * 0.26f, h * 0.42f)), 3))
                        {
                            using (var bg = new SolidBrush(Theme.BgSurface)) g.FillPath(bg, p2);
                            g.DrawPath(pen, p2);
                        }
                        break;

                    case VectorIconKind.NavMc:
                        // Crisp studio microphone icon for Máy MC
                        using (var mic = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.34f, y + h * 0.12f, w * 0.32f, h * 0.44f)), 5))
                            g.DrawPath(pen, mic);
                        g.DrawArc(pen, x + w * 0.22f, y + h * 0.30f, w * 0.56f, h * 0.42f, 0, 180);
                        g.DrawLine(pen, x + w * 0.50f, y + h * 0.72f, x + w * 0.50f, y + h * 0.88f);
                        g.DrawLine(pen, x + w * 0.34f, y + h * 0.88f, x + w * 0.66f, y + h * 0.88f);
                        break;

                    case VectorIconKind.NavAssistant:
                        // Crisp user + desk / headset icon for Máy Trợ lí
                        g.DrawEllipse(pen, x + w * 0.32f, y + h * 0.14f, w * 0.36f, h * 0.36f);
                        g.DrawArc(pen, x + w * 0.16f, y + h * 0.54f, w * 0.68f, h * 0.48f, 180, 180);
                        break;

                    case VectorIconKind.NavMonitor:
                        // 2x2 grid monitor wall icon
                        using (var g1 = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.10f, y + h * 0.12f, w * 0.35f, h * 0.34f)), 2)) g.DrawPath(pen, g1);
                        using (var g2 = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.55f, y + h * 0.12f, w * 0.35f, h * 0.34f)), 2)) g.DrawPath(pen, g2);
                        using (var g3 = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.10f, y + h * 0.56f, w * 0.35f, h * 0.34f)), 2)) g.DrawPath(pen, g3);
                        using (var g4 = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.55f, y + h * 0.56f, w * 0.35f, h * 0.34f)), 2)) g.DrawPath(pen, g4);
                        break;

                    case VectorIconKind.SnapshotCamera:
                        // Crisp camera icon
                        using (var cam = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.10f, y + h * 0.26f, w * 0.80f, h * 0.58f)), 5))
                            g.DrawPath(pen, cam);
                        g.DrawLine(pen, x + w * 0.32f, y + h * 0.26f, x + w * 0.40f, y + h * 0.14f);
                        g.DrawLine(pen, x + w * 0.40f, y + h * 0.14f, x + w * 0.60f, y + h * 0.14f);
                        g.DrawLine(pen, x + w * 0.60f, y + h * 0.14f, x + w * 0.68f, y + h * 0.26f);
                        float lr = Math.Min(w, h) * 0.17f;
                        g.DrawEllipse(pen, x + w * 0.50f - lr, y + h * 0.55f - lr, lr * 2, lr * 2);
                        break;

                    case VectorIconKind.NavMessages:
                        using (var p = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.12f, y + h * 0.16f, w * 0.76f, h * 0.54f)), 5))
                            g.DrawPath(pen, p);
                        g.DrawLine(pen, x + w * 0.28f, y + h * 0.70f, x + w * 0.22f, y + h * 0.86f);
                        g.DrawLine(pen, x + w * 0.22f, y + h * 0.86f, x + w * 0.44f, y + h * 0.70f);
                        g.DrawLine(pen, x + w * 0.28f, y + h * 0.36f, x + w * 0.72f, y + h * 0.36f);
                        g.DrawLine(pen, x + w * 0.28f, y + h * 0.52f, x + w * 0.58f, y + h * 0.52f);
                        break;

                    case VectorIconKind.NavSettings:
                        float cx = x + w / 2f;
                        float cy = y + h / 2f;
                        float rOuter = Math.Min(w, h) * 0.34f;
                        float rInner = Math.Min(w, h) * 0.14f;
                        g.DrawEllipse(pen, cx - rInner, cy - rInner, rInner * 2, rInner * 2);
                        g.DrawEllipse(pen, cx - rOuter * 0.82f, cy - rOuter * 0.82f, rOuter * 1.64f, rOuter * 1.64f);
                        for (int i = 0; i < 8; i++)
                        {
                            double ang = i * Math.PI / 4.0;
                            float x1 = cx + (float)(Math.Cos(ang) * rOuter * 0.85f);
                            float y1 = cy + (float)(Math.Sin(ang) * rOuter * 0.85f);
                            float x2 = cx + (float)(Math.Cos(ang) * rOuter * 1.18f);
                            float y2 = cy + (float)(Math.Sin(ang) * rOuter * 1.18f);
                            g.DrawLine(pen, x1, y1, x2, y2);
                        }
                        break;

                    case VectorIconKind.WinGrid:
                        float gap = Math.Max(1.6f, w * 0.10f);
                        float cell = (w - gap * 3) / 2f;
                        float ox = x + gap;
                        float oy = y + (h - (cell * 2 + gap)) / 2f;
                        g.FillRectangle(brush, ox, oy, cell, cell);
                        g.FillRectangle(brush, ox + cell + gap, oy, cell, cell);
                        g.FillRectangle(brush, ox, oy + cell + gap, cell, cell);
                        g.FillRectangle(brush, ox + cell + gap, oy + cell + gap, cell, cell);
                        break;

                    case VectorIconKind.AdminPin:
                        float pcx = x + w * 0.5f;
                        float pr = w * 0.32f;
                        g.FillEllipse(brush, pcx - pr, y + h * 0.10f, pr * 2, pr * 2);
                        g.FillPolygon(brush, new[]
                        {
                            new PointF(pcx - pr * 0.82f, y + h * 0.50f),
                            new PointF(pcx + pr * 0.82f, y + h * 0.50f),
                            new PointF(pcx, y + h * 0.90f)
                        });
                        using (var hole = new SolidBrush(Theme.BgSurface))
                            g.FillEllipse(hole, pcx - pr * 0.36f, y + h * 0.24f, pr * 0.72f, pr * 0.72f);
                        break;

                    case VectorIconKind.OneClickControl:
                        // Touch/click ripple + crisp pointer hand/cursor
                        g.DrawArc(pen, x + w * 0.24f, y + h * 0.08f, w * 0.44f, h * 0.44f, 195, 150);
                        g.DrawLine(pen, x + w * 0.46f, y + h * 0.22f, x + w * 0.46f, y + h * 0.58f);
                        using (var palm = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.32f, y + h * 0.46f, w * 0.42f, h * 0.40f)), 6))
                            g.DrawPath(pen, palm);
                        g.DrawLine(pen, x + w * 0.32f, y + h * 0.64f, x + w * 0.22f, y + h * 0.54f);
                        break;

                    case VectorIconKind.ViewScreen:
                        // Crisp Eye icon
                        using (var eyePath = new GraphicsPath())
                        {
                            eyePath.AddBezier(
                                new PointF(x + w * 0.08f, y + h * 0.50f),
                                new PointF(x + w * 0.30f, y + h * 0.16f),
                                new PointF(x + w * 0.70f, y + h * 0.16f),
                                new PointF(x + w * 0.92f, y + h * 0.50f));
                            eyePath.AddBezier(
                                new PointF(x + w * 0.92f, y + h * 0.50f),
                                new PointF(x + w * 0.70f, y + h * 0.84f),
                                new PointF(x + w * 0.30f, y + h * 0.84f),
                                new PointF(x + w * 0.08f, y + h * 0.50f));
                            g.DrawPath(pen, eyePath);
                        }
                        float prEye = Math.Min(w, h) * 0.15f;
                        g.DrawEllipse(pen, x + w * 0.5f - prEye, y + h * 0.5f - prEye, prEye * 2, prEye * 2);
                        g.FillEllipse(brush, x + w * 0.5f - prEye * 0.4f, y + h * 0.5f - prEye * 0.4f, prEye * 0.8f, prEye * 0.8f);
                        break;

                    case VectorIconKind.FileTransfer:
                        // Document with two-way arrows
                        using (var doc = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.18f, y + h * 0.10f, w * 0.64f, h * 0.80f)), 4))
                            g.DrawPath(pen, doc);
                        g.DrawLine(pen, x + w * 0.32f, y + h * 0.42f, x + w * 0.68f, y + h * 0.42f);
                        g.DrawLine(pen, x + w * 0.58f, y + h * 0.32f, x + w * 0.68f, y + h * 0.42f);
                        g.DrawLine(pen, x + w * 0.58f, y + h * 0.52f, x + w * 0.68f, y + h * 0.42f);
                        g.DrawLine(pen, x + w * 0.68f, y + h * 0.64f, x + w * 0.32f, y + h * 0.64f);
                        g.DrawLine(pen, x + w * 0.42f, y + h * 0.54f, x + w * 0.32f, y + h * 0.64f);
                        g.DrawLine(pen, x + w * 0.42f, y + h * 0.74f, x + w * 0.32f, y + h * 0.64f);
                        break;

                    case VectorIconKind.QuickMessage:
                        using (var msg = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.12f, y + h * 0.16f, w * 0.76f, h * 0.56f)), 6))
                            g.DrawPath(pen, msg);
                        g.DrawLine(pen, x + w * 0.30f, y + h * 0.72f, x + w * 0.22f, y + h * 0.88f);
                        g.DrawLine(pen, x + w * 0.22f, y + h * 0.88f, x + w * 0.46f, y + h * 0.72f);
                        g.DrawLine(pen, x + w * 0.28f, y + h * 0.38f, x + w * 0.72f, y + h * 0.38f);
                        g.DrawLine(pen, x + w * 0.28f, y + h * 0.54f, x + w * 0.56f, y + h * 0.54f);
                        break;

                    case VectorIconKind.ClipboardSync:
                        // Screen cast / clipboard sync icon
                        using (var box = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.12f, y + h * 0.18f, w * 0.76f, h * 0.58f)), 4))
                            g.DrawPath(pen, box);
                        g.DrawArc(pen, x + w * 0.04f, y + h * 0.56f, w * 0.42f, h * 0.42f, 270, 90);
                        g.DrawArc(pen, x + w * 0.08f, y + h * 0.64f, w * 0.26f, h * 0.26f, 270, 90);
                        g.FillEllipse(brush, x + w * 0.20f, y + h * 0.76f, w * 0.08f, h * 0.08f);
                        break;

                    case VectorIconKind.Properties:
                        // Circled 'i' icon (matches reference Properties icon)
                        g.DrawEllipse(pen, x + w * 0.12f, y + h * 0.12f, w * 0.76f, h * 0.76f);
                        g.FillEllipse(brush, x + w * 0.45f, y + h * 0.28f, w * 0.10f, h * 0.10f);
                        g.DrawLine(pen, x + w * 0.50f, y + h * 0.45f, x + w * 0.50f, y + h * 0.72f);
                        break;

                    case VectorIconKind.Lock:
                        using (var lbody = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.20f, y + h * 0.44f, w * 0.60f, h * 0.46f)), 3))
                            g.DrawPath(pen, lbody);
                        g.DrawArc(pen, x + w * 0.30f, y + h * 0.14f, w * 0.40f, h * 0.50f, 180, 180);
                        g.FillEllipse(brush, x + w * 0.45f, y + h * 0.60f, w * 0.10f, h * 0.10f);
                        break;

                    case VectorIconKind.Power:
                        g.DrawArc(pen, x + w * 0.18f, y + h * 0.22f, w * 0.64f, h * 0.64f, -55, 290);
                        g.DrawLine(pen, x + w * 0.50f, y + h * 0.12f, x + w * 0.50f, y + h * 0.50f);
                        break;

                    case VectorIconKind.EditPencil:
                        g.DrawLine(pen, x + w * 0.20f, y + h * 0.80f, x + w * 0.74f, y + h * 0.26f);
                        g.DrawLine(pen, x + w * 0.62f, y + h * 0.18f, x + w * 0.82f, y + h * 0.38f);
                        g.DrawLine(pen, x + w * 0.16f, y + h * 0.84f, x + w * 0.34f, y + h * 0.80f);
                        break;
                }
            }
        }
    }

    internal class ActionTileButton : Control
    {
        public VectorIconKind IconKind { get; set; }
        public Color IconColor { get; set; }
        public string SubCaption { get; set; }
        private bool _hover;
        private bool _pressed;

        public ActionTileButton()
        {
            Size = new Size(136, 98);
            IconColor = Theme.AccentHover;
            ForeColor = Theme.TextPrimary;
            Font = Theme.FontSemiBold(9.2f);
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(1, 1, Width - 3, Height - 3);

            if (_hover || _pressed)
            {
                Color bg = _pressed ? Theme.BgSelected : Theme.BgElevated;
                using (var path = Theme.CreateRoundRect(rect, 12))
                using (var br = new SolidBrush(bg))
                using (var pen = new Pen(_hover ? Theme.BorderFocus : Color.Transparent, 1f))
                {
                    e.Graphics.FillPath(br, path);
                    e.Graphics.DrawPath(pen, path);
                }
            }

            Color ic = Enabled ? IconColor : Theme.TextMuted;
            Color fc = Enabled ? Theme.TextPrimary : Theme.TextMuted;

            float iconSize = Math.Max(26f, Math.Min(38f, Height * 0.36f));
            float iconTop = Math.Max(8f, (Height - iconSize - 38f) / 2f);
            var iconRect = new RectangleF((Width - iconSize) / 2f, iconTop, iconSize, iconSize);
            VectorIconRenderer.Draw(e.Graphics, IconKind, iconRect, ic);

            int textTop = (int)(iconTop + iconSize + 6);
            TextRenderer.DrawText(
                e.Graphics,
                Text,
                Font,
                new Rectangle(4, textTop, Width - 8, 22),
                fc,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            if (!string.IsNullOrEmpty(SubCaption))
            {
                TextRenderer.DrawText(
                    e.Graphics,
                    SubCaption,
                    Theme.FontRegular(7.6f),
                    new Rectangle(4, textTop + 19, Width - 8, 16),
                    Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    internal class SidebarNavButton : Control
    {
        public VectorIconKind IconKind { get; set; }
        public string TooltipLabel { get; set; }
        private bool _active;
        private bool _hover;

        public bool Active
        {
            get { return _active; }
            set { if (_active != value) { _active = value; Invalidate(); } }
        }

        public SidebarNavButton()
        {
            Size = new Size(72, 62);
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (_hover && !_active)
            {
                using (var p = Theme.CreateRoundRect(new Rectangle(8, 4, Width - 16, Height - 8), 10))
                using (var br = new SolidBrush(Theme.BgElevated))
                    e.Graphics.FillPath(br, p);
            }
            if (_active)
            {
                using (var p = Theme.CreateRoundRect(new Rectangle(8, 4, Width - 16, Height - 8), 10))
                using (var br = new SolidBrush(Theme.BgSelected))
                    e.Graphics.FillPath(br, p);
                // Active accent left bar
                using (var bar = new SolidBrush(Theme.AccentHover))
                    e.Graphics.FillRectangle(bar, 0, 14, 3, Height - 28);
            }

            Color ic = _active ? Theme.AccentHover : (_hover ? Theme.TextPrimary : Theme.TextSecondary);
            VectorIconRenderer.Draw(e.Graphics, IconKind, new RectangleF((Width - 24) / 2f, 11f, 24f, 24f), ic);

            TextRenderer.DrawText(
                e.Graphics,
                Text,
                _active ? Theme.FontSemiBold(7.6f) : Theme.FontRegular(7.6f),
                new Rectangle(2, 39, Width - 4, 16),
                ic,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    internal class DashedDropZonePanel : Panel
    {
        public string Caption { get; set; }
        public string LinkText { get; set; }
        private bool _dragHover;
        private bool _mouseHover;

        public event Action BrowseClicked;
        public event Action<string[]> FilesDropped;

        public DashedDropZonePanel()
        {
            Caption = "Gửi tệp nhanh: kéo thả tệp vào đây hoặc";
            LinkText = "chọn tệp";
            AllowDrop = true;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
            BackColor = Color.Transparent;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _mouseHover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _mouseHover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { base.OnClick(e); var h = BrowseClicked; if (h != null) h(); }

        protected override void OnDragEnter(DragEventArgs drgevent)
        {
            base.OnDragEnter(drgevent);
            if (drgevent.Data.GetDataPresent(DataFormats.FileDrop))
            {
                drgevent.Effect = DragDropEffects.Copy;
                _dragHover = true;
                Invalidate();
            }
        }

        protected override void OnDragLeave(EventArgs e)
        {
            base.OnDragLeave(e);
            _dragHover = false;
            Invalidate();
        }

        protected override void OnDragDrop(DragEventArgs drgevent)
        {
            base.OnDragDrop(drgevent);
            _dragHover = false;
            Invalidate();
            var files = drgevent.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0)
            {
                var h = FilesDropped;
                if (h != null) h(files);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(1, 1, Width - 3, Height - 3);
            Color fill = _dragHover ? Theme.BgSelected : (_mouseHover ? Theme.BgElevated : Theme.BgSurface);
            Color border = _dragHover ? Theme.AccentHover : (_mouseHover ? Theme.Accent : Theme.Border);

            using (var path = Theme.CreateRoundRect(rect, 10))
            using (var br = new SolidBrush(fill))
            using (var pen = new Pen(border, 1.3f) { DashStyle = DashStyle.Dash })
            {
                e.Graphics.FillPath(br, path);
                e.Graphics.DrawPath(pen, path);
            }

            string full = Caption + " " + LinkText;
            Size sAll = TextRenderer.MeasureText(full, Theme.FontRegular(9.3f));
            Size sCap = TextRenderer.MeasureText(Caption + " ", Theme.FontRegular(9.3f));
            int startX = Math.Max(10, (Width - sAll.Width) / 2);
            int y = (Height - sAll.Height) / 2;

            TextRenderer.DrawText(e.Graphics, Caption + " ", Theme.FontRegular(9.3f), new Point(startX, y), Theme.TextSecondary);
            TextRenderer.DrawText(e.Graphics, LinkText, Theme.FontSemiBold(9.3f), new Point(startX + sCap.Width - 6, y), Theme.AccentHover);
        }
    }
}
