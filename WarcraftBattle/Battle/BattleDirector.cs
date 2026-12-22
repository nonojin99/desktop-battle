using System;
using System.Windows.Controls;
using System.Windows.Media;
using WarcraftBattle.Engine;

namespace WarcraftBattle.Battle
{
    internal interface IBattleScene
    {
        bool Finished { get; }
        void Update(double dt);
    }

    /// <summary>
    /// 워크래프트 3대 명장면 전투 감독.
    /// AutoCycle: 오닉시아의 둥지 → 데스윙 대격변 → 일리단 vs 실바나스 무한 순환.
    /// </summary>
    public sealed class BattleDirector
    {
        private readonly WarcraftStage _stage;
        private BattleMode _mode;
        private int _cycleIndex;
        private IBattleScene? _scene;
        private double _intermission;

        public BattleMode Mode => _mode;

        public BattleDirector(Canvas canvas, SpriteLibrary sprites, double width, double height, AudioEngine? audio, BattleMode initialMode)
        {
            _stage = new WarcraftStage(canvas, sprites, width, height, audio);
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
                BattleMode.OnyxiaRaid => new OnyxiaRaidScene(_stage),
                BattleMode.DeathwingCataclysm => new DeathwingCataclysmScene(_stage),
                _ => new IllidanVsSylvanasScene(_stage),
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
    // SCENE 1: 오닉시아의 둥지 — 깊은 숨결 (Onyxia vs Illidan & Sylvanas)
    // ═══════════════════════════════════════════════════════════════════════════
    internal sealed class OnyxiaRaidScene : IBattleScene
    {
        private readonly WarcraftStage _s;
        private readonly Actor _onyxia, _illidan, _sylvanas;
        private readonly AuraVisual _onyxAura, _felAura;
        private readonly EnergyBeam _breath;
        private double _t, _fxTimer;
        private bool _introBanner, _breathBanner, _breathSfx, _counterBanner, _finaleBoom;

        public bool Finished => _t >= 18.5;

        public OnyxiaRaidScene(WarcraftStage stage)
        {
            _s = stage;
            double gy = stage.GroundY;

            _onyxia = stage.AddActor(stage.Sprites.Onyxia, BattleConfig.DragonScale, 0.5, 0.85, WarcraftStage.ZActor + 2);
            _illidan = stage.AddActor(stage.Sprites.Illidan, BattleConfig.HeroScale, 0.5, 132.0 / 144.0, WarcraftStage.ZActor + 1);
            _sylvanas = stage.AddActor(stage.Sprites.Sylvanas, BattleConfig.HeroScale, 0.5, 132.0 / 144.0, WarcraftStage.ZActor);

            _onyxia.X = stage.Width * 0.78; _onyxia.Y = gy - 160; _onyxia.FlipX = true; _onyxia.Play("idle");
            _illidan.X = stage.Width * 0.26; _illidan.Y = gy; _illidan.FlipX = false; _illidan.Play("idle");
            _sylvanas.X = stage.Width * 0.14; _sylvanas.Y = gy; _sylvanas.FlipX = false; _sylvanas.Play("idle");

            _onyxAura = stage.CreateAura(Color.FromRgb(255, 118, 32), Color.FromRgb(255, 224, 96));
            _felAura = stage.CreateAura(Color.FromRgb(64, 255, 92), Color.FromRgb(190, 255, 145));
            _breath = stage.CreateBeam(Color.FromRgb(220, 48, 12), Color.FromRgb(255, 146, 28), Color.FromRgb(255, 248, 195));
        }

        public void Update(double dt)
        {
            _t += dt;
            _fxTimer += dt;
            double w = _s.Width, gy = _s.GroundY;

            if (!_introBanner)
            {
                _introBanner = true;
                _s.ShowBanner("오닉시아의 둥지 — 레이드 개시!", Color.FromRgb(255, 140, 42), Color.FromRgb(255, 232, 168), 3.0);
                _s.PlaySfx(SfxKind.DragonRoar, 0.9);
            }

            if (_t < 4.5)
            {
                // Phase 1: Onyxia circles overhead while Illidan dashes & Sylvanas fires arrows
                double u = _t / 4.5;
                _onyxia.X = w * (0.76 - 0.10 * Math.Sin(u * Math.PI * 2));
                _onyxia.Y = gy - 185 - Math.Sin(_t * 2.6) * 28;
                _onyxia.Play("idle");
                _onyxAura.Sync(_onyxia.X, _onyxia.Y - 60, 88, 0.35, _t * 6);

                _illidan.X = w * (0.28 + 0.34 * Math.Abs(Math.Sin(_t * 2.2)));
                _illidan.Y = gy - 70 - Math.Sin(_t * 4.4) * 55;
                _illidan.Play("attack");
                _sylvanas.Play("attack");

                if (_fxTimer >= 0.36)
                {
                    _fxTimer = 0;
                    _s.SpawnDarkArrow(_sylvanas.X + 42, _sylvanas.Y - 68, _onyxia.X - 24, _onyxia.Y - 70, 0.30);
                    _s.PlaySfx(SfxKind.DarkArrow, 0.45);
                    if (Math.Abs(_illidan.X - _onyxia.X) < 160)
                    {
                        _s.SpawnSpriteBurst(_s.Sprites.FelSlash, "slash", _onyxia.X - 45, _onyxia.Y - 58, 1.0);
                        _s.PlaySfx(SfxKind.FelSlash, 0.6);
                    }
                }
            }
            else if (_t < 7.2)
            {
                // Phase 2: Deep Breath inhale telegraph!
                double u = (_t - 4.5) / 2.7;
                if (!_breathBanner)
                {
                    _breathBanner = true;
                    _s.ShowBanner("오닉시아가 깊은 숨을 들이쉽니다!", Color.FromRgb(255, 68, 24), Color.FromRgb(255, 210, 120), 2.8);
                    _s.PlaySfx(SfxKind.DragonRoar, 1.0);
                }
                _onyxia.X = Lerp(_onyxia.X, w * 0.80, dt * 3.0);
                _onyxia.Y = Lerp(_onyxia.Y, gy - 250, dt * 2.5);
                _onyxia.Play("charge");
                _onyxAura.Sync(_onyxia.X - 26, _onyxia.Y - 82, 110 + u * 35, 0.72, _t * 14);
                _illidan.X = Lerp(_illidan.X, w * 0.24, dt * 3.5);
                _illidan.Y = Lerp(_illidan.Y, gy, dt * 3.5);
                _illidan.Play("charge");
                _sylvanas.Play("charge");
            }
            else if (_t < 12.6)
            {
                // Phase 3: Sweeping diagonal Deep Breath inferno!
                double u = (_t - 7.2) / 5.4;
                if (!_breathSfx)
                {
                    _breathSfx = true;
                    _s.PlaySfx(SfxKind.FireBreath, 1.0);
                    _s.ScreenFlash(Color.FromRgb(255, 118, 28), 0.24, 0.30);
                }
                _onyxia.X = w * (0.82 - u * 0.50);
                _onyxia.Y = gy - 260 + Math.Sin(_t * 5.0) * 14;
                _onyxia.FlipX = true;
                _onyxia.Play("beam");

                double mouthX = _onyxia.X - 62;
                double mouthY = _onyxia.Y - 72;
                double targetX = Math.Max(40, mouthX - 420);
                double targetY = gy - 12;
                _breath.Set(mouthX, mouthY, targetX, targetY, 62 + Math.Sin(_t * 28) * 10, 0.95);
                _onyxAura.Sync(mouthX, mouthY, 72, 0.85, _t * 18);

                _illidan.X = w * (0.14 + Math.Sin(u * Math.PI) * 0.14);
                _illidan.Play("idle");
                _sylvanas.X = w * 0.08;
                _sylvanas.Play("idle");

                if (_fxTimer >= 0.16)
                {
                    _fxTimer = 0;
                    double rx = targetX + (mouthX - targetX) * (0.15 + ((_t * 3.1) % 0.8));
                    _s.SpawnSpriteBurst(_s.Sprites.FireBurst, "boom", rx, gy - 24, 1.15);
                    _s.SpawnFireball(mouthX, mouthY, Math.Max(40, rx - 40), gy - 8, 0.34, 24);
                }
            }
            else
            {
                // Phase 4: Counterstrike! Illidan Metamorphosis glaives + Sylvanas dark arrow barrage
                _breath.Hide();
                double u = (_t - 12.6) / 5.9;
                if (!_counterBanner)
                {
                    _counterBanner = true;
                    _s.ShowBanner("너는 아직 준비가 안 됐다! — 반격 총공세", Color.FromRgb(57, 255, 20), Color.FromRgb(205, 255, 190), 2.8);
                    _s.PlaySfx(SfxKind.FelBeam, 0.85);
                }
                _onyxia.X = Lerp(_onyxia.X, w * 0.72, dt * 2.2);
                _onyxia.Y = Lerp(_onyxia.Y, gy - 150, dt * 2.2);
                _onyxia.Play("idle");
                _onyxAura.Hide();

                _illidan.X = Lerp(_illidan.X, _onyxia.X - 115, dt * 4.5);
                _illidan.Y = Lerp(_illidan.Y, _onyxia.Y + 12, dt * 4.5);
                _illidan.Play("attack");
                _felAura.Sync(_illidan.X, _illidan.Y - 62, 85, 0.78, _t * 15);
                _sylvanas.Play("beam");

                if (_fxTimer >= 0.18)
                {
                    _fxTimer = 0;
                    _s.SpawnAfterimage(_illidan, Color.FromRgb(57, 255, 20), 0.25);
                    _s.SpawnSpriteBurst(_s.Sprites.FelSlash, "slash", _onyxia.X - 40, _onyxia.Y - 65, 1.35, _t * 140);
                    _s.SpawnDarkArrow(_sylvanas.X + 46, _sylvanas.Y - 78, _onyxia.X - 20, _onyxia.Y - 58, 0.26);
                    _s.PlaySfx(SfxKind.FelSlash, 0.52);
                }

                if (u > 0.65 && !_finaleBoom)
                {
                    _finaleBoom = true;
                    _s.Hitstop(0.08);
                    _s.ScreenFlash(Color.FromRgb(120, 255, 140), 0.26, 0.26);
                    _s.SpawnShockwave(_onyxia.X - 20, _onyxia.Y - 65, Color.FromRgb(57, 255, 20), 25, 230, 8, 0.55);
                    _s.SpawnSpriteBurst(_s.Sprites.FireBurst, "boom", _onyxia.X - 18, _onyxia.Y - 65, 1.9);
                    _s.PlaySfx(SfxKind.Impact, 1.0);
                    _s.PlaySfx(SfxKind.BansheeWail, 0.85);
                }
            }
        }

        private static double Lerp(double a, double b, double t) => a + (b - a) * Math.Clamp(t, 0, 1);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // SCENE 2: 대격변 — 데스윙 강림 (Deathwing Cataclysm vs Fel Beam & Volley)
    // ═══════════════════════════════════════════════════════════════════════════
    internal sealed class DeathwingCataclysmScene : IBattleScene
    {
        private readonly WarcraftStage _s;
        private readonly Actor _deathwing, _illidan, _sylvanas;
        private readonly AuraVisual _dwAura, _felAura;
        private readonly EnergyBeam _magmaBeam, _felBeam;
        private double _t, _fxTimer;
        private bool _introBanner, _shattered, _clashStarted, _finale;

        public bool Finished => _t >= 18.8;

        public DeathwingCataclysmScene(WarcraftStage stage)
        {
            _s = stage;
            double gy = stage.GroundY;

            _deathwing = stage.AddActor(stage.Sprites.Deathwing, BattleConfig.DragonScale * 1.08, 0.5, 0.86, WarcraftStage.ZActor + 2);
            _illidan = stage.AddActor(stage.Sprites.Illidan, BattleConfig.HeroScale, 0.5, 132.0 / 144.0, WarcraftStage.ZActor + 1);
            _sylvanas = stage.AddActor(stage.Sprites.Sylvanas, BattleConfig.HeroScale, 0.5, 132.0 / 144.0, WarcraftStage.ZActor);

            _deathwing.X = stage.Width * 0.78; _deathwing.Y = gy - 260; _deathwing.FlipX = true; _deathwing.Play("idle");
            _illidan.X = stage.Width * 0.22; _illidan.Y = gy - 20; _illidan.FlipX = false; _illidan.Play("idle");
            _sylvanas.X = stage.Width * 0.12; _sylvanas.Y = gy; _sylvanas.FlipX = false; _sylvanas.Play("idle");

            _dwAura = stage.CreateAura(Color.FromRgb(255, 92, 16), Color.FromRgb(255, 218, 72));
            _felAura = stage.CreateAura(Color.FromRgb(57, 255, 20), Color.FromRgb(185, 255, 128));
            _magmaBeam = stage.CreateBeam(Color.FromRgb(210, 32, 8), Color.FromRgb(255, 128, 16), Color.FromRgb(255, 244, 175));
            _felBeam = stage.CreateBeam(Color.FromRgb(24, 168, 48), Color.FromRgb(72, 255, 98), Color.FromRgb(225, 255, 210));
        }

        public void Update(double dt)
        {
            _t += dt;
            _fxTimer += dt;
            double w = _s.Width, gy = _s.GroundY;

            if (!_introBanner)
            {
                _introBanner = true;
                _s.ShowBanner("대격변 — 데스윙 강림!", Color.FromRgb(255, 104, 16), Color.FromRgb(255, 216, 132), 3.0);
                _s.PlaySfx(SfxKind.DragonRoar, 1.0);
            }

            if (_t < 4.8)
            {
                // Phase 1: Descent slam shattering the taskbar edge with molten fissures
                double u = _t / 4.8;
                _deathwing.X = w * (0.78 - 0.10 * u);
                _deathwing.Y = gy - 260 + u * 235;
                _deathwing.Play(u < 0.72 ? "attack" : "charge");
                _dwAura.Sync(_deathwing.X, _deathwing.Y - 72, 105, 0.55, _t * 9);

                if (u >= 0.70 && !_shattered)
                {
                    _shattered = true;
                    _s.Hitstop(0.08);
                    _s.ScreenFlash(Color.FromRgb(255, 92, 16), 0.30, 0.30);
                    _s.PlaySfx(SfxKind.Cataclysm, 1.0);
                    _s.SpawnShockwave(_deathwing.X, gy - 8, Color.FromRgb(255, 138, 32), 20, 320, 9, 0.65);
                    for (int k = 0; k < 5; k++)
                    {
                        double x0 = w * (0.12 + k * 0.17);
                        _s.SpawnLavaCrack(x0, gy - 2, x0 + (k % 2 == 0 ? 110 : -110), gy - 55 - (k % 3) * 28, 8.5);
                        _s.SpawnSpriteBurst(_s.Sprites.MagmaCrack, "erupt", x0 + 40, gy - 56, 1.25);
                    }
                }
            }
            else if (_t < 13.5)
            {
                // Phase 2: Full-screen Molten Breath vs Illidan Fel Eye-Beam clash!
                double u = (_t - 4.8) / 8.7;
                if (!_clashStarted)
                {
                    _clashStarted = true;
                    _s.ShowBanner("용암 브레스 vs 지옥 안광 빔 격돌!", Color.FromRgb(255, 186, 48), Color.FromRgb(255, 245, 188), 2.8);
                    _s.PlaySfx(SfxKind.FireBreath, 0.95);
                    _s.PlaySfx(SfxKind.FelBeam, 0.95);
                }

                _deathwing.X = w * 0.76;
                _deathwing.Y = gy - 22;
                _deathwing.Play("beam");
                _illidan.X = w * 0.24;
                _illidan.Y = gy - 55;
                _illidan.Play("beam");
                _sylvanas.Play("beam");

                double dwMouthX = _deathwing.X - 68;
                double dwMouthY = _deathwing.Y - 92;
                double ilEyeX = _illidan.X + 36;
                double ilEyeY = _illidan.Y - 82;

                // Push beam clash midpoint back and forth before heroes push through!
                double midRatio = 0.44 + Math.Sin(u * Math.PI * 3.0) * 0.08 + u * 0.24;
                double midX = ilEyeX + (dwMouthX - ilEyeX) * midRatio;
                double midY = ilEyeY + (dwMouthY - ilEyeY) * midRatio;

                double pulse = Math.Sin(_t * 32) * 8;
                _magmaBeam.Set(dwMouthX, dwMouthY, midX, midY, 54 + pulse, 0.96);
                _felBeam.Set(ilEyeX, ilEyeY, midX, midY, 48 - pulse * 0.6, 0.96);
                _dwAura.Sync(_deathwing.X - 18, _deathwing.Y - 80, 120, 0.78, _t * 15);
                _felAura.Sync(_illidan.X, _illidan.Y - 68, 92, 0.85, _t * 16);

                if (_fxTimer >= 0.14)
                {
                    _fxTimer = 0;
                    _s.SpawnSpriteBurst(_s.Sprites.FireBurst, "boom", midX, midY, 1.15);
                    _s.SpawnDarkArrow(_sylvanas.X + 44, _sylvanas.Y - 76, midX, midY, 0.24);
                    if ((int)(_t * 10) % 5 == 0)
                    {
                        _s.SpawnSpriteBurst(_s.Sprites.MagmaCrack, "erupt", w * (0.2 + (_t * 0.37) % 0.65), gy - 54, 1.15);
                    }
                }
            }
            else
            {
                // Phase 3: Cataclysmic detonation finish!
                _magmaBeam.Hide();
                _felBeam.Hide();
                if (!_finale)
                {
                    _finale = true;
                    _s.Hitstop(0.10);
                    _s.ScreenFlash(Color.FromRgb(255, 198, 72), 0.30, 0.34);
                    _s.PlaySfx(SfxKind.Cataclysm, 1.0);
                    _s.SpawnShockwave(_deathwing.X - 24, _deathwing.Y - 82, Color.FromRgb(255, 168, 42), 30, 360, 10, 0.68);
                    _s.SpawnSpriteBurst(_s.Sprites.FireBurst, "boom", _deathwing.X - 20, _deathwing.Y - 82, 2.3);
                    _s.SpawnSpriteBurst(_s.Sprites.MagmaCrack, "erupt", _deathwing.X - 10, gy - 68, 1.7);
                    _s.SpawnSpriteBurst(_s.Sprites.FelSlash, "slash", _deathwing.X - 40, _deathwing.Y - 74, 1.6);
                    _s.ShowBanner("대격변 저지 — 아제로스 수호 완료!", Color.FromRgb(255, 212, 82), Color.FromRgb(255, 248, 210), 3.0);
                }
                _deathwing.Y -= dt * 38;
                _deathwing.Opacity = Math.Max(0.15, _deathwing.Opacity - dt * 0.18);
                _dwAura.Hide();
                _felAura.Sync(_illidan.X, _illidan.Y - 68, 76, 0.45, _t * 8);
                _illidan.Play("idle");
                _sylvanas.Play("idle");
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // SCENE 3: 어둠의 대결 — 일리단 vs 실바나스
    // ═══════════════════════════════════════════════════════════════════════════
    internal sealed class IllidanVsSylvanasScene : IBattleScene
    {
        private readonly WarcraftStage _s;
        private readonly Actor _illidan, _sylvanas;
        private readonly AuraVisual _felAura, _bansheeAura;
        private readonly EnergyBeam _felBeam;
        private double _t, _fxTimer;
        private bool _intro, _volleyBanner, _beamBanner, _finale;

        public bool Finished => _t >= 17.5;

        public IllidanVsSylvanasScene(WarcraftStage stage)
        {
            _s = stage;
            double gy = stage.GroundY;

            _illidan = stage.AddActor(stage.Sprites.Illidan, BattleConfig.HeroScale * 1.08, 0.5, 132.0 / 144.0, WarcraftStage.ZActor + 1);
            _sylvanas = stage.AddActor(stage.Sprites.Sylvanas, BattleConfig.HeroScale * 1.08, 0.5, 132.0 / 144.0, WarcraftStage.ZActor);

            _illidan.X = stage.Width * 0.24; _illidan.Y = gy; _illidan.FlipX = false; _illidan.Play("idle");
            _sylvanas.X = stage.Width * 0.76; _sylvanas.Y = gy; _sylvanas.FlipX = true; _sylvanas.Play("idle");

            _felAura = stage.CreateAura(Color.FromRgb(57, 255, 20), Color.FromRgb(190, 255, 145));
            _bansheeAura = stage.CreateAura(Color.FromRgb(168, 92, 255), Color.FromRgb(92, 240, 214));
            _felBeam = stage.CreateBeam(Color.FromRgb(20, 175, 44), Color.FromRgb(78, 255, 102), Color.FromRgb(230, 255, 220));
        }

        public void Update(double dt)
        {
            _t += dt;
            _fxTimer += dt;
            double w = _s.Width, gy = _s.GroundY;

            if (!_intro)
            {
                _intro = true;
                _s.ShowBanner("어둠의 대결 — 일리단 vs 실바나스", Color.FromRgb(178, 128, 255), Color.FromRgb(236, 220, 255), 2.8);
                _s.PlaySfx(SfxKind.FelSlash, 0.8);
            }

            if (_t < 5.8)
            {
                // Phase 1: High-speed aerial warglaive vs banshee-mist clash
                double swing = Math.Sin(_t * 2.4);
                _illidan.X = w * (0.48 + swing * 0.28);
                _illidan.Y = gy - 85 - Math.Abs(Math.Sin(_t * 3.1)) * 90;
                _illidan.FlipX = swing > 0.15;
                _illidan.Play("attack");
                _felAura.Sync(_illidan.X, _illidan.Y - 68, 74, 0.55, _t * 14);

                _sylvanas.X = w * (0.52 - swing * 0.28);
                _sylvanas.Y = gy - 55 - Math.Abs(Math.Cos(_t * 2.7)) * 75;
                _sylvanas.FlipX = _sylvanas.X > _illidan.X;
                _sylvanas.Play("attack");
                _bansheeAura.Sync(_sylvanas.X, _sylvanas.Y - 68, 70, 0.55, _t * 12);

                if (_fxTimer >= 0.20)
                {
                    _fxTimer = 0;
                    _s.SpawnAfterimage(_illidan, Color.FromRgb(57, 255, 20), 0.24);
                    _s.SpawnAfterimage(_sylvanas, Color.FromRgb(168, 92, 255), 0.24);
                    double mx = (_illidan.X + _sylvanas.X) * 0.5;
                    double my = (_illidan.Y + _sylvanas.Y) * 0.5 - 64;
                    if (Math.Abs(_illidan.X - _sylvanas.X) < 170)
                    {
                        _s.SpawnSpriteBurst(_s.Sprites.FelSlash, "slash", mx, my, 1.15, _t * 95);
                        _s.SpawnSlashArcLine(mx, my, Color.FromRgb(110, 255, 130), 68);
                        _s.PlaySfx(SfxKind.FelSlash, 0.55);
                    }
                    else
                    {
                        _s.SpawnDarkArrow(_sylvanas.X, _sylvanas.Y - 72, _illidan.X, _illidan.Y - 64, 0.26);
                        _s.PlaySfx(SfxKind.DarkArrow, 0.48);
                    }
                }
            }
            else if (_t < 11.2)
            {
                // Phase 2: Sylvanas Banshee Wail & sky-filling Dark Arrow Volley!
                if (!_volleyBanner)
                {
                    _volleyBanner = true;
                    _s.ShowBanner("실바나스 — 어둠의 화살 비 & 밴시의 통곡!", Color.FromRgb(178, 96, 255), Color.FromRgb(220, 248, 255), 2.8);
                    _s.PlaySfx(SfxKind.BansheeWail, 0.95);
                    _s.SpawnShockwave(_sylvanas.X, _sylvanas.Y - 72, Color.FromRgb(186, 112, 255), 22, 290, 7, 0.6);
                }
                _sylvanas.X = Lerp(_sylvanas.X, w * 0.80, dt * 3.5);
                _sylvanas.Y = Lerp(_sylvanas.Y, gy - 110, dt * 3.0);
                _sylvanas.FlipX = true;
                _sylvanas.Play("beam");
                _bansheeAura.Sync(_sylvanas.X, _sylvanas.Y - 68, 96, 0.82, _t * 16);

                _illidan.X = Lerp(_illidan.X, w * 0.25, dt * 2.8);
                _illidan.Y = Lerp(_illidan.Y, gy, dt * 3.0);
                _illidan.FlipX = false;
                _illidan.Play("charge");
                _felAura.Sync(_illidan.X, _illidan.Y - 68, 88, 0.72, _t * 18);

                if (_fxTimer >= 0.14)
                {
                    _fxTimer = 0;
                    double rx = _illidan.X + (((_t * 370) % 240) - 120);
                    _s.SpawnDarkArrow(rx + 180, 20, rx, gy - 18, 0.34);
                    _s.PlaySfx(SfxKind.DarkArrow, 0.42);
                }
            }
            else
            {
                // Phase 3: Illidan Metamorphosis Fel Eye-Beam counter!
                double u = (_t - 11.2) / 6.3;
                if (!_beamBanner)
                {
                    _beamBanner = true;
                    _s.ShowBanner("일리단 — 탈태 지옥 안광!", Color.FromRgb(57, 255, 20), Color.FromRgb(210, 255, 195), 2.8);
                    _s.PlaySfx(SfxKind.FelBeam, 1.0);
                    _s.ScreenFlash(Color.FromRgb(64, 255, 92), 0.24, 0.24);
                }

                _illidan.X = w * 0.24; _illidan.Y = gy - 28; _illidan.FlipX = false; _illidan.Play("beam");
                _sylvanas.X = w * 0.78; _sylvanas.Y = gy - 42; _sylvanas.FlipX = true; _sylvanas.Play("charge");
                _felAura.Sync(_illidan.X, _illidan.Y - 68, 108, 0.88, _t * 20);
                _bansheeAura.Sync(_sylvanas.X, _sylvanas.Y - 68, 84, 0.65, _t * 14);

                if (u < 0.72)
                {
                    _felBeam.Set(_illidan.X + 38, _illidan.Y - 82, _sylvanas.X - 18, _sylvanas.Y - 72, 48 + Math.Sin(_t * 34) * 8, 0.96);
                    if (_fxTimer >= 0.16)
                    {
                        _fxTimer = 0;
                        _s.SpawnSpriteBurst(_s.Sprites.FelSlash, "slash", _sylvanas.X - 24, _sylvanas.Y - 70, 1.1, _t * 120);
                    }
                }
                else
                {
                    _felBeam.Hide();
                    if (!_finale)
                    {
                        _finale = true;
                        _s.Hitstop(0.08);
                        _s.ScreenFlash(Color.FromRgb(140, 255, 165), 0.26, 0.26);
                        _s.PlaySfx(SfxKind.Impact, 1.0);
                        _s.SpawnShockwave(_sylvanas.X, _sylvanas.Y - 70, Color.FromRgb(186, 112, 255), 25, 260, 8, 0.6);
                        _s.SpawnSpriteBurst(_s.Sprites.DarkVolley, "impact", _sylvanas.X, _sylvanas.Y - 70, 2.0);
                        _s.SpawnSpriteBurst(_s.Sprites.FelSlash, "slash", _sylvanas.X, _sylvanas.Y - 70, 1.8);
                    }
                }
            }
        }

        private static double Lerp(double a, double b, double t) => a + (b - a) * Math.Clamp(t, 0, 1);
    }
}
