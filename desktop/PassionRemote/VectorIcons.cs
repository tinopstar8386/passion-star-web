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

        public static PointF[] CreateStarPolygon(float cx, float cy, float outerR, float innerR)
        {
            var pts = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double ang = -Math.PI / 2.0 + i * Math.PI / 5.0;
                float r = (i % 2 == 0) ? outerR : innerR;
                pts[i] = new PointF(cx + (float)(Math.Cos(ang) * r), cy + (float)(Math.Sin(ang) * r));
            }
            return pts;
        }

        private static void DrawDiagonalStreak(Graphics g, float x1, float y1, float x2, float y2, float thickness, Color c1, Color c2)
        {
            using (var br = new LinearGradientBrush(new PointF(x1, y1), new PointF(x2, y2), c1, c2))
            using (var pen = new Pen(br, thickness) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pen, x1, y1, x2, y2);
            }
        }

        /// <summary>
        /// Vẽ icon ứng dụng Passion Star độc quyền (Ngôi sao hồng-cam / xanh băng + vòng quỹ đạo + vệt tốc độ).
        /// </summary>
        public static void DrawPassionStarAppIcon(Graphics g, RectangleF b, bool isHost)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = b.X, y = b.Y, w = b.Width, h = b.Height;
            float cx = x + w * 0.50f;
            float cy = y + h * 0.52f;
            float s = Math.Min(w, h);

            Color bg1 = isHost ? Color.FromArgb(14, 21, 38) : Color.FromArgb(15, 29, 52);
            Color bg2 = isHost ? Color.FromArgb(24, 34, 58) : Color.FromArgb(22, 46, 78);

            using (var bgPath = Theme.CreateRoundRect(Rectangle.Round(new RectangleF(x + 2, y + 2, w - 4, h - 4)), (int)(s * 0.26f)))
            using (var bgBrush = new LinearGradientBrush(b, bg1, bg2, 45f))
            {
                g.FillPath(bgBrush, bgPath);
            }

            // Vệt tốc độ chéo góc 32 độ mang dấu ấn Passion Star
            Color streakA = isHost ? Color.FromArgb(56, 189, 248) : Color.FromArgb(255, 64, 129);
            Color streakB = isHost ? Color.FromArgb(14, 165, 233) : Color.FromArgb(255, 138, 76);
            DrawDiagonalStreak(g, x + w * 0.14f, y + h * 0.72f, x + w * 0.56f, y + h * 0.44f, s * 0.085f, streakA, streakB);
            DrawDiagonalStreak(g, x + w * 0.18f, y + h * 0.83f, x + w * 0.52f, y + h * 0.60f, s * 0.065f, streakB, streakA);

            // Vòng tròn năng lượng bao quanh sao
            using (var ringBr = new LinearGradientBrush(b, Color.FromArgb(255, 152, 67), Color.FromArgb(255, 42, 109), 50f))
            using (var ringPen = new Pen(ringBr, s * 0.055f))
            {
                g.DrawEllipse(ringPen, cx - s * 0.30f, cy - s * 0.30f, s * 0.60f, s * 0.60f);
            }

            // Ngôi sao 5 cánh Passion Star (viền sáng + thân gradient hồng-cam + lõi tối sâu)
            PointF[] outerStar = CreateStarPolygon(cx, cy, s * 0.36f, s * 0.155f);
            PointF[] midStar = CreateStarPolygon(cx, cy, s * 0.29f, s * 0.125f);
            PointF[] coreStar = CreateStarPolygon(cx, cy, s * 0.145f, s * 0.064f);

            using (var darkRim = new SolidBrush(Color.FromArgb(13, 21, 34)))
                g.FillPolygon(darkRim, outerStar);

            using (var rimPen = new Pen(Color.FromArgb(215, 232, 248), Math.Max(1.1f, s * 0.025f)) { LineJoin = LineJoin.Round })
                g.DrawPolygon(rimPen, outerStar);

            Color starTop = isHost ? Color.FromArgb(255, 136, 62) : Color.FromArgb(56, 189, 248);
            Color starBot = isHost ? Color.FromArgb(255, 34, 96) : Color.FromArgb(37, 99, 235);
            using (var starBr = new LinearGradientBrush(new RectangleF(cx - s * 0.32f, cy - s * 0.32f, s * 0.64f, s * 0.64f), starTop, starBot, 90f))
                g.FillPolygon(starBr, midStar);

            using (var coreBr = new SolidBrush(Color.FromArgb(13, 21, 34)))
                g.FillPolygon(coreBr, coreStar);
        }

        /// <summary>
        /// Vẽ đồ họa Hero phong cách logo Passion Star riêng biệt cho trang chính (thay hoàn toàn máy bay giấy AnyViewer).
        /// </summary>
        public static void DrawPaperPlaneHero(Graphics g, RectangleF b, bool isLeftAccept)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = b.X, y = b.Y, w = b.Width, h = b.Height;
            float cx = x + w * 0.50f;
            float cy = y + h * 0.48f;
            float s = Math.Min(w, h);

            Color navyDark = Theme.IsDarkTheme ? Color.FromArgb(14, 21, 34) : Color.FromArgb(18, 28, 45);
            Color silverEdge = Theme.IsDarkTheme ? Color.FromArgb(172, 194, 214) : Color.FromArgb(94, 118, 144);
            Color coralTop = Color.FromArgb(255, 142, 66);
            Color neonPink = Color.FromArgb(255, 38, 98);
            Color skyLight = Color.FromArgb(72, 206, 255);
            Color skyDeep = Color.FromArgb(14, 145, 248);
            Color dotInk = Theme.IsDarkTheme ? Color.FromArgb(116, 134, 158) : Color.FromArgb(26, 39, 58);

            // Bóng mềm nhẹ bên dưới
            using (var shBr = new SolidBrush(Theme.IsDarkTheme ? Color.FromArgb(40, 0, 0, 0) : Color.FromArgb(22, 15, 23, 42)))
                g.FillEllipse(shBr, cx - s * 0.36f, y + h * 0.85f, s * 0.72f, s * 0.12f);

            if (isLeftAccept)
            {
                // BÊN TRÁI (CHẤP NHẬN ĐIỀU KHIỂN): Huy hiệu Passion Star Orbit — Ngôi sao trung tâm trong vòng quỹ đạo + vệt tín hiệu đón vào
                // 3 vệt tốc độ chéo góc trái-dưới -> phải-trên giống logo Passion Star
                DrawDiagonalStreak(g, cx - s * 0.52f, cy + s * 0.24f, cx + s * 0.24f, cy - s * 0.20f, s * 0.082f, skyLight, skyDeep);
                DrawDiagonalStreak(g, cx - s * 0.48f, cy + s * 0.34f, cx + s * 0.16f, cy - s * 0.04f, s * 0.072f, skyDeep, Color.FromArgb(37, 99, 235));

                // Vệt động lực ngắn góc phải trên
                DrawDiagonalStreak(g, cx + s * 0.34f, cy - s * 0.26f, cx + s * 0.48f, cy - s * 0.35f, s * 0.052f, dotInk, dotInk);
                DrawDiagonalStreak(g, cx + s * 0.38f, cy - s * 0.14f, cx + s * 0.50f, cy - s * 0.22f, s * 0.052f, dotInk, dotInk);

                // Vòng tròn quỹ đạo kép (ngoài tối, giữa gradient cam->hồng)
                float ringR = s * 0.35f;
                using (var outerRingPen = new Pen(navyDark, s * 0.105f))
                    g.DrawEllipse(outerRingPen, cx - ringR, cy - ringR, ringR * 2, ringR * 2);
                using (var ringGrad = new LinearGradientBrush(new RectangleF(cx - ringR, cy - ringR, ringR * 2, ringR * 2), coralTop, neonPink, 45f))
                using (var ringPen = new Pen(ringGrad, s * 0.062f))
                    g.DrawEllipse(ringPen, cx - ringR, cy - ringR, ringR * 2, ringR * 2);

                // Các chấm sao vệ tinh
                using (var dBr = new SolidBrush(dotInk))
                {
                    g.FillEllipse(dBr, cx - s * 0.46f, cy + s * 0.02f, s * 0.062f, s * 0.062f);
                    g.FillEllipse(dBr, cx + s * 0.42f, cy + s * 0.06f, s * 0.058f, s * 0.058f);
                }
                using (var sparkBr = new SolidBrush(coralTop))
                {
                    g.FillEllipse(sparkBr, cx - s * 0.18f, cy - s * 0.21f, s * 0.036f, s * 0.036f);
                    g.FillEllipse(sparkBr, cx - s * 0.12f, cy - s * 0.25f, s * 0.028f, s * 0.028f);
                }

                // Ngôi sao 5 cánh Passion Star chính giữa
                PointF[] starOuter = CreateStarPolygon(cx, cy + s * 0.02f, s * 0.42f, s * 0.175f);
                PointF[] starInner = CreateStarPolygon(cx, cy + s * 0.02f, s * 0.32f, s * 0.132f);
                PointF[] starCore = CreateStarPolygon(cx, cy + s * 0.02f, s * 0.155f, s * 0.068f);

                using (var brDark = new SolidBrush(navyDark)) g.FillPolygon(brDark, starOuter);
                using (var penSilver = new Pen(silverEdge, 1.8f) { LineJoin = LineJoin.Round }) g.DrawPolygon(penSilver, starOuter);
                using (var brStar = new LinearGradientBrush(new RectangleF(cx - s * 0.34f, cy - s * 0.34f, s * 0.68f, s * 0.68f), coralTop, neonPink, 90f))
                    g.FillPolygon(brStar, starInner);
                using (var brCore = new SolidBrush(navyDark)) g.FillPolygon(brCore, starCore);
            }
            else
            {
                // BÊN PHẢI (BẮT ĐẦU ĐIỀU KHIỂN): Passion Star Comet — Ngôi sao phóng vút chéo lên trên kéo theo 3 vệt tốc độ xanh-hồng
                float scx = cx + s * 0.10f;
                float scy = cy - s * 0.05f;

                // 3 dải đuôi tốc độ chéo mạnh mẽ phóng từ góc trái-dưới lên ngôi sao
                DrawDiagonalStreak(g, cx - s * 0.48f, cy + s * 0.28f, scx - s * 0.06f, scy + s * 0.02f, s * 0.092f, skyLight, skyDeep);
                DrawDiagonalStreak(g, cx - s * 0.42f, cy + s * 0.38f, scx + s * 0.02f, scy + s * 0.10f, s * 0.075f, skyDeep, Color.FromArgb(47, 107, 255));
                DrawDiagonalStreak(g, cx - s * 0.34f, cy + s * 0.14f, scx - s * 0.08f, scy - s * 0.06f, s * 0.058f, coralTop, neonPink);

                // Vòng cung xung lực mở hướng phóng (không đóng kín để tạo cảm giác chuyển động tới đối tác)
                float arcR = s * 0.34f;
                using (var arcPen = new Pen(new LinearGradientBrush(new RectangleF(scx - arcR, scy - arcR, arcR * 2, arcR * 2), skyLight, neonPink, 35f), s * 0.048f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawArc(arcPen, scx - arcR, scy - arcR, arcR * 2, arcR * 2, -135, 165);
                }

                // Các hạt sáng bay theo
                using (var b1 = new SolidBrush(skyLight))
                    g.FillEllipse(b1, cx - s * 0.50f, cy + s * 0.10f, s * 0.056f, s * 0.056f);
                using (var b2 = new SolidBrush(neonPink))
                    g.FillEllipse(b2, scx + s * 0.36f, scy - s * 0.24f, s * 0.052f, s * 0.052f);
                using (var b3 = new SolidBrush(coralTop))
                    g.FillEllipse(b3, scx + s * 0.32f, scy + s * 0.24f, s * 0.044f, s * 0.044f);

                // Ngôi sao 5 cánh Passion Star đang phóng
                PointF[] starOuter = CreateStarPolygon(scx, scy, s * 0.36f, s * 0.155f);
                PointF[] starInner = CreateStarPolygon(scx, scy, s * 0.275f, s * 0.118f);
                PointF[] starCore = CreateStarPolygon(scx, scy, s * 0.132f, s * 0.058f);

                using (var brDark = new SolidBrush(navyDark)) g.FillPolygon(brDark, starOuter);
                using (var penSilver = new Pen(silverEdge, 1.8f) { LineJoin = LineJoin.Round }) g.DrawPolygon(penSilver, starOuter);
                using (var brStar = new LinearGradientBrush(new RectangleF(scx - s * 0.30f, scy - s * 0.30f, s * 0.60f, s * 0.60f), skyLight, Color.FromArgb(47, 107, 255), 60f))
                    g.FillPolygon(brStar, starInner);
                // Điểm nhấn cam-hồng nhỏ ở lõi sao tạo đồng bộ thương hiệu
                using (var brCoreRing = new Pen(neonPink, 1.8f) { LineJoin = LineJoin.Round })
                    g.DrawPolygon(brCoreRing, starCore);
                using (var brCore = new SolidBrush(navyDark)) g.FillPolygon(brCore, starCore);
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
