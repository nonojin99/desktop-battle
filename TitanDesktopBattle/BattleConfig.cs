namespace TitanDesktopBattle
{
    public enum TitanBattleMode
    {
        AutoCycle = 0,            // 3장면 자동 순환 (트로스트 → 초대형·뇌창 → 리바이 무쌍)
        SquadAssault = 1,         // 1. 트로스트구 탈환 — 조사병단 3인 합동 목덜미 토벌
        ColossalThunderSpears = 2,// 2. 시간시나구 결전 — 번개 강하 초대형 거인 & 뇌창 일제 폭파
        LeviRampage = 3,          // 3. 아커만 각성 — 신호탄 + 기행종 2마리 리바이 병장 6연참 무쌍
    }

    /// <summary>진격의 거인 데스크톱 전투 연출 수치. 여기만 수정하면 속도·크기·템포가 바뀝니다.</summary>
    public static class BattleConfig
    {
        /// <summary>목표 FPS. CompositionTarget.Rendering + Stopwatch 델타 타임으로 60fps 부드러운 입체기동 구현. 0이면 모니터 주사율.</summary>
        public const double TargetFps = 60;

        /// <summary>기본 거인 스프라이트 배율 (256x256 기준 약 294px 높이).</summary>
        public const double TitanScale = 1.15;

        /// <summary>초대형 거인 배율 (256x256 기준 약 415px 압도적 높이!).</summary>
        public const double ColossalTitanScale = 1.62;

        /// <summary>조사병단 스프라이트 배율 (128x128 기준 약 100px 높이).</summary>
        public const double ScoutScale = 0.78;

        /// <summary>거인이 화면 밖에서 걸어 들어오는 속도(px/s).</summary>
        public const double TitanEnterSpeed = 88;

        /// <summary>전투 중 거인이 천천히 전진하는 속도(px/s).</summary>
        public const double TitanBattleWalkSpeed = 24;

        /// <summary>기본 거인 토벌에 필요한 목덜미 참격 횟수.</summary>
        public const int TitanMaxHits = 3;

        /// <summary>조사병단 대원들이 차례로 기동하는 시간 간격(초).</summary>
        public const double ScoutStagger = 1.65;

        /// <summary>열린 창/화면 모서리 와이어 진자 스윙 시간(초).</summary>
        public const double SwingSeconds = 0.92;

        /// <summary>거인 어깨 와이어 재고정 후 목덜미 고속 돌진 시간(초).</summary>
        public const double DashToNapeSeconds = 0.58;

        /// <summary>목덜미 타격 순간의 애니메이션 히트스톱(정지 프레임) 시간(초).</summary>
        public const double HitstopSeconds = 0.055;

        /// <summary>한 장면 종료 후 다음 장면까지 쉬는 시간(초).</summary>
        public const double RestartDelay = 4.2;
    }
}
