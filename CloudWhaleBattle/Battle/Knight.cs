using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using CloudWhaleBattle.Engine;

namespace CloudWhaleBattle.Battle
{
    public enum KnightState { Waiting, Aiming, Firing, Reeling, Climbing, Prying, Leaping, Landed }

    /// <summary>
    /// 닻줄 기사 한 명. 작업 표시줄 위에서 작살 닻줄을 쏘아 고래 배에 걸고,
    /// 줄을 감아 올라가 옆구리를 타고 등에 올라, 맡은 비늘을 떼어낸 뒤 뛰어내립니다.
    /// </summary>
    public sealed class Knight
    {
        private const double AimSeconds = 0.35, FireSeconds = 0.3, ClimbSeconds = 0.9, Gravity = 900;
        private static readonly Brush RopeBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x6B, 0x4F, 0x2A)));
        private static readonly Brush HeadBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xC9, 0x96, 0x3A)));

        private readonly Stage _stage;
        private readonly Whale _whale;
        private readonly int _index;
        private readonly Actor _body;
        private readonly Line _rope;
        private readonly Polygon _head;
        private double _timer, _vx, _vy, _nextSpark;
        private Point _reelStart;
        private bool _cheerOnLand;

        public KnightState State { get; private set; } = KnightState.Waiting;

        public Knight(Stage stage, Whale whale, int index, double groundX)
        {
            _stage = stage; _whale = whale; _index = index;
            // 기준점 = 발끝 (임시 그림 기준 64px 프레임의 56px 지점)
            _body = stage.AddActor(stage.Sprites.Knight, BattleConfig.KnightScale, 0.5, 56.0 / 64.0, Stage.ZKnight);
            _body.X = groundX;
            _body.Y = stage.GroundY;
            _body.Play("idle");

            _rope = new Line { Stroke = RopeBrush, StrokeThickness = 2, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _head = new Polygon
            {
                Fill = HeadBrush, Visibility = Visibility.Collapsed, IsHitTestVisible = false,
                Points = new PointCollection { new(0, 0), new(-9, -4), new(-9, 4) },
                RenderTransform = new MatrixTransform(),
            };
            stage.Add(_rope, Stage.ZRope);
            stage.Add(_head, Stage.ZRope);
            Sync(0);
        }

        /// <summary>감독이 차례가 되면 부릅니다.</summary>
        public void Go()
        {
            if (State != KnightState.Waiting) return;
            State = KnightState.Aiming;
            _timer = 0;
            _body.Play("launch", restart: true);
        }

        public void Cheer()
        {
            if (State == KnightState.Landed) _body.Play("cheer");
            else _cheerOnLand = true;
        }

        public void Update(double dt)
        {
            _timer += dt;
            switch (State)
            {
                case KnightState.Waiting:
                    _body.FlipX = _whale.X < _body.X;
                    break;

                case KnightState.Aiming:
                    _body.FlipX = _whale.HookPoint(_index).X < _body.X;
                    if (_timer >= AimSeconds) { State = KnightState.Firing; _timer = 0; }
                    break;

                case KnightState.Firing:
                {
                    double u = Math.Min(1, _timer / FireSeconds);
                    Point hand = Hand();
                    Point hook = _whale.HookPoint(_index);
                    Point tip = Lerp(hand, hook, 1 - (1 - u) * (1 - u));
                    ShowRope(hand, tip);
                    if (u >= 1)
                    {
                        _stage.Sparks(hook, 3);
                        State = KnightState.Reeling;
                        _timer = 0;
                        _reelStart = new Point(_body.X, _body.Y);
                        _body.Play("swing");
                    }
                    break;
                }

                case KnightState.Reeling:
                {
                    // 감을수록 빨라지는 곡선 + 진자처럼 옆으로 흔들림
                    double u = Math.Min(1, _timer / BattleConfig.ReelSeconds);
                    Point hook = _whale.HookPoint(_index);
                    // 매달린 채 올라가다가 끝에서 발이 고래 배에 닿도록 높이를 맞춥니다.
                    Point hangTarget = new(hook.X, hook.Y + 34 * BattleConfig.KnightScale * (1 - u * u));
                    Point p = Lerp(_reelStart, hangTarget, u * u);
                    double side = _reelStart.X < hook.X ? -1 : 1;
                    p.X += side * Math.Sin(u * Math.PI) * 40;
                    _body.X = p.X; _body.Y = p.Y;
                    Vector toHook = hook - Hand();
                    _body.Rotation = Math.Clamp(Math.Atan2(toHook.X, -toHook.Y) * 180 / Math.PI, -35, 35);
                    ShowRope(Hand(), hook);
                    if (u >= 1)
                    {
                        HideRope();
                        _body.Rotation = 0;
                        State = KnightState.Climbing;
                        _timer = 0;
                        _body.Play("climb");
                    }
                    break;
                }

                case KnightState.Climbing:
                {
                    // 고래 기준 좌표에서 배 → 옆구리 → 등으로. 고래가 움직여도 붙어 다닙니다.
                    double u = Math.Min(1, _timer / ClimbSeconds);
                    Point a = _whale.HookLocal(_index), c = PryLocal();
                    var ctrl = new Point((a.X + c.X) / 2 + 0.05 * (_index - 1), (a.Y + c.Y) / 2);
                    Point local = Bezier(a, ctrl, c, u);
                    Place(_whale.ToScreen(local));
                    _body.Rotation = _whale.Rotation;
                    if (u >= 1)
                    {
                        State = KnightState.Prying;
                        _timer = 0;
                        _nextSpark = 0.3;
                        _body.Play("pry");
                        _body.FlipX = PryLocal().X > _whale.ScaleLocal(_index).X;
                        _whale.LoosenScale(_index);
                    }
                    break;
                }

                case KnightState.Prying:
                    Place(_whale.ToScreen(PryLocal()));
                    _body.Rotation = _whale.Rotation;
                    if (_timer >= _nextSpark) { _stage.Sparks(_whale.ScalePoint(_index), 1); _nextSpark += 0.4; }
                    if (_timer >= BattleConfig.PrySeconds)
                    {
                        _whale.PopScale(_index);
                        State = KnightState.Leaping;
                        _timer = 0;
                        _vx = (_body.X < _whale.X ? -1 : 1) * (120 + 30 * _index);
                        _vy = -340;
                        _body.Play("fall");
                    }
                    break;

                case KnightState.Leaping:
                    _vy += Gravity * dt;
                    _body.X = Math.Clamp(_body.X + _vx * dt, 20, _stage.Width - 20);
                    _body.Y += _vy * dt;
                    _body.Rotation = Math.Clamp(_vx * 0.08, -15, 15);
                    _body.FlipX = _vx < 0;
                    if (_vy > 0 && _body.Y >= _stage.GroundY)
                    {
                        _body.Y = _stage.GroundY;
                        _body.Rotation = 0;
                        State = KnightState.Landed;
                        _stage.CloudPuff(new Point(_body.X, _body.Y - 6), 0.4);
                        _body.Play(_cheerOnLand ? "cheer" : "idle");
                    }
                    break;

                case KnightState.Landed:
                    _body.FlipX = _whale.State != WhaleState.Gone && _whale.X < _body.X;
                    break;
            }
            Sync(dt);
        }

        // 비늘 바로 옆, 고래 중심 쪽이 아닌 바깥쪽에 섭니다.
        private Point PryLocal()
        {
            Point s = _whale.ScaleLocal(_index);
            double side = _index == 0 ? -1 : 1;
            return new Point(s.X + side * 0.045, s.Y + 0.02);
        }

        private void Place(Point feet) { _body.X = feet.X; _body.Y = feet.Y; }

        private Point Hand()
        {
            double s = BattleConfig.KnightScale;
            return new Point(_body.X + (_body.FlipX ? -6 : 6) * s, _body.Y - 36 * s);
        }

        private void ShowRope(Point from, Point to)
        {
            _rope.X1 = from.X; _rope.Y1 = from.Y; _rope.X2 = to.X; _rope.Y2 = to.Y;
            _rope.Visibility = Visibility.Visible;
            double angle = Math.Atan2(to.Y - from.Y, to.X - from.X);
            var m = new Matrix();
            m.Rotate(angle * 180 / Math.PI);
            m.Translate(to.X, to.Y);
            ((MatrixTransform)_head.RenderTransform).Matrix = m;
            _head.Visibility = Visibility.Visible;
        }

        private void HideRope()
        {
            _rope.Visibility = Visibility.Collapsed;
            _head.Visibility = Visibility.Collapsed;
        }

        private void Sync(double dt)
        {
            _body.Update(dt);
            _body.Sync();
        }

        private static Point Lerp(Point a, Point b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

        private static Point Bezier(Point a, Point c, Point b, double t)
        {
            double u = 1 - t;
            return new Point(u * u * a.X + 2 * u * t * c.X + t * t * b.X, u * u * a.Y + 2 * u * t * c.Y + t * t * b.Y);
        }

        private static Brush Frozen(Brush b) { b.Freeze(); return b; }
    }
}
