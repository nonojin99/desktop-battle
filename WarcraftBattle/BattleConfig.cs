namespace WarcraftBattle
{
    public enum BattleMode
    {
        AutoCycle = 0,         // 3장면 자동 순환 (오닉시아 → 데스윙 → 일리단 vs 실바나스)
        OnyxiaRaid = 1,        // 오닉시아의 둥지 — 깊은 숨결
        DeathwingCataclysm = 2,// 대격변 — 데스윙 강림
        IllidanVsSylvanas = 3, // 어둠의 대결 — 일리단 vs 실바나스
    }

    public static class BattleConfig
    {
        public const double TargetFps = 60;
        public const double DragonScale = 1.38;
        public const double HeroScale = 1.12;
        public const double HitstopSeconds = 0.06;
        public const double IntermissionSeconds = 3.2;
    }
}
