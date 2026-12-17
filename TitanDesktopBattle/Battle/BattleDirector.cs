using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using TitanDesktopBattle.Engine;

namespace TitanDesktopBattle.Battle
{
    internal interface ITitanScene
    {
        bool Finished { get; }
        void Update(double dt);
    }

    /// <summary>
    /// 진격의 거인 3대 명장면 전투 감독:
    /// 1) 트로스트구 탈환 — 조사병단 3인 합동 목덜미 토벌
    /// 2) 시간시나구 결전 — 황금 번개 강하 초대형 거인 & 뇌창(Thunder Spear) 일제 폭파
    /// 3) 아커만 각성 — 신호탄(녹·흑연) + 기행종 2마리 리바이 병장 6연참 무쌍
    /// </summary>
    public sealed class BattleDirector
    {
        private readonly Stage _stage;
        private TitanBattleMode _mode;
        private int _cycleIndex;
        private int _round;
        private ITitanScene? _scene;
        private double _restartTimer;

        public TitanBattleMode Mode => _mode;

        public BattleDirector(
            Canvas canvas,
            SpriteLibrary sprites,
            double width,
            double height,
            Func<IReadOnlyList<Point>>? windowAnchorProvider = null,
            AudioEngine? audio = null,
            TitanBattleMode initialMode = TitanBattleMode.AutoCycle)
        {
            _stage = new Stage(canvas, sprites, width, height, windowAnchorProvider, audio);
            _mode = initialMode;
            StartCurrentScene();
        }

        public void SetMode(TitanBattleMode mode)
        {
            _mode = mode;
            if (mode == TitanBattleMode.AutoCycle) _cycleIndex = 0;
            StartCurrentScene();
        }

        public void Reset() => StartCurrentScene();

        private void StartCurrentScene()
        {
            _stage.Clear();
            _restartTimer = 0;

            TitanBattleMode active = _mode == TitanBattleMode.AutoCycle
                ? (TitanBattleMode)(1 + (_cycleIndex % 3))
                : _mode;

            _scene = active switch
            {
                TitanBattleMode.SquadAssault => new SquadAssaultScene(_stage, _round++),
                TitanBattleMode.ColossalThunderSpears => new ColossalThunderSpearsScene(_stage),
                _ => new LeviRampageScene(_stage),
            };
        }

        public void Update(double dt)
        {
            if (_stage.ConsumeHitstop(dt))
            {
                _stage.UpdateEffects(dt * 0.30);
                return;
            }

            _scene?.Update(dt);
            _stage.UpdateEffects(dt);

            if (_scene != null && _scene.Finished && BattleConfig.RestartDelay > 0)
            {
                _restartTimer += dt;
                if (_restartTimer >= BattleConfig.RestartDelay)
                {
                    if (_mode == TitanBattleMode.AutoCycle) _cycleIndex++;
                    StartCurrentScene();
                }
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // SCENE 1: 트로스트구 탈환 — 조사병단 3인(에렌·미카사·리바이 병장) 합동 목덜미 토벌
    // ═══════════════════════════════════════════════════════════════════════════
    internal sealed class SquadAssaultScene : ITitanScene
    {
        private readonly Stage _stage;
        private readonly Titan _titan;
        private readonly List<Scout> _scouts = new();
        private double _battleTime;
        private bool _saluteTriggered;

        public bool Finished => _titan.State == TitanState.Gone;

        public SquadAssaultScene(Stage stage, int round)
        {
            _stage = stage;
            bool enterFromLeft = (round % 2) == 1;
            _titan = new Titan(stage, enterFromLeft);

            double frontSign = enterFromLeft ? 1 : -1;
            double[] offsets = { frontSign * 260, -frontSign * 220, frontSign * 360 };
            for (int i = 0; i < 3; i++)
            {
                double x = Math.Clamp(_titan.BattleX + offsets[i], 55, stage.Width - 55);
                _scouts.Add(new Scout(stage, _titan, i, x));
            }

            stage.ShowSceneBanner("TROST — 조사병단 3인 합동 목덜미 토벌", Color.FromRgb(86, 198, 122));
        }

        public void Update(double dt)
        {
            _titan.Update(dt);

            if (_titan.State == TitanState.Battling)
            {
                _battleTime += dt;
                for (int i = 0; i < _scouts.Count; i++)
                {
                    if (_battleTime >= 0.35 + i * BattleConfig.ScoutStagger)
                        _scouts[i].Launch();
                }
            }

            foreach (var scout in _scouts)
                scout.Update(dt);

            if (!_saluteTriggered && _titan.State is TitanState.Collapsing or TitanState.Evaporating or TitanState.Gone)
            {
                _saluteTriggered = true;
                foreach (var scout in _scouts)
                    scout.Salute();
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // SCENE 2: 시간시나구 결전 — 황금 번개 강하 초대형 거인 & 뇌창(Thunder Spear) 일제 폭파
    // ═══════════════════════════════════════════════════════════════════════════
    internal sealed class ColossalThunderSpearsScene : ITitanScene
    {
        private sealed class SpearScout
        {
            public Actor Body { get; }
            public Line WireA { get; }
            public Line WireB { get; }
            public double StartX { get; }
            public Point Anchor { get; set; }
            public Point FirePos { get; set; }
            public double LaunchTime { get; }
            public int Stage { get; set; } // 0=wait, 1=swinging, 2=falling, 3=landed
            public double Timer { get; set; }
            public double Vx { get; set; }
            public double Vy { get; set; }
            public double GasTimer { get; set; }
            public bool SpearFired { get; set; }
            public SpearScout(Actor body, Line wireA, Line wireB, double startX, double launchTime)
            {
                Body = body; WireA = wireA; WireB = wireB; StartX = startX; LaunchTime = launchTime;
            }
        }

        private sealed class ThunderSpear
        {
            public Actor Body { get; }
            public Line TriggerWire { get; }
            public SpearScout Owner { get; }
            public Point Pos { get; set; }
            public Point TargetLocal { get; }
            public double AngleDeg { get; set; }
            public bool Embedded { get; set; }
            public bool Detonated { get; set; }
            public double SmokeTimer { get; set; }
            public ThunderSpear(Actor body, Line triggerWire, SpearScout owner, Point start, Point targetLocal, double angleDeg)
            {
                Body = body; TriggerWire = triggerWire; Owner = owner; Pos = start; TargetLocal = targetLocal; AngleDeg = angleDeg;
            }
        }

        private static readonly Brush WireBrush = Frozen(new SolidColorBrush(Color.FromArgb(215, 214, 224, 236)));
        private static readonly Brush TriggerWireBrush = Frozen(new SolidColorBrush(Color.FromArgb(175, 240, 216, 168)));

        private readonly Stage _s;
        private readonly List<SpearScout> _scouts = new();
        private readonly List<ThunderSpear> _spears = new();
        private readonly double _colossalX;
        private Titan? _colossal;
        private double _t, _warnTimer;
        private bool _transformed, _saluted;
        private int _detonatedCount;

        public bool Finished => _colossal != null && _colossal.State == TitanState.Gone && _t >= 13.5;

        public ColossalThunderSpearsScene(Stage stage)
        {
            _s = stage;
            _colossalX = stage.Width * 0.62;

            double[] startXs = { stage.Width * 0.14, stage.Width * 0.26, stage.Width * 0.88 };
            double[] launchTimes = { 2.5, 3.0, 3.5 };

            for (int i = 0; i < 3; i++)
            {
                var actor = stage.AddActor(stage.Sprites.GetScout(i), BattleConfig.ScoutScale, 0.5, 114.0 / 128.0, Stage.ZScout + i);
                actor.X = startXs[i];
                actor.Y = stage.GroundY;
                actor.FlipX = _colossalX < actor.X;
                actor.Play("idle");
                actor.Update(0); actor.Sync();

                var wA = MakeWire(1.6);
                var wB = MakeWire(1.2);
                stage.Add(wA, Stage.ZWire);
                stage.Add(wB, Stage.ZWire);
                _scouts.Add(new SpearScout(actor, wA, wB, startXs[i], launchTimes[i]));
            }

            stage.ShowSceneBanner("SHIGANSHINA — 번개 강하 초대형 거인 & 뇌창 일제 폭파", Color.FromRgb(255, 184, 48));
        }

        public void Update(double dt)
        {
            _t += dt;
            double gy = _s.GroundY;

            // Phase 0 (0.0~1.45s): 번개 전조 스파크
            if (!_transformed)
            {
                _warnTimer += dt;
                if (_warnTimer >= 0.24)
                {
                    _warnTimer = 0;
                    _s.SpawnLightning(
                        new Point(_colossalX + _s.Rng.Next(-70, 71), Math.Max(40, gy - 260)),
                        new Point(_colossalX + _s.Rng.Next(-35, 36), gy - 10),
                        Color.FromRgb(255, 224, 92), 2.5, 0.14);
                }

                if (_t >= 1.45)
                {
                    _transformed = true;
                    _s.PlaySfx(SfxKind.Transform, 1.0);
                    _s.SpawnTransformLightning(new Point(_colossalX, gy));
                    _s.RequestHitstop(BattleConfig.HitstopSeconds * 1.8);

                    _colossal = new Titan(
                        _s,
                        enterFromLeft: false,
                        scale: BattleConfig.ColossalTitanScale,
                        maxHp: 3,
                        stopX: _colossalX,
                        battleWalkSpeed: 6,
                        spawnImmediatelyAtStop: true,
                        heavySteam: true);
                }
            }

            _colossal?.Update(dt);

            // 조사병단 3인 입체기동 + 뇌창 발사
            if (_colossal != null)
            {
                Point[] targetLocals = { new(0.49, 0.21), new(0.42, 0.28), new(0.56, 0.25) };

                for (int i = 0; i < _scouts.Count; i++)
                {
                    var sc = _scouts[i];
                    Point before = new(sc.Body.X, sc.Body.Y);

                    if (sc.Stage == 0 && _t >= sc.LaunchTime)
                    {
                        sc.Stage = 1;
                        sc.Timer = 0;
                        int side = i == 2 ? 1 : -1;
                        sc.Anchor = _s.PickWireAnchor(before, _colossal.NapePoint, side);
                        sc.FirePos = new Point(
                            Math.Clamp(_colossal.X + side * (205 + i * 24), 75, _s.Width - 75),
                            Math.Clamp(_colossal.NapePoint.Y - 45 - i * 24, 65, _s.Height * 0.56));
                        sc.Body.SetPivot(0.5, 0.5);
                        sc.Body.Play("zip");
                        _s.PlaySfx(SfxKind.Wire, 0.72);
                        _s.PlaySfx(SfxKind.Gas, 0.65);
                        _s.Sparks(sc.Anchor, 3, 0.75);
                        _s.SteamPuff(new Point(sc.Body.X, sc.Body.Y - 12), 0.55, 0, -25);
                    }
                    else if (sc.Stage == 1)
                    {
                        sc.Timer += dt;
                        double u = Math.Clamp(sc.Timer / 1.15, 0, 1);
                        double ease = u < 0.5 ? 2 * u * u : 1 - Math.Pow(-2 * u + 2, 2) / 2;
                        Point start = new(sc.StartX, gy);
                        Point mid = new((start.X + sc.FirePos.X) * 0.5, Math.Min(sc.FirePos.Y - 85, gy - 260));
                        Point pos = Bezier(start, mid, sc.FirePos, ease);
                        sc.Body.X = pos.X; sc.Body.Y = pos.Y;

                        Vector vel = pos - before;
                        if (vel.LengthSquared > 0.2)
                        {
                            sc.Body.FlipX = vel.X < 0;
                            double ang = Math.Atan2(vel.Y, Math.Abs(vel.X)) * 180 / Math.PI;
                            sc.Body.Rotation = Math.Clamp(sc.Body.FlipX ? -ang : ang, -40, 40);
                        }

                        ShowWires(sc, sc.Anchor);
                        sc.GasTimer += dt;
                        if (sc.GasTimer >= 0.045)
                        {
                            sc.GasTimer = 0;
                            _s.SpawnGasStreak(new Point(before.X, before.Y - 36), new Point(pos.X, pos.Y - 36), 4.0, 0.24);
                        }

                        if (u >= 0.85 && !sc.SpearFired)
                        {
                            sc.SpearFired = true;
                            sc.Body.FlipX = _colossal.X < sc.Body.X;
                            sc.Body.Play("slash", restart: true);
                            LaunchThunderSpear(sc, new Point(sc.Body.X, sc.Body.Y - 36), targetLocals[i]);
                        }
                        if (u >= 1)
                        {
                            HideWires(sc);
                            sc.Stage = 2;
                            sc.Body.Rotation = 0;
                            sc.Body.Play("fall");
                            sc.Vx = (sc.Body.X < _colossal.X ? -1 : 1) * (185 + i * 24);
                            sc.Vy = -210;
                        }
                    }
                    else if (sc.Stage == 2)
                    {
                        sc.Vy += 920 * dt;
                        sc.Body.X = Math.Clamp(sc.Body.X + sc.Vx * dt, 42, _s.Width - 42);
                        sc.Body.Y += sc.Vy * dt;
                        sc.Body.FlipX = sc.Vx < 0;
                        if (sc.Vy > 0 && sc.Body.Y >= gy)
                        {
                            sc.Body.Y = gy;
                            sc.Body.Rotation = 0;
                            sc.Body.SetPivot(0.5, 114.0 / 128.0);
                            sc.Stage = 3;
                            _s.SteamPuff(new Point(sc.Body.X, gy - 8), 0.42, 0, -16);
                            sc.Body.Play(_saluted ? "salute" : "idle");
                        }
                    }
                    else if (sc.Stage == 3)
                    {
                        sc.Body.FlipX = _colossal.X < sc.Body.X;
                    }

                    sc.Body.Update(dt);
                    sc.Body.Sync();
                }

                // 뇌창 비행(로켓 화염 + 연기 궤적 + 기폭 와이어), 꽂힘 점멸, 일제 폭파!
                for (int i = 0; i < _spears.Count; i++)
                {
                    var sp = _spears[i];
                    if (sp.Detonated) continue;

                    Point target = _colossal.ToScreen(sp.TargetLocal);
                    if (!sp.Embedded)
                    {
                        Vector dir = target - sp.Pos;
                        double dist = dir.Length;
                        double speed = 820;
                        if (dist <= speed * dt + 14)
                        {
                            sp.Pos = target;
                            sp.Embedded = true;
                            sp.Body.Play("embedded", restart: true);
                            _s.PlaySfx(SfxKind.Impact, 0.78);
                            _s.Sparks(target, 5, 0.90);
                        }
                        else
                        {
                            dir.Normalize();
                            sp.AngleDeg = Math.Atan2(dir.Y, dir.X) * 180.0 / Math.PI;
                            Point next = new(sp.Pos.X + dir.X * speed * dt, sp.Pos.Y + dir.Y * speed * dt);
                            sp.Pos = next;

                            sp.SmokeTimer += dt;
                            if (sp.SmokeTimer >= 0.022)
                            {
                                sp.SmokeTimer = 0;
                                Point nozzle = new(next.X - dir.X * 48, next.Y - dir.Y * 48);
                                _s.SpawnSmokeDot(nozzle, Color.FromArgb(225, 255, 212, 128), -dir.X * 55, -dir.Y * 55 - 12, 7.5, 0.36);
                                _s.SpawnSmokeDot(nozzle, Color.FromArgb(170, 226, 232, 238), -dir.X * 32, -dir.Y * 32 - 20, 10.5, 0.62);
                            }
                        }
                    }
                    else
                    {
                        sp.Pos = target;
                    }

                    // 뇌창 스프라이트 기준점 = 탄두 끝(0.95, 0.5) → 꽂힌 지점에 정확히 박힘
                    sp.Body.X = sp.Pos.X;
                    sp.Body.Y = sp.Pos.Y;
                    sp.Body.Rotation = sp.AngleDeg;
                    sp.Body.Update(dt);
                    sp.Body.Sync();

                    // 뇌창 후미에서 발사한 병사 쪽으로 연결된 기폭 와이어 (진격의 거인 원작 고증!)
                    double rad = sp.AngleDeg * Math.PI / 180.0;
                    Point tail = new(sp.Pos.X - Math.Cos(rad) * 52, sp.Pos.Y - Math.Sin(rad) * 52);
                    sp.TriggerWire.X1 = tail.X;
                    sp.TriggerWire.Y1 = tail.Y;
                    sp.TriggerWire.X2 = sp.Owner.Body.X;
                    sp.TriggerWire.Y2 = sp.Owner.Body.Y - 38;
                }

                // 3발 모두 꽂힌 뒤 0.24초 간격 일제 대폭발!
                if (_spears.Count == 3 && _spears.TrueForAll(s => s.Embedded || s.Detonated))
                {
                    if (_t >= 6.8 + _detonatedCount * 0.24 && _detonatedCount < 3)
                    {
                        var sp = _spears[_detonatedCount++];
                        sp.Detonated = true;
                        _s.Remove(sp.Body.View);
                        _s.Remove(sp.TriggerWire);

                        bool isFinal = _detonatedCount == 3;
                        _s.PlaySfx(SfxKind.Explosion, isFinal ? 1.0 : 0.88);
                        _s.SpawnFieryExplosion(sp.Pos, isFinal ? 1.55 : 1.15);
                        _s.RequestHitstop(BattleConfig.HitstopSeconds * (isFinal ? 1.8 : 1.1));
                        _colossal.TakeNapeHit(forceFatal: isFinal);

                        if (isFinal && !_saluted)
                        {
                            _saluted = true;
                            foreach (var sc in _scouts)
                                if (sc.Stage == 3) sc.Body.Play("salute");
                        }
                    }
                }
            }
            else
            {
                foreach (var sc in _scouts) { sc.Body.Update(dt); sc.Body.Sync(); }
            }
        }

        private void LaunchThunderSpear(SpearScout owner, Point from, Point targetLocal)
        {
            Point target = _colossal!.ToScreen(targetLocal);
            double angleDeg = Math.Atan2(target.Y - from.Y, target.X - from.X) * 180.0 / Math.PI;

            // 128x48 뇌창 스프라이트, 기준점 = 탄두 끝(0.95, 0.50)
            var body = _s.AddActor(_s.Sprites.ThunderSpear, 0.82, 0.95, 0.5, Stage.ZSlash);
            body.X = from.X;
            body.Y = from.Y;
            body.Rotation = angleDeg;
            body.Play("fly", restart: true);
            body.Update(0);
            body.Sync();

            var wire = new Line
            {
                Stroke = TriggerWireBrush,
                StrokeThickness = 1.1,
                StrokeDashArray = new DoubleCollection { 4, 2 },
                IsHitTestVisible = false,
            };
            _s.Add(wire, Stage.ZWire);

            _spears.Add(new ThunderSpear(body, wire, owner, from, targetLocal, angleDeg));
            _s.PlaySfx(SfxKind.Spear, 0.90);
            _s.SteamPuff(from, 0.45, 0, -15);
        }

        private static void ShowWires(SpearScout sc, Point anchor)
        {
            double wx = sc.Body.X; double wy = sc.Body.Y - 36;
            sc.WireA.X1 = wx; sc.WireA.Y1 = wy; sc.WireA.X2 = anchor.X; sc.WireA.Y2 = anchor.Y;
            sc.WireB.X1 = wx + 4; sc.WireB.Y1 = wy + 3; sc.WireB.X2 = anchor.X + 8; sc.WireB.Y2 = anchor.Y + 4;
            sc.WireA.Visibility = Visibility.Visible;
            sc.WireB.Visibility = Visibility.Visible;
        }

        private static void HideWires(SpearScout sc)
        {
            sc.WireA.Visibility = Visibility.Collapsed;
            sc.WireB.Visibility = Visibility.Collapsed;
        }

        private static Line MakeWire(double thick) => new()
        {
            Stroke = WireBrush, StrokeThickness = thick,
            Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };

        private static Point Bezier(Point a, Point c, Point b, double t)
        {
            double u = 1 - t;
            return new Point(u * u * a.X + 2 * u * t * c.X + t * t * b.X, u * u * a.Y + 2 * u * t * c.Y + t * t * b.Y);
        }

        private static Brush Frozen(Brush b) { b.Freeze(); return b; }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // SCENE 3: 아커만 각성 — 신호탄(녹·흑연) + 기행종 2마리 대상 리바이 병장 6연참 무쌍!
    // ═══════════════════════════════════════════════════════════════════════════
    internal sealed class LeviRampageScene : ITitanScene
    {
        private sealed class SignalFlare
        {
            public Point Pos { get; set; }
            public double Vx { get; set; }
            public double Vy { get; set; }
            public Color SmokeColor { get; }
            public double Age { get; set; }
            public double SmokeTimer { get; set; }
            public SignalFlare(Point pos, double vx, double vy, Color color)
            {
                Pos = pos; Vx = vx; Vy = vy; SmokeColor = color;
            }
        }

        private static readonly Brush WireBrush = Frozen(new SolidColorBrush(Color.FromArgb(225, 224, 234, 245)));

        private readonly Stage _s;
        private readonly Titan _titanA, _titanB;
        private readonly Actor _eren, _mikasa, _levi;
        private readonly Line _wireA, _wireB;
        private readonly List<SignalFlare> _flares = new();

        private double _t, _stepTimer, _afterimageTimer, _gasTimer, _leviVx, _leviVy;
        private int _strikeIndex = -1; // 0..5 (6연속 참격), 6=낙하, 7=착지 경례
        private Point _strikeStart, _strikeAnchor, _strikeTarget;
        private bool _flaresFired, _strikeHitDone, _leviEntered;

        public bool Finished => _titanA.State == TitanState.Gone && _titanB.State == TitanState.Gone && _strikeIndex >= 7;

        public LeviRampageScene(Stage stage)
        {
            _s = stage;
            double gy = stage.GroundY;

            // 좌·우에서 빠르게 돌진해 오는 기행종 거인 2마리!
            _titanA = new Titan(stage, enterFromLeft: true, scale: 1.06, maxHp: 3, stopX: stage.Width * 0.34, enterSpeed: 165, battleWalkSpeed: 32);
            _titanB = new Titan(stage, enterFromLeft: false, scale: 1.06, maxHp: 3, stopX: stage.Width * 0.66, enterSpeed: 165, battleWalkSpeed: 32);

            _eren = stage.AddActor(stage.Sprites.ScoutEren, BattleConfig.ScoutScale, 0.5, 114.0 / 128.0, Stage.ZScout);
            _mikasa = stage.AddActor(stage.Sprites.ScoutMikasa, BattleConfig.ScoutScale, 0.5, 114.0 / 128.0, Stage.ZScout);
            _levi = stage.AddActor(stage.Sprites.ScoutLevi, BattleConfig.ScoutScale * 1.05, 0.5, 114.0 / 128.0, Stage.ZScout + 3);

            _eren.X = stage.Width * 0.10; _eren.Y = gy; _eren.Play("idle");
            _mikasa.X = stage.Width * 0.90; _mikasa.Y = gy; _mikasa.FlipX = true; _mikasa.Play("idle");
            _levi.X = stage.Width * 0.50; _levi.Y = -90; _levi.Play("zip");

            _wireA = new Line { Stroke = WireBrush, StrokeThickness = 1.8, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            _wireB = new Line { Stroke = WireBrush, StrokeThickness = 1.3, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            stage.Add(_wireA, Stage.ZWire);
            stage.Add(_wireB, Stage.ZWire);

            stage.ShowSceneBanner("ACKERMAN — 신호탄 & 리바이 병장 6연참 무쌍", Color.FromRgb(118, 224, 152));
            SyncActors(0);
        }

        public void Update(double dt)
        {
            _t += dt;
            double gy = _s.GroundY;

            _titanA.Update(dt);
            _titanB.Update(dt);

            // 0.9초: 에렌(녹연) & 미카사(흑연) 신호탄 발사!
            if (!_flaresFired && _t >= 0.9)
            {
                _flaresFired = true;
                _eren.Play("launch", restart: true);
                _mikasa.Play("launch", restart: true);
                _s.PlaySfx(SfxKind.Flare, 0.90);
                _flares.Add(new SignalFlare(new Point(_eren.X + 12, gy - 54), 115, -520, Color.FromArgb(205, 62, 214, 112)));
                _flares.Add(new SignalFlare(new Point(_mikasa.X - 12, gy - 54), -115, -520, Color.FromArgb(205, 58, 62, 72)));
            }
            if (_eren.Playing == "launch" && _eren.Finished) _eren.Play("idle");
            if (_mikasa.Playing == "launch" && _mikasa.Finished) _mikasa.Play("idle");

            // 신호탄 상승 연기 궤적
            for (int i = _flares.Count - 1; i >= 0; i--)
            {
                var fl = _flares[i];
                fl.Age += dt;
                fl.Vy += 260 * dt;
                fl.Pos = new Point(fl.Pos.X + fl.Vx * dt, fl.Pos.Y + fl.Vy * dt);
                fl.SmokeTimer += dt;
                if (fl.SmokeTimer >= 0.032)
                {
                    fl.SmokeTimer = 0;
                    _s.SpawnSmokeDot(fl.Pos, fl.SmokeColor, _s.Rng.Next(-14, 15), -22, 11, 1.35);
                }
                if (fl.Age >= 1.55 || fl.Pos.Y < 10) _flares.RemoveAt(i);
            }

            // 2.4초: 하늘에서 리바이 병장 강림 → 6연속 초고속 회전참 무쌍!
            if (!_leviEntered && _t >= 2.4)
            {
                _leviEntered = true;
                _levi.X = _s.Width * 0.50;
                _levi.Y = 30;
                _levi.SetPivot(0.5, 0.5);
                StartNextStrike(0);
            }

            if (_leviEntered && _strikeIndex >= 0 && _strikeIndex < 6)
            {
                double strikeDur = 0.78;
                _stepTimer += dt;
                double u = Math.Clamp(_stepTimer / strikeDur, 0, 1);

                Point before = new(_levi.X, _levi.Y);
                Titan targetTitan = _strikeIndex < 3 ? _titanA : _titanB;
                Point liveNape = targetTitan.NapePoint;

                if (u < 0.62)
                {
                    // 초고속 입체기동 와이어 돌진 (0 → 0.62)
                    double p = u / 0.62;
                    double ease = p * p;
                    Point ctrl = new((_strikeStart.X + liveNape.X) * 0.5, Math.Min(_strikeStart.Y, liveNape.Y) - 70);
                    Point pos = Bezier(_strikeStart, ctrl, liveNape, ease);
                    _levi.X = pos.X; _levi.Y = pos.Y;

                    Vector vel = pos - before;
                    if (vel.LengthSquared > 0.2)
                    {
                        _levi.FlipX = vel.X < 0;
                        double ang = Math.Atan2(vel.Y, Math.Abs(vel.X)) * 180 / Math.PI;
                        _levi.Rotation = Math.Clamp(_levi.FlipX ? -ang : ang, -48, 48);
                    }
                    ShowLeviWires(_strikeAnchor);
                }
                else
                {
                    // 목덜미 돌파 720도 고속 회전참! (0.62 → 1.0)
                    HideLeviWires();
                    double p = (u - 0.62) / 0.38;
                    if (!_strikeHitDone)
                    {
                        _strikeHitDone = true;
                        _levi.Play("slash", restart: true);
                        bool fatal = (_strikeIndex == 2 || _strikeIndex == 5);
                        _s.PlaySfx(SfxKind.Slash, fatal ? 1.0 : 0.88);
                        _s.SlashArc(liveNape, fatal ? 1.55 : 1.25, _levi.FlipX ? 160 : -20, _levi.FlipX);
                        if (fatal)
                            _s.SlashArc(new Point(liveNape.X + 8, liveNape.Y - 8), 1.48, _levi.FlipX ? 30 : -145, !_levi.FlipX);
                        _s.RequestHitstop(BattleConfig.HitstopSeconds * (fatal ? 1.65 : 0.95));
                        targetTitan.TakeNapeHit(forceFatal: fatal);
                    }

                    // 돌파 선회 이동
                    double exitDir = (_strikeIndex % 2 == 0) ? -1 : 1;
                    _levi.X = liveNape.X + exitDir * (40 + p * 185);
                    _levi.Y = liveNape.Y - 25 - Math.Sin(p * Math.PI) * 90;
                    _levi.Rotation = (_levi.FlipX ? -1 : 1) * 720.0 * p;
                }

                // 빽빽한 아커만 잔상 + 가스 궤적!
                _afterimageTimer += dt;
                if (_afterimageTimer >= 0.032)
                {
                    _afterimageTimer = 0;
                    _s.SpawnAfterimage(_levi, 0.22, 0.48);
                }
                _gasTimer += dt;
                if (_gasTimer >= 0.028 && (new Point(_levi.X, _levi.Y) - before).LengthSquared > 12)
                {
                    _gasTimer = 0;
                    _s.SpawnGasStreak(new Point(before.X, before.Y - 34), new Point(_levi.X, _levi.Y - 34), 4.8, 0.24);
                }

                if (u >= 1.0)
                {
                    if (_strikeIndex < 5)
                    {
                        StartNextStrike(_strikeIndex + 1);
                    }
                    else
                    {
                        // 6연참 완료! 중앙 작업표시줄로 우아하게 착지
                        HideLeviWires();
                        _strikeIndex = 6;
                        _levi.Rotation = 0;
                        _levi.Play("fall");
                        _leviVx = (_s.Width * 0.50 - _levi.X) * 1.1;
                        _leviVy = -260;
                    }
                }
            }
            else if (_strikeIndex == 6)
            {
                _leviVy += 960 * dt;
                _levi.X = Math.Clamp(_levi.X + _leviVx * dt, 60, _s.Width - 60);
                _levi.Y += _leviVy * dt;
                _levi.FlipX = _leviVx < 0;
                if (_leviVy > 0 && _levi.Y >= gy)
                {
                    _levi.Y = gy;
                    _levi.Rotation = 0;
                    _levi.FlipX = false;
                    _levi.SetPivot(0.5, 114.0 / 128.0);
                    _strikeIndex = 7;
                    _s.SteamPuff(new Point(_levi.X, gy - 8), 0.45, 0, -16);
                    _levi.Play("salute");
                    _eren.Play("salute");
                    _mikasa.Play("salute");
                }
            }

            SyncActors(dt);
        }

        private void StartNextStrike(int idx)
        {
            _strikeIndex = idx;
            _stepTimer = 0;
            _strikeHitDone = false;
            _strikeStart = new Point(_levi.X, _levi.Y);

            Titan target = idx < 3 ? _titanA : _titanB;
            _strikeTarget = target.NapePoint;
            int side = (idx % 2 == 0) ? -1 : 1;
            _strikeAnchor = _s.PickWireAnchor(_strikeStart, _strikeTarget, side);

            _levi.Play("zip");
            _s.PlaySfx(SfxKind.Wire, 0.80);
            _s.PlaySfx(SfxKind.Gas, 0.72);
            _s.Sparks(_strikeAnchor, 3, 0.75);
        }

        private void ShowLeviWires(Point anchor)
        {
            double wx = _levi.X; double wy = _levi.Y - 38;
            _wireA.X1 = wx; _wireA.Y1 = wy; _wireA.X2 = anchor.X; _wireA.Y2 = anchor.Y;
            _wireB.X1 = wx + 5; _wireB.Y1 = wy + 3; _wireB.X2 = anchor.X + 9; _wireB.Y2 = anchor.Y + 4;
            _wireA.Visibility = Visibility.Visible;
            _wireB.Visibility = Visibility.Visible;
        }

        private void HideLeviWires()
        {
            _wireA.Visibility = Visibility.Collapsed;
            _wireB.Visibility = Visibility.Collapsed;
        }

        private void SyncActors(double dt)
        {
            _eren.Update(dt); _eren.Sync();
            _mikasa.Update(dt); _mikasa.Sync();
            _levi.Update(dt); _levi.Sync();
        }

        private static Point Bezier(Point a, Point c, Point b, double t)
        {
            double u = 1 - t;
            return new Point(u * u * a.X + 2 * u * t * c.X + t * t * b.X, u * u * a.Y + 2 * u * t * c.Y + t * t * b.Y);
        }

        private static Brush Frozen(Brush b) { b.Freeze(); return b; }
    }
}
