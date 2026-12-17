using System;
using System.Windows;
using TitanDesktopBattle.Engine;

namespace TitanDesktopBattle.Battle
{
    public enum TitanState { Entering, Roaring, Battling, Collapsing, Evaporating, Gone }

    /// <summary>
    /// 작업 표시줄 위를 묵직하게 걸어오는 거인.
    /// 조사병단의 목덜미 집중 타격을 받으면 무릎을 꿇고 쓰러진 뒤, 하얀 증기를 뿜으며 증발합니다.
    /// </summary>
    public sealed class Titan
    {
        // 256x256 프레임(왼쪽을 바라봄) 기준 부위 비율 좌표
        // 머리 뒤쪽 목덜미(약점)와 어깨 와이어 고정 지점
        private static readonly Point NapeLocal = new(0.51, 0.21);
        private static readonly Point ShoulderFrontLocal = new(0.42, 0.29);
        private static readonly Point ShoulderBackLocal = new(0.60, 0.28);

        private readonly Stage _stage;
        private readonly Actor _body;
        private readonly bool _facingRight;
        private readonly double _battleStopX;
        private double _stepTimer, _steamTimer, _evapTime, _roarCooldown;

        public TitanState State { get; private set; } = TitanState.Entering;
        public double X => _body.X;
        public double Y => _body.Y;
        public double Width => _body.Width;
        public double Height => _body.Height;
        public bool FacingRight => _facingRight;
        public int Hp { get; private set; } = BattleConfig.TitanMaxHits;
        public double BattleX => _battleStopX;

        public Titan(Stage stage, bool enterFromLeft = false)
        {
            _stage = stage;
            _facingRight = enterFromLeft;

            // 발끝 기준점 = 242/256 (작업 표시줄 위 가장자리에 정확히 발을 디딤)
            _body = stage.AddActor(stage.Sprites.Titan, BattleConfig.TitanScale, 0.5, 242.0 / 256.0, Stage.ZTitan);
            _body.FlipX = _facingRight;
            _body.Y = stage.GroundY;

            if (_facingRight)
            {
                _body.X = -_body.Width * 0.48;
                _battleStopX = stage.Width * 0.36;
            }
            else
            {
                _body.X = stage.Width + _body.Width * 0.48;
                _battleStopX = stage.Width * 0.64;
            }

            _body.Play("walk");
            _roarCooldown = 4.2;
            Update(0);
        }

        /// <summary>프레임 비율 좌표(왼쪽 기준) → 화면 좌표 (좌우 반전 자동 반영).</summary>
        public Point ToScreen(Point local)
        {
            double lx = _facingRight ? (1.0 - local.X) : local.X;
            double sx = _body.X + (lx - _body.AnchorX) * _body.Width;
            double sy = _body.Y + (local.Y - _body.AnchorY) * _body.Height;
            return new Point(sx, sy);
        }

        /// <summary>거인의 치명적 약점: 목덜미 화면 좌표.</summary>
        public Point NapePoint => ToScreen(NapeLocal);

        /// <summary>조사병단이 목덜미로 접근하기 전 와이어를 꽂는 어깨/등 상단 좌표.</summary>
        public Point ShoulderHookPoint(bool backSide) => ToScreen(backSide ? ShoulderBackLocal : ShoulderFrontLocal);

        /// <summary>거인의 등 뒤 방향 (+1이면 오른쪽, -1이면 왼쪽).</summary>
        public int BackDirection => _facingRight ? -1 : 1;

        public void Update(double dt)
        {
            switch (State)
            {
                case TitanState.Entering:
                {
                    double dir = _facingRight ? 1 : -1;
                    _body.X += dir * BattleConfig.TitanEnterSpeed * dt;
                    EmitFootstepSteam(dt, 0.36);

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
                    if (_steamTimer >= 0.22)
                    {
                        _steamTimer = 0;
                        EmitShoulderSteam(1);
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
                    // 피격/포효 중이 아니면 작업 표시줄을 따라 천천히 행진
                    if (_body.Playing == "walk")
                    {
                        double dir = _facingRight ? 1 : -1;
                        double minX = _stage.Width * 0.24;
                        double maxX = _stage.Width * 0.76;
                        _body.X = Math.Clamp(_body.X + dir * BattleConfig.TitanBattleWalkSpeed * dt, minX, maxX);
                        EmitFootstepSteam(dt, 0.55);

                        _roarCooldown -= dt;
                        if (_roarCooldown <= 0)
                        {
                            _roarCooldown = 4.5 + _stage.Rng.NextDouble() * 2.0;
                            _body.Play("roar", restart: true);
                            _stage.PlaySfx(SfxKind.Roar, 0.65);
                            EmitShoulderSteam(2);
                        }
                    }
                    else if (_body.Finished)
                    {
                        _body.Play("walk");
                    }

                    // 부상을 입은 상태라면 목덜미에서 계속 증기가 피어오름
                    if (Hp < BattleConfig.TitanMaxHits)
                    {
                        _steamTimer += dt;
                        if (_steamTimer >= 0.26)
                        {
                            _steamTimer = 0;
                            Point nape = NapePoint;
                            _stage.SteamPlume(
                                new Point(nape.X + _stage.Rng.Next(-16, 17), nape.Y - 8),
                                0.52 + _stage.Rng.NextDouble() * 0.25,
                                _stage.Rng.Next(-15, 16),
                                -48 - _stage.Rng.Next(25));
                        }
                    }
                    break;
                }

                case TitanState.Collapsing:
                {
                    _steamTimer += dt;
                    if (_steamTimer >= 0.16)
                    {
                        _steamTimer = 0;
                        Point p = ToScreen(new Point(0.35 + _stage.Rng.NextDouble() * 0.35, 0.35 + _stage.Rng.NextDouble() * 0.35));
                        _stage.SteamPlume(p, 0.75 + _stage.Rng.NextDouble() * 0.35, _stage.Rng.Next(-20, 21), -55 - _stage.Rng.Next(25));
                    }
                    if (_body.Finished)
                    {
                        // 무릎 꿇고 쓰러진 뒤 뼈대와 함께 본격 증발 시작
                        State = TitanState.Evaporating;
                        _evapTime = 0;
                        _body.Play("dissolve", restart: true);
                        for (int i = 0; i < 6; i++)
                        {
                            Point p = ToScreen(new Point(0.25 + _stage.Rng.NextDouble() * 0.5, 0.50 + _stage.Rng.NextDouble() * 0.35));
                            _stage.SteamPuff(p, 0.85 + _stage.Rng.NextDouble() * 0.5, _stage.Rng.Next(-35, 36), -35 - _stage.Rng.Next(30));
                        }
                    }
                    break;
                }

                case TitanState.Evaporating:
                {
                    _evapTime += dt;
                    _steamTimer += dt;
                    if (_steamTimer >= 0.14 && _evapTime < 1.8)
                    {
                        _steamTimer = 0;
                        Point p = ToScreen(new Point(0.25 + _stage.Rng.NextDouble() * 0.5, 0.55 + _stage.Rng.NextDouble() * 0.32));
                        _stage.SteamPlume(p, 0.8 + _stage.Rng.NextDouble() * 0.55, _stage.Rng.Next(-22, 23), -62 - _stage.Rng.Next(32));
                    }

                    // Opacity 서서히 감소시키며 완전히 증발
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

        /// <summary>조사병단의 목덜미 참격 피격 처리. 체력이 0이 되면 쓰러지고 증발합니다.</summary>
        public bool TakeNapeHit(bool forceFatal = false)
        {
            if (State is TitanState.Collapsing or TitanState.Evaporating or TitanState.Gone)
                return false;

            Hp = forceFatal ? 0 : Math.Max(0, Hp - 1);
            Point nape = NapePoint;

            // 목덜미 타격 증기 폭발 + 스파크 + 효과음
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
                _stage.PlaySfx(SfxKind.Collapse, 0.90);
                // 쓰러질 때 발밑 충격 먼지/증기
                _stage.SteamPuff(new Point(_body.X - 35, _stage.GroundY - 14), 0.72, -35, -18);
                _stage.SteamPuff(new Point(_body.X + 35, _stage.GroundY - 14), 0.72, 35, -18);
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
                    new Point(p.X + _stage.Rng.Next(-16, 17), p.Y - 6),
                    0.55 + _stage.Rng.NextDouble() * 0.3,
                    _stage.Rng.Next(-20, 21),
                    -45 - _stage.Rng.Next(25));
            }
        }
    }
}
