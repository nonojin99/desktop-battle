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

    /// <summary>
    /// 원작 애니메이션 스타일 다층 그라데이션 에네르기파 격돌 렌더러 (BlurEffect 없이 60fps 경량 구현):
    /// - 상하 다단계 LinearGradientBrush 외곽 광채 + 플라즈마 본체 + 순백 코어
    /// - 손 앞 원뿔 발사구 확산(Emitter Cone) + 빔을 따라 고속 전진하는 타원 충격파 링
    /// - 빔을 휘감는 나선형 에너지 리본(Polyline) + RadialGradientBrush 발사구/충돌 구체 + 회전 성광(Starburst)
    /// </summary>
    public sealed class BeamStruggle
    {
        private readonly DbzStage _stage;
        private readonly Rectangle _leftHalo, _leftBody, _leftCore;
        private readonly Rectangle _rightHalo, _rightBody, _rightCore;
        private readonly Polygon _leftCone, _rightCone, _clashStar;
        private readonly Polyline _leftSpiralA, _leftSpiralB, _rightSpiral;
        private readonly Ellipse[] _leftRings = new Ellipse[5];
        private readonly Ellipse[] _rightRings = new Ellipse[4];
        private readonly Ellipse _leftCharge, _rightCharge, _clashBloom, _clashCore;
        private readonly Color _leftColor, _rightColor;
        private double _phase, _particleTimer;

        public BeamStruggle(DbzStage stage, Color leftOuter, Color leftCore, Color rightOuter, Color rightCore)
        {
            _stage = stage;
            _leftColor = leftOuter;
            _rightColor = rightOuter;

            _leftHalo = MakeGradRect(MakeBeamGradient(leftOuter, leftOuter, 0.55));
            _leftBody = MakeGradRect(MakeBeamGradient(leftOuter, leftCore, 0.96));
            _leftCore = MakeGradRect(MakeCoreGradient(leftCore));

            _rightHalo = MakeGradRect(MakeBeamGradient(rightOuter, rightOuter, 0.55));
            _rightBody = MakeGradRect(MakeBeamGradient(rightOuter, rightCore, 0.96));
            _rightCore = MakeGradRect(MakeCoreGradient(rightCore));

            _leftCone = MakeCone(leftOuter, leftCore, flip: false);
            _rightCone = MakeCone(rightOuter, rightCore, flip: true);

            _leftSpiralA = MakeSpiral(Color.FromArgb(225, 225, 250, 255), 3.4);
            _leftSpiralB = MakeSpiral(Color.FromArgb(195, leftOuter.R, leftOuter.G, leftOuter.B), 2.4);
            _rightSpiral = MakeSpiral(Color.FromArgb(215, 255, 232, 245), 3.0);

            _leftCharge = MakeRadialOrb(leftCore, leftOuter);
            _rightCharge = MakeRadialOrb(rightCore, rightOuter);
            _clashBloom = MakeRadialOrb(Colors.White, Color.FromRgb(255, 222, 92));
            _clashCore = MakeRadialOrb(Colors.White, Colors.White);

            _clashStar = new Polygon
            {
                Fill = DbzStage.Frozen(new SolidColorBrush(Color.FromArgb(225, 255, 246, 180))),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };

            stage.Add(_leftHalo, DbzStage.ZBeam - 1);
            stage.Add(_rightHalo, DbzStage.ZBeam - 1);
            stage.Add(_leftBody, DbzStage.ZBeam);
            stage.Add(_rightBody, DbzStage.ZBeam);
            stage.Add(_leftCore, DbzStage.ZBeam + 1);
            stage.Add(_rightCore, DbzStage.ZBeam + 1);
            stage.Add(_leftCone, DbzStage.ZBeam + 1);
            stage.Add(_rightCone, DbzStage.ZBeam + 1);
            stage.Add(_leftSpiralA, DbzStage.ZBeam + 2);
            stage.Add(_leftSpiralB, DbzStage.ZBeam + 2);
            stage.Add(_rightSpiral, DbzStage.ZBeam + 2);

            for (int i = 0; i < _leftRings.Length; i++)
            {
                _leftRings[i] = MakeRing(Color.FromArgb(220, 215, 248, 255));
                stage.Add(_leftRings[i], DbzStage.ZBeam + 3);
            }
            for (int i = 0; i < _rightRings.Length; i++)
            {
                _rightRings[i] = MakeRing(Color.FromArgb(210, rightOuter.R, rightOuter.G, rightOuter.B));
                stage.Add(_rightRings[i], DbzStage.ZBeam + 3);
            }

            stage.Add(_leftCharge, DbzStage.ZOrb);
            stage.Add(_rightCharge, DbzStage.ZOrb);
            stage.Add(_clashBloom, DbzStage.ZOrb + 1);
            stage.Add(_clashStar, DbzStage.ZOrb + 2);
            stage.Add(_clashCore, DbzStage.ZOrb + 3);
        }

        public void SetChargeOnly(Point leftHand, Point rightHand, double intensity, double dt)
        {
            _phase += dt * 24.0;
            _particleTimer += dt;
            HideBeams();

            double pulse = 1.0 + 0.16 * Math.Sin(_phase);
            double rad = (20 + 46 * intensity) * pulse;
            PlaceOrb(_leftCharge, leftHand, rad, true);
            PlaceOrb(_rightCharge, rightHand, rad * 0.95, true);

            // 손으로 기가 빨려 들어오는 차지 스파크
            if (_particleTimer >= 0.08)
            {
                _particleTimer = 0;
                SpawnChargeRay(leftHand, _leftColor);
                SpawnChargeRay(rightHand, _rightColor);
            }

            _clashBloom.Visibility = Visibility.Collapsed;
            _clashStar.Visibility = Visibility.Collapsed;
            _clashCore.Visibility = Visibility.Collapsed;
        }

        public void SetStruggle(Point leftHand, Point rightHand, double clashX, double thicknessScale, double dt)
        {
            _phase += dt * 30.0;
            _particleTimer += dt;

            double y = (leftHand.Y + rightHand.Y) * 0.5;
            double wobble = Math.Sin(_phase) * 4.5;
            double bodyH = (56 + wobble) * thicknessScale;
            double haloH = bodyH * 1.95;
            double coreH = bodyH * 0.44;

            // Left Beam (에네르기파)
            double lx = Math.Min(leftHand.X, clashX);
            double lw = Math.Max(6, clashX - lx);
            PlaceBeam(_leftHalo, lx, y, lw, haloH);
            PlaceBeam(_leftBody, lx, y, lw, bodyH);
            PlaceBeam(_leftCore, lx, y, lw, coreH);
            PlaceCone(_leftCone, leftHand.X, y, Math.Min(110, lw * 0.45), bodyH * 0.34, bodyH * 0.92, 1);

            // Right Beam (데스빔 / 솔라 에네르기파)
            double rx = Math.Min(clashX, rightHand.X);
            double rw = Math.Max(6, rightHand.X - rx);
            bool rightVisible = rw > 12;
            if (rightVisible)
            {
                PlaceBeam(_rightHalo, rx, y, rw, haloH * 0.92);
                PlaceBeam(_rightBody, rx, y, rw, bodyH * 0.92);
                PlaceBeam(_rightCore, rx, y, rw, coreH * 0.90);
                PlaceCone(_rightCone, rightHand.X, y, Math.Min(100, rw * 0.45), bodyH * 0.32, bodyH * 0.85, -1);
            }
            else
            {
                _rightHalo.Visibility = Visibility.Collapsed;
                _rightBody.Visibility = Visibility.Collapsed;
                _rightCore.Visibility = Visibility.Collapsed;
                _rightCone.Visibility = Visibility.Collapsed;
            }

            // 나선형 에너지 리본
            UpdateSpiral(_leftSpiralA, lx, clashX, y, bodyH * 0.46, _phase * 0.55, 0.036, 1);
            UpdateSpiral(_leftSpiralB, lx, clashX, y, bodyH * 0.38, _phase * 0.55 + Math.PI, 0.036, 1);
            if (rightVisible)
                UpdateSpiral(_rightSpiral, clashX, rightHand.X, y, bodyH * 0.42, -_phase * 0.55, 0.038, -1);
            else
                _rightSpiral.Visibility = Visibility.Collapsed;

            // 빔을 따라 고속 전진하는 타원형 충격파 링
            UpdateTravelingRings(_leftRings, lx + 12, clashX - 10, y, bodyH * 0.96, _phase * 0.042, forward: true);
            if (rightVisible)
                UpdateTravelingRings(_rightRings, rightHand.X - 12, clashX + 10, y, bodyH * 0.88, _phase * 0.042, forward: false);
            else
                foreach (var r in _rightRings) r.Visibility = Visibility.Collapsed;

            // 발사구 & 충돌 성광(Starburst) 구체
            PlaceOrb(_leftCharge, new Point(leftHand.X, y), bodyH * 0.98, true);
            PlaceOrb(_rightCharge, new Point(rightHand.X, y), bodyH * 0.90, rightVisible);

            double orbR = (68 + 12 * Math.Sin(_phase * 1.3)) * thicknessScale;
            PlaceOrb(_clashBloom, new Point(clashX, y), orbR * 1.45, true);
            PlaceOrb(_clashCore, new Point(clashX, y), orbR * 0.62, true);
            UpdateClashStar(_clashStar, clashX, y, orbR * 1.25, _phase * 0.14);

            // 발밑 역풍 에너지 파편
            if (_particleTimer >= 0.065)
            {
                _particleTimer = 0;
                SpawnGroundWind(leftHand.X - 35, _stage.GroundY - 12, -1, _leftColor);
                if (rightVisible) SpawnGroundWind(rightHand.X + 35, _stage.GroundY - 12, 1, _rightColor);
            }
        }

        public void HideAll()
        {
            HideBeams();
            _leftCharge.Visibility = Visibility.Collapsed;
            _rightCharge.Visibility = Visibility.Collapsed;
            _clashBloom.Visibility = Visibility.Collapsed;
            _clashStar.Visibility = Visibility.Collapsed;
            _clashCore.Visibility = Visibility.Collapsed;
        }

        private void HideBeams()
        {
            _leftHalo.Visibility = Visibility.Collapsed;
            _leftBody.Visibility = Visibility.Collapsed;
            _leftCore.Visibility = Visibility.Collapsed;
            _rightHalo.Visibility = Visibility.Collapsed;
            _rightBody.Visibility = Visibility.Collapsed;
            _rightCore.Visibility = Visibility.Collapsed;
            _leftCone.Visibility = Visibility.Collapsed;
            _rightCone.Visibility = Visibility.Collapsed;
            _leftSpiralA.Visibility = Visibility.Collapsed;
            _leftSpiralB.Visibility = Visibility.Collapsed;
            _rightSpiral.Visibility = Visibility.Collapsed;
            foreach (var r in _leftRings) r.Visibility = Visibility.Collapsed;
            foreach (var r in _rightRings) r.Visibility = Visibility.Collapsed;
        }

        private void SpawnChargeRay(Point hand, Color color)
        {
            double ang = _stage.Rng.NextDouble() * Math.PI * 2;
            double dist = 68 + _stage.Rng.Next(65);
            Point outer = new(hand.X + Math.Cos(ang) * dist, hand.Y + Math.Sin(ang) * dist);
            _stage.SpawnLightning(outer, hand, Color.FromArgb(200, color.R, color.G, color.B), 1.8, 0.11);
        }

        private void SpawnGroundWind(double x, double groundY, int dir, Color color)
        {
            Point a = new(x, groundY - _stage.Rng.Next(4, 28));
            Point b = new(x + dir * (48 + _stage.Rng.Next(65)), a.Y - _stage.Rng.Next(6, 26));
            _stage.SpawnLightning(a, b, Color.FromArgb(165, color.R, color.G, color.B), 2.0, 0.14);
        }

        private static void UpdateSpiral(Polyline poly, double x0, double x1, double cy, double amp, double ph, double freq, int dir)
        {
            double len = Math.Abs(x1 - x0);
            if (len < 24) { poly.Visibility = Visibility.Collapsed; return; }
            int steps = Math.Clamp((int)(len / 18), 8, 42);
            var pts = new PointCollection(steps + 1);
            for (int i = 0; i <= steps; i++)
            {
                double u = (double)i / steps;
                double x = x0 + (x1 - x0) * u;
                double envelope = Math.Sin(u * Math.PI);
                double y = cy + Math.Sin(x * freq - dir * ph) * amp * (0.45 + 0.55 * envelope);
                pts.Add(new Point(x, y));
            }
            poly.Points = pts;
            poly.Visibility = Visibility.Visible;
        }

        private static void UpdateTravelingRings(Ellipse[] rings, double startX, double endX, double cy, double height, double scroll, bool forward)
        {
            double span = Math.Abs(endX - startX);
            if (span < 36)
            {
                foreach (var r in rings) r.Visibility = Visibility.Collapsed;
                return;
            }
            for (int i = 0; i < rings.Length; i++)
            {
                double u = (scroll + (double)i / rings.Length) % 1.0;
                double x = startX + (endX - startX) * u;
                double h = height * (0.68 + 0.52 * Math.Sin(u * Math.PI));
                double w = Math.Max(10, h * 0.24);
                var r = rings[i];
                r.Width = w; r.Height = h;
                Canvas.SetLeft(r, x - w * 0.5);
                Canvas.SetTop(r, cy - h * 0.5);
                r.Opacity = Math.Clamp(Math.Sin(u * Math.PI) * 1.25, 0, 0.92);
                r.Visibility = Visibility.Visible;
            }
        }

        private static void UpdateClashStar(Polygon star, double cx, double cy, double rad, double rot)
        {
            var pts = new PointCollection(20);
            for (int i = 0; i < 20; i++)
            {
                double ang = rot + i * Math.PI * 2 / 20;
                double r = (i % 2 == 0) ? rad * (0.9 + 0.25 * Math.Sin(rot * 3 + i)) : rad * 0.36;
                pts.Add(new Point(cx + Math.Cos(ang) * r, cy + Math.Sin(ang) * r));
            }
            star.Points = pts;
            star.Visibility = Visibility.Visible;
        }

        private static void PlaceCone(Polygon cone, double x, double cy, double len, double halfNear, double halfFar, int dir)
        {
            cone.Points = new PointCollection
            {
                new(x, cy - halfNear),
                new(x + dir * len, cy - halfFar),
                new(x + dir * len, cy + halfFar),
                new(x, cy + halfNear),
            };
            cone.Visibility = Visibility.Visible;
        }

        private static LinearGradientBrush MakeBeamGradient(Color edge, Color mid, double alphaScale)
        {
            byte aEdge = (byte)Math.Clamp(alphaScale * 175, 0, 255);
            byte aMid = (byte)Math.Clamp(alphaScale * 255, 0, 255);
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, edge.R, edge.G, edge.B), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(aEdge, edge.R, edge.G, edge.B), 0.22));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(aMid, mid.R, mid.G, mid.B), 0.50));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(aEdge, edge.R, edge.G, edge.B), 0.78));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, edge.R, edge.G, edge.B), 1.0));
            b.Freeze();
            return b;
        }

        private static LinearGradientBrush MakeCoreGradient(Color core)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, core.R, core.G, core.B), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(245, 255, 255, 255), 0.35));
            b.GradientStops.Add(new GradientStop(Colors.White, 0.50));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(245, 255, 255, 255), 0.65));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, core.R, core.G, core.B), 1.0));
            b.Freeze();
            return b;
        }

        private static Polygon MakeCone(Color outer, Color core, bool flip)
        {
            var b = new LinearGradientBrush
            {
                StartPoint = new Point(flip ? 1 : 0, 0.5),
                EndPoint = new Point(flip ? 0 : 1, 0.5),
            };
            b.GradientStops.Add(new GradientStop(Color.FromArgb(235, core.R, core.G, core.B), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(140, outer.R, outer.G, outer.B), 0.55));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, outer.R, outer.G, outer.B), 1.0));
            b.Freeze();
            return new Polygon { Fill = b, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        }

        private static Rectangle MakeGradRect(Brush fill) => new()
        {
            Fill = fill,
            RadiusX = 12,
            RadiusY = 12,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };

        private static Polyline MakeSpiral(Color c, double thick) => new()
        {
            Stroke = DbzStage.Frozen(new SolidColorBrush(c)),
            StrokeThickness = thick,
            StrokeLineJoin = PenLineJoin.Round,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };

        private static Ellipse MakeRing(Color c) => new()
        {
            Stroke = DbzStage.Frozen(new SolidColorBrush(c)),
            StrokeThickness = 3.2,
            Fill = Brushes.Transparent,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };

        private static Ellipse MakeRadialOrb(Color inner, Color outer)
        {
            var b = new RadialGradientBrush();
            b.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0.0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(235, inner.R, inner.G, inner.B), 0.35));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(150, outer.R, outer.G, outer.B), 0.68));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, outer.R, outer.G, outer.B), 1.0));
            b.Freeze();
            return new Ellipse { Fill = b, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        }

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
