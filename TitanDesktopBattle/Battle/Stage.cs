using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using TitanDesktopBattle.Engine;

namespace TitanDesktopBattle.Battle
{
    /// <summary>
    /// 캔버스, 스프라이트, 열린 창 와이어 앵커, VFX(증기·참격·스파크·잔상·가스 궤적·황금 변신 번개·폭발·신호탄 연기) 및 히트스톱을 관리하는 전투 무대.
    /// </summary>
    public sealed class Stage
    {
        public const int ZTitan = 10, ZAfterimage = 15, ZGasTrail = 17, ZWire = 19, ZScout = 22, ZEffect = 30, ZSlash = 34, ZBanner = 50;

        private static readonly Brush GasBrush = Frozen(new SolidColorBrush(Color.FromArgb(195, 240, 247, 255)));

        private readonly List<SpriteEffect> _effects = new();
        private readonly List<AnimElement> _anims = new();
        private readonly Func<IReadOnlyList<Point>>? _windowAnchorProvider;
        private readonly AudioEngine? _audio;
        private IReadOnlyList<Point> _cachedWindowAnchors = Array.Empty<Point>();
        private double _anchorRefreshTimer;

        public Canvas Canvas { get; }
        public SpriteLibrary Sprites { get; }
        public double Width { get; }
        public double Height { get; }
        /// <summary>작업 표시줄 위 가장자리 = 거인과 조사병단이 서는 땅.</summary>
        public double GroundY => Height;
        public Random Rng { get; } = new();
        public double HitstopTimer { get; private set; }

        public Stage(Canvas canvas, SpriteLibrary sprites, double width, double height, Func<IReadOnlyList<Point>>? windowAnchorProvider = null, AudioEngine? audio = null)
        {
            Canvas = canvas;
            Sprites = sprites;
            Width = width;
            Height = height;
            _windowAnchorProvider = windowAnchorProvider;
            _audio = audio;
            RefreshWindowAnchors();
        }

        public void PlaySfx(SfxKind kind, double volumeScale = 1.0) => _audio?.PlaySfx(kind, volumeScale);

        public Actor AddActor(SpriteSheet sheet, double scale, double anchorX, double anchorY, int z)
        {
            var actor = new Actor(sheet, scale, anchorX, anchorY, z);
            Canvas.Children.Add(actor.View);
            return actor;
        }

        public void Add(UIElement element, int z)
        {
            Panel.SetZIndex(element, z);
            Canvas.Children.Add(element);
        }

        public void Remove(UIElement element) => Canvas.Children.Remove(element);

        public void Clear()
        {
            _effects.Clear();
            _anims.Clear();
            HitstopTimer = 0;
            Canvas.Children.Clear();
            RefreshWindowAnchors();
        }

        public void RequestHitstop(double seconds)
        {
            if (seconds > HitstopTimer) HitstopTimer = seconds;
        }

        public bool ConsumeHitstop(double dt)
        {
            if (HitstopTimer <= 0) return false;
            HitstopTimer = Math.Max(0, HitstopTimer - dt);
            return true;
        }

        public void RefreshWindowAnchors()
        {
            if (_windowAnchorProvider != null)
            {
                try { _cachedWindowAnchors = _windowAnchorProvider(); }
                catch { _cachedWindowAnchors = Array.Empty<Point>(); }
            }
        }

        /// <summary>
        /// 입체기동 와이어를 꽂을 최적의 상단 앵커 좌표를 고릅니다.
        /// 1순위: 현재 바탕화면에 열려 있는 창들의 상단 모서리/가장자리
        /// 2순위: 모니터 좌/우 상단 모서리 및 상단 테두리
        /// </summary>
        public Point PickWireAnchor(Point scoutPos, Point targetPoint, int preferredSide)
        {
            double idealX = Math.Clamp(targetPoint.X + preferredSide * 190, 60, Width - 60);
            double idealY = Math.Clamp(targetPoint.Y - 190, 22, Height * 0.45);

            Point? best = null;
            double bestScore = double.MaxValue;

            foreach (var p in _cachedWindowAnchors)
            {
                if (p.Y > scoutPos.Y - 120 || p.Y > Height * 0.62) continue;
                double dx = p.X - idealX;
                double dy = p.Y - idealY;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist < 420 && dist < bestScore)
                {
                    bestScore = dist;
                    best = p;
                }
            }

            if (best.HasValue) return best.Value;

            double edgeX = preferredSide < 0
                ? Math.Clamp(targetPoint.X - 240 + Rng.Next(-50, 51), 24, Width * 0.55)
                : Math.Clamp(targetPoint.X + 240 + Rng.Next(-50, 51), Width * 0.45, Width - 24);
            double edgeY = Rng.NextDouble() < 0.45 ? 8 : Math.Clamp(idealY + Rng.Next(-40, 30), 12, Height * 0.25);
            return new Point(edgeX, edgeY);
        }

        public void UpdateEffects(double dt)
        {
            _anchorRefreshTimer += dt;
            if (_anchorRefreshTimer >= 1.2)
            {
                _anchorRefreshTimer = 0;
                RefreshWindowAnchors();
            }

            for (int i = _effects.Count - 1; i >= 0; i--)
            {
                if (!_effects[i].Update(dt))
                {
                    Remove(_effects[i].Actor.View);
                    _effects.RemoveAt(i);
                }
            }

            for (int i = _anims.Count - 1; i >= 0; i--)
            {
                if (!_anims[i].Update(dt))
                {
                    Remove(_anims[i].Element);
                    _anims.RemoveAt(i);
                }
            }
        }

        /// <summary>장면 시작 시 상단 중앙에 잠깐 떴다 사라지는 타이틀 배너.</summary>
        public void ShowSceneBanner(string title, Color accentColor)
        {
            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(188, 18, 22, 20)),
                BorderBrush = new SolidColorBrush(accentColor),
                BorderThickness = new Thickness(1.8),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(20, 7, 20, 7),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = title,
                    Foreground = Brushes.White,
                    FontSize = 15,
                    FontWeight = FontWeights.Bold,
                    FontFamily = new FontFamily("Malgun Gothic, Segoe UI"),
                },
            };
            border.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(border, (Width - border.DesiredSize.Width) * 0.5);
            Canvas.SetTop(border, 22);
            Add(border, ZBanner);

            _anims.Add(new AnimElement(border, 2.8, (el, u) =>
            {
                double op = u < 0.14 ? u / 0.14 : (u > 0.72 ? (1 - u) / 0.28 : 1.0);
                el.Opacity = Math.Clamp(op, 0, 1);
            }));
        }

        public SpriteEffect Spawn(SpriteSheet sheet, string anim, Point at, double scale = 1, double life = 0, int z = ZEffect)
        {
            var actor = AddActor(sheet, scale, 0.5, 0.5, z);
            actor.X = at.X;
            actor.Y = at.Y;
            actor.Play(anim, restart: true);
            var fx = new SpriteEffect(actor, life);
            _effects.Add(fx);
            actor.Update(0);
            actor.Sync();
            return fx;
        }

        public void Sparks(Point at, int count, double scale = 0.85)
        {
            for (int i = 0; i < count; i++)
            {
                var p = new Point(at.X + Rng.Next(-16, 17), at.Y + Rng.Next(-16, 17));
                var fx = Spawn(Sprites.Spark, "spark", p, scale * (0.65 + Rng.NextDouble() * 0.55), z: ZSlash);
                fx.Vx = Rng.Next(-95, 96);
                fx.Vy = Rng.Next(-100, 55);
                fx.Actor.Rotation = Rng.Next(0, 360);
            }
        }

        public void SteamPuff(Point at, double scale, double vx = 0, double vy = -25)
        {
            var fx = Spawn(Sprites.Steam, "puff", at, scale, z: ZEffect);
            fx.Vx = vx;
            fx.Vy = vy;
            fx.Actor.Rotation = Rng.Next(-25, 26);
        }

        public void SteamPlume(Point at, double scale, double vx = 0, double vy = -45)
        {
            var fx = Spawn(Sprites.Steam, "plume", at, scale, z: ZEffect);
            fx.Vx = vx;
            fx.Vy = vy;
            fx.Actor.FlipX = Rng.Next(2) == 0;
        }

        public void SlashArc(Point at, double scale, double rotation, bool flipX)
        {
            var fx = Spawn(Sprites.Slash, "slash", at, scale, z: ZSlash);
            fx.Actor.Rotation = rotation;
            fx.Actor.FlipX = flipX;
            fx.Actor.Sync();
        }

        /// <summary>진격의 거인 시그니처: 하늘에서 작업표시줄까지 내리꽂히는 황금빛 거인 변신 번개 기둥!</summary>
        public void SpawnTransformLightning(Point groundTarget)
        {
            // 외곽 주황-황금 굵은 번개 기둥 + 중심 순백 번개 + 보조 가지 번개 3줄
            Point skyTop = new(groundTarget.X + Rng.Next(-45, 46), 0);
            SpawnLightning(skyTop, groundTarget, Color.FromArgb(205, 255, 168, 28), 26.0, 0.52);
            SpawnLightning(skyTop, groundTarget, Color.FromRgb(255, 245, 155), 11.0, 0.44);
            SpawnLightning(skyTop, groundTarget, Colors.White, 4.5, 0.36);

            for (int i = 0; i < 4; i++)
            {
                double startY = Rng.Next((int)(Height * 0.12), (int)(Height * 0.55));
                Point branchStart = new(groundTarget.X + Rng.Next(-30, 31), startY);
                Point branchEnd = new(groundTarget.X + Rng.Next(-220, 221), Math.Min(GroundY, startY + Rng.Next(120, 320)));
                SpawnLightning(branchStart, branchEnd, Color.FromRgb(255, 224, 92), 3.2, 0.32);
            }

            Point blastCenter = new(groundTarget.X, groundTarget.Y - 120);
            SpawnFlashOrb(blastCenter, Color.FromRgb(255, 232, 118), 290, 0.52);
            SpawnShockwave(blastCenter, Color.FromRgb(255, 185, 42), 420, 0.62, 10);
            SpawnShockwave(blastCenter, Colors.White, 300, 0.44, 6);

            for (int i = 0; i < 10; i++)
            {
                double ox = Rng.Next(-130, 131);
                SteamPuff(new Point(groundTarget.X + ox, groundTarget.Y - Rng.Next(20, 140)),
                    1.05 + Rng.NextDouble() * 0.7, ox * 1.15, -35 - Rng.Next(55));
            }
        }

        public void SpawnLightning(Point from, Point to, Color color, double thickness = 3.0, double duration = 0.22)
        {
            var pts = new PointCollection { from };
            int segs = 9;
            Vector d = to - from;
            Vector perp = new(-d.Y, d.X);
            if (perp.Length > 0.1) perp.Normalize();

            for (int i = 1; i < segs; i++)
            {
                double t = (double)i / segs;
                double jitter = (Rng.NextDouble() - 0.5) * 68;
                pts.Add(new Point(from.X + d.X * t + perp.X * jitter, from.Y + d.Y * t + perp.Y * jitter));
            }
            pts.Add(to);

            var poly = new Polyline
            {
                Points = pts,
                Stroke = Frozen(new SolidColorBrush(color)),
                StrokeThickness = thickness,
                StrokeLineJoin = PenLineJoin.Bevel,
                IsHitTestVisible = false,
            };
            Add(poly, ZSlash + 2);
            _anims.Add(new AnimElement(poly, duration, (el, u) => el.Opacity = Math.Clamp(1 - u * u, 0, 1)));
        }

        public void SpawnShockwave(Point center, Color color, double maxRadius = 200, double duration = 0.42, double thickness = 7.0)
        {
            var ell = new Ellipse
            {
                Stroke = Frozen(new SolidColorBrush(color)),
                StrokeThickness = thickness,
                Fill = Brushes.Transparent,
                IsHitTestVisible = false,
            };
            Add(ell, ZSlash);
            _anims.Add(new AnimElement(ell, duration, (el, u) =>
            {
                double eased = 1 - (1 - u) * (1 - u);
                double r = 16 + (maxRadius - 16) * eased;
                var e = (Ellipse)el;
                e.Width = r * 2; e.Height = r * 2;
                e.StrokeThickness = Math.Max(1.0, thickness * (1 - u));
                Canvas.SetLeft(e, center.X - r); Canvas.SetTop(e, center.Y - r);
                e.Opacity = Math.Clamp(1 - u, 0, 1);
            }));
        }

        public void SpawnFlashOrb(Point center, Color color, double maxRadius = 150, double duration = 0.30)
        {
            var ell = new Ellipse
            {
                Fill = Frozen(new SolidColorBrush(color)),
                IsHitTestVisible = false,
            };
            Add(ell, ZSlash + 1);
            _anims.Add(new AnimElement(ell, duration, (el, u) =>
            {
                double r = maxRadius * (0.35 + 0.65 * Math.Sin(u * Math.PI * 0.85));
                var e = (Ellipse)el;
                e.Width = r * 2; e.Height = r * 2;
                Canvas.SetLeft(e, center.X - r); Canvas.SetTop(e, center.Y - r);
                e.Opacity = Math.Clamp(1 - u * u, 0, 1);
            }));
        }

        /// <summary>뇌창(Thunder Spear) 폭발 이펙트 (셀 애니메이션 화염구 + 충격파 + 스파크 + 증기).</summary>
        public void SpawnFieryExplosion(Point at, double scale = 1.0)
        {
            var boom = Spawn(Sprites.Explosion, "boom", at, 1.35 * scale, z: ZSlash + 1);
            boom.Actor.Rotation = Rng.Next(0, 360);
            boom.Actor.Sync();

            SpawnFlashOrb(at, Color.FromArgb(225, 255, 236, 150), 96 * scale, 0.22);
            SpawnShockwave(at, Color.FromRgb(255, 152, 42), 235 * scale, 0.45, 7.5);
            Sparks(at, 8, 1.05 * scale);
            for (int i = 0; i < 4; i++)
            {
                SteamPuff(new Point(at.X + Rng.Next(-32, 33), at.Y + Rng.Next(-26, 27)),
                    (0.80 + Rng.NextDouble() * 0.45) * scale, Rng.Next(-82, 83), -48 - Rng.Next(52));
            }
        }

        /// <summary>신호탄(녹/흑연) 및 뇌창 로켓 꼬리 연기 입자.</summary>
        public void SpawnSmokeDot(Point at, Color color, double vx, double vy, double startSize, double duration = 0.85)
        {
            var ell = new Ellipse
            {
                Fill = Frozen(new SolidColorBrush(color)),
                IsHitTestVisible = false,
            };
            Add(ell, ZGasTrail);
            _anims.Add(new AnimElement(ell, duration, (el, u) =>
            {
                double x = at.X + vx * u * duration;
                double y = at.Y + vy * u * duration;
                double s = startSize * (1.0 + u * 2.2);
                var e = (Ellipse)el;
                e.Width = s; e.Height = s;
                Canvas.SetLeft(e, x - s * 0.5);
                Canvas.SetTop(e, y - s * 0.5);
                e.Opacity = Math.Clamp(0.82 * (1 - u), 0, 1);
            }));
        }

        /// <summary>고속 입체기동·참격 시 남는 반투명 잔상(이미 Freeze된 현재 프레임 재사용, 할당 최소화).</summary>
        public void SpawnAfterimage(Actor source, double duration = 0.20, double startOpacity = 0.42)
        {
            BitmapSource? frame = source.CurrentFrame;
            if (frame == null) return;

            var group = new TransformGroup();
            group.Children.Add(new ScaleTransform(source.FlipX ? -1 : 1, 1));
            group.Children.Add(new RotateTransform(source.Rotation));
            group.Freeze();

            var ghost = new Image
            {
                Source = frame,
                Width = source.Width,
                Height = source.Height,
                Stretch = Stretch.Fill,
                RenderTransformOrigin = new Point(source.AnchorX, source.AnchorY),
                RenderTransform = group,
                Opacity = startOpacity,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(ghost, source.X - source.AnchorX * source.Width);
            Canvas.SetTop(ghost, source.Y - source.AnchorY * source.Height);
            Add(ghost, ZAfterimage);
            _anims.Add(new AnimElement(ghost, duration, (el, u) => el.Opacity = startOpacity * Math.Clamp(1 - u, 0, 1)));
        }

        /// <summary>입체기동장치 가스 분사 흰색 벡터 궤적.</summary>
        public void SpawnGasStreak(Point from, Point to, double thickness = 4.2, double duration = 0.26)
        {
            var line = new Line
            {
                X1 = from.X,
                Y1 = from.Y,
                X2 = to.X,
                Y2 = to.Y,
                Stroke = GasBrush,
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Opacity = 0.72,
                IsHitTestVisible = false,
            };
            Add(line, ZGasTrail);
            _anims.Add(new AnimElement(line, duration, (el, u) => el.Opacity = 0.72 * Math.Clamp(1 - u, 0, 1)));
        }

        private static Brush Frozen(Brush b) { b.Freeze(); return b; }
    }

    /// <summary>날아가다 사라지는 일회성 스프라이트 이펙트.</summary>
    public sealed class SpriteEffect
    {
        private double _age;

        public Actor Actor { get; }
        public double Vx { get; set; }
        public double Vy { get; set; }
        public double Gravity { get; set; }
        public double Spin { get; set; }
        public double Life { get; set; }

        public SpriteEffect(Actor actor, double life) { Actor = actor; Life = life; }

        public bool Update(double dt)
        {
            _age += dt;
            Vy += Gravity * dt;
            Actor.X += Vx * dt;
            Actor.Y += Vy * dt;
            Actor.Rotation += Spin * dt;
            Actor.Update(dt);
            if (Life > 0) Actor.Opacity = Math.Clamp(1.4 * (1 - _age / Life), 0, 1);
            Actor.Sync();
            return Life > 0 ? _age < Life : !Actor.Finished;
        }
    }

    internal sealed class AnimElement
    {
        private double _age;
        private readonly double _duration;
        private readonly Action<UIElement, double> _apply;

        public UIElement Element { get; }

        public AnimElement(UIElement element, double duration, Action<UIElement, double> apply)
        {
            Element = element;
            _duration = Math.Max(0.02, duration);
            _apply = apply;
            _apply(element, 0);
        }

        public bool Update(double dt)
        {
            _age += dt;
            double u = Math.Clamp(_age / _duration, 0, 1);
            _apply(Element, u);
            return _age < _duration;
        }
    }
}
