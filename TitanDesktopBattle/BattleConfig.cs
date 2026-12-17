namespace TitanDesktopBattle
{
    /// <summary>진격의 거인 데스크톱 전투 연출 수치. 여기만 수정하면 속도·크기·템포가 바뀝니다.</summary>
    public static class BattleConfig
    {
        /// <summary>목표 FPS. CompositionTarget.Rendering + Stopwatch 델타 타임으로 60fps 부드러운 입체기동 구현. 0이면 모니터 주사율.</summary>
        public const double TargetFps = 60;

        /// <summary>거인 스프라이트 배율 (256x256 기준 약 294px 높이로 작업 표시줄 위를 행진).</summary>
        public const double TitanScale = 1.15;

        /// <summary>조사병단 스프라이트 배율 (128x128 기준 약 100px 높이).</summary>
        public const double ScoutScale = 0.78;

        /// <summary>거인이 화면 밖에서 걸어 들어오는 속도(px/s).</summary>
        public const double TitanEnterSpeed = 88;

        /// <summary>전투 중 거인이 천천히 전진하는 속도(px/s).</summary>
        public const double TitanBattleWalkSpeed = 24;

        /// <summary>거인 토벌에 필요한 목덜미 참격 횟수 (조사병단 3인의 연속 합동 공격).</summary>
        public const int TitanMaxHits = 3;

        /// <summary>조사병단 대원들이 차례로 기동하는 시간 간격(초).</summary>
        public const double ScoutStagger = 1.65;

        /// <summary>열린 창/화면 모서리 와이어 진자 스윙 시간(초).</summary>
        public const double SwingSeconds = 0.92;

        /// <summary>거인 어깨 와이어 재고정 후 목덜미 고속 돌진 시간(초).</summary>
        public const double DashToNapeSeconds = 0.58;

        /// <summary>목덜미 타격 순간의 애니메이션 히트스톱(정지 프레임) 시간(초).</summary>
        public const double HitstopSeconds = 0.055;

        /// <summary>거인이 증발한 뒤 다음 거인이 나타날 때까지 대기 시간(초). 0 이하면 한 판으로 종료.</summary>
        public const double RestartDelay = 5.2;
    }
}
