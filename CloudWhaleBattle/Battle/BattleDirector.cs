using System.Collections.Generic;
using System.Windows.Controls;
using CloudWhaleBattle.Engine;

namespace CloudWhaleBattle.Battle
{
    /// <summary>
    /// 전투 진행표.
    /// 고래 입장 → 기사들이 차례로 닻줄 발사 → 비늘 3개 제거 → 고래가 구름으로 흩어짐 → 환호 → 잠시 뒤 다시.
    /// </summary>
    public sealed class BattleDirector
    {
        private readonly Stage _stage;
        private Whale _whale = null!;
        private readonly List<Knight> _knights = new();
        private double _battleTime, _dissolveDelay, _restartTimer;
        private bool _dissolveQueued;

        public BattleDirector(Canvas canvas, SpriteLibrary sprites, double width, double height)
        {
            _stage = new Stage(canvas, sprites, width, height);
            Reset();
        }

        public void Reset()
        {
            _stage.Clear();
            _knights.Clear();
            _battleTime = _restartTimer = 0;
            _dissolveQueued = false;

            _whale = new Whale(_stage);
            // 기사들은 처음부터 작업 표시줄 위, 고래가 멈출 자리 아래에 흩어져 서 있어요.
            double[] offsets = { -170, 10, 190 };
            for (int i = 0; i < BattleConfig.KnightCount; i++)
            {
                double x = _whale.BattleX + offsets[i % offsets.Length] + 40 * (i / offsets.Length);
                _knights.Add(new Knight(_stage, _whale, i % 3, System.Math.Clamp(x, 30, _stage.Width - 30)));
            }
        }

        public void Update(double dt)
        {
            _whale.Update(dt);

            if (_whale.State == WhaleState.Battling)
            {
                _battleTime += dt;
                for (int i = 0; i < _knights.Count; i++)
                    if (_battleTime >= 0.6 + i * BattleConfig.KnightStagger) _knights[i].Go();
            }

            foreach (var k in _knights) k.Update(dt);

            if (_whale.ScalesLeft == 0 && !_dissolveQueued)
            {
                _dissolveQueued = true;
                _dissolveDelay = 0.7; // 마지막 비늘이 떨어지는 걸 잠깐 보여 주고
            }
            if (_dissolveQueued && _whale.State == WhaleState.Battling)
            {
                _dissolveDelay -= dt;
                if (_dissolveDelay <= 0)
                {
                    _whale.StartDissolve();
                    foreach (var k in _knights) k.Cheer();
                }
            }

            if (_whale.State == WhaleState.Gone && BattleConfig.RestartDelay > 0)
            {
                _restartTimer += dt;
                if (_restartTimer >= BattleConfig.RestartDelay) Reset();
            }

            _stage.UpdateEffects(dt);
        }
    }
}
