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
    /// 캔버스, 스프라이트, 열린 창 와이어 앵커, VFX(증기·참격·스파크·잔상·가스 궤적) 및 히트스톱을 관리하는 전투 무대.
    /// </summary>
    public sealed class Stage
    {
        public const int ZTitan = 10, ZAfterimage = 15, ZGasTrail = 17, ZWire = 19, ZScout = 22, ZEffect = 30, ZSlash = 34;

        private static readonly Brush GasBrush = Frozen(new SolidColorBrush(Color.FromArgb(195, 240, 247, 255)));

        private readonly List<SpriteEffect> _effects = new();
        private readonly List<FadingElement> _fades = new();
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
            _fades.Clear();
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
        public Point PickWireAnchor(Point scoutPos, Point titanNape, int preferredSide)
        {
            // 선호 방향: -1이면 거인 왼쪽 상공, +1이면 거인 오른쪽 상공
            double idealX = Math.Clamp(titanNape.X + preferredSide * 190, 60, Width - 60);
            double idealY = Math.Clamp(titanNape.Y - 190, 22, Height * 0.45);

            Point? best = null;
            double bestScore = double.MaxValue;

            foreach (var p in _cachedWindowAnchors)
            {
                // 병사보다 충분히 높은 곳에만 와이어 고정
                if (p.Y > scoutPos.Y - 140 || p.Y > Height * 0.62) continue;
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

            // 열린 창이 적절한 위치에 없으면 모니터 상단 모서리/천장 테두리에 와이어를 꽂음
            double edgeX = preferredSide < 0
                ? Math.Clamp(titanNape.X - 240 + Rng.Next(-50, 51), 24, Width * 0.55)
                : Math.Clamp(titanNape.X + 240 + Rng.Next(-50, 51), Width * 0.45, Width - 24);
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

            for (int i = _fades.Count - 1; i >= 0; i--)
            {
                if (!_fades[i].Update(dt))
                {
                    Remove(_fades[i].Element);
                    _fades.RemoveAt(i);
                }
            }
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
                var p = new Point(at.X + Rng.Next(-14, 15), at.Y + Rng.Next(-14, 15));
                var fx = Spawn(Sprites.Spark, "spark", p, scale * (0.65 + Rng.NextDouble() * 0.55), z: ZSlash);
                fx.Vx = Rng.Next(-90, 91);
                fx.Vy = Rng.Next(-95, 55);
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
            _fades.Add(new FadingElement(ghost, duration, startOpacity));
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
            _fades.Add(new FadingElement(line, duration, 0.72));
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

    /// <summary>서서히 투명해지며 사라지는 벡터 궤적·잔상.</summary>
    internal sealed class FadingElement
    {
        private double _age;
        private readonly double _duration;
        private readonly double _startOpacity;

        public UIElement Element { get; }

        public FadingElement(UIElement element, double duration, double startOpacity)
        {
            Element = element;
            _duration = Math.Max(0.02, duration);
            _startOpacity = startOpacity;
        }

        public bool Update(double dt)
        {
            _age += dt;
            double remain = Math.Clamp(1 - _age / _duration, 0, 1);
            Element.Opacity = _startOpacity * remain;
            return _age < _duration;
        }
    }
}
