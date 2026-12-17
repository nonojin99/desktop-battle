namespace CloudWhaleBattle
{
    /// <summary>연출 수치. 여기만 고치면 속도·크기·반복이 바뀝니다.</summary>
    public static class BattleConfig
    {
        /// <summary>갱신 빈도 상한. 투명 창은 다시 그릴 때마다 비용이 드니 30이면 충분해요. 0이면 모니터 주사율.</summary>
        public const double TargetFps = 30;

        /// <summary>고래 스프라이트 배율 (임시 고래 프레임은 480x240).</summary>
        public const double WhaleScale = 1.0;

        /// <summary>기사 스프라이트 배율 (임시 기사 프레임은 64x64).</summary>
        public const double KnightScale = 1.0;

        /// <summary>고래가 오른쪽 밖에서 전투 위치까지 들어오는 속도(px/s).</summary>
        public const double WhaleEnterSpeed = 260;

        /// <summary>전투 중 고래가 왼쪽으로 흘러가는 속도(px/s).</summary>
        public const double WhaleDriftSpeed = 14;

        /// <summary>기사 수 = 비늘 수.</summary>
        public const int KnightCount = 3;

        /// <summary>기사들이 차례로 출발하는 간격(초).</summary>
        public const double KnightStagger = 1.3;

        /// <summary>닻줄을 감아 올라가는 시간(초).</summary>
        public const double ReelSeconds = 1.3;

        /// <summary>비늘 하나를 떼어내는 데 걸리는 시간(초).</summary>
        public const double PrySeconds = 1.8;

        /// <summary>고래가 흩어진 뒤 다음 판까지 쉬는 시간(초). 0 이하이면 한 판으로 끝.</summary>
        public const double RestartDelay = 6;
    }
}
