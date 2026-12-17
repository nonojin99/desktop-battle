using System;
using System.Windows;
using TitanDesktopBattle.Engine;

namespace TitanDesktopBattle.Battle
{
    public enum TitanState { Entering, Roaring, Battling, Collapsing, Evaporating, Gone }

    /// <summary>
    /// 작업 표시줄 위를 묵직하게 걸어오는 거인 (일반 / 초대형 / 고속 기행종 모두 지원).
    /// 조사병단의 목덜미 집중 타격이나 뇌창 폭발을 맞으면 무릎을 꿇고 쓰러진 뒤, 하얀 증기를 뿜으며 증발합니다.
    /// </summary>
    public sealed class Titan
    {
        private static readonly Point NapeLocal = new(0.51, 0.21);
        private static readonly Point ShoulderFrontLocal = new(0.42, 0.29);
        private static readonly Point ShoulderBackLocal = new(0.60, 0.28);

        private readonly Stage _stage;
        private readonly Actor _body;
        private readonly bool _facingRight;
        private readonly double _battleStopX;
        private readonly double _enterSpeed;
        private readonly double _battleWalkSpeed;
        private readonly bool _heavySteam;
        private readonly int _maxHp;
        private double _stepTimer, _steamTimer, _evapTime, _roarCooldown;

        public TitanState State { get; private set; } = TitanState.Entering;
        public double X => _body.X;
        public double Y => _body.Y;
        public double Width => _body.Width;
        public double Height => _body.Height;
        public bool FacingRight => _facingRight;
        public int Hp { get; private set; }
        public double BattleX => _battleStopX;

        public Titan(
            Stage stage,
            bool enterFromLeft = false,
            double? scale = null,
            int maxHp = BattleConfig.TitanMaxHits,
            double? stopX = null,
            double? enterSpeed = null,
            double? battleWalkSpeed = null,
            bool spawnImmediatelyAtStop = false,
            bool heavySteam = false)
        {
            _stage = stage;
            _facingRight = enterFromLeft;
            _maxHp = maxHp;
            Hp = maxHp;
            _enterSpeed = enterSpeed ?? BattleConfig.TitanEnterSpeed;
            _battleWalkSpeed = battleWalkSpeed ?? BattleConfig.TitanBattleWalkSpeed;
            _heavySteam = heavySteam;

            double sc = scale ?? BattleConfig.TitanScale;
            _body = stage.AddActor(stage.Sprites.Titan, sc, 0.5, 242.0 / 256.0, Stage.ZTitan);
            _body.FlipX = _facingRight;
            _body.Y = stage.GroundY;

            _battleStopX = stopX ?? (_facingRight ? stage.Width * 0.36 : stage.Width * 0.64);

            if (spawnImmediatelyAtStop)
            {
                // 초대형 거인처럼 황금 번개와 함께 그 자리에 즉시 출현!
                _body.X = _battleStopX;
                State = TitanState.Roaring;
                _body.Play("roar", restart: true);
                _stage.PlaySfx(SfxKind.Roar, 0.85);
            }
            else
            {
                _body.X = _facingRight ? -_body.Width * 0.48 : stage.Width + _body.Width * 0.48;
                _body.Play("walk");
            }

            _roarCooldown = 4.2;
            Update(0);
        }

        public Point ToScreen(Point local)
        {
            double lx = _facingRight ? (1.0 - local.X) : local.X;
            double sx = _body.X + (lx - _body.AnchorX) * _body.Width;
            double sy = _body.Y + (local.Y - _body.AnchorY) * _body.Height;
            return new Point(sx, sy);
        }

        public Point NapePoint => ToScreen(NapeLocal);
        public Point ShoulderHookPoint(bool backSide) => ToScreen(backSide ? ShoulderBackLocal : ShoulderFrontLocal);
        public int BackDirection => _facingRight ? -1 : 1;

        public void Update(double dt)
        {
            switch (State)
            {
                case TitanState.Entering:
                {
                    double dir = _facingRight ? 1 : -1;
                    _body.X += dir * _enterSpeed * dt;
                    EmitFootstepSteam(dt, _enterSpeed > 120 ? 0.25 : 0.36);

                    bool arrived = _facingRight ? _body.X >= _battleStopX : _body.X <= _battleStopX;
                    if (arrived)
                    {
                        _body.X = _battleStopX;
                        State = TitanState.Roaring;
                        _body.Play("roar", restart: true);
                        _stage.PlaySfx(SfxKind.Roar, 0.72);
                        EmitShoulderSteam(3);
                    }
                    break;
                }

                case TitanState.Roaring:
                {
                    _steamTimer += dt;
                    if (_steamTimer >= (_heavySteam ? 0.14 : 0.22))
                    {
                        _steamTimer = 0;
                        EmitShoulderSteam(_heavySteam ? 2 : 1);
                    }
                    if (_body.Finished)
                    {
                        State = TitanState.Battling;
                        _body.Play("walk");
                    }
                    break;
                }

                case TitanState.Battling:
                {
                    if (_body.Playing == "walk")
                    {
                        double dir = _facingRight ? 1 : -1;
                        double minX = _stage.Width * 0.18;
                        double maxX = _stage.Width * 0.82;
                        _body.X = Math.Clamp(_body.X + dir * _battleWalkSpeed * dt, minX, maxX);
                        if (_battleWalkSpeed > 4) EmitFootstepSteam(dt, 0.55);

                        _roarCooldown -= dt;
                        if (_roarCooldown <= 0)
                        {
                            _roarCooldown = 4.2 + _stage.Rng.NextDouble() * 2.0;
                            _body.Play("roar", restart: true);
                            _stage.PlaySfx(SfxKind.Roar, 0.65);
                            EmitShoulderSteam(2);
                        }
                    }
                    else if (_body.Finished)
                    {
                        _body.Play("walk");
                    }

                    // 초대형 거인은 평상시에도 열기 증기 분출, 일반 거인은 부상 시 목덜미 증기
                    if (_heavySteam || Hp < _maxHp)
                    {
                        _steamTimer += dt;
                        if (_steamTimer >= (_heavySteam ? 0.16 : 0.26))
                        {
                            _steamTimer = 0;
                            Point p = _heavySteam
                                ? ToScreen(new Point(0.30 + _stage.Rng.NextDouble() * 0.40, 0.18 + _stage.Rng.NextDouble() * 0.35))
                                : NapePoint;
                            _stage.SteamPlume(
                                new Point(p.X + _stage.Rng.Next(-18, 19), p.Y - 8),
                                (_heavySteam ? 0.88 : 0.52) + _stage.Rng.NextDouble() * 0.30,
                                _stage.Rng.Next(-18, 19),
                                -52 - _stage.Rng.Next(30));
                        }
                    }
                    break;
                }

                case TitanState.Collapsing:
                {
                    _steamTimer += dt;
                    if (_steamTimer >= 0.14)
                    {
                        _steamTimer = 0;
                        Point p = ToScreen(new Point(0.30 + _stage.Rng.NextDouble() * 0.40, 0.32 + _stage.Rng.NextDouble() * 0.38));
                        _stage.SteamPlume(p, (_heavySteam ? 1.05 : 0.75) + _stage.Rng.NextDouble() * 0.35, _stage.Rng.Next(-22, 23), -58 - _stage.Rng.Next(28));
                    }
                    if (_body.Finished)
                    {
                        State = TitanState.Evaporating;
                        _evapTime = 0;
                        _body.Play("dissolve", restart: true);
                        for (int i = 0; i < (_heavySteam ? 9 : 6); i++)
                        {
                            Point p = ToScreen(new Point(0.22 + _stage.Rng.NextDouble() * 0.56, 0.48 + _stage.Rng.NextDouble() * 0.36));
                            _stage.SteamPuff(p, 0.90 + _stage.Rng.NextDouble() * 0.55, _stage.Rng.Next(-42, 43), -38 - _stage.Rng.Next(32));
                        }
                    }
                    break;
                }

                case TitanState.Evaporating:
                {
                    _evapTime += dt;
                    _steamTimer += dt;
                    if (_steamTimer >= 0.13 && _evapTime < 1.8)
                    {
                        _steamTimer = 0;
                        Point p = ToScreen(new Point(0.24 + _stage.Rng.NextDouble() * 0.52, 0.52 + _stage.Rng.NextDouble() * 0.34));
                        _stage.SteamPlume(p, (_heavySteam ? 1.15 : 0.80) + _stage.Rng.NextDouble() * 0.55, _stage.Rng.Next(-24, 25), -64 - _stage.Rng.Next(34));
                    }

                    if (_evapTime >= 0.75)
                    {
                        double fade = (_evapTime - 0.75) / 1.45;
                        _body.Opacity = Math.Clamp(1.0 - fade, 0, 1);
                    }

                    if (_evapTime >= 2.25)
                    {
                        State = TitanState.Gone;
                        _stage.Remove(_body.View);
                        return;
                    }
                    break;
                }

                case TitanState.Gone:
                    return;
            }

            _body.Update(dt);
            _body.Sync();
        }

        public bool TakeNapeHit(bool forceFatal = false)
        {
            if (State is TitanState.Collapsing or TitanState.Evaporating or TitanState.Gone)
                return false;

            Hp = forceFatal ? 0 : Math.Max(0, Hp - 1);
            Point nape = NapePoint;

            _stage.PlaySfx(SfxKind.Impact, forceFatal || Hp == 0 ? 1.0 : 0.82);
            _stage.Sparks(nape, forceFatal || Hp == 0 ? 7 : 4, forceFatal || Hp == 0 ? 1.15 : 0.85);
            for (int i = 0; i < (Hp == 0 ? 5 : 3); i++)
            {
                _stage.SteamPuff(
                    new Point(nape.X + _stage.Rng.Next(-22, 23), nape.Y + _stage.Rng.Next(-16, 17)),
                    0.55 + _stage.Rng.NextDouble() * 0.4,
                    _stage.Rng.Next(-55, 56),
                    -45 - _stage.Rng.Next(45));
            }

            if (Hp <= 0)
            {
                State = TitanState.Collapsing;
                _steamTimer = 0;
                _body.Play("collapse", restart: true);
                _stage.PlaySfx(SfxKind.Collapse, 0.92);
                _stage.SteamPuff(new Point(_body.X - 42, _stage.GroundY - 14), 0.80, -38, -20);
                _stage.SteamPuff(new Point(_body.X + 42, _stage.GroundY - 14), 0.80, 38, -20);
                return true;
            }

            _body.Play("hit", restart: true);
            return false;
        }

        private void EmitFootstepSteam(double dt, double interval)
        {
            _stepTimer += dt;
            if (_stepTimer < interval) return;
            _stepTimer = 0;
            _stage.PlaySfx(SfxKind.Stomp, 0.48);
            double offset = _stage.Rng.Next(-38, 39);
            _stage.SteamPuff(
                new Point(_body.X + offset, _stage.GroundY - 10),
                0.34 + _stage.Rng.NextDouble() * 0.16,
                (_facingRight ? -24 : 24),
                -14);
        }

        private void EmitShoulderSteam(int count)
        {
            for (int i = 0; i < count; i++)
            {
                Point p = ShoulderHookPoint(i % 2 == 0);
                _stage.SteamPlume(
                    new Point(p.X + _stage.Rng.Next(-18, 19), p.Y - 6),
                    (_heavySteam ? 0.90 : 0.55) + _stage.Rng.NextDouble() * 0.3,
                    _stage.Rng.Next(-20, 21),
                    -48 - _stage.Rng.Next(26));
            }
        }
    }
}
