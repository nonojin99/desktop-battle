# 닻줄 기사단 vs 구름고래 — 데스크톱 전투 애니메이션 (WPF 프로토타입)

바탕화면 위에 투명 창을 띄워, 작업 표시줄에 선 기사 셋이 작살 닻줄을 쏘아 하늘의 구름고래에 올라타고
등의 빛나는 비늘 세 개를 떼어내는 장면을 반복 재생합니다. 마우스 클릭은 창을 통과해서 평소처럼 PC를 쓸 수 있어요.

그림 파일이 없어도 코드로 그린 임시 스프라이트로 바로 돌아갑니다.

## 실행

1. Windows 10/11에 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) 설치
2. `CloudWhaleBattle` 폴더에서 `dotnet run` (또는 Visual Studio로 `CloudWhaleBattle.csproj` 열기)

| 단축키 | 동작 |
|---|---|
| Ctrl+Alt+Q | 종료 |
| Ctrl+Alt+R | 처음부터 다시 |

`CloudWhaleBattle.exe --export-placeholders` 로 실행하면 임시 스프라이트시트를 `Assets/_placeholder/` 에 PNG+JSON으로 저장하고 끝납니다. 실제 그림을 만들 때 크기·행 배치 견본으로 쓰세요.

## 연출 시나리오 (한 판 약 15초)

| 시간 | 장면 |
|---|---|
| 0~4초 | 구름고래가 화면 오른쪽 밖에서 헤엄쳐 들어와 화면 위쪽(가로 62% 지점)에 머묾. 몸이 위아래로 출렁이고 꼬리가 흔들림. 기사 셋은 작업 표시줄 위에 서서 고래를 올려다봄 |
| +0.6초 | 첫 기사가 몸을 웅크렸다 작살 발사기를 들어 올려 발사 → 닻줄이 고래 배에 박히며 반짝 |
| +0.3초 | 줄을 감아 올라감 (갈수록 빨라지고 진자처럼 옆으로 흔들림) |
| +1.3초 | 고래 옆구리를 타고 등으로 기어오름 (고래가 움직여도 붙어 다님) |
| +0.9초 | 비늘 옆에서 창을 지렛대 삼아 비늘을 들어 올림. 비늘이 덜컹거리고 불꽃이 튐 |
| +1.8초 | 비늘이 빙글빙글 날아가 떨어지고 고래가 움찔(눈을 질끈) → 기사는 뛰어내려 작업 표시줄에 착지 |
| (1.3초 간격) | 둘째, 셋째 기사가 같은 순서로 반복 |
| 마지막 비늘 후 0.7초 | 고래가 구름 조각으로 흩어지며 사라지고, 기사들이 발사기를 치켜들고 환호 |
| +6초 | 다음 고래가 들어오며 다시 시작 |

시간·속도·크기는 `BattleConfig.cs` 한 곳에서 바꿉니다.

## 스프라이트 목록

한 시트 = 한 캐릭터, **한 행 = 한 동작, 왼쪽부터 프레임 순서**입니다. 이름이 코드와 맞아야 해요.

| 시트 | 프레임 크기 | 동작 (프레임 수 / fps / 반복) |
|---|---|---|
| `whale` 구름고래 (머리가 왼쪽) | 480×240 | `swim` 8/8/반복, `hit` 4/12/1회, `dissolve` 8/6/1회 |
| `knight` 닻줄 기사 (오른쪽을 봄) | 64×64 | `idle` 4/5/반복, `launch` 4/10/1회, `swing` 4/8/반복, `climb` 4/8/반복, `pry` 6/10/반복, `fall` 4/10/반복, `cheer` 4/6/반복 |
| `scale` 빛나는 비늘 | 48×48 | `glow` 6/8/반복, `loose` 4/14/반복 |
| `puff` 구름 연기 | 96×96 | `puff` 6/5/1회 |
| `spark` 반짝임 | 32×32 | `spark` 5/16/1회 |

닻줄과 작살촉은 그림이 아니라 선·삼각형으로 그립니다.

기준점: 고래와 효과는 프레임 가운데, 기사는 **발끝**(64px 프레임의 56px 높이)입니다.
고래 그림을 바꾸면 비늘 자리와 닻줄 거는 자리를 `Battle/Whale.cs` 의 `ScaleSpots`, `HookSpots`(프레임 안 0~1 비율)로 맞춰 주세요.

### 실제 그림 넣기

`CloudWhaleBattle/Assets/` 에 `whale.png` + `whale.json` 처럼 넣으면 그 시트를 씁니다. 없는 시트는 임시 그림으로 채워져서 하나씩 바꿔 나갈 수 있어요.
JSON 형식 (`tools/pack_spritesheet.py` 가 만들어 줌):

```json
{ "name": "knight", "frameWidth": 64, "frameHeight": 64,
  "anims": [ { "name": "idle", "row": 0, "frames": 4, "fps": 5, "loop": true } ] }
```

## 구조

```
CloudWhaleBattle/
  OverlayWindow.xaml(.cs)  투명·최상위·클릭 통과 창, 렌더 루프(CompositionTarget.Rendering + 경과 시간), 단축키
  Native.cs                WS_EX_TRANSPARENT | LAYERED | TOOLWINDOW | NOACTIVATE, RegisterHotKey
  BattleConfig.cs          연출 수치
  Engine/SheetDef.cs       시트 배치 정의 + 기본값(SpriteDefs)
  Engine/SpriteSheet.cs    시트 → CroppedBitmap 프레임 (불러올 때 한 번 자르고 Freeze)
  Engine/Actor.cs          Image 하나 + 프레임 재생 + 위치/회전/반전
  Engine/SpriteLibrary.cs  Assets PNG/JSON 불러오기, 없으면 임시 그림
  Engine/PlaceholderArt.cs 코드로 그린 임시 스프라이트시트
  Battle/BattleDirector.cs 전투 진행표 (입장 → 발사 → 비늘 3개 → 흩어짐 → 반복)
  Battle/Whale.cs          고래 이동·출렁임·비늘·흩어짐
  Battle/Knight.cs         기사 상태 머신 (대기 → 조준 → 발사 → 감아오르기 → 기어오르기 → 비늘 떼기 → 뛰어내리기 → 착지)
  Battle/Stage.cs          캔버스·효과(반짝임, 연기, 떨어지는 비늘)
tools/
  blender_render_frames.py Blender 동작 → 투명 PNG 프레임
  pack_spritesheet.py      PNG 프레임 폴더들 → 스프라이트시트 PNG + JSON
```

### 성능 메모

- `AllowsTransparency` 창은 다시 그릴 때마다 비용이 드는데, 화면 변화가 없으면 WPF는 다시 그리지 않아요. 그래서 갱신을 `TargetFps = 30` 으로 묶었습니다.
- 창은 작업 영역 전체를 덮지만 그리는 것은 이미지 몇 장과 선 몇 개라서 가볍습니다. 4K에서 무겁다면 `TargetFps` 를 24로 낮추거나 블러·그림자 효과를 넣지 마세요.
- 작업 표시줄이 아래에 있다고 가정합니다 (기사는 작업 영역 바닥에 섭니다). 주 모니터에만 나옵니다.

## 실제 스프라이트 만들기: Meshy → Blender → 시트

연결된 Meshy 플러그인으로 3D 캐릭터를 만들고, Blender에서 측면 정사영으로 렌더해 시트로 묶는 흐름입니다.
Meshy 생성·리깅·애니메이션은 크레딧이 듭니다.

### 1. 기사 (사람형이라 Meshy 리깅이 됨)

1. **모델**: text-to-3d를 A-pose로 생성 → refine으로 텍스처. 프롬프트 예: "small chibi knight, brass helmet with amber plume, steel breastplate, short crimson cape, brass harpoon launcher strapped to right forearm, A-pose, stylized game character"
2. **리깅**: rigging에 키 1.7m 정도로 넣으면 걷기·달리기 클립이 함께 나옵니다.
3. **동작**: animate로 애니메이션 카탈로그에서 고릅니다. 카탈로그에서 찾을 만한 것: idle, jump, climb, fall, cheer/victory, push/pull. 없는 동작(`launch`, `swing`, `pry`)은 Blender에서 몇 프레임 직접 키를 잡는 게 빠릅니다. 동작이 4~6장이라 키 4~6개면 충분해요.
4. GLB를 Blender로 가져와 동작마다 Action 이름을 `idle`, `launch` … 로 맞춥니다.

### 2. 구름고래 (사람형이 아니라 Meshy 리깅이 안 됨)

1. **모델**: text-to-3d → refine. 프롬프트 예: "giant whale made of soft white clouds, puffy cloud ridges along its back, three glowing golden hexagonal scales on its back, gentle eyes, stylized, side silhouette"
2. **움직임**: Blender에서 머리→꼬리 방향 본 체인 5~6개를 넣고 자동 웨이트 → `swim`(꼬리 흔들기 8프레임), `hit`(움찔 4프레임) 키를 잡습니다.
3. **흩어짐**: `dissolve` 는 2D로 그리는 편이 쉬워요. 코드가 고래 몸 위에 구름 연기를 따로 뿌리기 때문에, 시트에는 고래가 점점 투명해지고 작아지는 8장만 있어도 충분합니다.
4. 비늘은 고래 몸에 넣지 말고 따로 렌더하세요 (`scale` 시트). 하나씩 떨어져야 하니까요.

### 3. Blender에서 프레임 렌더 → 시트로 묶기

카메라: 정사영(Orthographic), 캐릭터 측면, 모든 동작에 같은 카메라. 기사는 발이 프레임 아래에서 8px 위(64px 기준)에 오도록 맞추면 코드의 발끝 기준점과 맞습니다.

```bash
# 동작마다 프레임 렌더 (헤드리스)
blender -b knight.blend -P tools/blender_render_frames.py -- --object Armature --action climb --frames 4 --size 256 256 --loop --out frames/knight/climb

# 시트로 묶기 (큰 렌더를 64x64로 줄이면 깔끔함)
python tools/pack_spritesheet.py --name knight --frame 64 64 --out CloudWhaleBattle/Assets \
  --anim idle=frames/knight/idle:5:loop  --anim launch=frames/knight/launch:10:once \
  --anim swing=frames/knight/swing:8:loop --anim climb=frames/knight/climb:8:loop \
  --anim pry=frames/knight/pry:10:loop    --anim fall=frames/knight/fall:10:loop \
  --anim cheer=frames/knight/cheer:6:loop
```

`pack_spritesheet.py` 는 Pillow가 필요합니다 (`pip install pillow`).
