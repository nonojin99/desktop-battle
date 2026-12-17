using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using TitanDesktopBattle.Engine;

namespace TitanDesktopBattle.Battle
{
    public enum ScoutState { Waiting, Launching, Swinging, DashingToNape, Slashing, Disengaging, Landed }

    /// <summary>
    /// 조사병단 대원 1인 (에렌 / 미카사 / 리바이 병장).
    /// 1) 작업 표시줄 위에서 대기하다가 열린 창 상단 모서리 또는 화면 모서리에 입체기동 와이어 발사
    /// 2) 진자 운동 + 포물선 물리 궤도로 공중 스윙 (가스 궤적 + RotateTransform 회전)
    /// 3) 공중에서 거인 어깨에 와이어 재고정 후 목덜미로 고속 돌진 (잔상 생성)
    /// 4) 목덜미 고속 회전 참격 (히트스톱 + 참격 아크 + 증기 폭발)
    /// 5) 포물선 낙하 착지 → 거인 토벌 시 "심장을 바쳐라" 경례
    /// </summary>
    public sealed class Scout
    {
        private const double AimSeconds = 0.28, FireSeconds = 0.22, SlashSeconds = 0.34, Gravity = 980;

        private static readonly Brush WireBrushA = Frozen(new SolidColorBrush(Color.FromArgb(220, 214, 224, 236)));
        private static readonly Brush WireBrushB = Frozen(new SolidColorBrush(Color.FromArgb(190, 154, 168, 184)));
        private static readonly Brush HookBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xD8, 0xE2, 0xEC)));

        private readonly Stage _stage;
        private readonly Titan _titan;
        private readonly int _index; // 0: 에렌, 1: 미카사, 2: 리바이 병장(마무리 일격)
        private readonly bool _isCaptain;
        private readonly Actor _body;

        // 양쪽 허리에서 발사되는 입체기동 쌍와이어 + 앵커 촉
        private readonly Line _wireA, _wireB;
        private readonly Polygon _hookA, _hookB;

        private double _timer, _vx, _vy, _gasTimer, _afterimageTimer;
        private Point _anchor, _swingStart, _swingMid, _swingEnd;
        private Point _dashStart, _dashCtrl, _prevPos;
        private bool _wired, _slashHitDone, _secondSlashDone, _saluteOnLand;

        public ScoutState State { get; private set; } = ScoutState.Waiting;

        public Scout(Stage stage, Titan titan, int index, double groundX)
        {
            _stage = stage;
            _titan = titan;
            _index = index;
            _isCaptain = (index % 3) == 2;

            // 발끝 기준점 = 114/128
            _body = stage.AddActor(stage.Sprites.GetScout(index), BattleConfig.ScoutScale, 0.5, 114.0 / 128.0, Stage.ZScout + index);
            _body.X = groundX;
            _body.Y = stage.GroundY;
            _body.Play("idle");
            _prevPos = new Point(_body.X, _body.Y);

            _wireA = MakeWire(WireBrushA, 1.7);
            _wireB = MakeWire(WireBrushB, 1.3);
            _hookA = MakeHook();
            _hookB = MakeHook();

            stage.Add(_wireA, Stage.ZWire);
            stage.Add(_wireB, Stage.ZWire);
            stage.Add(_hookA, Stage.ZWire);
            stage.Add(_hookB, Stage.ZWire);

            Sync(0);
        }

        public void Launch()
        {
            if (State != ScoutState.Waiting) return;
            State = ScoutState.Launching;
            _timer = 0;
            _wired = false;
            _slashHitDone = false;
            _secondSlashDone = false;

            // 열린 창 상단 모서리 또는 화면 모서리에서 최적 와이어 앵커 선택
            int preferredSide = _index switch
            {
                0 => -_titan.BackDirection, // 거인 앞쪽 상공에서 크게 넘어감
                1 => _titan.BackDirection,  // 거인 등 뒤 상공에서 급강하
                _ => _titan.BackDirection,  // 병장: 등 뒤 고공에서 최속 수직 회전참
            };
            _anchor = _stage.PickWireAnchor(new Point(_body.X, _body.Y), _titan.NapePoint, preferredSide);
            _body.FlipX = _anchor.X < _body.X;
            _body.Play("launch", restart: true);
        }

        public void Salute()
        {
            if (State == ScoutState.Landed || State == ScoutState.Waiting)
            {
                _body.Rotation = 0;
                _body.Play("salute");
            }
            else
            {
                _saluteOnLand = true;
            }
        }

        public void Update(double dt)
        {
            _timer += dt;
            Point before = new(_body.X, _body.Y);

            switch (State)
            {
                case ScoutState.Waiting:
                    _body.FlipX = _titan.X < _body.X;
                    break;

                case ScoutState.Launching:
                {
                    _body.FlipX = _anchor.X < _body.X;
                    if (_timer >= AimSeconds)
                    {
                        double u = Math.Clamp((_timer - AimSeconds) / FireSeconds, 0, 1);
                        double eased = 1 - (1 - u) * (1 - u);
                        Point waist = WaistPoint();
                        Point tipA = Lerp(waist, _anchor, eased);
                        Point tipB = Lerp(waist, new Point(_anchor.X + 10, _anchor.Y + 4), eased);
                        ShowWires(waist, tipA, tipB);

                        if (u >= 1 && !_wired)
                        {
                            _wired = true;
                            _stage.PlaySfx(SfxKind.Wire, 0.72);
                            _stage.PlaySfx(SfxKind.Gas, 0.62);
                            _stage.Sparks(_anchor, 3, 0.7);
                            // 발밑 가스 분사!
                            _stage.SteamPuff(new Point(_body.X, _body.Y - 12), 0.52, (_body.X - _anchor.X) * 0.18, 22);

                            // 진자 운동 + 포물선 스윙 궤적 설정
                            State = ScoutState.Swinging;
                            _timer = 0;
                            _gasTimer = 0;
                            _swingStart = new Point(_body.X, _body.Y);

                            Point nape = _titan.NapePoint;
                            // 거인 등 뒤 고공 도약 지점(목덜미를 노리기 좋은 위치)
                            double behindX = Math.Clamp(nape.X + _titan.BackDirection * (155 + 25 * _index), 70, _stage.Width - 70);
                            double highY = Math.Clamp(nape.Y - (105 + 35 * (_index % 2)), 55, _stage.Height * 0.58);
                            _swingEnd = new Point(behindX, highY);

                            // 입체기동 고공 도약 호: 거인 머리 위를 역동적으로 가로지르는 궤도
                            double midX = (_swingStart.X + _swingEnd.X) * 0.5;
                            double arcPeakY = Math.Clamp(Math.Min(nape.Y - 125, (_anchor.Y + nape.Y) * 0.5), 42, Math.Max(42, _stage.GroundY - 260));
                            _swingMid = new Point(midX + (_anchor.X - midX) * 0.35, arcPeakY);

                            _body.SetPivot(0.5, 0.5);
                            _body.Play("zip");
                        }
                    }
                    break;
                }

                case ScoutState.Swinging:
                {
                    double u = Math.Clamp(_timer / BattleConfig.SwingSeconds, 0, 1);
                    // 가속감 있는 진자 스윙 이징
                    double ease = u < 0.5 ? 2 * u * u : 1 - Math.Pow(-2 * u + 2, 2) / 2;
                    Point pos = Bezier(_swingStart, _swingMid, _swingEnd, ease);
                    _body.X = pos.X;
                    _body.Y = pos.Y;

                    Vector vel = pos - before;
                    if (vel.LengthSquared > 0.2)
                    {
                        _body.FlipX = vel.X < 0;
                        double angle = Math.Atan2(vel.Y, Math.Abs(vel.X)) * 180 / Math.PI;
                        _body.Rotation = Math.Clamp(_body.FlipX ? -angle : angle, -42, 42);
                    }

                    ShowWires(WaistPoint(), _anchor, new Point(_anchor.X + 8, _anchor.Y + 4));
                    EmitGasTrail(dt, before, pos, 0.045);

                    if (u >= 1)
                    {
                        // 공중에서 와이어를 풀고 거인 어깨에 재고정 → 목덜미 고속 돌진!
                        State = ScoutState.DashingToNape;
                        _timer = 0;
                        _afterimageTimer = 0;
                        _dashStart = new Point(_body.X, _body.Y);

                        Point nape = _titan.NapePoint;
                        _dashCtrl = new Point(
                            (_dashStart.X + nape.X) * 0.5 + _titan.BackDirection * 45,
                            Math.Min(_dashStart.Y, nape.Y) - 65);

                        _stage.PlaySfx(SfxKind.Wire, 0.78);
                        _stage.PlaySfx(SfxKind.Gas, 0.70);
                        _stage.Sparks(_titan.ShoulderHookPoint(true), 3, 0.75);
                        _stage.SteamPuff(WaistPoint(), 0.58, -_titan.BackDirection * 65, -20);
                    }
                    break;
                }

                case ScoutState.DashingToNape:
                {
                    if (_titan.State is TitanState.Evaporating or TitanState.Gone)
                    {
                        BeginDisengage();
                        break;
                    }

                    double u = Math.Clamp(_timer / BattleConfig.DashToNapeSeconds, 0, 1);
                    // 끝부분에서 폭발적으로 가속 (t^1.55)
                    double ease = Math.Pow(u, 1.55);
                    Point nape = _titan.NapePoint;
                    Point pos = Bezier(_dashStart, _dashCtrl, nape, ease);
                    _body.X = pos.X;
                    _body.Y = pos.Y;

                    Vector vel = pos - before;
                    if (vel.LengthSquared > 0.2)
                    {
                        _body.FlipX = vel.X < 0;
                        double angle = Math.Atan2(vel.Y, Math.Abs(vel.X)) * 180 / Math.PI;
                        _body.Rotation = Math.Clamp(_body.FlipX ? -angle : angle, -48, 48);
                    }

                    // 거인 양쪽 어깨에 쌍와이어 고정
                    ShowWires(WaistPoint(), _titan.ShoulderHookPoint(true), _titan.ShoulderHookPoint(false));
                    EmitGasTrail(dt, before, pos, 0.032);
                    EmitAfterimage(dt, _isCaptain ? 0.036 : 0.055);

                    if (u >= 1)
                    {
                        HideWires();
                        State = ScoutState.Slashing;
                        _timer = 0;
                        _body.SetPivot(0.5, 0.5);
                        _body.Play("slash", restart: true);
                        // 목덜미를 가로질러 통과하는 돌파 속도
                        double dirX = -_titan.BackDirection;
                        _vx = dirX * (_isCaptain ? 340 : 270);
                        _vy = -55;
                        _body.FlipX = dirX < 0;
                    }
                    break;
                }

                case ScoutState.Slashing:
                {
                    double u = Math.Clamp(_timer / SlashSeconds, 0, 1);
                    _body.X += _vx * dt;
                    _body.Y += _vy * dt;

                    // 병장은 720도 고속 리바이 회전참, 일반 대원은 날카로운 360도 선회참
                    double totalSpin = _isCaptain ? 720.0 : 360.0;
                    double spinSign = _body.FlipX ? -1 : 1;
                    _body.Rotation = spinSign * totalSpin * u;

                    EmitGasTrail(dt, before, new Point(_body.X, _body.Y), 0.025);
                    EmitAfterimage(dt, 0.032);

                    if (!_slashHitDone && u >= 0.14)
                    {
                        _slashHitDone = true;
                        Point nape = _titan.NapePoint;
                        _stage.PlaySfx(SfxKind.Slash, _isCaptain ? 0.95 : 0.82);
                        _stage.SlashArc(nape, _isCaptain ? 1.38 : 1.12, _body.FlipX ? 165 : -18, _body.FlipX);
                        _stage.RequestHitstop(BattleConfig.HitstopSeconds);
                        if (!_isCaptain)
                        {
                            _titan.TakeNapeHit(forceFatal: false);
                        }
                        else
                        {
                            // 병장의 1타: 먼저 스파크 + 증기 분출
                            _stage.PlaySfx(SfxKind.Impact, 0.75);
                            _stage.Sparks(nape, 5, 1.0);
                            _stage.SteamPuff(nape, 0.7, 0, -45);
                        }
                    }

                    // 리바이 병장 2연속 회전참 마무리 일격!
                    if (_isCaptain && !_secondSlashDone && u >= 0.56)
                    {
                        _secondSlashDone = true;
                        Point nape = _titan.NapePoint;
                        _stage.PlaySfx(SfxKind.Slash, 1.0);
                        _stage.SlashArc(new Point(nape.X + 8, nape.Y - 6), 1.55, _body.FlipX ? 25 : -150, !_body.FlipX);
                        _stage.RequestHitstop(BattleConfig.HitstopSeconds * 1.45);
                        _titan.TakeNapeHit(forceFatal: true);
                    }

                    if (u >= 1)
                    {
                        BeginDisengage();
                    }
                    break;
                }

                case ScoutState.Disengaging:
                {
                    _vy += Gravity * dt;
                    _body.X = Math.Clamp(_body.X + _vx * dt, 36, _stage.Width - 36);
                    _body.Y += _vy * dt;
                    _body.FlipX = _vx < 0;
                    _body.Rotation = Math.Clamp(_vx * 0.05, -18, 18);

                    if (_vy < 120) EmitGasTrail(dt, before, new Point(_body.X, _body.Y), 0.06);

                    if (_vy > 0 && _body.Y >= _stage.GroundY)
                    {
                        _body.Y = _stage.GroundY;
                        _body.Rotation = 0;
                        _body.SetPivot(0.5, 114.0 / 128.0);
                        State = ScoutState.Landed;
                        _stage.SteamPuff(new Point(_body.X, _body.Y - 8), 0.38, -_vx * 0.12, -16);
                        _body.Play(_saluteOnLand ? "salute" : "idle");
                    }
                    break;
                }

                case ScoutState.Landed:
                    _body.FlipX = _titan.State != TitanState.Gone && _titan.X < _body.X;
                    break;
            }

            _prevPos = new Point(_body.X, _body.Y);
            Sync(dt);
        }

        private void BeginDisengage()
        {
            HideWires();
            State = ScoutState.Disengaging;
            _timer = 0;
            _body.Rotation = 0;
            _body.Play("fall");

            // 거인 반대편 착지 지점으로 우아하게 포물선 이탈
            double dir = _body.X < _titan.X ? -1 : 1;
            _vx = dir * (165 + 32 * _index);
            _vy = -270;
        }

        private Point WaistPoint()
        {
            double s = BattleConfig.ScoutScale;
            return new Point(_body.X + (_body.FlipX ? 6 : -6) * s, _body.Y - 46 * s);
        }

        private void EmitGasTrail(double dt, Point from, Point to, double interval)
        {
            _gasTimer += dt;
            if (_gasTimer < interval) return;
            _gasTimer = 0;

            if ((to - from).LengthSquared > 16)
            {
                Point wFrom = new(from.X, from.Y - 42 * BattleConfig.ScoutScale);
                Point wTo = new(to.X, to.Y - 42 * BattleConfig.ScoutScale);
                _stage.SpawnGasStreak(wFrom, wTo, _isCaptain ? 5.0 : 3.8, 0.24);
            }
            if (_stage.Rng.NextDouble() < 0.35)
            {
                _stage.SteamPuff(WaistPoint(), 0.28 + _stage.Rng.NextDouble() * 0.14, (from.X - to.X) * 2.5, (from.Y - to.Y) * 2.5);
            }
        }

        private void EmitAfterimage(double dt, double interval)
        {
            _afterimageTimer += dt;
            if (_afterimageTimer < interval) return;
            _afterimageTimer = 0;
            _stage.SpawnAfterimage(_body, _isCaptain ? 0.24 : 0.18, _isCaptain ? 0.46 : 0.34);
        }

        private void ShowWires(Point waist, Point targetA, Point targetB)
        {
            SetWire(_wireA, _hookA, waist, targetA);
            SetWire(_wireB, _hookB, new Point(waist.X + 4, waist.Y + 3), targetB);
        }

        private static void SetWire(Line line, Polygon hook, Point from, Point to)
        {
            line.X1 = from.X; line.Y1 = from.Y;
            line.X2 = to.X; line.Y2 = to.Y;
            line.Visibility = Visibility.Visible;

            double angle = Math.Atan2(to.Y - from.Y, to.X - from.X) * 180 / Math.PI;
            var m = new Matrix();
            m.Rotate(angle);
            m.Translate(to.X, to.Y);
            ((MatrixTransform)hook.RenderTransform).Matrix = m;
            hook.Visibility = Visibility.Visible;
        }

        private void HideWires()
        {
            _wireA.Visibility = Visibility.Collapsed;
            _wireB.Visibility = Visibility.Collapsed;
            _hookA.Visibility = Visibility.Collapsed;
            _hookB.Visibility = Visibility.Collapsed;
        }

        private void Sync(double dt)
        {
            _body.Update(dt);
            _body.Sync();
        }

        private static Line MakeWire(Brush brush, double thickness) => new()
        {
            Stroke = brush,
            StrokeThickness = thickness,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };

        private static Polygon MakeHook() => new()
        {
            Fill = HookBrush,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Points = new PointCollection { new(0, 0), new(-8, -3.5), new(-6, 0), new(-8, 3.5) },
            RenderTransform = new MatrixTransform(),
        };

        private static Point Lerp(Point a, Point b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

        private static Point Bezier(Point a, Point c, Point b, double t)
        {
            double u = 1 - t;
            return new Point(u * u * a.X + 2 * u * t * c.X + t * t * b.X, u * u * a.Y + 2 * u * t * c.Y + t * t * b.Y);
        }

        private static Brush Frozen(Brush b) { b.Freeze(); return b; }
    }
}
