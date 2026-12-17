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
        EditPencil,
        WifiSignal,
        CopyDoc,
        RefreshSpin,
        PaperPlaneAccept,
        PaperPlaneStart,
        ShieldCheck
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
                        // Biểu tượng Ngôi sao 5 cánh Passion Star sắc nét
                        {
                            PointF[] starPts = CreateStarPolygon(x + w * 0.50f, y + h * 0.52f, w * 0.44f, w * 0.19f);
                            g.DrawPolygon(pen, starPts);
                        }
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

                    case VectorIconKind.WifiSignal:
                        g.DrawArc(pen, x + w * 0.10f, y + h * 0.18f, w * 0.80f, h * 0.74f, 225, 90);
                        g.DrawArc(pen, x + w * 0.24f, y + h * 0.38f, w * 0.52f, h * 0.50f, 225, 90);
                        g.FillEllipse(brush, x + w * 0.43f, y + h * 0.68f, w * 0.14f, h * 0.14f);
                        break;

                    case VectorIconKind.CopyDoc:
                        using (var back = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.30f, y + h * 0.12f, w * 0.54f, h * 0.62f)), 3))
                            g.DrawPath(pen, back);
                        using (var front = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + w * 0.16f, y + h * 0.28f, w * 0.54f, h * 0.60f)), 3))
                        {
                            using (var bg = new SolidBrush(Theme.BgRoot)) g.FillPath(bg, front);
                            g.DrawPath(pen, front);
                        }
                        break;

                    case VectorIconKind.RefreshSpin:
                        g.DrawArc(pen, x + w * 0.16f, y + h * 0.16f, w * 0.68f, h * 0.68f, 30, 290);
                        g.DrawLine(pen, x + w * 0.66f, y + h * 0.14f, x + w * 0.82f, y + h * 0.28f);
                        g.DrawLine(pen, x + w * 0.82f, y + h * 0.28f, x + w * 0.64f, y + h * 0.36f);
                        break;

                    case VectorIconKind.ShieldCheck:
                        using (var sh = new GraphicsPath())
                        {
                            sh.AddLine(x + w * 0.50f, y + h * 0.10f, x + w * 0.84f, y + h * 0.24f);
                            sh.AddLine(x + w * 0.84f, y + h * 0.24f, x + w * 0.80f, y + h * 0.60f);
                            sh.AddLine(x + w * 0.80f, y + h * 0.60f, x + w * 0.50f, y + h * 0.90f);
                            sh.AddLine(x + w * 0.50f, y + h * 0.90f, x + w * 0.20f, y + h * 0.60f);
                            sh.AddLine(x + w * 0.20f, y + h * 0.60f, x + w * 0.16f, y + h * 0.24f);
                            sh.CloseFigure();
                            g.DrawPath(pen, sh);
                        }
                        g.DrawLine(pen, x + w * 0.34f, y + h * 0.52f, x + w * 0.46f, y + h * 0.64f);
                        g.DrawLine(pen, x + w * 0.46f, y + h * 0.64f, x + w * 0.68f, y + h * 0.38f);
                        break;

                    case VectorIconKind.PaperPlaneAccept:
                    case VectorIconKind.PaperPlaneStart:
                        DrawPaperPlaneHero(g, bounds, kind == VectorIconKind.PaperPlaneAccept);
                        break;
                }
            }
        }

        public static PointF[] CreateStarPolygon(float cx, float cy, float outerR, float innerR, double rotationDeg = 0.0)
        {
            var pts = new PointF[10];
            double rotRad = rotationDeg * Math.PI / 180.0;
            for (int i = 0; i < 10; i++)
            {
                double ang = -Math.PI / 2.0 + rotRad + i * Math.PI / 5.0;
                float r = (i % 2 == 0) ? outerR : innerR;
                pts[i] = new PointF(cx + (float)(Math.Cos(ang) * r), cy + (float)(Math.Sin(ang) * r));
            }
            return pts;
        }

        /// <summary>
        /// Vẽ ngôi sao 5 cánh 3D đa diện (faceted star — mỗi cánh chia 2 mặt sáng/tối mượt mà, không dùng viền đen thô).
        /// </summary>
        private static void DrawFacetedStar3D(Graphics g, float cx, float cy, float outerR, float innerR, double rotDeg, Color lightFacet, Color midFacet, Color darkFacet)
        {
            PointF[] pts = CreateStarPolygon(cx, cy, outerR, innerR, rotDeg);
            PointF center = new PointF(cx, cy);

            for (int i = 0; i < 5; i++)
            {
                int tipIdx = i * 2;
                int leftValIdx = (tipIdx + 9) % 10;
                int rightValIdx = (tipIdx + 1) % 10;

                // Mặt sáng (nửa trái cánh sao đón sáng)
                Color cL = (i == 0 || i == 4) ? lightFacet : midFacet;
                // Mặt tối (nửa phải cánh sao tạo khối 3D nổi)
                Color cR = (i == 0 || i == 1) ? midFacet : darkFacet;

                using (var brL = new SolidBrush(cL))
                    g.FillPolygon(brL, new[] { center, pts[leftValIdx], pts[tipIdx] });
                using (var brR = new SolidBrush(cR))
                    g.FillPolygon(brR, new[] { center, pts[tipIdx], pts[rightValIdx] });
            }
        }

        /// <summary>
        /// Icon ứng dụng Passion Star tối giản, tương phản cực cao — nhìn rõ hình ngôi sao ngay cả ở 16x16px trên System Tray!
        /// Host: nền gradient Hồng-Cam Passion Star + ngôi sao trắng sắc nét.
        /// Client: nền gradient Xanh Sky-Royal + ngôi sao trắng sắc nét.
        /// </summary>
        public static void DrawPassionStarAppIcon(Graphics g, RectangleF b, bool isHost)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = b.X, y = b.Y, w = b.Width, h = b.Height;
            float s = Math.Min(w, h);
            float pad = Math.Max(1f, s * 0.04f);

            Color bgTop = isHost ? Color.FromArgb(255, 107, 74) : Color.FromArgb(56, 189, 248);
            Color bgBot = isHost ? Color.FromArgb(236, 36, 98) : Color.FromArgb(37, 99, 235);

            var bgRect = new RectangleF(x + pad, y + pad, w - pad * 2, h - pad * 2);
            using (var bgPath = Theme.CreateRoundRect(Rectangle.Round(bgRect), Math.Max(4, (int)(s * 0.25f))))
            using (var bgBrush = new LinearGradientBrush(bgRect, bgTop, bgBot, 135f))
            {
                g.FillPath(bgBrush, bgPath);
            }

            // Ngôi sao 5 cánh trắng tinh khôi chiếm 70% khung, tách 2 mặt nhẹ tạo độ nổi sang trọng
            float cx = x + w * 0.50f;
            float cy = y + h * 0.525f;
            float outerR = s * 0.365f;
            float innerR = s * 0.165f;

            DrawFacetedStar3D(
                g, cx, cy, outerR, innerR, 0.0,
                Color.White,
                Color.FromArgb(245, 247, 255),
                isHost ? Color.FromArgb(255, 218, 228) : Color.FromArgb(214, 232, 255));
        }

        /// <summary>
        /// Đồ họa Hero tối giản cao cấp mang dấu ấn Ngôi sao 3D Passion Star (không viền đen thô, hợp cả Dark & Light).
        /// </summary>
        public static void DrawPaperPlaneHero(Graphics g, RectangleF b, bool isLeftAccept)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = b.X, y = b.Y, w = b.Width, h = b.Height;
            float s = Math.Min(w, h);
            float cx = x + w * 0.50f;
            float cy = y + h * 0.46f;

            // Bóng đổ mềm đáy
            using (var shBr = new SolidBrush(Theme.IsDarkTheme ? Color.FromArgb(42, 0, 0, 0) : Color.FromArgb(18, 37, 99, 235)))
                g.FillEllipse(shBr, cx - s * 0.34f, y + h * 0.84f, s * 0.68f, s * 0.11f);

            if (isLeftAccept)
            {
                // BÊN TRÁI (Thiết bị này / Chấp nhận điều khiển):
                // Vòng hào quang bán trong suốt mềm + Ngôi sao 3D đa diện Passion Star (Hồng Coral -> Đỏ Dâu)
                float glowR = s * 0.44f;
                using (var glowPath = new GraphicsPath())
                {
                    glowPath.AddEllipse(cx - glowR, cy - glowR, glowR * 2, glowR * 2);
                    using (var pgb = new PathGradientBrush(glowPath))
                    {
                        pgb.CenterColor = Color.FromArgb(Theme.IsDarkTheme ? 52 : 34, 255, 72, 118);
                        pgb.SurroundColors = new[] { Color.FromArgb(0, 255, 72, 118) };
                        g.FillPath(pgb, glowPath);
                    }
                }

                // Vòng quỹ đạo mảnh thanh thoát
                float ringR = s * 0.37f;
                using (var ringBr = new LinearGradientBrush(new RectangleF(cx - ringR, cy - ringR, ringR * 2, ringR * 2),
                    Color.FromArgb(Theme.IsDarkTheme ? 160 : 120, 255, 122, 82),
                    Color.FromArgb(Theme.IsDarkTheme ? 50 : 35, 255, 48, 108), 45f))
                using (var ringPen = new Pen(ringBr, Math.Max(1.8f, s * 0.022f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawArc(ringPen, cx - ringR, cy - ringR, ringR * 2, ringR * 2, -55, 255);
                }

                // Ngôi sao 3D đa diện Hồng-Cam mượt mà (không viền đen thô)
                DrawFacetedStar3D(
                    g, cx, cy + s * 0.02f, s * 0.33f, s * 0.145f, 0.0,
                    Color.FromArgb(255, 162, 118), // mặt đón sáng (cam đào sáng)
                    Color.FromArgb(255, 78, 116),  // mặt trung gian (hồng san hô)
                    Color.FromArgb(204, 34, 88));  // mặt khối tối (đỏ dâu sâu)

                // Một ngôi sao phụ nhỏ lấp lánh góc trên phải
                DrawFacetedStar3D(
                    g, cx + s * 0.32f, cy - s * 0.25f, s * 0.085f, s * 0.036f, 15.0,
                    Color.FromArgb(147, 217, 255),
                    Color.FromArgb(56, 189, 248),
                    Color.FromArgb(37, 99, 235));
            }
            else
            {
                // BÊN PHẢI (Bắt đầu điều khiển):
                // Dải luồng sáng mềm mượt bán trong suốt + Ngôi sao 3D đa diện Xanh Sapphire phóng chéo tinh tế
                float scx = cx + s * 0.09f;
                float scy = cy - s * 0.02f;

                // Vùng sáng tỏa mềm sau ngôi sao
                float glowR = s * 0.42f;
                using (var glowPath = new GraphicsPath())
                {
                    glowPath.AddEllipse(scx - glowR, scy - glowR, glowR * 2, glowR * 2);
                    using (var pgb = new PathGradientBrush(glowPath))
                    {
                        pgb.CenterColor = Color.FromArgb(Theme.IsDarkTheme ? 58 : 36, 56, 148, 255);
                        pgb.SurroundColors = new[] { Color.FromArgb(0, 56, 148, 255) };
                        g.FillPath(pgb, glowPath);
                    }
                }

                // Dải vệt ánh sáng mờ dần (tail fade mượt, KHÔNG thô cứng!)
                PointF tailStart = new PointF(cx - s * 0.44f, cy + s * 0.28f);
                PointF tailEnd = new PointF(scx, scy);
                using (var tailBr = new LinearGradientBrush(tailStart, tailEnd, Color.FromArgb(0, 56, 189, 248), Color.FromArgb(Theme.IsDarkTheme ? 155 : 120, 59, 130, 246)))
                {
                    PointF[] ribbon = new[]
                    {
                        new PointF(scx - s * 0.06f, scy - s * 0.10f),
                        new PointF(scx + s * 0.04f, scy + s * 0.10f),
                        new PointF(cx - s * 0.44f, cy + s * 0.30f),
                        new PointF(cx - s * 0.48f, cy + s * 0.22f)
                    };
                    g.FillPolygon(tailBr, ribbon);
                }

                // Tia phụ mảnh phía dưới (mờ dần về đuôi)
                using (var subBr = new LinearGradientBrush(new PointF(cx - s * 0.38f, cy + s * 0.36f), new PointF(scx - s * 0.02f, scy + s * 0.10f),
                    Color.FromArgb(0, 255, 86, 130), Color.FromArgb(Theme.IsDarkTheme ? 145 : 110, 255, 86, 130)))
                using (var subPen = new Pen(subBr, Math.Max(2.2f, s * 0.030f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(subPen, cx - s * 0.38f, cy + s * 0.36f, scx - s * 0.04f, scy + s * 0.12f);
                }

                // Ngôi sao 3D đa diện Xanh Sapphire nghiêng nhẹ 12 độ đầy sức phóng (không viền đen)
                DrawFacetedStar3D(
                    g, scx, scy, s * 0.32f, s * 0.142f, 12.0,
                    Color.FromArgb(148, 212, 255), // mặt đón sáng (xanh băng)
                    Color.FromArgb(59, 130, 246),  // mặt trung gian (xanh royal)
                    Color.FromArgb(29, 78, 216));  // mặt khối tối (sapphire sâu)

                // Ngôi sao phụ nhỏ hồng san hô phía đuôi tạo điểm nhấn đồng bộ Passion Star
                DrawFacetedStar3D(
                    g, cx - s * 0.34f, cy + s * 0.06f, s * 0.075f, s * 0.032f, -10.0,
                    Color.FromArgb(255, 165, 125),
                    Color.FromArgb(255, 78, 118),
                    Color.FromArgb(204, 34, 88));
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
                using (var p = Theme.CreateRoundRect(new Rectangle(8, 4, Width - 16, Height - 8), 8))
                using (var br = new SolidBrush(Theme.BgElevated))
                    e.Graphics.FillPath(br, p);
            }
            if (_active)
            {
                // Clean AnyViewer left blue accent bar
                using (var bar = new SolidBrush(Theme.Accent))
                    e.Graphics.FillRectangle(bar, 0, 14, 3, Height - 28);
            }

            Color ic = _active ? Theme.Accent : (_hover ? Theme.TextPrimary : Theme.TextSecondary);
            VectorIconRenderer.Draw(e.Graphics, IconKind, new RectangleF((Width - 22) / 2f, 11f, 22f, 22f), ic);

            TextRenderer.DrawText(
                e.Graphics,
                Text,
                _active ? Theme.FontSemiBold(7.5f) : Theme.FontRegular(7.5f),
                new Rectangle(2, 37, Width - 4, 16),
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
