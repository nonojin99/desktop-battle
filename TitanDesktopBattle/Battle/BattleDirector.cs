using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using TitanDesktopBattle.Engine;

namespace TitanDesktopBattle.Battle
{
    /// <summary>
    /// 진격의 거인 전투 연출 감독:
    /// 거인 작업표시줄 행진 입장 → 포효 → 조사병단 3인(에렌·미카사·리바이 병장) 차례로 입체기동 합동 목덜미 참격
    /// → 거인 무릎 꿇고 붕괴 & 하얀 증기 증발 → 조사병단 "심장을 바쳐라" 경례 → 잠시 후 다음 거인 등장.
    /// </summary>
    public sealed class BattleDirector
    {
        private readonly Stage _stage;
        private Titan _titan = null!;
        private readonly List<Scout> _scouts = new();
        private double _battleTime, _restartTimer;
        private bool _saluteTriggered;
        private int _round;

        public BattleDirector(Canvas canvas, SpriteLibrary sprites, double width, double height, Func<IReadOnlyList<Point>>? windowAnchorProvider = null, AudioEngine? audio = null)
        {
            _stage = new Stage(canvas, sprites, width, height, windowAnchorProvider, audio);
            Reset();
        }

        public void Reset()
        {
            _stage.Clear();
            _scouts.Clear();
            _battleTime = 0;
            _restartTimer = 0;
            _saluteTriggered = false;

            // 판마다 거인이 오른쪽 / 왼쪽에서 번갈아 등장해 지루하지 않게 연출
            bool enterFromLeft = (_round % 2) == 1;
            _round++;

            _titan = new Titan(_stage, enterFromLeft);

            // 조사병단 3인(에렌, 미카사, 리바이 병장)을 작업 표시줄 위 거인 양옆에 배치
            double frontSign = enterFromLeft ? 1 : -1;
            double[] offsets = { frontSign * 260, -frontSign * 220, frontSign * 360 };

            for (int i = 0; i < 3; i++)
            {
                double x = Math.Clamp(_titan.BattleX + offsets[i], 55, _stage.Width - 55);
                _scouts.Add(new Scout(_stage, _titan, i, x));
            }
        }

        public void Update(double dt)
        {
            // 목덜미 타격 순간의 짧은 히트스톱 (임팩트 강조)
            if (_stage.ConsumeHitstop(dt))
            {
                _stage.UpdateEffects(dt * 0.35);
                return;
            }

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

            if (_titan.State == TitanState.Gone && BattleConfig.RestartDelay > 0)
            {
                _restartTimer += dt;
                if (_restartTimer >= BattleConfig.RestartDelay)
                    Reset();
            }

            _stage.UpdateEffects(dt);
        }
    }
}
