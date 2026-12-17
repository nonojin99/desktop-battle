using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DragonBallBattle.Engine;

namespace DragonBallBattle.Battle
{
    internal interface IBattleScene
    {
        bool Finished { get; }
        void Update(double dt);
    }

    /// <summary>
    /// 드래곤볼 Z 3대 명장면 전투 감독.
    /// AutoCycle 모드에서는 프리저전 → 셀전 → 마인부우전을 차례로 무한 순환하고,
    /// 트레이 메뉴나 단축키(Ctrl+Alt+1/2/3)로 원하는 장면을 즉시 전환·고정 재생할 수 있습니다.
    /// </summary>
    public sealed class BattleDirector
    {
        private readonly DbzStage _stage;
        private BattleMode _mode;
        private int _cycleIndex;
        private IBattleScene? _scene;
        private double _intermission;

        public BattleMode Mode => _mode;

        public BattleDirector(Canvas canvas, SpriteLibrary sprites, double width, double height, AudioEngine? audio, BattleMode initialMode)
        {
            _stage = new DbzStage(canvas, sprites, width, height, audio);
            _mode = initialMode;
            StartCurrentScene();
        }

        public void SetMode(BattleMode mode)
        {
            _mode = mode;
            if (mode == BattleMode.AutoCycle) _cycleIndex = 0;
            StartCurrentScene();
        }

        public void Reset() => StartCurrentScene();

        private void StartCurrentScene()
        {
            _stage.Clear();
            _intermission = 0;

            BattleMode active = _mode == BattleMode.AutoCycle
                ? (BattleMode)(1 + (_cycleIndex % 3))
                : _mode;

            _scene = active switch
            {
                BattleMode.NamekFrieza => new NamekFriezaScene(_stage),
                BattleMode.CellGame => new CellGameScene(_stage),
                _ => new BuuGotenksScene(_stage),
            };
        }

        public void Update(double dt)
        {
            if (_stage.ConsumeHitstop(dt))
            {
                _stage.UpdateEffects(dt * 0.25);
                return;
            }

            _scene?.Update(dt);
            _stage.UpdateEffects(dt);

            if (_scene != null && _scene.Finished)
            {
                _intermission += dt;
                if (_intermission >= BattleConfig.IntermissionSeconds)
                {
                    if (_mode == BattleMode.AutoCycle) _cycleIndex++;
                    StartCurrentScene();
                }
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // SCENE 1: 나메크성 프리저전 — 크리링 피격 → 손오공 초사이어인 각성 → 초격전 & 에네르기파
    // ═══════════════════════════════════════════════════════════════════════════
    internal sealed class NamekFriezaScene : IBattleScene
    {
        private readonly DbzStage _s;
        private readonly Actor _gokuBase, _gokuSsj, _krillin, _frieza;
        private readonly AuraVisual _ssjAura, _friezaAura;
        private readonly BeamStruggle _beam;
        private readonly Point[] _clashPoints;

        private double _t, _fxTimer;
        private int _clashStep = -1;
        private bool _krillinBoom, _awakened, _chargeSfx, _beamSfx, _friezaBoom;

        public bool Finished => _t >= 19.6;

        public NamekFriezaScene(DbzStage stage)
        {
            _s = stage;
            double sc = BattleConfig.FighterScale;
            double gy = stage.GroundY;

            _gokuBase = stage.AddActor(stage.Sprites.GokuBase, sc, 0.5, 132.0 / 144.0, DbzStage.ZFighter);
            _gokuSsj = stage.AddActor(stage.Sprites.GokuSsj, sc, 0.5, 132.0 / 144.0, DbzStage.ZFighter + 1);
            _krillin = stage.AddActor(stage.Sprites.Krillin, sc * 0.92, 0.5, 132.0 / 144.0, DbzStage.ZFighter);
            _frieza = stage.AddActor(stage.Sprites.Frieza, sc, 0.5, 132.0 / 144.0, DbzStage.ZFighter);

            _gokuBase.X = stage.Width * 0.22; _gokuBase.Y = gy; _gokuBase.Play("idle");
            _gokuSsj.X = _gokuBase.X; _gokuSsj.Y = gy; _gokuSsj.Visible = false; _gokuSsj.Play("idle");
            _krillin.X = stage.Width * 0.35; _krillin.Y = gy; _krillin.Play("idle");
            _frieza.X = stage.Width * 0.76; _frieza.Y = gy - 75; _frieza.Play("idle");

            _ssjAura = stage.CreateAura(Color.FromRgb(255, 210, 38), Color.FromRgb(255, 250, 175));
            _friezaAura = stage.CreateAura(Color.FromRgb(178, 52, 232), Color.FromRgb(240, 185, 255));
            _beam = stage.CreateBeamStruggle(
                Color.FromRgb(42, 182, 255), Color.FromRgb(235, 252, 255),
                Color.FromRgb(218, 42, 148), Color.FromRgb(255, 215, 245));

            _clashPoints = new[]
            {
                new Point(stage.Width * 0.48, stage.Height * 0.42),
                new Point(stage.Width * 0.66, stage.Height * 0.26),
                new Point(stage.Width * 0.34, stage.Height * 0.30),
                new Point(stage.Width * 0.56, stage.Height * 0.52),
                new Point(stage.Width * 0.44, stage.Height * 0.24),
            };

            stage.ShowSceneBanner("NAMEK SAGA — 크리링 피격 & 초사이어인 각성", Color.FromRgb(255, 214, 48));
            SyncAll(0);
        }

        public void Update(double dt)
        {
            _t += dt;
            _fxTimer += dt;
            double gy = _s.GroundY;

            // Phase 0 (0.0~1.8s): 대치
            if (_t < 1.8)
            {
                _frieza.Y = gy - 75 + Math.Sin(_t * 3.0) * 12;
            }
            // Phase 1 (1.8~4.4s): 프리저 염동력으로 크리링 공중 부양 → 폭발!
            else if (_t < 4.4)
            {
                double u = (_t - 1.8) / 2.6;
                _frieza.Play("charge");
                _friezaAura.Visible = true;
                _friezaAura.Update(new Point(_frieza.X, _frieza.Y - 62), dt, 0.95);

                if (u < 0.72)
                {
                    double lift = u / 0.72;
                    _krillin.Play(lift < 0.55 ? "float" : "shock");
                    _krillin.Y = gy - lift * 215 + Math.Sin(_t * 18) * 6;
                    _krillin.X = _s.Width * 0.35 + Math.Sin(_t * 24) * 5;
                    if (_fxTimer >= 0.16)
                    {
                        _fxTimer = 0;
                        _s.SpawnLightning(new Point(_frieza.X - 30, _frieza.Y - 90), new Point(_krillin.X, _krillin.Y - 50), Color.FromRgb(220, 110, 255), 2.2, 0.12);
                    }
                }
                else if (!_krillinBoom)
                {
                    _krillinBoom = true;
                    Point kp = new(_krillin.X, _krillin.Y - 55);
                    _krillin.Visible = false;
                    _s.PlaySfx(SfxKind.Explosion, 0.95);
                    _s.SpawnFlashOrb(kp, Color.FromRgb(255, 215, 255), 145, 0.32);
                    _s.SpawnExplosion(kp, 1.55);
                    _s.SpawnShockwave(kp, Color.FromRgb(215, 95, 255), 230, 0.42, 7);
                    _s.RequestHitstop(BattleConfig.HitstopSeconds * 1.4);
                    _gokuBase.Play("charge");
                }
            }
            // Phase 2 (4.4~7.4s): 손오공 분노 → 황금 번개 & 초사이어인 각성!
            else if (_t < 7.4)
            {
                _friezaAura.Visible = false;
                _frieza.Play("idle");
                _frieza.Y = gy - 75 + Math.Sin(_t * 3.0) * 10;

                double u = (_t - 4.4) / 3.0;
                double baseX = _s.Width * 0.22;
                double shake = (1.0 - Math.Abs(u - 0.65)) * 7.0;
                _gokuBase.X = baseX + Math.Sin(_t * 58) * shake;
                _gokuSsj.X = _gokuBase.X;

                _ssjAura.Visible = u >= 0.25;
                _ssjAura.Update(new Point(baseX, gy - 68), dt, 0.75 + u * 0.65);

                if (_fxTimer >= 0.14)
                {
                    _fxTimer = 0;
                    _s.PlaySfx(SfxKind.Lightning, 0.55);
                    Point top = new(baseX + _s.Rng.Next(-110, 111), Math.Max(30, gy - 260 - _s.Rng.Next(120)));
                    _s.SpawnLightning(top, new Point(baseX + _s.Rng.Next(-35, 36), gy - 55), Color.FromRgb(255, 240, 110), 3.0, 0.16);
                }

                // 흑발 ↔ 금발 고속 점멸 후 완전 각성!
                if (u < 0.72)
                {
                    bool flashGold = u > 0.42 && ((int)(_t * 22) % 2 == 0);
                    _gokuBase.Visible = !flashGold;
                    _gokuSsj.Visible = flashGold;
                }
                else if (!_awakened)
                {
                    _awakened = true;
                    _gokuBase.Visible = false;
                    _gokuSsj.Visible = true;
                    _gokuSsj.X = baseX;
                    _gokuSsj.Play("idle");
                    Point gp = new(baseX, gy - 70);
                    _s.PlaySfx(SfxKind.Aura, 1.0);
                    _s.SpawnFlashOrb(gp, Color.FromRgb(255, 245, 145), 170, 0.36);
                    _s.SpawnShockwave(gp, Color.FromRgb(255, 218, 46), 310, 0.48, 8);
                    _s.RequestHitstop(BattleConfig.HitstopSeconds * 1.5);
                }
            }
            // Phase 3 (7.4~12.0s): 5연속 순간이동 초고속 난타전!
            else if (_t < 12.0)
            {
                int step = Math.Min(_clashPoints.Length - 1, (int)((_t - 7.4) / 0.90));
                if (step != _clashStep)
                {
                    _clashStep = step;
                    _s.SpawnAfterimage(_gokuSsj, 0.28, 0.45);
                    _s.SpawnAfterimage(_frieza, 0.28, 0.45);
                    _s.SpawnTeleportBurst(new Point(_gokuSsj.X, _gokuSsj.Y - 60), Color.FromRgb(255, 234, 110));
                    _s.SpawnTeleportBurst(new Point(_frieza.X, _frieza.Y - 60), Color.FromRgb(218, 128, 255));

                    Point cp = _clashPoints[step];
                    bool gokuLeft = (step % 2 == 0);
                    _gokuSsj.X = cp.X + (gokuLeft ? -56 : 56);
                    _gokuSsj.Y = cp.Y + 60;
                    _gokuSsj.FlipX = !gokuLeft;
                    _gokuSsj.Play(step % 2 == 0 ? "attack" : "kick");

                    _frieza.X = cp.X + (gokuLeft ? 56 : -56);
                    _frieza.Y = cp.Y + 60;
                    _frieza.FlipX = !gokuLeft;
                    _frieza.Play("attack");

                    _s.PlaySfx(SfxKind.Teleport, 0.72);
                    _s.PlaySfx(SfxKind.Clash, 0.88);
                    _s.SpawnClashSpark(cp, 1.25);
                    _s.SpawnShockwave(cp, Color.FromRgb(255, 232, 120), 145, 0.30, 5);
                    _s.RequestHitstop(BattleConfig.HitstopSeconds);
                }
                else
                {
                    // 격돌 중 고속 진동 + 스파크
                    double jit = Math.Sin(_t * 65) * 4;
                    _gokuSsj.X += jit * dt * 12;
                    _frieza.X -= jit * dt * 12;
                }
                _ssjAura.Visible = true;
                _ssjAura.Update(new Point(_gokuSsj.X, _gokuSsj.Y - 64), dt, 1.05);
            }
            // Phase 4 (12.0~17.2s): 앵그리 에네르기파 vs 데스빔 화면 횡단 대결!
            else if (_t < 17.2)
            {
                _gokuSsj.FlipX = false;
                _frieza.FlipX = false;
                _gokuSsj.X = _s.Width * 0.16; _gokuSsj.Y = gy;
                _frieza.X = _s.Width * 0.84; _frieza.Y = gy - 42;
                _gokuSsj.Play("beam");
                _frieza.Play("beam");

                _ssjAura.Visible = true;
                _ssjAura.Update(new Point(_gokuSsj.X, _gokuSsj.Y - 68), dt, 1.22);
                _friezaAura.Visible = !_friezaBoom;
                _friezaAura.Update(new Point(_frieza.X, _frieza.Y - 64), dt, 1.05);

                Point lh = new(_gokuSsj.X + 58, gy - 78);
                Point rh = new(_frieza.X - 58, gy - 78);

                if (_t < 13.3)
                {
                    if (!_chargeSfx) { _chargeSfx = true; _s.PlaySfx(SfxKind.Charge, 0.90); }
                    _beam.SetChargeOnly(lh, rh, (_t - 12.0) / 1.3, dt);
                }
                else if (_t < 16.5)
                {
                    if (!_beamSfx)
                    {
                        _beamSfx = true;
                        _s.PlaySfx(SfxKind.Beam, 1.0);
                        _s.SpawnShockwave(new Point(_s.Width * 0.5, lh.Y), Color.FromRgb(120, 225, 255), 220, 0.36, 7);
                    }
                    double u = (_t - 13.3) / 3.2;
                    // 중앙 팽팽 → 오공 분노 폭발 밀어붙이기!
                    double ratio = u < 0.42
                        ? 0.50 + Math.Sin(u * 14) * 0.05
                        : 0.50 + Math.Pow((u - 0.42) / 0.58, 1.5) * 0.44;
                    double clashX = lh.X + (rh.X - lh.X) * Math.Clamp(ratio, 0.12, 0.96);
                    _beam.SetStruggle(lh, rh, clashX, 1.0 + Math.Max(0, u - 0.4) * 0.45, dt);

                    if (_fxTimer >= 0.14)
                    {
                        _fxTimer = 0;
                        _s.SpawnLightning(new Point(clashX, lh.Y), new Point(clashX + _s.Rng.Next(-110, 111), lh.Y + _s.Rng.Next(-110, 111)), Color.FromRgb(170, 240, 255), 2.5, 0.12);
                    }
                }
                else if (!_friezaBoom)
                {
                    _friezaBoom = true;
                    _beam.HideAll();
                    _frieza.Visible = false;
                    _friezaAura.Visible = false;
                    Point fp = new(_frieza.X, _frieza.Y - 60);
                    _s.PlaySfx(SfxKind.Explosion, 1.0);
                    _s.SpawnFlashOrb(fp, Color.FromRgb(215, 250, 255), 220, 0.42);
                    _s.SpawnExplosion(fp, 2.0);
                    _s.SpawnShockwave(fp, Color.FromRgb(255, 224, 72), 340, 0.52, 9);
                    _s.RequestHitstop(BattleConfig.HitstopSeconds * 1.6);
                }
            }
            // Phase 5 (17.2~19.6s): 승리 여운
            else
            {
                _gokuSsj.Play("idle");
                _ssjAura.Visible = _t < 18.8;
                _ssjAura.Update(new Point(_gokuSsj.X, _gokuSsj.Y - 68), dt, 0.85);
            }

            SyncAll(dt);
        }

        private void SyncAll(double dt)
        {
            _gokuBase.Update(dt); _gokuBase.Sync();
            _gokuSsj.Update(dt); _gokuSsj.Sync();
            _krillin.Update(dt); _krillin.Sync();
            _frieza.Update(dt); _frieza.Sync();
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // SCENE 2: 셀 게임 최종전 — 초사이어인 2 손오반(+오공 환영) 부자 에네르기파 vs 퍼펙트 셀
    // ═══════════════════════════════════════════════════════════════════════════
    internal sealed class CellGameScene : IBattleScene
    {
        private readonly DbzStage _s;
        private readonly Actor _gohan, _gokuSpirit, _cell;
        private readonly AuraVisual _gohanAura, _spiritAura, _cellAura;
        private readonly BeamStruggle _beam;
        private readonly Point[] _clashPoints;

        private double _t, _fxTimer;
        private int _clashStep = -1;
        private bool _spiritShown, _chargeSfx, _beamSfx, _pushSfx, _cellGone;

        public bool Finished => _t >= 17.6;

        public CellGameScene(DbzStage stage)
        {
            _s = stage;
            double sc = BattleConfig.FighterScale;
            double gy = stage.GroundY;

            _gohan = stage.AddActor(stage.Sprites.GohanSsj2, sc, 0.5, 132.0 / 144.0, DbzStage.ZFighter + 1);
            _gokuSpirit = stage.AddActor(stage.Sprites.GokuBase, sc * 1.12, 0.5, 132.0 / 144.0, DbzStage.ZSpirit);
            _cell = stage.AddActor(stage.Sprites.Cell, sc * 1.08, 0.5, 132.0 / 144.0, DbzStage.ZFighter);

            _gohan.X = stage.Width * 0.22; _gohan.Y = gy; _gohan.Play("idle");
            _gokuSpirit.X = stage.Width * 0.12; _gokuSpirit.Y = gy - 12; _gokuSpirit.Visible = false; _gokuSpirit.Opacity = 0; _gokuSpirit.Play("beam");
            _cell.X = stage.Width * 0.78; _cell.Y = gy; _cell.Play("idle");

            _gohanAura = stage.CreateAura(Color.FromRgb(255, 218, 42), Color.FromRgb(195, 245, 255));
            _spiritAura = stage.CreateAura(Color.FromRgb(74, 214, 255), Color.FromRgb(235, 252, 255));
            _cellAura = stage.CreateAura(Color.FromRgb(64, 224, 118), Color.FromRgb(210, 255, 225));
            _beam = stage.CreateBeamStruggle(
                Color.FromRgb(36, 174, 255), Color.FromRgb(240, 252, 255),
                Color.FromRgb(56, 225, 140), Color.FromRgb(225, 255, 240));

            _clashPoints = new[]
            {
                new Point(stage.Width * 0.52, stage.Height * 0.44),
                new Point(stage.Width * 0.36, stage.Height * 0.28),
                new Point(stage.Width * 0.64, stage.Height * 0.34),
            };

            stage.ShowSceneBanner("CELL GAMES — 초사이어인 2 부자 에네르기파", Color.FromRgb(74, 210, 255));
            SyncAll(0);
        }

        public void Update(double dt)
        {
            _t += dt;
            _fxTimer += dt;
            double gy = _s.GroundY;

            // Phase 0 (0.0~1.8s): SSJ2 스파크 대치
            if (_t < 1.8)
            {
                _gohanAura.Visible = true;
                _cellAura.Visible = true;
                _gohanAura.Update(new Point(_gohan.X, _gohan.Y - 62), dt, 1.0);
                _cellAura.Update(new Point(_cell.X, _cell.Y - 72), dt, 1.05);
                if (_fxTimer >= 0.22)
                {
                    _fxTimer = 0;
                    _s.PlaySfx(SfxKind.Lightning, 0.42);
                    _s.SpawnLightning(new Point(_gohan.X - 42, _gohan.Y - 125), new Point(_gohan.X + 42, _gohan.Y - 25), Color.FromRgb(135, 228, 255), 2.5, 0.14);
                }
            }
            // Phase 1 (1.8~4.8s): 3연속 초고속 순간이동 격돌
            else if (_t < 4.8)
            {
                int step = Math.Min(_clashPoints.Length - 1, (int)((_t - 1.8) / 0.98));
                if (step != _clashStep)
                {
                    _clashStep = step;
                    _s.SpawnAfterimage(_gohan, 0.25, 0.45);
                    _s.SpawnAfterimage(_cell, 0.25, 0.45);
                    Point cp = _clashPoints[step];
                    bool gohanLeft = (step % 2 == 0);
                    _gohan.X = cp.X + (gohanLeft ? -56 : 56); _gohan.Y = cp.Y + 60; _gohan.FlipX = !gohanLeft; _gohan.Play("attack");
                    _cell.X = cp.X + (gohanLeft ? 56 : -56); _cell.Y = cp.Y + 60; _cell.FlipX = !gohanLeft; _cell.Play("attack");

                    _s.PlaySfx(SfxKind.Teleport, 0.72);
                    _s.PlaySfx(SfxKind.Clash, 0.90);
                    _s.SpawnClashSpark(cp, 1.3);
                    _s.SpawnShockwave(cp, Color.FromRgb(125, 232, 255), 160, 0.30, 5.5);
                    _s.RequestHitstop(BattleConfig.HitstopSeconds);
                }
                _gohanAura.Update(new Point(_gohan.X, _gohan.Y - 62), dt, 1.05);
                _cellAura.Update(new Point(_cell.X, _cell.Y - 68), dt, 1.05);
            }
            // Phase 2 (4.8~7.6s): 차지 + 오공 환영 출현!
            else if (_t < 7.6)
            {
                _gohan.FlipX = false; _cell.FlipX = false;
                _gohan.X = _s.Width * 0.18; _gohan.Y = gy; _gohan.Play("beam");
                _cell.X = _s.Width * 0.84; _cell.Y = gy; _cell.Play("beam");

                _gohanAura.Update(new Point(_gohan.X, gy - 64), dt, 1.15);
                _cellAura.Update(new Point(_cell.X, gy - 72), dt, 1.18);

                if (!_chargeSfx) { _chargeSfx = true; _s.PlaySfx(SfxKind.Charge, 0.95); }
                if (_t >= 5.9 && !_spiritShown)
                {
                    _spiritShown = true;
                    _gokuSpirit.Visible = true;
                    _gokuSpirit.X = _gohan.X - 46;
                    _gokuSpirit.Y = gy - 14;
                    _spiritAura.Visible = true;
                    _s.PlaySfx(SfxKind.Aura, 0.95);
                    _s.SpawnShockwave(new Point(_gokuSpirit.X, gy - 78), Color.FromRgb(150, 235, 255), 190, 0.42, 5);
                }
                if (_spiritShown)
                {
                    _gokuSpirit.Opacity = Math.Min(0.62, (_t - 5.9) / 0.8 * 0.62);
                    _spiritAura.Update(new Point(_gokuSpirit.X, gy - 76), dt, 1.15);
                }

                Point lh = new(_gohan.X + 54, gy - 74);
                Point rh = new(_cell.X - 64, gy - 74);
                _beam.SetChargeOnly(lh, rh, (_t - 4.8) / 2.8, dt);
            }
            // Phase 3 (7.6~14.8s): 화면을 가로지르는 부자 에네르기파 대결!
            else if (_t < 14.8)
            {
                Point lh = new(_gohan.X + 54, gy - 74);
                Point rh = new(_cell.X - 64, gy - 74);
                _gohanAura.Update(new Point(_gohan.X, gy - 64), dt, 1.32);
                _spiritAura.Visible = !_cellGone;
                _spiritAura.Update(new Point(_gokuSpirit.X, gy - 76), dt, _pushSfx ? 1.42 : 1.15);
                _cellAura.Visible = !_cellGone;
                _cellAura.Update(new Point(_cell.X, gy - 72), dt, 1.22);

                if (!_beamSfx)
                {
                    _beamSfx = true;
                    _s.PlaySfx(SfxKind.Beam, 1.0);
                    _s.SpawnShockwave(new Point(_s.Width * 0.5, lh.Y), Color.FromRgb(140, 235, 255), 250, 0.40, 8);
                }

                if (_t < 14.1)
                {
                    double u = (_t - 7.6) / 6.5;
                    double ratio;
                    double thickScale;
                    if (u < 0.44)
                    {
                        // 셀에게 밀리는 긴장감 (0.50 → 0.27)
                        double p = u / 0.44;
                        ratio = 0.50 - p * 0.23 + Math.Sin(u * 26) * 0.025;
                        thickScale = 1.05;
                        _gokuSpirit.Opacity = 0.54 + 0.08 * Math.Sin(_t * 14);
                    }
                    else
                    {
                        // "지금이다 오반!" 오공 환영 점화 + 부자 에네르기파 역전 돌파!
                        if (!_pushSfx)
                        {
                            _pushSfx = true;
                            _s.PlaySfx(SfxKind.Aura, 1.0);
                            _s.PlaySfx(SfxKind.Beam, 1.0);
                            _s.SpawnShockwave(new Point(_gohan.X, gy - 74), Color.FromRgb(255, 232, 92), 280, 0.45, 8);
                            _s.RequestHitstop(BattleConfig.HitstopSeconds * 1.4);
                        }
                        double p = (u - 0.44) / 0.56;
                        ratio = 0.27 + Math.Pow(p, 1.35) * 0.70;
                        thickScale = 1.15 + p * 0.55;
                        _gokuSpirit.Opacity = 0.78 + 0.12 * Math.Sin(_t * 24);
                        if (p > 0.55) _cell.Play("hit");
                    }

                    double clashX = lh.X + (rh.X - lh.X) * Math.Clamp(ratio, 0.14, 0.97);
                    _beam.SetStruggle(lh, rh, clashX, thickScale, dt);

                    if (_fxTimer >= 0.11)
                    {
                        _fxTimer = 0;
                        _s.SpawnLightning(new Point(clashX, lh.Y), new Point(clashX + _s.Rng.Next(-130, 131), lh.Y + _s.Rng.Next(-130, 131)), Color.FromRgb(145, 238, 255), 2.8, 0.13);
                    }
                }
                else if (!_cellGone)
                {
                    _cellGone = true;
                    _beam.HideAll();
                    _cell.Visible = false;
                    _cellAura.Visible = false;
                    Point cp = new(_cell.X, gy - 72);
                    _s.PlaySfx(SfxKind.Explosion, 1.0);
                    _s.SpawnFlashOrb(cp, Color.FromRgb(220, 252, 255), 260, 0.48);
                    _s.SpawnExplosion(cp, 2.25);
                    _s.SpawnShockwave(cp, Color.FromRgb(120, 235, 255), 390, 0.58, 10);
                    _s.RequestHitstop(BattleConfig.HitstopSeconds * 1.8);
                }
            }
            // Phase 4 (14.8~17.6s): 오공 환영이 부드럽게 사라지고 오반 승리
            else
            {
                _gohan.Play("idle");
                _spiritAura.Visible = false;
                double u = (_t - 14.8) / 2.8;
                _gokuSpirit.Opacity = Math.Max(0, 0.65 * (1 - u * 1.3));
                _gokuSpirit.Y -= dt * 16;
                _gohanAura.Visible = u < 0.55;
                _gohanAura.Update(new Point(_gohan.X, gy - 64), dt, 0.85);
            }

            SyncAll(dt);
        }

        private void SyncAll(double dt)
        {
            _gohan.Update(dt); _gohan.Sync();
            _gokuSpirit.Update(dt); _gokuSpirit.Sync();
            _cell.Update(dt); _cell.Sync();
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // SCENE 3: 마인부우 vs 초사이어인 3 오천크스 — 퓨전 플래시 & 슈퍼 고스트 가미카제 어택!
    // ═══════════════════════════════════════════════════════════════════════════
    internal sealed class BuuGotenksScene : IBattleScene
    {
        private sealed class KamikazeGhost
        {
            public Actor Actor { get; }
            public double Age { get; set; }
            public double BaseY { get; }
            public bool Detonated { get; set; }
            public KamikazeGhost(Actor actor, double baseY) { Actor = actor; BaseY = baseY; }
        }

        private readonly DbzStage _s;
        private readonly Actor _gotenks, _buu;
        private readonly AuraVisual _gotenksAura, _buuAura;
        private readonly List<KamikazeGhost> _ghosts = new();
        private readonly Point[] _clashPoints;

        private double _t, _fxTimer, _buuVx, _buuVy;
        private int _clashStep = -1, _ghostsSpawned;
        private bool _fused, _buuLaunched;

        public bool Finished => _t >= 16.0;

        public BuuGotenksScene(DbzStage stage)
        {
            _s = stage;
            double sc = BattleConfig.FighterScale;
            double gy = stage.GroundY;

            _gotenks = stage.AddActor(stage.Sprites.GotenksSsj3, sc * 0.96, 0.5, 132.0 / 144.0, DbzStage.ZFighter + 1);
            _buu = stage.AddActor(stage.Sprites.Buu, sc * 1.10, 0.5, 132.0 / 144.0, DbzStage.ZFighter);

            _gotenks.X = stage.Width * 0.22; _gotenks.Y = gy; _gotenks.Visible = false; _gotenks.Play("idle");
            _buu.X = stage.Width * 0.76; _buu.Y = gy - 48; _buu.Play("idle");

            _gotenksAura = stage.CreateAura(Color.FromRgb(255, 224, 52), Color.FromRgb(255, 255, 210));
            _buuAura = stage.CreateAura(Color.FromRgb(255, 128, 185), Color.FromRgb(255, 224, 240));

            _clashPoints = new[]
            {
                new Point(stage.Width * 0.50, stage.Height * 0.40),
                new Point(stage.Width * 0.66, stage.Height * 0.25),
                new Point(stage.Width * 0.36, stage.Height * 0.32),
                new Point(stage.Width * 0.54, stage.Height * 0.48),
            };

            stage.ShowSceneBanner("BUU SAGA — 초사이어인 3 오천크스 vs 마인부우", Color.FromRgb(255, 142, 200));
            SyncAll(0);
        }

        public void Update(double dt)
        {
            _t += dt;
            _fxTimer += dt;
            double gy = _s.GroundY;

            // Phase 0 (0.0~2.4s): 퓨전 섬광 폭발 → 초사이어인 3 오천크스 등장!
            if (_t < 2.4)
            {
                _buu.Y = gy - 48 + Math.Sin(_t * 4.5) * 14;
                _buuAura.Visible = true;
                _buuAura.Update(new Point(_buu.X, _buu.Y - 68), dt, 1.0);

                if (_t >= 0.75 && !_fused)
                {
                    _fused = true;
                    _gotenks.Visible = true;
                    Point gp = new(_gotenks.X, gy - 68);
                    _s.PlaySfx(SfxKind.Aura, 1.0);
                    _s.PlaySfx(SfxKind.Lightning, 0.85);
                    _s.SpawnFlashOrb(gp, Color.FromRgb(255, 248, 160), 195, 0.42);
                    _s.SpawnShockwave(gp, Color.FromRgb(255, 222, 54), 310, 0.48, 8);
                    _s.RequestHitstop(BattleConfig.HitstopSeconds * 1.3);
                }

                if (_fused)
                {
                    _gotenksAura.Visible = true;
                    _gotenksAura.Update(new Point(_gotenks.X, gy - 64), dt, 1.18);
                    if (_fxTimer >= 0.18)
                    {
                        _fxTimer = 0;
                        _s.SpawnLightning(new Point(_gotenks.X - 45, gy - 135), new Point(_gotenks.X + 45, gy - 35), Color.FromRgb(255, 242, 110), 2.6, 0.14);
                    }
                }
            }
            // Phase 1 (2.4~6.0s): 4연속 초고속 난타전
            else if (_t < 6.0)
            {
                int step = Math.Min(_clashPoints.Length - 1, (int)((_t - 2.4) / 0.88));
                if (step != _clashStep)
                {
                    _clashStep = step;
                    _s.SpawnAfterimage(_gotenks, 0.25, 0.45);
                    _s.SpawnAfterimage(_buu, 0.25, 0.45);
                    Point cp = _clashPoints[step];
                    bool left = (step % 2 == 0);
                    _gotenks.X = cp.X + (left ? -54 : 54); _gotenks.Y = cp.Y + 58; _gotenks.FlipX = !left; _gotenks.Play("attack");
                    _buu.X = cp.X + (left ? 54 : -54); _buu.Y = cp.Y + 58; _buu.FlipX = !left; _buu.Play("attack");

                    _s.PlaySfx(SfxKind.Teleport, 0.72);
                    _s.PlaySfx(SfxKind.Clash, 0.90);
                    _s.SpawnClashSpark(cp, 1.25);
                    _s.SpawnShockwave(cp, Color.FromRgb(255, 222, 92), 150, 0.30, 5.5);
                    _s.RequestHitstop(BattleConfig.HitstopSeconds);
                }
                _gotenksAura.Update(new Point(_gotenks.X, _gotenks.Y - 62), dt, 1.1);
                _buuAura.Update(new Point(_buu.X, _buu.Y - 66), dt, 1.0);
            }
            // Phase 2 & 3 (6.0~13.4s): 슈퍼 고스트 가미카제 어택 4연속 연쇄 폭발!
            else if (_t < 13.4)
            {
                _gotenks.FlipX = false;
                _gotenks.X = _s.Width * 0.20;
                _gotenks.Y = gy;
                _gotenks.Play(_ghostsSpawned < 4 ? "charge" : "cheer");
                _gotenksAura.Update(new Point(_gotenks.X, gy - 62), dt, 1.05);

                if (!_buuLaunched)
                {
                    _buu.FlipX = false;
                    _buu.X = _s.Width * 0.78;
                    _buu.Y = gy - 42 + Math.Sin(_t * 5.0) * 10;
                    _buuAura.Update(new Point(_buu.X, _buu.Y - 66), dt, 0.95);
                }
                else
                {
                    // 마지막 폭발에 맞아 빙글빙글 날아가는 마인부우!
                    _buu.X += _buuVx * dt;
                    _buu.Y += _buuVy * dt;
                    _buuVy += 420 * dt;
                    _buu.Rotation += 680 * dt;
                    _buu.Opacity = Math.Max(0, _buu.Opacity - dt * 0.75);
                    _buuAura.Visible = false;
                }

                // 0.55초마다 고스트 4마리 소환
                if (_ghostsSpawned < 4 && _t >= 6.2 + _ghostsSpawned * 0.58)
                {
                    int idx = _ghostsSpawned++;
                    var ga = _s.AddActor(_s.Sprites.Ghost, 0.95, 0.5, 0.5, DbzStage.ZOrb);
                    double startY = gy - 95 - idx * 36;
                    ga.X = _gotenks.X + 62;
                    ga.Y = startY;
                    ga.Play("float");
                    _ghosts.Add(new KamikazeGhost(ga, startY));
                    _s.PlaySfx(SfxKind.Ghost, 0.85);
                    _s.SpawnShockwave(new Point(ga.X, ga.Y), Color.FromRgb(210, 245, 255), 55, 0.24, 3);
                }

                // 고스트들이 통통 튀며 마인부우에게 돌진 → 연쇄 대폭발!
                for (int i = 0; i < _ghosts.Count; i++)
                {
                    var g = _ghosts[i];
                    if (g.Detonated) continue;
                    g.Age += dt;

                    double targetX = _buu.X;
                    double targetY = _buu.Y - 64;
                    double dx = targetX - g.Actor.X;
                    double dy = (targetY + Math.Sin(g.Age * 9 + i * 1.5) * 42) - g.Actor.Y;
                    double dist = Math.Sqrt(dx * dx + dy * dy);
                    double speed = 340 + i * 35;

                    if (dist < 46 || g.Age > 2.8)
                    {
                        g.Detonated = true;
                        _s.Remove(g.Actor.View);

                        bool isFinal = (i == 3);
                        Point bp = new(_buu.X, _buu.Y - 64);
                        _buu.Play("hit");
                        _s.PlaySfx(SfxKind.Explosion, isFinal ? 1.0 : 0.85);
                        _s.SpawnExplosion(bp, isFinal ? 2.2 : 1.45);
                        _s.SpawnFlashOrb(bp, isFinal ? Color.FromRgb(255, 238, 128) : Color.FromRgb(255, 190, 225), isFinal ? 220 : 120, 0.34);
                        _s.SpawnShockwave(bp, isFinal ? Color.FromRgb(255, 215, 64) : Color.FromRgb(255, 130, 195), isFinal ? 350 : 190, 0.45, isFinal ? 9 : 6);
                        _s.RequestHitstop(BattleConfig.HitstopSeconds * (isFinal ? 1.7 : 1.0));

                        if (isFinal)
                        {
                            _buuLaunched = true;
                            _buuVx = 480;
                            _buuVy = -380;
                        }
                    }
                    else
                    {
                        g.Actor.X += (dx / dist) * speed * dt;
                        g.Actor.Y += (dy / dist) * speed * dt;
                        g.Actor.Rotation = Math.Sin(g.Age * 10) * 14;
                        g.Actor.Update(dt);
                        g.Actor.Sync();
                    }
                }
            }
            // Phase 4 (13.4~16.0s): 오천크스 승리 포즈
            else
            {
                _gotenks.Play("cheer");
                _gotenksAura.Visible = _t < 15.0;
                _gotenksAura.Update(new Point(_gotenks.X, gy - 62), dt, 0.9);
                _buu.Visible = false;
            }

            SyncAll(dt);
        }

        private void SyncAll(double dt)
        {
            _gotenks.Update(dt); _gotenks.Sync();
            _buu.Update(dt); _buu.Sync();
        }
    }
}
