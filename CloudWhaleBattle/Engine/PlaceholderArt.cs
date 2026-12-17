using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CloudWhaleBattle.Engine
{
    /// <summary>
    /// 그림 파일 없이 돌려 보기 위한 임시 스프라이트시트.
    /// 실제 PNG와 똑같이 "한 장의 시트 → CroppedBitmap으로 자르기" 경로를 탑니다.
    /// </summary>
    public static class PlaceholderArt
    {
        public static BitmapSource Build(SheetDef def)
        {
            int fw = def.FrameWidth, fh = def.FrameHeight;
            int cols = def.Anims.Max(a => a.Frames);
            int rows = def.Anims.Max(a => a.Row) + 1;

            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                foreach (var anim in def.Anims)
                {
                    for (int f = 0; f < anim.Frames; f++)
                    {
                        dc.PushTransform(new TranslateTransform(f * fw, anim.Row * fh));
                        dc.PushClip(new RectangleGeometry(new Rect(0, 0, fw, fh)));
                        DrawFrame(dc, def, anim, f);
                        dc.Pop();
                        dc.Pop();
                    }
                }
            }

            var bitmap = new RenderTargetBitmap(cols * fw, rows * fh, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        private static void DrawFrame(DrawingContext dc, SheetDef def, AnimDef anim, int f)
        {
            int n = Math.Max(1, anim.Frames);
            double phase = 2 * Math.PI * f / n;
            double t = n > 1 ? (double)f / (n - 1) : 0;

            switch (def.Name)
            {
                case "whale":
                    dc.PushTransform(new ScaleTransform(def.FrameWidth / 480.0, def.FrameHeight / 240.0));
                    Whale(dc, anim.Name, phase, t);
                    dc.Pop();
                    break;
                case "knight":
                    dc.PushTransform(new ScaleTransform(def.FrameWidth / 64.0, def.FrameHeight / 64.0));
                    Knight(dc, anim.Name, f, phase);
                    dc.Pop();
                    break;
                case "scale":
                    dc.PushTransform(new ScaleTransform(def.FrameWidth / 48.0, def.FrameHeight / 48.0));
                    Scale(dc, anim.Name, f, phase);
                    dc.Pop();
                    break;
                case "puff":
                    dc.PushTransform(new ScaleTransform(def.FrameWidth / 96.0, def.FrameHeight / 96.0));
                    Puff(dc, t);
                    dc.Pop();
                    break;
                case "spark":
                    dc.PushTransform(new ScaleTransform(def.FrameWidth / 32.0, def.FrameHeight / 32.0));
                    Spark(dc, t);
                    dc.Pop();
                    break;
                default:
                    Unknown(dc, def, anim, f);
                    break;
            }
        }

        // ── 색 ───────────────────────────────────────────────
        private static SolidColorBrush Solid(string hex, double opacity = 1)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) { Opacity = opacity };
            b.Freeze();
            return b;
        }

        private static Pen MakePen(string hex, double thickness, double opacity = 1)
        {
            var p = new Pen(Solid(hex, opacity), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }

        private static readonly Brush CloudWhite = Solid("#F7FAFF");
        private static readonly Brush WhaleFin = Solid("#C9D8EF");
        private static readonly Brush WhaleBody = MakeWhaleBody();
        private static readonly Pen WhaleOutline = MakePen("#8EA5C9", 2);
        private static readonly Pen WhaleLine = MakePen("#A9BCDA", 2);
        private static readonly Brush Socket = Solid("#6F86AD", 0.55);
        private static readonly Brush Dark = Solid("#27303C");
        private static readonly Pen DarkPen = MakePen("#27303C", 2);

        private static Brush MakeWhaleBody()
        {
            var b = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#F5F9FF"),
                                            (Color)ColorConverter.ConvertFromString("#AFC4E4"), 90);
            b.Freeze();
            return b;
        }

        // ── 구름고래 (기준 480x240, 머리가 왼쪽) ───────────────────
        private static void Whale(DrawingContext dc, string anim, double phase, double t)
        {
            switch (anim)
            {
                case "hit":
                {
                    double jitter = (t < 0.99 ? (Math.Round(t * 3) % 2 == 0 ? -5 : 5) : 0) * (1 - t);
                    dc.PushTransform(new TranslateTransform(jitter, 0));
                    dc.PushTransform(new ScaleTransform(1, 1 - 0.08 * Math.Sin(Math.PI * t), 250, 130));
                    WhaleBodyShape(dc, phase * 0.5, squint: t < 0.75);
                    dc.PushOpacity(0.55 * (1 - t));
                    dc.DrawEllipse(Solid("#FFD7D2"), null, new Point(250, 130), 192, 74);
                    dc.Pop();
                    dc.Pop();
                    dc.Pop();
                    break;
                }
                case "dissolve":
                {
                    dc.PushOpacity(1 - t);
                    dc.PushTransform(new ScaleTransform(1 - 0.25 * t, 1 - 0.25 * t, 250, 130));
                    WhaleBodyShape(dc, phase, squint: true);
                    dc.Pop();
                    dc.Pop();

                    var rng = new Random(7); // 프레임마다 같은 순서 → 조각이 이어져 보임
                    for (int k = 0; k < 18; k++)
                    {
                        double a = rng.NextDouble() * Math.PI * 2;
                        double r0 = 0.3 + rng.NextDouble() * 0.7;
                        double size = 12 + rng.NextDouble() * 12;
                        double out1 = (0.5 + rng.NextDouble()) * 70 * t;
                        var c = new Point(250 + Math.Cos(a) * (180 * r0 + out1), 130 + Math.Sin(a) * (66 * r0 + out1 * 0.5) - 20 * t);
                        dc.PushOpacity(Math.Max(0, 0.9 * t * (1.2 - t)));
                        dc.DrawEllipse(CloudWhite, null, c, size + 16 * t, size + 16 * t);
                        dc.Pop();
                    }
                    break;
                }
                default: // swim
                    WhaleBodyShape(dc, phase, squint: false);
                    break;
            }
        }

        private static void WhaleBodyShape(DrawingContext dc, double phase, bool squint)
        {
            double wag = Math.Sin(phase) * 16;

            // 꼬리
            var tail = new StreamGeometry();
            using (var g = tail.Open())
            {
                g.BeginFigure(new Point(408, 110), true, true);
                g.QuadraticBezierTo(new Point(440, 96 + wag * 0.4), new Point(474, 78 + wag), true, true);
                g.QuadraticBezierTo(new Point(452, 128 + wag * 0.6), new Point(474, 182 + wag), true, true);
                g.QuadraticBezierTo(new Point(440, 162 + wag * 0.4), new Point(408, 150), true, true);
            }
            tail.Freeze();
            dc.DrawGeometry(WhaleBody, WhaleOutline, tail);

            // 배지느러미
            dc.PushTransform(new RotateTransform(Math.Sin(phase + 1) * 18, 215, 190));
            dc.DrawEllipse(WhaleFin, WhaleOutline, new Point(235, 196), 32, 10);
            dc.Pop();

            // 몸통
            dc.DrawEllipse(WhaleBody, WhaleOutline, new Point(250, 130), 190, 72);

            // 등의 구름 덩어리
            for (int k = 0; k < 7; k++)
            {
                double cx = 120 + k * 42;
                double cy = 74 + (k == 0 || k == 6 ? 10 : 0) + Math.Sin(phase + k) * 2.5;
                double r = 20 + (k % 2) * 7;
                dc.DrawEllipse(CloudWhite, null, new Point(cx, cy), r, r * 0.85);
            }

            // 비늘 자리 (비늘은 따로 그린 스프라이트가 위에 얹힙니다)
            foreach (var p in new[] { new Point(170, 62), new Point(245, 52), new Point(320, 62) })
                dc.DrawEllipse(Socket, null, p, 10, 6);

            // 배 줄무늬
            for (int k = 0; k < 3; k++)
            {
                var line = new StreamGeometry();
                using (var g = line.Open())
                {
                    g.BeginFigure(new Point(120, 160 + k * 10), false, false);
                    g.QuadraticBezierTo(new Point(230, 182 + k * 8), new Point(340, 166 + k * 8), true, true);
                }
                line.Freeze();
                dc.DrawGeometry(null, WhaleLine, line);
            }

            // 눈과 입
            if (squint)
            {
                dc.DrawLine(DarkPen, new Point(86, 112), new Point(100, 118));
                dc.DrawLine(DarkPen, new Point(86, 124), new Point(100, 118));
            }
            else
            {
                dc.DrawEllipse(Brushes.White, WhaleOutline, new Point(95, 118), 9, 9);
                dc.DrawEllipse(Dark, null, new Point(93, 118), 5, 5);
            }
            var mouth = new StreamGeometry();
            using (var g = mouth.Open())
            {
                g.BeginFigure(new Point(64, 138), false, false);
                g.QuadraticBezierTo(new Point(95, 152), new Point(132, 146), true, true);
            }
            mouth.Freeze();
            dc.DrawGeometry(null, WhaleOutline, mouth);
        }

        // ── 닻줄 기사 (기준 64x64, 오른쪽을 봄) ───────────────────
        private static readonly Brush Armor = Solid("#A9B6C8");
        private static readonly Pen ArmorPen = MakePen("#566273", 1.2);
        private static readonly Brush Cape = Solid("#8E2B3A");
        private static readonly Pen LimbPen = MakePen("#3A4452", 4);
        private static readonly Pen ArmPen = MakePen("#7E8C9F", 3.5);
        private static readonly Pen BrassPen = MakePen("#C9963A", 4);
        private static readonly Brush Plume = Solid("#E8B44A");
        private static readonly Pen SpearPen = MakePen("#6B4F2A", 2.5);
        private static readonly Brush Flash = Solid("#FFF2B0");

        private struct Pose
        {
            public double Tilt, ArmFront, ArmBack, LegFront, LegBack, Crouch, Lift, Cape;
            public bool Spear, Muzzle;
        }

        // 각도: 0=아래, 90=앞(오른쪽), 180=위
        private static Vector Dir(double deg)
        {
            double r = deg * Math.PI / 180;
            return new Vector(Math.Sin(r), Math.Cos(r));
        }

        private static void Knight(DrawingContext dc, string anim, int f, double phase)
        {
            double s = Math.Sin(phase);
            var p = new Pose { ArmFront = 25, ArmBack = -10, LegFront = 6, LegBack = -6, Cape = s * 3 };
            switch (anim)
            {
                case "idle":
                    p.Lift = s; break;
                case "launch":
                    p.Crouch = new[] { 6, 3, 0, 0 }[Math.Min(f, 3)];
                    p.ArmFront = new[] { 60, 120, 150, 140 }[Math.Min(f, 3)];
                    p.Lift = f == 3 ? 2 : 0;
                    p.Muzzle = f == 2;
                    break;
                case "swing":
                    p.Tilt = 10 * s; p.ArmFront = 170; p.ArmBack = 160;
                    p.LegFront = 25 * s; p.LegBack = 25 * s - 15; p.Cape = -10 + 6 * s;
                    break;
                case "climb":
                    p.Tilt = -15; p.ArmFront = 150 + 20 * s; p.ArmBack = 150 - 20 * s;
                    p.LegFront = 30 * s; p.LegBack = -30 * s;
                    break;
                case "pry":
                    p.Tilt = 20; p.Crouch = 3; p.ArmFront = 100 + 25 * s; p.ArmBack = 95 + 25 * s;
                    p.LegFront = 20; p.LegBack = -20; p.Spear = true;
                    break;
                case "fall":
                    p.Tilt = 10 * s; p.ArmFront = 130; p.ArmBack = -130;
                    p.LegFront = 30; p.LegBack = -30; p.Cape = -14;
                    break;
                case "cheer":
                    p.ArmFront = 165 + 10 * s; p.ArmBack = 30; p.Lift = Math.Abs(s) * 3;
                    break;
            }
            DrawKnight(dc, p);
        }

        private static void DrawKnight(DrawingContext dc, Pose p)
        {
            var hip = new Point(32, 42 + p.Crouch - p.Lift);
            var shoulder = hip + new Vector(0, -13 + p.Crouch * 0.3);
            var head = shoulder + new Vector(1, -7);

            dc.PushTransform(new RotateTransform(p.Tilt, 32, 36));

            // 뒤쪽 팔, 망토, 뒤쪽 다리
            dc.DrawLine(ArmPen, shoulder, shoulder + Dir(p.ArmBack) * 11);
            var cape = new StreamGeometry();
            using (var g = cape.Open())
            {
                g.BeginFigure(shoulder + new Vector(-3, 0), true, true);
                g.LineTo(shoulder + new Vector(-12 - p.Cape, 19), true, true);
                g.LineTo(shoulder + new Vector(-2, 16), true, true);
            }
            cape.Freeze();
            dc.DrawGeometry(Cape, null, cape);
            dc.DrawLine(LimbPen, hip, hip + Dir(p.LegBack) * 14);
            dc.DrawLine(LimbPen, hip, hip + Dir(p.LegFront) * 14);

            // 몸통과 투구
            dc.DrawRoundedRectangle(Armor, ArmorPen, new Rect(shoulder.X - 6, shoulder.Y - 1, 12, hip.Y - shoulder.Y + 3), 3, 3);
            dc.DrawEllipse(Armor, ArmorPen, head, 6.5, 6.5);
            dc.DrawRectangle(Dark, null, new Rect(head.X + 1, head.Y - 1.5, 5, 2));
            dc.DrawEllipse(Plume, null, head + new Vector(-5, -6), 4, 2.5);

            // 앞쪽 팔 + 작살 발사기
            var hand = shoulder + Dir(p.ArmFront) * 12;
            dc.DrawLine(ArmPen, shoulder, hand);
            if (p.Spear)
            {
                dc.DrawLine(SpearPen, hand, hand + Dir(35) * 16);
            }
            else
            {
                dc.DrawLine(BrassPen, hand, hand + Dir(p.ArmFront) * 6);
                if (p.Muzzle) DrawStar(dc, hand + Dir(p.ArmFront) * 10, 6, Flash);
            }

            dc.Pop();
        }

        // ── 비늘 (기준 48x48) ─────────────────────────────────
        private static void Scale(DrawingContext dc, string anim, int f, double phase)
        {
            bool loose = anim == "loose";
            double pulse = 0.5 + 0.5 * Math.Sin(phase);
            double haloR = loose ? 10 + 4 * (f % 2) : 14 + 6 * pulse;

            var halo = new RadialGradientBrush(Color.FromArgb(190, 255, 244, 190), Color.FromArgb(0, 255, 244, 190));
            halo.Freeze();
            dc.DrawEllipse(halo, null, new Point(24, 24), haloR, haloR);

            dc.PushTransform(new RotateTransform(loose ? (f % 2 == 0 ? -14 : 14) : 0, 24, 30));
            var hex = new StreamGeometry();
            using (var g = hex.Open())
            {
                for (int i = 0; i < 6; i++)
                {
                    double a = Math.PI / 3 * i - Math.PI / 2;
                    var pt = new Point(24 + Math.Cos(a) * 11, 24 + Math.Sin(a) * 13);
                    if (i == 0) g.BeginFigure(pt, true, true); else g.LineTo(pt, true, true);
                }
            }
            hex.Freeze();
            var fill = new LinearGradientBrush(Color.FromRgb(255, 229, 138), Color.FromRgb(127, 216, 240), 90);
            fill.Freeze();
            dc.DrawGeometry(fill, MakePen("#FFFFFF", 1.5), hex);
            dc.DrawLine(MakePen("#FFFFFF", 1.5, 0.8), new Point(20, 17), new Point(22, 28));
            if (loose) dc.DrawLine(MakePen("#5A6F95", 1.2), new Point(27, 15), new Point(24, 33));
            dc.Pop();
        }

        // ── 구름 연기, 반짝임 ────────────────────────────────
        private static void Puff(DrawingContext dc, double t)
        {
            var rng = new Random(3);
            dc.PushOpacity(0.9 * Math.Pow(1 - t, 0.8));
            for (int k = 0; k < 5; k++)
            {
                double a = rng.NextDouble() * Math.PI * 2;
                double d = 6 + 18 * t;
                double r = 12 + rng.NextDouble() * 6 + 14 * t;
                dc.DrawEllipse(CloudWhite, MakePen("#C9D8EF", 1), new Point(48 + Math.Cos(a) * d, 48 + Math.Sin(a) * d), r, r);
            }
            dc.Pop();
        }

        private static void Spark(DrawingContext dc, double t)
        {
            dc.PushOpacity(1 - t * 0.6);
            DrawStar(dc, new Point(16, 16), 4 + 11 * Math.Sin(Math.PI * Math.Min(1, t + 0.15)), Solid("#FFF7C8"));
            dc.Pop();
        }

        private static void DrawStar(DrawingContext dc, Point c, double r, Brush brush)
        {
            var star = new StreamGeometry();
            using (var g = star.Open())
            {
                for (int i = 0; i < 8; i++)
                {
                    double a = Math.PI / 4 * i;
                    double len = i % 2 == 0 ? r : r * 0.28;
                    var pt = new Point(c.X + Math.Cos(a) * len, c.Y + Math.Sin(a) * len);
                    if (i == 0) g.BeginFigure(pt, true, true); else g.LineTo(pt, true, true);
                }
            }
            star.Freeze();
            dc.DrawGeometry(brush, null, star);
        }

        // ── 모르는 시트: 이름과 프레임 번호만 ─────────────────────
        private static void Unknown(DrawingContext dc, SheetDef def, AnimDef anim, int f)
        {
            dc.DrawRectangle(Solid("#FF00FF", 0.25), MakePen("#FF00FF", 1), new Rect(0.5, 0.5, def.FrameWidth - 1, def.FrameHeight - 1));
            var text = new FormattedText($"{anim.Name} {f}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                                         new Typeface("Segoe UI"), 10, Brushes.White, 1.0);
            dc.DrawText(text, new Point(3, 3));
        }
    }
}
