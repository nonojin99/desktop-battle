using System;
using System.Windows;
using CloudWhaleBattle.Engine;

namespace CloudWhaleBattle.Battle
{
    public enum WhaleState { Entering, Battling, Dissolving, Gone }

    /// <summary>
    /// 구름고래. 오른쪽 밖에서 헤엄쳐 들어와 화면 위쪽에 머물고,
    /// 등의 비늘 세 개가 모두 떨어지면 구름으로 흩어집니다.
    /// </summary>
    public sealed class Whale
    {
        // 고래 프레임 안에서의 위치(0~1 비율). 실제 그림으로 바꾸면 여기만 맞춰 주세요.
        private static readonly Point[] ScaleSpots = { new(0.354, 0.258), new(0.510, 0.217), new(0.667, 0.258) };
        private static readonly Point[] HookSpots = { new(0.375, 0.817), new(0.521, 0.842), new(0.667, 0.817) };

        private readonly Stage _stage;
        private readonly Actor _body;
        private readonly Actor?[] _scales;
        private readonly double _battleX;
        private double _time, _baseY, _fadeTime;

        public WhaleState State { get; private set; } = WhaleState.Entering;
        public double X => _body.X;
        public double Y => _body.Y;
        public double Width => _body.Width;
        public int ScalesLeft { get; private set; }

        public Whale(Stage stage)
        {
            _stage = stage;
            _body = stage.AddActor(stage.Sprites.Whale, BattleConfig.WhaleScale, 0.5, 0.5, Stage.ZWhale);
            _body.Play("swim");
            _body.X = stage.Width + _body.Width * 0.6;
            _baseY = _body.Height * 0.5 + 24;
            _body.Y = _baseY;
            _battleX = stage.Width * 0.62;

            _scales = new Actor?[ScaleSpots.Length];
            for (int i = 0; i < _scales.Length; i++)
            {
                var scale = stage.AddActor(stage.Sprites.Scale, BattleConfig.WhaleScale, 0.5, 0.5, Stage.ZScale);
                scale.Play("glow");
                _scales[i] = scale;
            }
            ScalesLeft = _scales.Length;
            Update(0);
        }

        /// <summary>전투 위치에 도착했을 때 고래 중심 X (기사 배치용).</summary>
        public double BattleX => _battleX;

        /// <summary>고래 프레임 안의 비율 좌표 → 화면 좌표. 기울기와 흔들림을 따라갑니다.</summary>
        public Point ToScreen(Point local)
        {
            double dx = (local.X - 0.5) * _body.Width;
            double dy = (local.Y - 0.5) * _body.Height;
            double r = _body.Rotation * Math.PI / 180;
            return new Point(_body.X + dx * Math.Cos(r) - dy * Math.Sin(r),
                             _body.Y + dx * Math.Sin(r) + dy * Math.Cos(r));
        }

        public Point ScaleLocal(int i) => ScaleSpots[i];
        public Point HookLocal(int i) => HookSpots[i];
        public Point ScalePoint(int i) => ToScreen(ScaleSpots[i]);
        public Point HookPoint(int i) => ToScreen(HookSpots[i]);
        public double Rotation => _body.Rotation;

        public void Update(double dt)
        {
            _time += dt;
            switch (State)
            {
                case WhaleState.Entering:
                    _body.X -= BattleConfig.WhaleEnterSpeed * dt;
                    if (_body.X <= _battleX) { _body.X = _battleX; State = WhaleState.Battling; }
                    break;
                case WhaleState.Battling:
                    _body.X = Math.Max(_stage.Width * 0.3, _body.X - BattleConfig.WhaleDriftSpeed * dt);
                    break;
                case WhaleState.Dissolving:
                    if (_body.Finished)
                    {
                        _fadeTime += dt;
                        _body.Opacity = 1 - _fadeTime / 0.6;
                        if (_fadeTime >= 0.6) { State = WhaleState.Gone; _stage.Remove(_body.View); return; }
                    }
                    break;
                case WhaleState.Gone:
                    return;
            }

            _body.Y = _baseY + Math.Sin(_time * 1.1) * 10;
            _body.Rotation = Math.Cos(_time * 1.1) * 2.5;
            if (_body.Playing == "hit" && _body.Finished) _body.Play("swim");
            _body.Update(dt);
            _body.Sync();

            for (int i = 0; i < _scales.Length; i++)
            {
                var s = _scales[i];
                if (s == null) continue;
                Point p = ScalePoint(i);
                s.X = p.X; s.Y = p.Y; s.Rotation = _body.Rotation;
                s.Update(dt);
                s.Sync();
            }
        }

        /// <summary>기사가 지렛대를 걸면 비늘이 덜컹거리기 시작.</summary>
        public void LoosenScale(int i) => _scales[i]?.Play("loose");

        /// <summary>비늘이 떨어져 나감: 빙글빙글 떨어지는 비늘 + 반짝임 + 고래 움찔.</summary>
        public void PopScale(int i)
        {
            var s = _scales[i];
            if (s == null) return;
            Point at = new(s.X, s.Y);
            _stage.Remove(s.View);
            _scales[i] = null;
            ScalesLeft--;

            var fx = _stage.Spawn(_stage.Sprites.Scale, "glow", at, BattleConfig.WhaleScale, life: 2.2);
            fx.Vx = _stage.Rng.Next(-90, 91);
            fx.Vy = -260;
            fx.Gravity = 520;
            fx.Spin = 540;
            _stage.Sparks(at, 6);
            _body.Play("hit", restart: true);
        }

        /// <summary>마지막 비늘이 떨어진 뒤: 고래가 구름으로 흩어집니다.</summary>
        public void StartDissolve()
        {
            if (State == WhaleState.Dissolving || State == WhaleState.Gone) return;
            State = WhaleState.Dissolving;
            _body.Play("dissolve", restart: true);
            for (int i = 0; i < 12; i++)
            {
                var local = new Point(0.15 + _stage.Rng.NextDouble() * 0.7, 0.25 + _stage.Rng.NextDouble() * 0.5);
                Point p = ToScreen(local);
                _stage.CloudPuff(p, 0.8 + _stage.Rng.NextDouble() * 0.8,
                                 (local.X - 0.5) * 120, -15 - _stage.Rng.Next(30));
            }
        }
    }
}
