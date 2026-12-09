<div align="center">

<pre>
┌───────────────────────────────┐
│   ▼  B1              SUBLEVEL │
├───────────────┬───────────────┤
│               │               │
│               │               │
│             ◀ │ ▶             │
│               │               │
│               │               │
└───────────────┴───────────────┘
   doors open in  3 . . 2 . . 1
</pre>

**비행기에서 뛰어내리지 않는 배틀로얄.<br>엘리베이터 타고 내려간다.**

[![Unity](https://img.shields.io/badge/Unity-6000.3_LTS-222?logo=unity)](https://unity.com/releases/editor/archive)
[![Render](https://img.shields.io/badge/render-URP_17.3-555)](#어떻게-만들고-있나-이상한-부분)
[![Netcode](https://img.shields.io/badge/net-Fish--Net_4.7-1f6feb)](https://github.com/FirstGearGames/FishNet)
[![Platforms](https://img.shields.io/badge/platform-macOS%20%7C%20Windows-lightgrey)](#상태)
[![Status](https://img.shields.io/badge/status-closed%20test-orange)](#상태)
[![Last commit](https://img.shields.io/github/last-commit/junans0boi/sublevel)](https://github.com/junans0boi/sublevel/commits/main)

[English](README.md) · **한국어**

</div>

<p align="center">
  <img src="docs/tracks/map_mood_captures/after_air_wide.jpg" width="860" alt="위에서 본 섬">
</p>

## 이게 뭐냐면

SUBLEVEL은 Unity로 만들고 있는 PC 배틀로얄이다. macOS와 Windows용이고, 한 판에 80명이 솔로나 4인 스쿼드로 들어간다.

낙하는 없다. 서버가 참가자를 섬 곳곳의 엘리베이터에 나눠 태우고, 엘리베이터마다 무작위 지역으로 내려보낸다. 문이 열리면 6초 동안 스폰 보호가 걸리고, 그다음부터는 각자 알아서 살아남아야 한다.

섬은 지역 6개로 나뉜다. 그중 5개가 차례로 닫힌다. 어떤 지역은 바닥부터 가스가 차오르고, 어떤 지역은 폭격을 맞는다. 남은 하나가 마지막 지역인데, 그게 어디인지는 처음에 아무도 모른다.

배틀로얄을 해 봤다면 차이점은 이 정도다:

```diff
- 비행기에서 뛰어내려 내릴 곳을 고른다
+ 엘리베이터를 타면 서버가 내릴 곳을 정한다

- 원이 무작위 지점으로 줄어든다
+ 지역이 하나씩 닫힌다. 가스가 차오르거나, 포탄이 떨어지거나
+ 마지막 지역은 처음엔 숨겨져 있다

- 자기장 온다, 뛰어
+ 아니면 희귀한 열쇠를 찾아 승강기를 불러서 아직 안전한 지역으로 빠져나간다
+ (팀당 두 번. 그리고 아무나 같이 탈 수 있다. 진짜 아무나.)

- 죽은 팀원은 그걸로 끝
+ 칩을 떨군다. 그 칩을 승강기까지 들고 가면 살아 돌아온다
```

한 판은 20~25분을 목표로 한다. 전체 규칙은 [`docs/SPEC.md`](docs/SPEC.md)에 있고, 수치는 플레이테스트 때마다 바뀐다.

## 상태

출시 전이고, 공개 다운로드는 없다. 클로즈드 테스트 빌드는 로그인한 테스터에게만 런처로 보낸다. 최신 태그는 `v0.3.5`. 아직 매주 뭔가 깨진다.

## 스크린샷

전부 Unity에서 직접 캡처한 실제 게임 화면이다. AI로 만든 이미지는 없다.

| | |
|---|---|
| ![스쿼드 로비](docs/bible/img/ui/iter7_lobby_squad_1920x1080_after.png) | ![지상 시점](docs/tracks/map_mood_captures/after_eye2.jpg) |
| 스쿼드 로비. 엘리베이터 안에서 기다린다. 로비가 곧 엘리베이터다. | 지상 시점. 숲과 마을 사이 어딘가. |
| ![비](docs/diary/img/ep03/rain_day.png) | ![번지 타워](docs/diary/img/ep09/pov_008_02.00.png) |
| 비 오는 날. | 매치 전 대기 섬에는 번지 타워가 있다. |
| ![래그돌](docs/diary/img/ep08/w1_shot_blood_ragdoll.png) | ![경주 서킷](docs/diary/img/ep09/race_main_straight.jpg) |
| 래그돌은 마지막으로 맞은 총알 방향으로 밀려난다. | 대기 섬에는 543 m짜리 경주 서킷도 있다. 범위가 좀 새긴 했는데, 트랙은 괜찮다. |
| ![벽돌 전후](docs/diary/img/ep05/building_brick_before_after.jpg) | ![80명](docs/diary/img/ep10/perf80_worst_gear_gun.png) |
| 벽돌 전후 비교. 커밋 로그 대부분이 이런 식이다. | 성능 테스트. 풀템 80명을 한자리에 세워 둔다. 머지 전에 매번 돈다. |

## 한 판의 흐름

```mermaid
stateDiagram-v2
    direction LR
    state "로비" as Lobby
    state "엘리베이터" as Elevator
    state "파밍" as Loot
    state "교전" as Fight
    state "열쇠 탈출" as KeyRide
    state "기절" as Down
    state "칩" as Chip
    state "우승" as Winner
    [*] --> Lobby
    Lobby --> Elevator: 매칭
    Elevator --> Loot: 문 열림, 6초 보호
    Loot --> Fight
    Fight --> Loot
    Loot --> KeyRide: 열쇠 획득
    KeyRide --> Loot: 안전 지역 도착
    Fight --> Down: 기절
    Down --> Loot: 팀원이 수혈
    Down --> Chip: 사망(스쿼드)
    Chip --> Elevator: 팀원이 칩을 승강기로
    Fight --> Winner: 최후 생존
    Winner --> [*]
```

## 들어가 있는 것

- **이동**: 3인칭/1인칭 전환, 정조준, Q/E 기울이기, 앉기, 엎드리기, 점프, 매달리기, 수영
- **총**: 권총, SMG, AR, DMR, 볼트액션 저격총, 샷건. 이름은 전부 지어낸 것이다. 조준경 8종, 단발/연사, 탄도, 헤드샷, 반동, 저지력. 근접 무기, 파편·연막 수류탄도 있다
- **생존**: 헬멧과 조끼 3단계, 가방 용량, 회복 아이템, 기절과 수혈, 낙하 피해
- **차량**: 승용차, 스포츠카, 오토바이. 기름이 떨어지면 멈춘다
- **매치**: 지역 경고와 종료, 열쇠 엘리베이터, 스쿼드 칩 부활, 킬 로그, 관전, 결과 화면
- **봇**: 서버에서 도는 AI. 이동, 파밍, 교전, 엄폐, 회복, 열쇠 사용까지 한다. 난이도가 있고, 사람이 모자라면 봇이 자리를 채운다
- **멀티플레이**: Fish-Net 기반 서버 권위 구조, 전용 서버 빌드, 지연 보상, 매치 전 대기 섬
- **UI**: 지금은 한국어만. 솔로/스쿼드 로비, 캐릭터 15종, 훈련장, 설정, 미니맵과 전체 지도, 인벤토리, 크레딧

진행 상황은 [`docs/PROGRESS.md`](docs/PROGRESS.md)에, 모든 결정은 [`docs/DECISIONS.md`](docs/DECISIONS.md)에 있다.

## 어떻게 만들고 있나 (이상한 부분)

Unity 에디터를 열 필요가 없다. 전부 `-batchmode`로 헤드리스 실행한다.

- **씬, 프리팹, 재질, 섬 전체를 Editor 스크립트가 만든다.** 코드는 [`Assets/_Project/Editor/`](Assets/_Project/Editor)에 있다. 씬이 틀렸으면 씬이 아니라 빌더를 고친다.
- **코드는 대부분 Claude Code 에이전트가 쓴다.** 나는 게임 방향을 정하고, 직접 해 보고, 한 줄짜리 불만을 던진다. "저격총이 DMR처럼 탕탕탕 나간다"는 ADR-488이 됐고, 지금 저격총은 볼트액션이다.
- **규칙을 바꿀 때는 ADR부터 쓴다.** 코드와 [`docs/SPEC.md`](docs/SPEC.md)가 다르면 SPEC이 이긴다. 바꾸고 싶으면 ADR을 남겨야 한다.
- **성능 예산을 넘으면 머지가 막힌다.** 기준은 [`docs/PERF_BUDGET.md`](docs/PERF_BUDGET.md)에 있다. 위에 있는 80명 스크린샷이 그 테스트다.
- **Unity를 최대 3개까지 동시에 돌린다.** 각자 다른 git 워크트리에서, 락 파일로 서로 안 부딪히게.
- **AI로 만든 그림과 소리는 빌드에 못 들어간다.** 외부 에셋은 전부 [`docs/ASSET_LEDGER.md`](docs/ASSET_LEDGER.md)에 출처, 라이선스, 날짜를 한 줄씩 적는다. 기록이 없으면 커밋도 없다.

Unity 작업은 전부 래퍼 하나를 거친다:

```bash
tools/unity.sh test editmode            # → Logs/test-editmode.xml
tools/unity.sh test playmode            # → Logs/test-playmode.xml
tools/unity.sh build mac                # → Build/mac/Sublevel.app
tools/unity.sh build win                # → Build/win/Sublevel.exe
tools/unity.sh build server             # 전용 서버(macOS), Windows는 server-win
tools/unity.sh run <Class.Method>       # Editor 스크립트 실행, 예: CharacterImport.SyncStaging
```

## 숫자로 보면

2026년 12월 기준.

| | |
|---|---|
| 첫 커밋 | 2026-11-12 |
| 커밋 | 825개 |
| 최신 ADR | ADR-563 |
| `Assets/_Project` 아래 C# | 166,757줄 |
| 테스트 메서드 (EditMode + PlayMode) | 약 2,000개 |
| 마크다운 문서 | 232개 |
| 섬 | 2.4 × 2.0 km, 지역 6개, 마을 17곳, 건물 약 400채 |
| 엘리베이터 | 승강장 20곳 × 3기 |
| 손으로 편집한 씬 | 0개 |

## 직접 빌드하기

필요한 것:

- macOS(Apple Silicon 권장), Unity Hub, Unity **6000.3.x**(Mac·Windows IL2CPP 빌드 모듈 포함)
- `git-lfs`. 이미지·모델·씬이 LFS에 있으니 클론 전에 `git lfs install`
- 환경 설정은 [`docs/SETUP.md`](docs/SETUP.md), 명령 모음은 [`docs/UNITY_CLI.md`](docs/UNITY_CLI.md)

`tools/unity.sh`는 설치된 6000.3.x 중 가장 최신 버전을 알아서 고른다. 다른 버전을 쓰려면 `UNITY_PATH`를 지정하면 된다.

그 밖에:

- 릴리스 패키징(zip + sha256 + manifest): [`tools/release.sh`](tools/release.sh), 절차는 [`docs/RELEASE.md`](docs/RELEASE.md)
- 전용 서버: [`docs/DEDICATED_SERVER.md`](docs/DEDICATED_SERVER.md), [`docs/DEPLOY_GAME_SERVER.md`](docs/DEPLOY_GAME_SERVER.md)

### 캐릭터가 왜 없지?

일부러 안 넣었다. Mixamo 약관상 원본 FBX를 재배포할 수 없어서, `.meta`와 프리팹만 커밋돼 있다([ADR-192, ADR-228](docs/DECISIONS.md)). 내 컴퓨터에서는 `CharacterImport.SyncStaging`이 로컬 `AssetStaging/` 폴더에서 원본을 복원한다.

그래서 저장소만 새로 클론하면 캐릭터 15종 전체가 들어간 빌드는 못 만든다. 나머지는 다 빌드된다.

## 구조

```
Assets/_Project/
  Scripts/Core/      순수 규칙: 데미지, 탄도, 가스, 봇 판단, 월드 생성. EditMode 테스트 대상
  Scripts/Gameplay/  MonoBehaviour: 화면, 소리, HUD, 입력
  Scripts/Net/       Fish-Net: 전투원, 매치, 로비, 대기 섬
  Scripts/AI/        서버 쪽 봇
  Editor/            씬·프리팹·월드·캐릭터를 코드로 만드는 빌더, BuildScript
  Tests/             EditMode / PlayMode
  Scenes/            Bootstrap, MainMenu, World, TrainingRange, TestBox (전부 생성물)
docs/                기획서와 정의서, 결정 기록, 진행 상황, 에셋 대장, 릴리스·배포 문서
tools/               unity.sh, release.sh, 성능·사운드·지도 보조 스크립트
placeholder/         임시 에셋. 릴리스 전에 지운다
```

## 관련 저장소

| 저장소 | 내용 | 공개 |
|---|---|---|
| `junans0boi/sublevel` (여기) | 게임 클라이언트와 전용 서버(Unity) | 공개 |
| `junans0boi/sublevel-web` | 웹사이트(Next.js 정적 사이트), 배포 스크립트 | 비공개 |
| `junans0boi/sublevel-backend` | 계정(구글 로그인), 닉네임, 판 결과, 친구, 파티, 매칭, 런처 다운로드 API | 비공개 |
| `junans0boi/sublevel-launcher` | 데스크톱 런처(Tauri 2): 로그인, 다운로드, 검증, 설치, 실행 | 비공개 |

흐름: 웹사이트나 런처에서 구글 로그인 → 백엔드가 세션과 게임 토큰 발급 → 런처가 서명된 URL로 게임 zip을 받아 sha256 확인 후 설치 → 게임이 토큰으로 매칭하고 게임 서버에 접속 → 게임 서버가 판 결과를 백엔드에 기록.

## 자주 받는 질문

**다른 배틀로얄 베낀 거 아냐?**
배틀로얄이니까 장르의 뼈대는 같다. 파밍하고, 싸우고, 맵이 닫히고, 한 팀이 남는다. 대신 투입, 자기장, 부활은 다르게 돌아간다(위의 diff 참고). 게임 안의 이름, 지명, 무기, 차량은 전부 오리지널이다. 실존 브랜드는 안 쓴다.

**AI가 만든 거야?**
코드는 대부분 그렇다. Claude Code 에이전트가 헤드리스로 짠다. 기획 판단, 플레이테스트, "이거 느낌 이상한데" 같은 피드백은 내가 한다. 그림과 소리는 실제 사람이 만든 CC0·CC BY 에셋(아래 크레딧)이거나 코드로 합성한 것이다. AI 생성 그림은 빌드에 못 들어간다.

**해 볼 수 있어?**
아직은 안 된다. 공개 빌드가 나오면 [웹사이트](https://sublevel.steady2vivid.kro.kr)에 먼저 올라온다.

**왜 Godot 말고 Unity야?**
Unity를 커맨드라인만으로 끝까지 굴릴 수 없으면 Godot 4로 갈아탈 계획이었다. 굴러갔다. 그래서 Unity다.

**개발 일지는?**
[`docs/diary/`](docs/diary/)에 있다. 열하루 만에 커밋 760개가 쌓인 과정과 그 사이에 망가졌던 것들을 적었다.

## 라이선스와 크레딧

**코드**: 아직 오픈소스 라이선스를 붙이지 않았다. 따로 표기가 없으면 모든 권리는 STEADY TO VIVID STUDIO에 있다.

**에셋**: 외부 에셋은 전부 출처, 라이선스, 수정 여부를 [`docs/ASSET_LEDGER.md`](docs/ASSET_LEDGER.md)에 기록하고, 허용 기준은 [`docs/LICENSE_POLICY.md`](docs/LICENSE_POLICY.md)를 따른다.

| 출처 | 라이선스 | 쓰는 곳 |
|---|---|---|
| [ambientCG](https://ambientcg.com), [Poly Haven](https://polyhaven.com) | CC0 | 지형·건물 재질, 하늘(HDRI) |
| [Quaternius](https://quaternius.com) (Universal Base Characters·Animation Library, Ultimate Guns 등), [Poly Pizza](https://poly.pizza) 일부 모델 | CC0 | 캐릭터 2종, 맨손 애니메이션, 총기·소품 모델 |
| [Freesound](https://freesound.org) 녹음 대부분, [OpenGameArt](https://opengameart.org), [Kenney](https://kenney.nl) | CC0 | 총성·발소리·환경음 등 |
| Mixamo (Adobe) | Mixamo 약관(게임 내 사용 가능, 원본 파일 재배포 금지) | 캐릭터 13종, 소총·이동 애니메이션. 원본 파일은 저장소·배포물에 넣지 않음 |
| Noto Sans KR | SIL Open Font License 1.1 | UI 글꼴 |
| Fish-Net | 개발사 라이선스(무료·로열티 프리) | 네트워크 |
| Unity 패키지(URP·Input System·Cinemachine·Test Framework) | Unity Companion License | 엔진 패키지 |
| 자체 제작 | STEADY TO VIVID STUDIO | UI 아이콘, 코드로 합성한 효과음·환경음, 코드로 생성한 월드·건물 |

### 크레딧(CC BY)

다음 에셋은 CC BY 라이선스로 쓰고 있고, 게임 메인 메뉴의 **크레딧** 화면에도 같은 내용이 나온다([`Credits.cs`](Assets/_Project/Scripts/Core/Credits.cs)).

| 작품 | 작가 | 라이선스 | 용도 |
|---|---|---|---|
| [Fairheaven LT '80 - Low Poly Model](https://sketchfab.com/3d-models/fairheaven-lt-80-low-poly-model-e2678da920cc4be68dbc193727919ffb) | DanielZhabotinsky | CC BY 4.0 | 차량(세단) |
| [Fairheaven SW '84 - Low Poly Model](https://sketchfab.com/3d-models/fairheaven-sw-84-low-poly-model-aa0becb6e854422596cac6b21bf79787) | DanielZhabotinsky | CC BY 4.0 | 차량(왜건) |
| [Lightbody Lifted '85 - Low Poly Model](https://sketchfab.com/3d-models/lightbody-lifted-85-low-poly-model-67beae18c3d24be68f9c8f0ec382d8e3) | DanielZhabotinsky | CC BY 4.0 | 차량(픽업) |
| [Shvan '92 - Low Poly Model](https://sketchfab.com/3d-models/shvan-92-low-poly-model-09d718c9cf72401b8534d265a06a803f) | DanielZhabotinsky | CC BY 4.0 | 차량(밴) |
| [Fictional supercar - V12 Goblin](https://sketchfab.com/3d-models/fictional-supercar-v12-goblin-0a20e49ad5774d778567cb5c3f345786) | ollitei | CC BY 4.0 (수정함) | 차량(스포츠카) |
| [Mid poly dirt bike](https://sketchfab.com/3d-models/mid-poly-dirt-bike-3009c80ec6cc47fcaad27cf96f2a0822) | danilloribeiro | CC BY 4.0 | 오토바이(오프로드) |
| [Motorcycle](https://sketchfab.com/3d-models/motorcycle-38404e2077ca4b209cd2f1db30541b94) | animanyarty | CC BY 4.0 | 오토바이(로드) |
| [Generic passenger car pack](https://sketchfab.com/3d-models/generic-passenger-car-pack-20f9af9b8a404d5cb022ac6fe87f21f5) | comrade1280 | CC BY 4.0 | 주차·폐차 소품 |
| [Glock19_reload](https://freesound.org/s/100804/) | Fr3yr | CC BY 3.0 (수정함) | 권총 재장전 소리 |

라이선스 원문: [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/).

---

<p align="center">
© STEADY TO VIVID STUDIO · 버그와 아이디어는 <a href="https://github.com/junans0boi/sublevel/issues">Issues</a>로<br>
<sub>going down.</sub>
</p>
