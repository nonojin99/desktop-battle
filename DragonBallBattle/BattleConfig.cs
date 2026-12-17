namespace DragonBallBattle
{
    public enum BattleMode
    {
        AutoCycle = 0,   // 3장면 자동 순환 (프리저전 → 셀전 → 마인부우전)
        NamekFrieza = 1, // 나메크성 프리저전 (크리링 피격 → 손오공 초사이어인 각성)
        CellGame = 2,    // 셀 게임 최종전 (초사이어인2 손오반 + 오공 환영 부자 에네르기파 vs 퍼펙트 셀)
        BuuGotenks = 3,  // 마인부우 vs 초사이어인3 오천크스 (슈퍼 고스트 가미카제 어택)
    }

    public static class BattleConfig
    {
        /// <summary>목표 FPS. CompositionTarget.Rendering + Stopwatch 델타 타임 루프.</summary>
        public const double TargetFps = 60;

        /// <summary>전사 스프라이트 배율 (144x144 기준 약 144px 높이).</summary>
        public const double FighterScale = 1.05;

        /// <summary>고속 격돌/폭발 순간 히트스톱 시간(초).</summary>
        public const double HitstopSeconds = 0.06;

        /// <summary>장면 종료 후 다음 장면까지 쉬는 시간(초).</summary>
        public const double IntermissionSeconds = 3.2;
    }
}
