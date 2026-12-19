# Desktop Battle — WPF 투명 오버레이 전투 컬렉션

Windows 바탕화면 위에 투명·최상위·클릭 투과 창(`WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`)을 띄워, 평소 PC 작업을 방해하지 않고 **진격의 거인**과 **드래곤볼 Z** 명장면 전투를 재생합니다.

두 앱 모두 **명령 프롬프트(콘솔 창) 없이** 단일 `.exe` 파일 하나만 더블클릭하면 바로 실행되며, .NET 런타임·스프라이트·아이콘·BGM·효과음(SFX)이 전부 내장되어 있습니다.

---

## 바로 다운로드 & 실행 (프롬프트 없음)

| 버전 | 단일 실행 파일 | 주요 연출 |
|---|---|---|
| **진격의 거인 (3대 명장면)** | `release/TitanDesktopBattle.exe` ([다운로드](https://github.com/nonojin99/desktop-battle/raw/main/release/TitanDesktopBattle.exe)) | ① 조사병단 3인 합동 목덜미 토벌 ② 황금 번개 강하 초대형 거인 & 뇌창 일제 폭파 ③ 신호탄 + 기행종 2마리 리바이 병장 6연참 무쌍 |
| **드래곤볼 Z (3대 명장면)** | `release/DragonBallBattle.exe` ([다운로드](https://github.com/nonojin99/desktop-battle/raw/main/release/DragonBallBattle.exe)) | ① 나메크성 크리링 폭발→초사이어인 각성 ② 셀 게임 부자 에네르기파 대결 ③ 마인부우 vs 초사이어인 3 오천크스(슈퍼 고스트 가미카제 어택) |

---

## 1. 진격의 거인 데스크톱 배틀 (`TitanDesktopBattle`)

하나의 `.exe` 안에 3대 명장면이 모두 들어 있으며, 기본으로 자동 순환하거나 트레이 메뉴·단축키로 원하는 장면만 고정 재생할 수 있습니다.

1. **트로스트구 탈환 (`Ctrl+Alt+1`)**: 작업표시줄 거인 행진 → 열린 Windows 창 상단 모서리(DPI 보정) 쌍와이어 스윙 → 에렌·미카사·리바이 병장 합동 목덜미 회전참 → 붕괴·뼈대 증발 & 경례
2. **시간시나구 결전 (`Ctrl+Alt+2`)**: 하늘에서 내리꽂히는 **황금 변신 번개 기둥** → 초대형 거인 강하 → 조사병단 3인 고공 기동 & **뇌창(Thunder Spear) 3발 일제 폭파**
3. **아커만 각성 (`Ctrl+Alt+3`)**: 에렌(녹연)·미카사(흑연) **신호탄** 발사 → 좌·우 기행종 거인 2마리 대상 **리바이 병장 초고속 6연속 회전참 무쌍**

- **오디오**: 오리지널 오케스트라·타이고 전투 BGM + 11종 SFX(와이어·가스·참격·타격·발걸음·포효·붕괴·변신 번개·뇌창·폭발·신호탄) 내장. 트레이 메뉴에서 보유한 MP3/WAV로 교체 가능.
- **단축키**: `Ctrl+Alt+0`(3장면 자동 순환) / `Ctrl+Alt+1·2·3`(장면 즉시 전환) / `Ctrl+Alt+R`(재시작) / `Ctrl+Alt+P`(일시정지) / `Ctrl+Alt+M`(BGM 음소거) / `Ctrl+Alt+Q`(종료)

---

## 2. 드래곤볼 Z 데스크톱 배틀 (`DragonBallBattle`)

하나의 `.exe` 안에 3대 명장면이 모두 들어 있으며, 기본으로 자동 순환하거나 트레이 메뉴·단축키로 원하는 장면만 고정 재생할 수 있습니다.

1. **나메크성 프리저전 (`Ctrl+Alt+1`)**: 프리저 염동력으로 크리링 공중 부양·폭발 → 손오공 황금 번개 & 초사이어인 각성 → 5연속 순간이동 난타전 → 앵그리 에네르기파 vs 데스빔 화면 횡단 격돌
2. **셀 게임 최종전 (`Ctrl+Alt+2`)**: 초사이어인 2 손오반 vs 퍼펙트 셀 고속 격돌 → 손오공 환영 출현 → 화면을 가로지르는 **부자 에네르기파** 역전 대결
3. **마인부우 vs 초사이어인 3 오천크스 (`Ctrl+Alt+3`)**: 퓨전 섬광 폭발 등장 → 초고속 공중 난타 → **슈퍼 고스트 가미카제 어택** 4연쇄 대폭발

- **오디오**: 160 BPM 오리지널 록/브라스 전투 BGM + 8종 DBZ SFX(순간이동·격돌·오라·번개·차지·에너지파·대폭발·고스트) 내장.
- **트레이 메뉴 & 단축키**:
  - `Ctrl+Alt+0`: 3장면 자동 순환
  - `Ctrl+Alt+1 / 2 / 3`: 프리저전 / 셀전 / 마인부우전 즉시 전환
  - `Ctrl+Alt+R`: 현재 장면 다시 시작 (트레이 더블클릭 동일)
  - `Ctrl+Alt+P`: 일시정지 / 재개 (BGM 연동)
  - `Ctrl+Alt+M`: BGM 음소거 / 켜기
  - `Ctrl+Alt+Q`: 종료
  - 트레이 우클릭 → `BGM 파일 선택 (MP3/WAV)...` 또는 실행 파일 옆에 `bgm.mp3` 배치로 사용자 BGM 사용 가능

---

## 3. DesktopCompanion — Stage 4 AI 클립보드 비서

캐릭터 머리 위에 **클릭할 수 있는 말풍선**을 띄워, 복사한 글을 요약·번역·설명하거나 에러 로그·코드·JSON·계산식을 분석합니다. 말풍선을 눌러도 지금 쓰던 창의 포커스를 뺏지 않습니다.

1. 트레이 메뉴 → **AI 클립보드 비서 사용 (Stage 4)** 를 켭니다 (기본은 꺼짐).
2. 트레이 → **AI 클립보드 비서 (Stage 4) → AI 비서 설정…** 에서 공급자(OpenAI / Anthropic / Ollama), 모델 이름, API 키를 넣고 **연결 테스트** 후 저장합니다.
3. 글을 복사하고 `Ctrl+Alt+A` → 말풍선의 버튼(요약·번역·에러 분석·코드 리뷰 등)을 누릅니다. `Ctrl+Alt+X`로 닫습니다.
   - 설정의 **복사할 때마다 자동으로 말풍선 띄우기**를 켜면 단축키 없이도 복사할 때 말풍선이 뜹니다.

- **키 보관**: API 키는 `settings.json`에 들어가지 않고, Windows DPAPI(현재 사용자)로 암호화해 `%LOCALAPPDATA%\DesktopCompanion\secrets\`에 저장합니다. 다른 계정·다른 PC로 복사하면 읽을 수 없습니다.
- **보내지 않는 내용**: API 키·토큰·개인 키·비밀번호·카드 번호·주민등록번호로 보이는 글, 비밀번호 관리자가 "기록 제외"로 표시한 클립보드는 AI로 보내지 않습니다. 긴 글은 앞 4,000자만 보냅니다(`ai.maxInputChars`).
- **엔드포인트**: https 주소만 허용하며, http는 `localhost`(Ollama·LM Studio)만 허용합니다.

---

## 직접 다시 빌드하기 (Windows)

- 진격의 거인 빌드: `build_exe.bat` 실행 → `release\TitanDesktopBattle.exe`
- 드래곤볼 Z 빌드: `build_dbz_exe.bat` 실행 → `release\DragonBallBattle.exe`
- DesktopCompanion 빌드: `build_companion_exe.bat` 실행 → `release\DesktopCompanion.exe` (코어 테스트: `dotnet test tests\DesktopCompanion.Core.Tests`)
- 커스텀 스프라이트 교체: 실행 파일 옆에 `Assets/{시트명}.png`를 넣으면 내장 리소스보다 우선 불러옵니다.
