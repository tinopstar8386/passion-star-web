using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PassionRemote
{
    /// <summary>
    /// Vẽ Logo Passion Star nguyên bản (ngôi sao hồng-cam lõi tối + vòng quỹ đạo + 3 vệt xanh dương chéo)
    /// kèm phụ kiện theo mùa lễ hội (Giáng sinh, Tết, Valentine) và hiệu ứng bay lơ lửng mượt mà.
    /// </summary>
    internal static class PassionStarLogoArt
    {
        public static void DrawBrandLogo(Graphics g, RectangleF bounds, bool isStartVariant, float floatOffsetY, double phaseSec)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = bounds.X;
            float y = bounds.Y;
            float w = bounds.Width;
            float h = bounds.Height;
            // Để dư khoảng trống phía trên cho Mũ Noel & biên độ bay lơ lửng -> không bao giờ bị cắt đỉnh!
            float s = Math.Min(w, h) * 0.72f;
            float cx = x + w * 0.50f;
            float baseCy = y + h * 0.54f;
            float cy = baseCy + floatOffsetY;

            // Bóng đổ co giãn ngược pha với độ cao bay lơ lửng
            float liftNorm = (-floatOffsetY + 6.5f) / 13.0f; // 0 (thấp) -> 1 (cao)
            float shScale = 1.0f - liftNorm * 0.16f;
            int shAlpha = (int)((Theme.IsDarkTheme ? 56 : 28) * (1.0f - liftNorm * 0.35f));
            using (var shBr = new SolidBrush(Color.FromArgb(Math.Max(10, shAlpha), 0, 0, 0)))
            {
                float sw = s * 0.66f * shScale;
                float sh = s * 0.105f * shScale;
                g.FillEllipse(shBr, cx - sw / 2f, y + h * 0.91f - sh / 2f, sw, sh);
            }

            string season = Theme.CurrentSeason ?? "Default";
            Color navyInk = Color.FromArgb(14, 22, 34);
            Color silverEdge = Theme.IsDarkTheme ? Color.FromArgb(190, 210, 228) : Color.FromArgb(88, 112, 138);
            Color coralTop = Color.FromArgb(255, 148, 68);
            Color neonPink = Color.FromArgb(255, 34, 96);
            Color skyBright = Color.FromArgb(68, 206, 255);
            Color skyDeep = Color.FromArgb(14, 132, 245);
            Color dashInk = Theme.IsDarkTheme ? Color.FromArgb(130, 152, 178) : Color.FromArgb(20, 32, 48);

            // Nếu là bản bên phải (Bắt đầu điều khiển), đảo nhẹ điểm nhấn xanh dương sáng rực hơn nhưng giữ nguyên phong cách Logo Passion Star!
            Color starTop = isStartVariant ? Color.FromArgb(110, 215, 255) : coralTop;
            Color starBot = isStartVariant ? Color.FromArgb(37, 99, 235) : neonPink;
            Color streak1A = isStartVariant ? coralTop : skyBright;
            Color streak1B = isStartVariant ? neonPink : skyDeep;

            // Hào quang nhẹ phía sau theo mùa
            Color glowColor = neonPink;
            if (string.Equals(season, "Christmas", StringComparison.OrdinalIgnoreCase)) glowColor = Color.FromArgb(244, 63, 94);
            else if (string.Equals(season, "Tet", StringComparison.OrdinalIgnoreCase)) glowColor = Color.FromArgb(251, 191, 36);
            else if (string.Equals(season, "Valentine", StringComparison.OrdinalIgnoreCase)) glowColor = Color.FromArgb(236, 72, 153);
            else if (isStartVariant) glowColor = Color.FromArgb(56, 189, 248);

            float glowR = s * 0.50f;
            using (var gp = new GraphicsPath())
            {
                gp.AddEllipse(cx - glowR, cy - glowR, glowR * 2, glowR * 2);
                using (var pgb = new PathGradientBrush(gp))
                {
                    pgb.CenterColor = Color.FromArgb(Theme.IsDarkTheme ? 48 : 30, glowColor);
                    pgb.SurroundColors = new[] { Color.FromArgb(0, glowColor) };
                    g.FillPath(pgb, gp);
                }
            }

            // 1. 3 vệt tốc độ chéo góc trái-dưới -> phải-trên giống logo Passion Star gốc
            DrawStreak(g, cx - s * 0.56f, cy + s * 0.22f, cx + s * 0.22f, cy - s * 0.24f, s * 0.088f, navyInk, navyInk);
            DrawStreak(g, cx - s * 0.55f, cy + s * 0.24f, cx + s * 0.20f, cy - s * 0.20f, s * 0.070f, streak1A, streak1B);
            DrawStreak(g, cx - s * 0.51f, cy + s * 0.34f, cx + s * 0.18f, cy - s * 0.06f, s * 0.068f, streak1B, streak1A);
            DrawStreak(g, cx - s * 0.42f, cy + s * 0.41f, cx + s * 0.14f, cy + s * 0.08f, s * 0.056f, streak1A, streak1B);

            // 2. Các vệt động lực ngắn ở góc phải-trên giống logo Passion Star gốc
            DrawStreak(g, cx + s * 0.36f, cy - s * 0.29f, cx + s * 0.52f, cy - s * 0.39f, s * 0.056f, dashInk, dashInk);
            DrawStreak(g, cx + s * 0.41f, cy - s * 0.17f, cx + s * 0.54f, cy - s * 0.25f, s * 0.056f, dashInk, dashInk);
            using (var dBr = new SolidBrush(dashInk))
            {
                g.FillEllipse(dBr, cx + s * 0.31f, cy - s * 0.26f, s * 0.054f, s * 0.054f);
                g.FillEllipse(dBr, cx + s * 0.50f, cy - s * 0.15f, s * 0.044f, s * 0.044f);
                // 2 chấm tròn đối xứng 2 bên vòng quỹ đạo
                g.FillEllipse(dBr, cx - s * 0.52f, cy + s * 0.01f, s * 0.068f, s * 0.068f);
                g.FillEllipse(dBr, cx + s * 0.46f, cy + s * 0.04f, s * 0.064f, s * 0.064f);
            }

            // 3. Vòng tròn quỹ đạo kép (viền tối + lõi gradient Cam -> Hồng Neon)
            float ringR = s * 0.37f;
            Color ringA = string.Equals(season, "Tet", StringComparison.OrdinalIgnoreCase) ? Color.FromArgb(253, 224, 71) : coralTop;
            Color ringB = string.Equals(season, "Tet", StringComparison.OrdinalIgnoreCase) ? Color.FromArgb(239, 68, 68) : neonPink;
            using (var outerPen = new Pen(navyInk, s * 0.115f))
                g.DrawEllipse(outerPen, cx - ringR, cy - ringR, ringR * 2, ringR * 2);
            using (var ringBr = new LinearGradientBrush(new RectangleF(cx - ringR, cy - ringR, ringR * 2, ringR * 2), ringA, ringB, 42f))
            using (var innerPen = new Pen(ringBr, s * 0.068f))
                g.DrawEllipse(innerPen, cx - ringR, cy - ringR, ringR * 2, ringR * 2);

            // 2 chấm cam nhỏ trong vòng (chi tiết đặc trưng của logo Passion Star)
            using (var spBr = new SolidBrush(coralTop))
            {
                g.FillEllipse(spBr, cx - s * 0.18f, cy - s * 0.22f, s * 0.036f, s * 0.036f);
                g.FillEllipse(spBr, cx - s * 0.12f, cy - s * 0.26f, s * 0.030f, s * 0.030f);
            }

            // 4. Ngôi sao 5 cánh Passion Star trung tâm (nhọn, sắc nét, lõi tối)
            double rotDeg = isStartVariant ? 6.0 : 0.0;
            float starCy = cy + s * 0.02f;
            PointF[] starOuter = VectorIconRenderer.CreateStarPolygon(cx, starCy, s * 0.45f, s * 0.185f, rotDeg);
            PointF[] starMid = VectorIconRenderer.CreateStarPolygon(cx, starCy, s * 0.34f, s * 0.140f, rotDeg);
            PointF[] starCore = VectorIconRenderer.CreateStarPolygon(cx, starCy, s * 0.165f, s * 0.072f, rotDeg);

            using (var brDark = new SolidBrush(navyInk)) g.FillPolygon(brDark, starOuter);
            using (var penRim = new Pen(silverEdge, 1.8f) { LineJoin = LineJoin.Round }) g.DrawPolygon(penRim, starOuter);
            using (var brStar = new LinearGradientBrush(new RectangleF(cx - s * 0.36f, starCy - s * 0.36f, s * 0.72f, s * 0.72f), starTop, starBot, 90f))
                g.FillPolygon(brStar, starMid);
            using (var brCore = new SolidBrush(navyInk)) g.FillPolygon(brCore, starCore);

            // 5. Phụ kiện trang trí theo 4 mùa lễ hội gắn lên Logo!
            if (string.Equals(season, "Christmas", StringComparison.OrdinalIgnoreCase))
            {
                DrawSantaHatOnStar(g, cx, starCy - s * 0.36f, s * 0.36f, phaseSec);
            }
            else if (string.Equals(season, "Tet", StringComparison.OrdinalIgnoreCase))
            {
                // Hoa mai vàng 5 cánh gắn góc sao + điểm sáng kim tuyến
                DrawBlossomFlower(g, cx + s * 0.30f, starCy - s * 0.26f, s * 0.115f, Color.FromArgb(250, 204, 21), Color.FromArgb(220, 38, 38));
                DrawBlossomFlower(g, cx - s * 0.33f, starCy + s * 0.24f, s * 0.088f, Color.FromArgb(251, 146, 178), Color.FromArgb(250, 204, 21));
            }
            else if (string.Equals(season, "Valentine", StringComparison.OrdinalIgnoreCase))
            {
                float pulse = (float)(1.0 + 0.08 * Math.Sin(phaseSec * 3.8));
                DrawHeart(g, cx + s * 0.33f, starCy - s * 0.27f, s * 0.125f * pulse, Color.FromArgb(244, 63, 94));
                DrawHeart(g, cx - s * 0.35f, starCy - s * 0.20f, s * 0.085f * pulse, Color.FromArgb(244, 114, 182));
            }
        }

        private static void DrawStreak(Graphics g, float x1, float y1, float x2, float y2, float thickness, Color c1, Color c2)
        {
            using (var br = new LinearGradientBrush(new PointF(x1, y1), new PointF(x2, y2), c1, c2))
            using (var pen = new Pen(br, thickness) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pen, x1, y1, x2, y2);
            }
        }

        private static void DrawSantaHatOnStar(Graphics g, float tipX, float tipY, float size, double phaseSec)
        {
            float sway = (float)(Math.Sin(phaseSec * 2.4) * 2.2);
            // Thân mũ đỏ nghiêng phải nhẹ
            using (var path = new GraphicsPath())
            {
                PointF pLeft = new PointF(tipX - size * 0.42f, tipY + size * 0.18f);
                PointF pRight = new PointF(tipX + size * 0.42f, tipY + size * 0.04f);
                PointF pPeak = new PointF(tipX + size * 0.48f + sway, tipY - size * 0.46f);
                PointF pCtrl1 = new PointF(tipX - size * 0.20f, tipY - size * 0.56f);
                PointF pCtrl2 = new PointF(tipX + size * 0.22f + sway * 0.5f, tipY - size * 0.60f);

                path.AddBezier(pLeft, pCtrl1, pCtrl2, pPeak);
                path.AddLine(pPeak, pRight);
                path.CloseFigure();

                using (var hatBr = new LinearGradientBrush(new RectangleF(tipX - size, tipY - size, size * 2, size * 1.4f), Color.FromArgb(239, 68, 68), Color.FromArgb(185, 28, 28), 65f))
                    g.FillPath(hatBr, path);
            }

            // Viền bông trắng bồng bềnh
            using (var whitePen = new Pen(Color.White, Math.Max(5f, size * 0.22f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(whitePen, tipX - size * 0.44f, tipY + size * 0.17f, tipX + size * 0.40f, tipY + size * 0.05f);
            }

            // Cục bông tròn chóp mũ
            float pomR = size * 0.17f;
            using (var pomBr = new SolidBrush(Color.White))
                g.FillEllipse(pomBr, tipX + size * 0.48f + sway - pomR, tipY - size * 0.46f - pomR, pomR * 2, pomR * 2);
        }

        public static void DrawBlossomFlower(Graphics g, float cx, float cy, float radius, Color petalColor, Color centerColor)
        {
            using (var pBr = new SolidBrush(petalColor))
            {
                for (int i = 0; i < 5; i++)
                {
                    double a = -Math.PI / 2.0 + i * 2.0 * Math.PI / 5.0;
                    float px = cx + (float)(Math.Cos(a) * radius * 0.55f);
                    float py = cy + (float)(Math.Sin(a) * radius * 0.55f);
                    float pr = radius * 0.48f;
                    g.FillEllipse(pBr, px - pr, py - pr, pr * 2, pr * 2);
                }
            }
            using (var cBr = new SolidBrush(centerColor))
            {
                float cr = radius * 0.28f;
                g.FillEllipse(cBr, cx - cr, cy - cr, cr * 2, cr * 2);
            }
        }

        public static void DrawHeart(Graphics g, float cx, float cy, float size, Color color)
        {
            using (var path = new GraphicsPath())
            {
                float r = size * 0.5f;
                path.AddBezier(
                    new PointF(cx, cy + r * 0.95f),
                    new PointF(cx - r * 1.45f, cy + r * 0.15f),
                    new PointF(cx - r * 1.15f, cy - r * 1.05f),
                    new PointF(cx, cy - r * 0.30f));
                path.AddBezier(
                    new PointF(cx, cy - r * 0.30f),
                    new PointF(cx + r * 1.15f, cy - r * 1.05f),
                    new PointF(cx + r * 1.45f, cy + r * 0.15f),
                    new PointF(cx, cy + r * 0.95f));
                path.CloseFigure();
                using (var br = new SolidBrush(color))
                    g.FillPath(br, path);
            }
        }

        public static void DrawSnowflake(Graphics g, float cx, float cy, float r, Color color)
        {
            using (var pen = new Pen(color, Math.Max(1.1f, r * 0.22f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                for (int i = 0; i < 3; i++)
                {
                    double a = i * Math.PI / 3.0;
                    float dx = (float)(Math.Cos(a) * r);
                    float dy = (float)(Math.Sin(a) * r);
                    g.DrawLine(pen, cx - dx, cy - dy, cx + dx, cy + dy);
                }
            }
        }

        public static void DrawMiniLantern(Graphics g, float x, float topY, float swayRad)
        {
            var state = g.Save();
            g.TranslateTransform(x, topY);
            g.RotateTransform((float)(swayRad * 180.0 / Math.PI));

            // Dây treo vàng
            using (var goldPen = new Pen(Color.FromArgb(245, 158, 11), 1.6f))
            {
                g.DrawLine(goldPen, 0, 0, 0, 14);
                g.DrawLine(goldPen, 0, 42, 0, 56);
                g.DrawLine(goldPen, -3, 46, -5, 55);
                g.DrawLine(goldPen, 3, 46, 5, 55);
            }

            // Thân đèn lồng đỏ
            var body = new RectangleF(-13, 14, 26, 28);
            using (var redBr = new LinearGradientBrush(body, Color.FromArgb(239, 68, 68), Color.FromArgb(185, 28, 28), 90f))
                g.FillEllipse(redBr, body);
            using (var ribPen = new Pen(Color.FromArgb(160, 251, 191, 36), 1.2f))
                g.DrawEllipse(ribPen, -7, 14, 14, 28);

            // Chụp trên/dưới vàng kim
            using (var capBr = new SolidBrush(Color.FromArgb(250, 204, 21)))
            {
                g.FillRectangle(capBr, -7, 12, 14, 4);
                g.FillRectangle(capBr, -7, 40, 14, 4);
            }

            g.Restore(state);
        }
    }

    /// <summary>
    /// Panel có DoubleBuffered chống chớp 100% cho các khối chức năng tĩnh nằm trên nền động.
    /// </summary>
    internal class AntiFlickerPanel : Panel
    {
        public AntiFlickerPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        }
    }

    internal class FloatingLogoSlot
    {
        public RectangleF Bounds { get; set; }
        public bool IsStartVariant { get; set; }
        public double PhaseOffset { get; set; }
    }

    /// <summary>
    /// Nền lễ hội hoạt hình (Tuyết rơi Noel, Hoa mai/đào + Đèn lồng Tết, Trái tim bay Valentine, Sao lấp lánh Mặc định)
    /// vẽ TRỰC TIẾP cả các Logo Passion Star bay lơ lửng để 0% cắt mép và 0% chớp!
    /// Tự ngủ khi Form ẩn/thu nhỏ -> 0% CPU chạy ngầm.
    /// </summary>
    internal class SeasonalBackdropPanel : Panel
    {
        private class Particle
        {
            public float X;
            public float Y;
            public float SpeedY;
            public float DriftAmp;
            public float DriftFreq;
            public float Phase;
            public float Size;
            public int Kind; // 0: primary, 1: secondary
            public int Alpha;
        }

        private readonly List<Particle> _particles = new List<Particle>();
        private readonly List<FloatingLogoSlot> _logoSlots = new List<FloatingLogoSlot>();
        private readonly Random _rng = new Random();
        private readonly System.Windows.Forms.Timer _timer;
        private double _elapsedSec;
        private string _builtSeason = "";
        private int _builtWidth = 0;

        public bool DrawCenterDivider { get; set; }

        public SeasonalBackdropPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.BgRoot;

            _timer = new System.Windows.Forms.Timer { Interval = 33 }; // ~30 FPS mượt mà
            _timer.Tick += OnTick;
            VisibleChanged += (s, e) => UpdateTimerState();
            HandleCreated += (s, e) => UpdateTimerState();
            SizeChanged += (s, e) =>
            {
                if (Width > 360 && Math.Abs(Width - _builtWidth) > 120)
                {
                    _builtWidth = Width;
                    _particles.Clear();
                    EnsureParticles();
                }
            };
            HandleDestroyed += (s, e) => _timer.Stop();
        }

        public void SetLogoSlots(params FloatingLogoSlot[] slots)
        {
            _logoSlots.Clear();
            if (slots != null) _logoSlots.AddRange(slots);
            Invalidate(false);
        }

        public void SyncTimerWithHostVisibility(bool formVisible)
        {
            if (IsDisposed) return;
            if (formVisible && Visible) { EnsureParticles(); if (!_timer.Enabled) _timer.Start(); }
            else _timer.Stop();
        }

        private void UpdateTimerState()
        {
            if (IsDisposed) return;
            var form = FindForm();
            bool shouldRun = Visible && (form == null || (form.Visible && form.WindowState != FormWindowState.Minimized));
            if (shouldRun)
            {
                EnsureParticles();
                if (!_timer.Enabled) _timer.Start();
            }
            else
            {
                _timer.Stop();
            }
        }

        private void EnsureParticles()
        {
            string season = Theme.CurrentSeason ?? "Default";
            int w = Math.Max(360, Width);
            int h = Math.Max(360, Height);

            if (_builtSeason != season || _particles.Count == 0)
            {
                _builtSeason = season;
                _builtWidth = w;
                _particles.Clear();
                int count = string.Equals(season, "Default", StringComparison.OrdinalIgnoreCase) ? 14 : 34;
                for (int i = 0; i < count; i++)
                {
                    _particles.Add(CreateParticle(season, w, h, true));
                }
            }
        }

        private Particle CreateParticle(string season, int w, int h, bool randomY)
        {
            bool rises = string.Equals(season, "Valentine", StringComparison.OrdinalIgnoreCase);
            float yPos = randomY ? (float)(_rng.NextDouble() * h) : (rises ? (h + 14f) : -14f);
            float spd = 16f + (float)_rng.NextDouble() * 34f;
            if (string.Equals(season, "Default", StringComparison.OrdinalIgnoreCase)) spd = 6f + (float)_rng.NextDouble() * 12f;

            return new Particle
            {
                X = (float)(_rng.NextDouble() * w),
                Y = yPos,
                SpeedY = rises ? -spd : spd,
                DriftAmp = 8f + (float)_rng.NextDouble() * 18f,
                DriftFreq = 0.8f + (float)_rng.NextDouble() * 1.4f,
                Phase = (float)(_rng.NextDouble() * Math.PI * 2.0),
                Size = 4.5f + (float)_rng.NextDouble() * 7.5f,
                Kind = _rng.Next(0, 2),
                Alpha = 95 + _rng.Next(0, 125)
            };
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (IsDisposed || !Visible) { _timer.Stop(); return; }
            var form = FindForm();
            if (form != null && (!form.Visible || form.WindowState == FormWindowState.Minimized))
            {
                _timer.Stop();
                return;
            }

            const float dt = 0.033f;
            _elapsedSec += dt;
            EnsureParticles();

            int w = Math.Max(300, Width);
            int h = Math.Max(300, Height);
            string season = Theme.CurrentSeason ?? "Default";
            bool rises = string.Equals(season, "Valentine", StringComparison.OrdinalIgnoreCase);

            for (int i = 0; i < _particles.Count; i++)
            {
                var p = _particles[i];
                p.Y += p.SpeedY * dt;
                if (!rises && p.Y > h + 20f)
                {
                    _particles[i] = CreateParticle(season, w, h, false);
                }
                else if (rises && p.Y < -20f)
                {
                    _particles[i] = CreateParticle(season, w, h, false);
                }
            }

            // Chỉ Invalidate(false) chính bề mặt nền + logo (KHÔNG ép vẽ lại các control con -> 0% chớp!)
            Invalidate(false);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Theme.BgRoot);
            EnsureParticles();

            string season = Theme.CurrentSeason ?? "Default";
            bool dark = Theme.IsDarkTheme;

            // Đường ngăn dọc giữa 2 cột (Host)
            if (DrawCenterDivider && ClientSize.Width > 300)
            {
                int midX = ClientSize.Width / 2;
                using (var pen = new Pen(Color.FromArgb(140, Theme.Border), 1f))
                    e.Graphics.DrawLine(pen, midX, 64, midX, Math.Max(120, ClientSize.Height - 48));
            }

            // Trang trí góc trên cho Giáng sinh (dây đèn ấm) hoặc Tết (2 đèn lồng đung đưa)
            if (string.Equals(season, "Christmas", StringComparison.OrdinalIgnoreCase))
            {
                DrawChristmasLightGarland(e.Graphics, Width);
            }
            else if (string.Equals(season, "Tet", StringComparison.OrdinalIgnoreCase))
            {
                float sway = (float)(Math.Sin(_elapsedSec * 1.8) * 0.11);
                PassionStarLogoArt.DrawMiniLantern(e.Graphics, 36, 0, sway);
                if (Width > 320)
                    PassionStarLogoArt.DrawMiniLantern(e.Graphics, Width - 36, 0, -sway * 0.9f);
            }

            // Vẽ các hạt theo mùa
            for (int i = 0; i < _particles.Count; i++)
            {
                var p = _particles[i];
                float px = p.X + (float)(Math.Sin(_elapsedSec * p.DriftFreq + p.Phase) * p.DriftAmp);
                float py = p.Y;
                int a = dark ? p.Alpha : Math.Min(210, p.Alpha + 25);

                if (string.Equals(season, "Christmas", StringComparison.OrdinalIgnoreCase))
                {
                    Color snowCol = dark ? Color.FromArgb(a, 235, 245, 255) : Color.FromArgb(a, 148, 197, 248);
                    if (p.Kind == 0)
                    {
                        using (var br = new SolidBrush(snowCol))
                            e.Graphics.FillEllipse(br, px - p.Size * 0.35f, py - p.Size * 0.35f, p.Size * 0.7f, p.Size * 0.7f);
                    }
                    else
                    {
                        PassionStarLogoArt.DrawSnowflake(e.Graphics, px, py, p.Size * 0.58f, snowCol);
                    }
                }
                else if (string.Equals(season, "Tet", StringComparison.OrdinalIgnoreCase))
                {
                    if (p.Kind == 0)
                        PassionStarLogoArt.DrawBlossomFlower(e.Graphics, px, py, p.Size * 0.65f, Color.FromArgb(a, 250, 204, 21), Color.FromArgb(a, 220, 38, 38));
                    else
                        PassionStarLogoArt.DrawBlossomFlower(e.Graphics, px, py, p.Size * 0.60f, Color.FromArgb(a, 244, 114, 182), Color.FromArgb(a, 250, 204, 21));
                }
                else if (string.Equals(season, "Valentine", StringComparison.OrdinalIgnoreCase))
                {
                    Color hCol = (p.Kind == 0)
                        ? Color.FromArgb(a, 244, 63, 94)
                        : Color.FromArgb(a, 236, 72, 153);
                    PassionStarLogoArt.DrawHeart(e.Graphics, px, py, p.Size * 0.95f, hCol);
                }
                else
                {
                    float twinkle = (float)(0.45 + 0.55 * Math.Abs(Math.Sin(_elapsedSec * 1.6 + p.Phase)));
                    int ta = Math.Max(20, (int)(a * 0.48f * twinkle));
                    Color sCol = (p.Kind == 0) ? Color.FromArgb(ta, 96, 165, 250) : Color.FromArgb(ta, 251, 113, 133);
                    using (var br = new SolidBrush(sCol))
                        e.Graphics.FillEllipse(br, px, py, p.Size * 0.42f, p.Size * 0.42f);
                }
            }

            // Vẽ trực tiếp các Logo Passion Star bay lơ lửng ngay trên lớp double-buffer (0% cắt mép, 0% chớp!)
            for (int i = 0; i < _logoSlots.Count; i++)
            {
                var slot = _logoSlots[i];
                float bobY = (float)(Math.Sin((_elapsedSec + slot.PhaseOffset) * 2.2) * 5.8);
                PassionStarLogoArt.DrawBrandLogo(e.Graphics, slot.Bounds, slot.IsStartVariant, bobY, _elapsedSec + slot.PhaseOffset);
            }
        }

        private void DrawChristmasLightGarland(Graphics g, int width)
        {
            if (width < 120) return;
            using (var wirePen = new Pen(Color.FromArgb(Theme.IsDarkTheme ? 70 : 50, 148, 163, 184), 1.3f))
            {
                int segs = Math.Max(3, width / 170);
                float segW = (float)width / segs;
                Color[] bulbColors = new[]
                {
                    Color.FromArgb(244, 63, 94),
                    Color.FromArgb(250, 204, 21),
                    Color.FromArgb(34, 197, 94),
                    Color.FromArgb(56, 189, 248)
                };

                for (int s = 0; s < segs; s++)
                {
                    float x0 = s * segW;
                    float x1 = (s + 1) * segW;
                    float xm = (x0 + x1) * 0.5f;
                    g.DrawBezier(wirePen, x0, 0, x0 + segW * 0.28f, 18, x1 - segW * 0.28f, 18, x1, 0);

                    for (int k = 1; k <= 3; k++)
                    {
                        float t = k / 4.0f;
                        float bx = x0 + segW * t;
                        float by = (float)(Math.Sin(t * Math.PI) * 14.5);
                        Color bc = bulbColors[(s * 3 + k) % bulbColors.Length];
                        float glow = (float)(0.55 + 0.45 * Math.Sin(_elapsedSec * 2.8 + s + k));
                        int ga = (int)(110 * glow);
                        using (var gBr = new SolidBrush(Color.FromArgb(ga, bc)))
                            g.FillEllipse(gBr, bx - 7, by - 4, 14, 14);
                        using (var bBr = new SolidBrush(Color.FromArgb(230, bc)))
                            g.FillEllipse(bBr, bx - 2.6f, by, 5.2f, 6.2f);
                    }
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Stop();
                _timer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
