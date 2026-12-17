# 진격의 거인 데스크톱 배틀 (`TitanDesktopBattle`) — WPF 투명 오버레이

Windows 바탕화면 위에 투명 최상위 창(`WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`)을 띄워,
작업 표시줄 위를 걸어오는 **거인**과 입체기동장치를 타고 **열린 창 상단 모서리 / 화면 모서리**에 와이어를 꽂으며 날아다니는 **조사병단 3인(에렌·미카사·리바이 병장)**의 전투를 실시간으로 재생합니다.

- 마우스 클릭은 완전히 통과되므로 평소처럼 PC 작업을 방해하지 않습니다.
- **프롬프트(콘솔 창) 없이** `release/TitanDesktopBattle.exe` 를 더블클릭하면 바로 실행됩니다. (단일 파일 `.exe` + .NET 런타임 및 스프라이트 리소스 전부 내장!)

---

## 바로 실행하기 (프롬프트 없음)

1. `release/TitanDesktopBattle.exe` 를 Windows 10/11에서 **더블클릭**하여 바로 실행합니다.
   - 별도의 .NET SDK/런타임 설치나 명령 프롬프트 실행이 필요 없습니다.
   - 모든 스프라이트 이미지, 아이콘, 오리지널 전투 BGM 및 효과음(SFX)이 `.exe` 내부에 내장되어 있어 파일 하나만 바탕화면 등으로 옮겨도 그대로 동작합니다.
   - 보유하신 MP3/WAV 음악을 깔고 싶다면 실행 파일 옆에 `bgm.mp3`(또는 `bgm.wav`)를 두거나, **트레이 아이콘 우클릭 → `BGM 파일 선택 (MP3/WAV)...`**으로 지정할 수 있습니다. (선택한 경로와 볼륨·음소거 상태는 자동 저장됩니다.)
2. 제어 방법 (**시스템 트레이 아이콘** 또는 **전역 단축키**):

| 방법 | 동작 |
|---|---|
| 트레이 아이콘 우클릭 | 다시 시작 / 일시정지 / BGM·효과음 켜기·끄기 / BGM 볼륨(25~100%) / BGM 파일 선택 / 종료 |
| `Ctrl + Alt + R` | 처음부터 다시 (트레이 아이콘 더블클릭 동일) |
| `Ctrl + Alt + P` | 일시정지 / 재개 (BGM도 함께 일시정지·재개) |
| `Ctrl + Alt + M` | BGM 음소거 / 켜기 |
| `Ctrl + Alt + Q` | 종료 |

---

## 전투 연출 구성

1. **거인 행진**: 거인이 작업 표시줄 위를 묵직하게 걸어 들어오며 발걸음마다 증기/먼지를 일으키고, 전투 위치에서 포효합니다. (판마다 오른쪽·왼쪽에서 번갈아 등장)
2. **열린 창 와이어 앵커 & 입체기동 스윙**: 조사병단 3인이 차례로 현재 열려 있는 바탕화면 창 상단 모서리(열린 창이 없으면 모니터 상단 모서리)에 쌍와이어를 꽂고, 가스 궤적과 함께 진자/포물선 궤도로 거인 머리 위를 가로질러 등 뒤로 도약합니다.
3. **어깨 재고정 & 고속 목덜미 회전참**: 공중에서 거인 어깨에 와이어를 재고정한 뒤 잔상을 남기며 목덜미로 돌진합니다. 타격 순간 짧은 **히트스톱(정지 프레임)**과 참격 이펙트, 스파크, 증기 폭발이 터집니다.
4. **마무리 일격 & 증발**: 리바이 병장의 2연속 720° 회전참으로 목덜미가 베이면 거인이 무릎을 꿇고 쓰러진 뒤, 뼈대와 함께 하얀 증기를 뿜으며 투명하게 증발합니다.
5. **경례 & 반복**: 거인이 토벌되면 조사병단 3인이 작업 표시줄 위에서 "심장을 바쳐라" 경례를 올리고, 잠시 뒤 다음 거인이 등장합니다.

속도·크기·히트스톱·재시작 간격은 `TitanDesktopBattle/BattleConfig.cs` 에서 한 번에 조정할 수 있습니다.

---

## 기술 구현 포인트

- **단일 전체 캔버스 투명 오버레이**: `AllowsTransparency="True"`, `Topmost="True"`, `WindowStyle="None"` + Win32 `WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`
- **DPI / 멀티 모니터 보정**: Win32 `EnumWindows` + `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)`로 얻은 물리 픽셀 창 좌표를 `CompositionTarget.TransformFromDevice`로 WPF DIP 좌표로 변환해 125%·150% 배율에서도 열린 창 상단 모서리에 정확히 와이어를 꽂습니다.
- **제로 GC 프레임 캐싱**: 앱 시작 시 스프라이트시트를 `CroppedBitmap[]`으로 한 번만 잘라 `.Freeze()`로 캐싱하고, `CompositionTarget.Rendering` + `Stopwatch` 델타 타임 루프(60fps)로 부드럽게 재생합니다.
- **내장 리소스 + 외부 교체 지원**: `TitanDesktopBattle/Assets/`의 PNG/JSON은 빌드 시 `.exe` 내부에 내장되며, 실행 파일 옆에 `Assets/{name}.png`를 두면 내장 리소스 대신 외부 이미지를 우선 로드합니다.

---

## 스프라이트 시트 목록

| 시트 | 프레임 크기 | 동작 (프레임 수 / fps / 반복) |
|---|---|---|
| `titan` (거인, 왼쪽 바라봄) | 256×256 | `walk` 4/5.5/반복, `roar` 4/7/1회, `hit` 4/11/1회, `collapse` 4/5/1회, `dissolve` 6/5/1회 |
| `scout_eren` / `scout_mikasa` / `scout_levi` (오른쪽 바라봄) | 128×128 | `idle` 4/5/반복, `launch` 4/12/1회, `zip` 4/10/반복, `slash` 4/14/반복, `fall` 4/8/반복, `salute` 4/5/반복 |
| `steam` (입체기동 가스·거인 증발 증기) | 128×128 | `puff` 6/9/1회, `plume` 6/7/1회 |
| `slash` (쌍검 참격 호) | 128×128 | `slash` 5/18/1회 |
| `spark` (와이어·칼날 금속 스파크) | 64×64 | `spark` 5/18/1회 |

---

## 직접 다시 빌드하기

Windows에서 `build_exe.bat` 을 실행하거나 아래 명령을 실행하면 `release/TitanDesktopBattle.exe` 단일 실행 파일이 생성됩니다:

```bash
dotnet publish TitanDesktopBattle/TitanDesktopBattle.csproj \
  -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -p:DebugSymbols=false \
  -o release
```
