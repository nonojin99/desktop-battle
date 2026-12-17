using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DragonBallBattle.Engine;

namespace DragonBallBattle.Battle
{
    /// <summary>
    /// 드래곤볼 Z 전용 고성능 벡터 + 스프라이트 연출 무대.
    /// - BlurEffect/DropShadowEffect 없이 다층 반투명 벡터로 초사이어인 기(Aura), 번개, 충격파,
    ///   순간이동 잔상, 화면을 가로지르는 에네르기파 빔 격돌(Beam Struggle)을 60fps로 가볍게 그립니다.
    /// </summary>
    public sealed class DbzStage
    {
        public const int ZSpirit = 12, ZAura = 14, ZAfterimage = 16, ZFighter = 20, ZBeam = 26, ZOrb = 30, ZLightning = 34, ZExplosion = 38, ZBanner = 50;

        private readonly List<SpriteFx> _spriteFx = new();
        private readonly List<AnimElement> _animElements = new();
        private readonly AudioEngine? _audio;

        public Canvas Canvas { get; }
        public SpriteLibrary Sprites { get; }
        public double Width { get; }
        public double Height { get; }
        public double GroundY => Height;
        public Random Rng { get; } = new();
        public double HitstopTimer { get; private set; }

        public DbzStage(Canvas canvas, SpriteLibrary sprites, double width, double height, AudioEngine? audio)
        {
            Canvas = canvas;
            Sprites = sprites;
            Width = width;
            Height = height;
            _audio = audio;
        }

        public void PlaySfx(SfxKind kind, double volumeScale = 1.0) => _audio?.PlaySfx(kind, volumeScale);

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

        public Actor AddActor(SpriteSheet sheet, double scale, double anchorX, double anchorY, int z)
        {
            var actor = new Actor(sheet, scale, anchorX, anchorY, z);
            Canvas.Children.Add(actor.View);
            return actor;
        }

        public void Add(UIElement el, int z)
        {
            Panel.SetZIndex(el, z);
            Canvas.Children.Add(el);
        }

        public void Remove(UIElement el) => Canvas.Children.Remove(el);

        public void Clear()
        {
            _spriteFx.Clear();
            _animElements.Clear();
            HitstopTimer = 0;
            Canvas.Children.Clear();
        }

        public void UpdateEffects(double dt)
        {
            for (int i = _spriteFx.Count - 1; i >= 0; i--)
            {
                if (!_spriteFx[i].Update(dt))
                {
                    Remove(_spriteFx[i].Actor.View);
                    _spriteFx.RemoveAt(i);
                }
            }
            for (int i = _animElements.Count - 1; i >= 0; i--)
            {
                if (!_animElements[i].Update(dt))
                {
                    Remove(_animElements[i].Element);
                    _animElements.RemoveAt(i);
                }
            }
        }

        /// <summary>장면 전환 시 화면 상단 중앙에 잠깐 표시되었다 사라지는 깔끔한 배너.</summary>
        public void ShowSceneBanner(string title, Color accentColor)
        {
            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(188, 16, 18, 28)),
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
            double bw = border.DesiredSize.Width;
            Canvas.SetLeft(border, (Width - bw) * 0.5);
            Canvas.SetTop(border, 22);
            Add(border, ZBanner);

            _animElements.Add(new AnimElement(border, 2.8, (el, u) =>
            {
                double op = u < 0.14 ? u / 0.14 : (u > 0.72 ? (1 - u) / 0.28 : 1.0);
                el.Opacity = Math.Clamp(op, 0, 1);
            }));
        }

        /// <summary>초사이어인/기 폭발 시 캐릭터 주위를 타오르게 하는 다층 벡터 오라.</summary>
        public AuraVisual CreateAura(Color outerColor, Color innerColor) => new(this, outerColor, innerColor);

        /// <summary>화면을 가로지르는 에네르기파 vs 데스빔/솔라 에네르기파 격돌 렌더러.</summary>
        public BeamStruggle CreateBeamStruggle(Color leftOuter, Color leftCore, Color rightOuter, Color rightCore) =>
            new(this, leftOuter, leftCore, rightOuter, rightCore);

        public void SpawnExplosion(Point at, double scale = 1.25)
        {
            var actor = AddActor(Sprites.Explosion, scale, 0.5, 0.5, ZExplosion);
            actor.X = at.X; actor.Y = at.Y;
            actor.Rotation = Rng.Next(0, 360);
            actor.Play("boom", restart: true);
            actor.Sync();
            _spriteFx.Add(new SpriteFx(actor));
        }

        public void SpawnClashSpark(Point at, double scale = 1.0)
        {
            var actor = AddActor(Sprites.ClashSpark, scale, 0.5, 0.5, ZExplosion);
            actor.X = at.X; actor.Y = at.Y;
            actor.Rotation = Rng.Next(0, 360);
            actor.Play("spark", restart: true);
            actor.Sync();
            _spriteFx.Add(new SpriteFx(actor));
        }

        /// <summary>확장하며 사라지는 에너지 충격파 링.</summary>
        public void SpawnShockwave(Point center, Color color, double maxRadius = 180, double duration = 0.36, double thickness = 6.0)
        {
            var ell = new Ellipse
            {
                Stroke = Frozen(new SolidColorBrush(color)),
                StrokeThickness = thickness,
                Fill = Brushes.Transparent,
                IsHitTestVisible = false,
            };
            Add(ell, ZOrb);
            _animElements.Add(new AnimElement(ell, duration, (el, u) =>
            {
                double eased = 1 - (1 - u) * (1 - u);
                double r = 14 + (maxRadius - 14) * eased;
                var e = (Ellipse)el;
                e.Width = r * 2;
                e.Height = r * 2;
                e.StrokeThickness = Math.Max(1.0, thickness * (1 - u));
                Canvas.SetLeft(e, center.X - r);
                Canvas.SetTop(e, center.Y - r);
                e.Opacity = Math.Clamp(1 - u, 0, 1);
            }));
        }

        /// <summary>초사이어인 각성 / SSJ2·SSJ3 / 빔 격돌 시 번쩍이는 지그재그 번개.</summary>
        public void SpawnLightning(Point from, Point to, Color color, double thickness = 2.6, double duration = 0.14)
        {
            var pts = new PointCollection { from };
            int segs = 6;
            Vector d = to - from;
            Vector perp = new(-d.Y, d.X);
            if (perp.Length > 0.1) perp.Normalize();

            for (int i = 1; i < segs; i++)
            {
                double t = (double)i / segs;
                double jitter = (Rng.NextDouble() - 0.5) * 44;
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
            Add(poly, ZLightning);
            _animElements.Add(new AnimElement(poly, duration, (el, u) => el.Opacity = Math.Clamp(1 - u * u, 0, 1)));
        }

        /// <summary>순간이동(Z-Vanish) 잔상 + 고속 스피드 라인.</summary>
        public void SpawnTeleportBurst(Point at, Color color)
        {
            for (int i = 0; i < 5; i++)
            {
                double y = at.Y - 45 + i * 22 + Rng.Next(-6, 7);
                double len = 45 + Rng.Next(55);
                var line = new Line
                {
                    X1 = at.X - len * 0.5,
                    Y1 = y,
                    X2 = at.X + len * 0.5,
                    Y2 = y,
                    Stroke = Frozen(new SolidColorBrush(color)),
                    StrokeThickness = 2.5,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    IsHitTestVisible = false,
                };
                Add(line, ZAfterimage);
                _animElements.Add(new AnimElement(line, 0.16, (el, u) => el.Opacity = Math.Clamp(1 - u, 0, 1)));
            }
        }

        /// <summary>고속 이동·순간이동 시 남는 반투명 잔상(이미 Freeze된 프레임 재사용).</summary>
        public void SpawnAfterimage(Actor source, double duration = 0.22, double startOpacity = 0.45)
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
            _animElements.Add(new AnimElement(ghost, duration, (el, u) => el.Opacity = startOpacity * Math.Clamp(1 - u, 0, 1)));
        }

        /// <summary>충돌/변신 순간의 짧은 섬광 플래시 원.</summary>
        public void SpawnFlashOrb(Point at, Color color, double maxRadius = 110, double duration = 0.24)
        {
            var ell = new Ellipse
            {
                Fill = Frozen(new SolidColorBrush(color)),
                IsHitTestVisible = false,
            };
            Add(ell, ZExplosion);
            _animElements.Add(new AnimElement(ell, duration, (el, u) =>
            {
                double r = maxRadius * (0.35 + 0.65 * Math.Sin(u * Math.PI * 0.85));
                var e = (Ellipse)el;
                e.Width = r * 2; e.Height = r * 2;
                Canvas.SetLeft(e, at.X - r); Canvas.SetTop(e, at.Y - r);
                e.Opacity = Math.Clamp(1 - u * u, 0, 1);
            }));
        }

        internal static Brush Frozen(Brush b) { b.Freeze(); return b; }

        private sealed class SpriteFx
        {
            public Actor Actor { get; }
            public SpriteFx(Actor actor) { Actor = actor; }
            public bool Update(double dt)
            {
                Actor.Update(dt);
                Actor.Sync();
                return !Actor.Finished;
            }
        }

        private sealed class AnimElement
        {
            private double _age;
            private readonly double _duration;
            private readonly Action<UIElement, double> _apply;
            public UIElement Element { get; }

            public AnimElement(UIElement el, double duration, Action<UIElement, double> apply)
            {
                Element = el; _duration = Math.Max(0.02, duration); _apply = apply;
                _apply(el, 0);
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

    /// <summary>캐릭터 주위에서 이글거리는 드래곤볼 기(Ki Aura) 다층 폴리곤.</summary>
    public sealed class AuraVisual
    {
        private readonly DbzStage _stage;
        private readonly Polygon _outer, _inner;
        private double _phase;

        public bool Visible
        {
            get => _outer.Visibility == Visibility.Visible;
            set
            {
                var v = value ? Visibility.Visible : Visibility.Collapsed;
                _outer.Visibility = v;
                _inner.Visibility = v;
            }
        }

        public AuraVisual(DbzStage stage, Color outerColor, Color innerColor)
        {
            _stage = stage;
            _outer = new Polygon
            {
                Fill = DbzStage.Frozen(new SolidColorBrush(Color.FromArgb(115, outerColor.R, outerColor.G, outerColor.B))),
                Stroke = DbzStage.Frozen(new SolidColorBrush(Color.FromArgb(200, outerColor.R, outerColor.G, outerColor.B))),
                StrokeThickness = 2.5,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
            };
            _inner = new Polygon
            {
                Fill = DbzStage.Frozen(new SolidColorBrush(Color.FromArgb(140, innerColor.R, innerColor.G, innerColor.B))),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
            };
            stage.Add(_outer, DbzStage.ZAura);
            stage.Add(_inner, DbzStage.ZAura + 1);
        }

        public void Update(Point center, double dt, double scale = 1.0)
        {
            if (!Visible) return;
            _phase += dt * 16.0;
            BuildFlame(_outer, center, 68 * scale, 96 * scale, _phase);
            BuildFlame(_inner, center, 44 * scale, 68 * scale, _phase + 1.7);
        }

        private static void BuildFlame(Polygon poly, Point c, double rx, double ry, double ph)
        {
            var pts = new PointCollection(12);
            for (int i = 0; i < 12; i++)
            {
                double ang = i * Math.PI * 2 / 12;
                double wobble = 1.0 + 0.16 * Math.Sin(ph + i * 2.1);
                // 위쪽으로 날카롭게 치솟는 불꽃 실루엣
                double topBoost = Math.Sin(ang) < 0 ? 1.28 : 0.82;
                double x = c.X + Math.Cos(ang) * rx * wobble;
                double y = c.Y + Math.Sin(ang) * ry * wobble * topBoost - 12;
                pts.Add(new Point(x, y));
            }
            poly.Points = pts;
        }
    }

    /// <summary>화면을 가로지르는 양쪽 에너지파(에네르기파 vs 데스빔/솔라 에네르기파) 격돌 연출.</summary>
    public sealed class BeamStruggle
    {
        private readonly DbzStage _stage;
        private readonly Rectangle _leftOuter, _leftCore, _rightOuter, _rightCore;
        private readonly Ellipse _leftCharge, _rightCharge, _clashOuter, _clashCore;
        private double _phase;

        public BeamStruggle(DbzStage stage, Color leftOuter, Color leftCore, Color rightOuter, Color rightCore)
        {
            _stage = stage;
            _leftOuter = MakeRect(Color.FromArgb(195, leftOuter.R, leftOuter.G, leftOuter.B));
            _leftCore = MakeRect(leftCore);
            _rightOuter = MakeRect(Color.FromArgb(195, rightOuter.R, rightOuter.G, rightOuter.B));
            _rightCore = MakeRect(rightCore);

            _leftCharge = MakeOrb(leftOuter);
            _rightCharge = MakeOrb(rightOuter);
            _clashOuter = MakeOrb(Color.FromArgb(210, 255, 242, 175));
            _clashCore = MakeOrb(Colors.White);

            stage.Add(_leftOuter, DbzStage.ZBeam);
            stage.Add(_rightOuter, DbzStage.ZBeam);
            stage.Add(_leftCore, DbzStage.ZBeam + 1);
            stage.Add(_rightCore, DbzStage.ZBeam + 1);
            stage.Add(_leftCharge, DbzStage.ZOrb);
            stage.Add(_rightCharge, DbzStage.ZOrb);
            stage.Add(_clashOuter, DbzStage.ZOrb + 1);
            stage.Add(_clashCore, DbzStage.ZOrb + 2);
        }

        public void SetChargeOnly(Point leftHand, Point rightHand, double intensity, double dt)
        {
            _phase += dt * 22.0;
            HideBeams();
            double pulse = 1.0 + 0.14 * Math.Sin(_phase);
            PlaceOrb(_leftCharge, leftHand, (14 + 30 * intensity) * pulse, true);
            PlaceOrb(_rightCharge, rightHand, (14 + 30 * intensity) * pulse, true);
            _clashOuter.Visibility = Visibility.Collapsed;
            _clashCore.Visibility = Visibility.Collapsed;
        }

        public void SetStruggle(Point leftHand, Point rightHand, double clashX, double thicknessScale, double dt)
        {
            _phase += dt * 28.0;
            double y = (leftHand.Y + rightHand.Y) * 0.5;
            double jitter = Math.Sin(_phase) * 5.0;
            double thick = (46 + jitter) * thicknessScale;
            double coreThick = thick * 0.50;

            double lx = Math.Min(leftHand.X, clashX);
            double lw = Math.Max(4, clashX - lx);
            PlaceBeam(_leftOuter, lx, y, lw, thick);
            PlaceBeam(_leftCore, lx, y, lw, coreThick);

            double rx = Math.Min(clashX, rightHand.X);
            double rw = Math.Max(4, rightHand.X - rx);
            PlaceBeam(_rightOuter, rx, y, rw, thick * 0.94);
            PlaceBeam(_rightCore, rx, y, rw, coreThick * 0.92);

            PlaceOrb(_leftCharge, new Point(leftHand.X, y), thick * 0.72, true);
            PlaceOrb(_rightCharge, new Point(rightHand.X, y), thick * 0.68, rw > 12);

            double orbR = (42 + 9 * Math.Sin(_phase * 1.4)) * thicknessScale;
            PlaceOrb(_clashOuter, new Point(clashX, y), orbR, true);
            PlaceOrb(_clashCore, new Point(clashX, y), orbR * 0.58, true);
        }

        public void HideAll()
        {
            HideBeams();
            _leftCharge.Visibility = Visibility.Collapsed;
            _rightCharge.Visibility = Visibility.Collapsed;
            _clashOuter.Visibility = Visibility.Collapsed;
            _clashCore.Visibility = Visibility.Collapsed;
        }

        private void HideBeams()
        {
            _leftOuter.Visibility = Visibility.Collapsed;
            _leftCore.Visibility = Visibility.Collapsed;
            _rightOuter.Visibility = Visibility.Collapsed;
            _rightCore.Visibility = Visibility.Collapsed;
        }

        private static Rectangle MakeRect(Color c) => new()
        {
            Fill = DbzStage.Frozen(new SolidColorBrush(c)),
            RadiusX = 16,
            RadiusY = 16,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };

        private static Ellipse MakeOrb(Color c) => new()
        {
            Fill = DbzStage.Frozen(new SolidColorBrush(c)),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };

        private static void PlaceBeam(Rectangle r, double x, double cy, double w, double h)
        {
            r.Width = w; r.Height = h;
            Canvas.SetLeft(r, x); Canvas.SetTop(r, cy - h * 0.5);
            r.Visibility = Visibility.Visible;
        }

        private static void PlaceOrb(Ellipse e, Point c, double rad, bool visible)
        {
            e.Width = rad * 2; e.Height = rad * 2;
            Canvas.SetLeft(e, c.X - rad); Canvas.SetTop(e, c.Y - rad);
            e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
