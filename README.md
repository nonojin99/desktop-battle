# Desktop Battle — WPF 투명 오버레이 전투 컬렉션

Windows 바탕화면 위에 투명·최상위·클릭 투과 창(`WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`)을 띄워, 평소 PC 작업을 방해하지 않고 **진격의 거인**과 **드래곤볼 Z** 명장면 전투를 재생합니다.

두 앱 모두 **명령 프롬프트(콘솔 창) 없이** 단일 `.exe` 파일 하나만 더블클릭하면 바로 실행되며, .NET 런타임·스프라이트·아이콘·BGM·효과음(SFX)이 전부 내장되어 있습니다.

---

## 바로 다운로드 & 실행 (프롬프트 없음)

| 버전 | 단일 실행 파일 | 주요 연출 |
|---|---|---|
| **진격의 거인** | `release/TitanDesktopBattle.exe` ([다운로드](https://github.com/nonojin99/desktop-battle/raw/main/release/TitanDesktopBattle.exe)) | 작업표시줄 거인 행진, 열린 창 모서리 입체기동 와이어 스윙, 에렌·미카사·리바이 병장 합동 목덜미 회전참, 증발 & 경례 |
| **드래곤볼 Z (3대 명장면)** | `release/DragonBallBattle.exe` ([다운로드](https://github.com/nonojin99/desktop-battle/raw/main/release/DragonBallBattle.exe)) | ① 나메크성 크리링 폭발→초사이어인 각성 ② 셀 게임 부자 에네르기파 대결 ③ 마인부우 vs 초사이어인 3 오천크스(슈퍼 고스트 가미카제 어택) |

---

## 1. 진격의 거인 데스크톱 배틀 (`TitanDesktopBattle`)

- **전투 연출**: 거인이 작업 표시줄을 걸어 들어와 포효하면, 조사병단 3인이 현재 열려 있는 Windows 창 상단 모서리(DPI 보정)에 쌍와이어를 꽂고 진자 스윙 → 거인 어깨 재고정 → 목덜미 회전참(히트스톱 + 참격 + 증기 폭발) → 붕괴 및 뼈대 증발 → "심장을 바쳐라" 경례 순으로 반복됩니다.
- **오디오**: 오리지널 오케스트라·타이고 전투 BGM + 7종 SFX 내장. 트레이 메뉴에서 보유한 MP3/WAV로 교체 가능.
- **단축키**: `Ctrl+Alt+R`(재시작) / `Ctrl+Alt+P`(일시정지) / `Ctrl+Alt+M`(BGM 음소거) / `Ctrl+Alt+Q`(종료)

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

## 직접 다시 빌드하기 (Windows)

- 진격의 거인 빌드: `build_exe.bat` 실행 → `release\TitanDesktopBattle.exe`
- 드래곤볼 Z 빌드: `build_dbz_exe.bat` 실행 → `release\DragonBallBattle.exe`
- 커스텀 스프라이트 교체: 실행 파일 옆에 `Assets/{시트명}.png`를 넣으면 내장 리소스보다 우선 불러옵니다.
