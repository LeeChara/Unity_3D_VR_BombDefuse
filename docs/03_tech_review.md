# 03. 기술 검토

> 현재 프로젝트: **Unity 6.3 LTS (6000.3.9f1)**, URP, Input System. **VR Multiplayer 템플릿**으로 새로 만들었다.
> 팀 전원 같은 에디터 버전(6000.3.9f1)을 쓴다. 패키지 버전은 템플릿에 들어 있는 것을 기준으로 한다 ([06_vr_setup.md](06_vr_setup.md) 참고).

---

## 1. 기술 스택 (권장)

| 영역 | 선택 | 이유 |
|---|---|---|
| XR | OpenXR + **XR Interaction Toolkit (XRI) 3.x** | Unity 공식 표준. 잡기·버튼 누르기가 기본으로 제공된다 |
| 네트워크 | **Netcode for GameObjects (NGO)** | Unity 공식이고, 2인 소규모 게임에 충분하다. 문서와 예제가 많다 |
| 연결 | 발표용: **LAN 직접 연결** / 출시용: Unity Relay + Lobby | 발표 현장 와이파이를 믿지 말 것. 노트북 핫스팟이나 유선 공유기를 준비한다 |
| 보이스챗 | **Vivox** (Unity Gaming Services) | NGO와 연동 예제가 있다. 이 게임에서 보이스챗은 핵심 기능이다 |
| 출발점 | **Unity VR Multiplayer 템플릿** | XRI + NGO + Vivox가 이미 연결된 공식 템플릿. 아바타 동기화까지 들어 있어서 1주차 작업이 크게 줄어든다. **이 템플릿으로 프로젝트를 새로 만들었다** |
| 멀티 테스트 | **Multiplayer Play Mode** (Unity 6 패키지) + **XR Device Simulator** | 헤드셋 없이 에디터 하나에서 플레이어 2명을 띄울 수 있다. 헤드셋 테스트는 하루 1~2회로 제한해서 반복 속도를 지킨다 |
| 연출 | Timeline, URP Volume (후처리) | 진행자 연출, 시야 제한·출혈 효과 |
| 데이터 | CSV → ScriptableObject 변환 | 콘텐츠 담당이 유니티 없이 스프레드시트로 문제를 관리한다 |

### 타깃 기기

> **결정: Quest 단독(Android APK).** 두 사람이 각자 Quest 헤드셋으로 APK를 실행해 같은 LAN에서 플레이한다. 장비: VR 구동 PC 1대, 성능 낮은 노트북 1대, Quest 헤드셋 2대.

- **개발**: VR PC + Quest Link로 에디터에서 바로 확인한다.
- **테스트·발표**: APK를 Quest 2대에 설치해서 실행한다. PC VR은 VR이 돌아가는 PC가 2대 필요해서 쓰지 않는다.
- Quest 단독은 성능 여유가 적다. 조명·그림자·후처리는 Quest에서 72fps 이상이 나오는 범위로 맞추고, APK로 자주 성능을 확인한다.

## 2. "멀티플레이가 어렵다"는 말의 의미

**장비 문제가 아니라 기술 문제다.** 장비가 있으면 테스트가 편해질 뿐, 어려움은 그대로다.

1. **두 개의 진실**: 같은 순간에 두 플레이어의 화면이 서로 다르다. "누가 먼저 눌렀나", "총알이 머리에 맞았나"를 **누가 결정하는지** 정해야 한다.
2. **지연(latency)**: 상대 머리는 항상 조금 과거의 위치로 보인다. 피하기 기능이 있는 이 게임에서는 이게 곧 공정성 문제가 된다.
3. **디버깅 비용**: 버그가 한쪽 화면에서만 생긴다. 재현하려면 2인 환경이 필요하다.
4. **설계가 처음부터 달라진다**: 싱글로 만든 뒤 멀티를 붙이면 거의 다시 짜야 한다. 그래서 **1주차부터 멀티 구조로 시작한다.**

> 지난번에는 "싱글 버전을 먼저 만들라"고 조언했는데, 멀티플레이 전담 인원과 장비가 있다면 이 권장을 바꾼다. **게임 로직은 네트워크와 분리된 순수 C# 클래스로 만들고**, 네트워크 계층이 그것을 감싸는 구조로 처음부터 간다. 그러면 로직은 싱글로 테스트할 수 있고, 멀티 구조도 유지된다.

## 3. 아키텍처

### 권한 모델: 호스트가 모든 결정을 한다 (Host-authoritative)

- 플레이어 1이 호스트(서버 + 클라이언트), 플레이어 2는 클라이언트다.
- 클라이언트는 **요청만** 보낸다. "2번 버튼 눌렀어요", "방아쇠 당겼어요(조준 방향 포함)".
- **판정, 무작위(약실 등), 상태 변경은 전부 호스트만** 한다.
- **약실 상태는 클라이언트에 보내지 않는다.** 결과(발사/불발)만 보낸다. 보내면 메모리를 들여다보는 것만으로 치트가 된다.

### 상태 머신

```
Lobby → Seating → Intro
  → QuizActive → QuizResolve
      ├→ GunHandover → ShooterTurn → ShotResolve → HostReaction
      └→ BothFailPenalty
  → DeathCheck → (QuizActive | GameOver)
```

| 상태 | 하는 일 | 다음 |
|---|---|---|
| Lobby | 두 사람 접속 대기 | 접속 완료 → Seating |
| Seating | 각자 의자 뒤에서 등장, 착석 안내 → 경고 → 강제 착석 (규칙서 2절) | 둘 다 앉음 → Intro |
| Intro | 규칙 설명 세 문장 | 끝 → QuizActive |
| QuizActive | 문제 출제, 버튼 입력, 압박 대사 | 정답·둘 다 오답·시간 초과 → QuizResolve |
| QuizResolve | 정답 판정 | 정답자 있음 → GunHandover / 없음 → BothFailPenalty |
| GunHandover | 총 지급, 대상 구속 | → ShooterTurn |
| ShooterTurn | 상대 쏘기, 자신 쏘기(공포탄이면 이 상태에 머물며 한 번 더). 제한시간이 지나면 총 반납 | 상대 쏘기·자신 쏘기 실탄·시간 초과 → ShotResolve |
| ShotResolve | 공이치기 연출, 실탄/공포탄, 피해, 총알이 0발이면 재장전(넣는 수가 1발씩 늘어남) | → HostReaction |
| HostReaction | 결과 브리핑 (진행자 반응) | → DeathCheck |
| BothFailPenalty | 공포 단계 +1 | → DeathCheck |
| DeathCheck | 사망자 확인 | 있음 → GameOver / 없음 → QuizActive |
| GameOver | 승리·사망 연출 | → Lobby |

- 양측 패널티: BothFailPenalty에서 공포 단계를 1 올리고 `dread_changed`를 낸다. 단계가 오르는 연출(`Penalty Duration`)이 끝나면 진행자가 `dread_worsened`("상황이 악화되었군." 등)를 말하고 다음 문제로 간다. 공포 단계가 이미 최대(3)면 벌 대사(`penalty_announce`)와 단계 상승 없이 상태만 지나간다. 문제 안내는 열 번째까지 "자, N번째 문제다."(`quiz_intro`), 열한 번째부터 "자, 다음 문제다."(`quiz_next`)다 (`Counted Intro Count`). DeathCheck는 바로 지나 다음 문제(QuizActive)로 간다. 문제 종류는 CSV의 `difficulty`(1 = 순발력, 2 = 사고력, 3 = 괴상한 문제)이고, 제한시간은 `TuningConfig`의 단계별 값(순발력 `Quiz Time Limits`, 사고력 `Thinking Time Limits`, 괴상 `Hard Time Limits`), 종류 비율은 `Quiz Difficulty Weights`를 쓴다. 종류는 `QuizDeck.DrawWeighted`가 단계의 비율로 먼저 뽑고 그 종류에서 아직 안 낸 문제를 꺼낸다. 문제가 없는 난이도는 비율에서 빠진다. 공포 단계는 새 게임에서 0이 된다. 문제 화면(`QuizScreen`)의 글자는 자동 크기(문제 36~72pt, 보기 32~60pt)라 짧은 문제는 크게, 긴 문제(140자까지 확인)는 칸에 맞게 줄어든다.
- 분위기 연출: `DreadAtmosphere`(GameFlow 오브젝트)가 `dread_changed`를 받아 천장 조명 색·밝기·깜빡임, 환경광, 진행자만 비추는 조명(`HostLight`, 3단계), 단계별 배경음(반복, 겹쳐 넘어감)을 바꾼다. 조명은 흰색과 붉은색만 쓴다. 단계가 오르면 방(`Room`)이 1.5초 흔들리고(이 기기 사람의 시야도 함께 흔들림), 조명이 2초 완전히 꺼졌다가 새 단계로 켜지고, 그때부터 네 벽이 4초 동안(천천히 출발해 천천히 멈춤) 단계별 거리(3.95 / 3.3 / 2.8 / 2.35m)까지 다가오며 시야가 지진처럼 우르르 흔들린다. 진행 쪽은 `Penalty Duration`(8초) 동안 기다린 뒤 다음 문제로 간다. 새 게임에서는 바로 제자리로 돌아간다. 총 지급·사수 턴 동안 `TargetLight`가 사수의 상대 머리 위에서 비추고 머리를 따라간다(`gun_handover`의 대상, `GameFlowController.HeadOf`). 같은 동안 단계 배경음 대신 사격 배경음(`Shooter Music`)이 나오고, 사수 턴 제한시간에 맞춰 점점 빨라지며(최대 1.3배), 심장박동(`Heartbeat`)이 커지고 빨라진다(표적 기기에서 크게, 사수 기기에서 0.8배. 전체를 `Heartbeat Gain` 1.6배로 키우고, AudioSource 음량 1을 넘는 만큼은 두 번째 소스가 같은 위치에서 겹쳐 울린다). 턴이 끝나면 단계 배경음이 돌아온다. 방아쇠(`hammer_cock`)와 사망(`player_died`) 때는 배경음을 잠깐 죽인다(정적). 이벤트가 네트워크로 전달되므로 클라이언트도 같이 바뀐다. 깜빡임은 라이트 세기만 바꾼다(아래 위험 표). 모니터 2대와 노트북 1대의 화면에 은은하게 빛나는 판(`ScreenGlow`, `Art/Material/ScreenGlow` Unlit 회백색)을 덧대고, 그 화면에서 앞으로만 비추는 넓은 스포트 조명(`PropLight`, 150도, 범위 1.5m, 그림자 없음, 천장 조명과 같은 흰빛)을 두어 벽이 다가오는 게 보이게 한다(`Prop Lights` 칸, 단계별 `PropLightIntensity` 0.3 / 0.25 / 0.35 / 0.4). 학교 소품은 아틀라스 재질 하나를 같이 써서 재질 발광 대신 판을 덧댔다. 정면 모니터는 화면이 벽을 향해 있어 벽이 모니터 뒤로 밝아진다. 빛과 판은 소품의 자식이라 소품이 밀리고 넘어지면 같이 움직인다. 오브젝트당 추가 조명이 4개까지라 범위를 작게 잡았다. 고조음은 `TensionPulse`(GameFlow 오브젝트)가 낸다: 총 지급·사수 턴 동안 낮은 베이스 두 음(`Audio/TensionLow`, `TensionHigh`)을 0.75초마다 번갈아 울리고, `hammer_cock`을 받으면 아직 시작하지 않은 음을 취소하고 발사까지 울리지 않는다(`Stop On Trigger`). 이 칸을 끄면 예전처럼 공이치기 시간(1.5초) 동안 0.4초에서 0.08초 간격으로 빨라지며 커지다가(크기 0.35 → 방아쇠 순간 0.9 → 1.25, 음 높이 1.12배까지) 발사 순간에 멈춘다(AudioSource 음량은 1까지라 1을 넘는 만큼은 같은 음을 같은 시각에 하나 더 울린다). 정적(방아쇠·사망) 동안 심장박동은 `Silence Heartbeat Scale`(0)배라 함께 멎는다. 음성 채팅(Vivox)은 Unity 오디오 밖에서 재생되어 정적·먹먹함을 받지 않는다. 사수 턴 시계: `GameFlowController`가 양쪽 기기에서 `ShooterTurn`이 된 때부터 제한시간을 재서 퀴즈 화면 시간 줄과 째깍 소리(`QuizBoard`)로 보이고, `hammer_cock`에 멈추고 `shoot_again`에 다시 간다(`Shooter Clock`). 상대를 쐈는데 공포탄이면 총을 치운 뒤 `Blank Pause`(2초) 더 쉬고 진행자가 말한다. 방아쇠 순간 진동은 `GunEffects`의 `Hammer Haptic`(0.9, 0.15초). 음은 오디오 시계(`AudioSettings.dspTime`)에 예약해서(`PlayScheduled`) 프레임이 흔들려도 박자가 밀리지 않는다. 단계별 값과 배경음 칸은 Inspector에서 고친다.
- 상대가 접속을 끊으면 어느 상태에서든(Lobby 제외) GameOver로 간다. `LanSession.OpponentLeft` → `LanGameStarter`가 이 기기를 혼자 진행으로 돌리고 `GameFlowController.EndByOpponentLeft`를 부른다. 남은 쪽 승리를 보여 준 뒤 Lobby로 가고, 호스트는 다시 START를 받을 수 있다.
- 한 판이 끝나면(사망 → GameOver) 멀티에서는 자동으로 다시 시작하지 않고 Lobby(메인 메뉴)로 돌아간다. 접속은 유지되고, 호스트가 시작을 누르면 새 판을 한다 (`GameFlowController.AutoRestart`를 `LanGameStarter`가 끈다, `LanSession.ResetForNextGame`). 혼자 테스트(`LanGameStarter` 없음)는 예전처럼 바로 다시 시작한다.
- `GameStateMachine`(순수 C#, `Core/`)은 현재 상태와 허용된 전이만 관리한다. 타이머와 판정은 하지 않는다.
  - **허용되지 않은 전이**를 요청하면 `false`를 돌려주고 상태는 그대로 둔다. 예외를 던지지 않는다. 시간 초과와 정답이 거의 동시에 들어오는 것처럼 늦게 도착한 요청은 정상적으로 생기기 때문이다. 실패하면 안 되는 곳에서는 부른 쪽이 에러 로그를 남긴다.
  - 상태 변경 알림을 처리하는 도중에 또 전이를 요청하면, 지금 알림이 끝난 뒤에 **순서대로** 처리한다.
- 현재 상태는 `NetworkVariable<GameState>` 하나로 동기화한다. 각 시스템(UI, 사운드, 조명)은 이 값이 바뀌는 이벤트를 구독해서 반응한다.
- 이렇게 하면 사운드·연출 담당은 **상태 변경 이벤트에 반응하는 코드만** 작성하면 된다. 메인 로직을 건드릴 필요가 없다.
- 상태 안에서 일어나는 일(오답, 사격 결과 등)은 정보가 함께 오는 **게임 이벤트**로 보낸다. 전체 목록은 [07_event_list.md](07_event_list.md)에 있다.

### 코드 구조 (제안)

```
Assets/_Project/
  Scripts/
    Core/        GameStateMachine, QuizDeck, QuizRound, Revolver, DamageModel, HostLinePool   ← 순수 C#, 네트워크 모름
    Net/         LanSession, LanDiscovery, NetworkPlayer, NetworkGameController, RPC 정의   ← NGO 의존
    Gameplay/    GameFlowController, QuizButton, QuizTerminal, Gun, SpareBullet, Seat, SeatedPlayer, SeatRegistry, Hitbox, Damageable, PlayerBody   ← MonoBehaviour
    Presentation/ QuizBoard, QuizScreen, InteractionPrompt, GunEffects, RevolverModel, HostDialogue, HostSubtitle, HostCharacter, DreadLevelController, VoiceLinePlayer
    Data/        CsvReader, QuizQuestion, QuizCsvParser, HostLine, HostLineCsvParser, VoiceLineData, TuningConfig (ScriptableObject)
    Editor/      RoomNetworkSetup (씬 구성 메뉴)
  Art/  Audio/  Prefabs/  Scenes/
```

### 네트워크 구성 (1주차)

템플릿의 네트워크 코드(`XRINetworkGameManager`, `SessionManager`, `XRINetworkPlayer`)는 **쓰지 않는다**.
- 템플릿은 세션을 **Distributed Authority**로 만든다. 각 클라이언트가 자기 오브젝트를 결정하는 방식이라 위의 호스트 권한 모델과 맞지 않는다.
- `XRINetworkPlayer`는 템플릿의 게임 매니저, Vivox 매니저, 이름표 UI를 전부 전제로 해서 따로 떼어 쓸 수 없다.

대신 `Net/`에 작은 LAN 전용 구성을 두었다. RoomScene에는 `BombDefuse > Set Up Room Network` 메뉴로 한 번에 넣는다(여러 번 실행해도 된다).

| 구성 | 하는 일 |
|---|---|
| `NetworkManager` | **Client-Server** 토폴로지, 접속 승인 켬, Player Prefab = `Prefabs/NetworkPlayer` |
| `LanSession` | 호스트 열기·접속·나가기. 호스트는 UDP 47777로 게임 포트(7777)를 1초마다 알린다. 접속하는 쪽은 3초 동안 알림을 듣고, 못 들으면 `127.0.0.1`로 붙는다. 정원 2명이 차면 다음 접속은 "Room is full"로 거절 |
| `NetworkPlayer` | 좌석별 전신 모델(`AvatarModel`, 좌석 1 = `Models/Player1_Model`, 좌석 2 = `Player2_Model`). 머리 뼈는 받은 머리 방향, 몸통은 목이 머리에 닿게 기울고, 다리는 앉은 자세, 팔은 2관절 IK로 받은 손까지 굽힌다(손이 멀면 팔을 최대 1.8배 늘리고 손 크기는 그대로). 팔이 잘리면 위팔만 처져 남는다. 모델이 있으면 원래 머리·양손 상자와 몸통·양팔 캡슐은 숨기고, 맞는 판정은 `AvatarBody` 히트박스가 그대로 맡는다. 주인이 자기 XR 리그 위치를 복사하고, 자식 `NetworkTransform`(주인 권한)이 보낸다. 자기 화면에서는 숨긴다 |
| 좌석 배정 | 호스트가 접속 순서대로 빈 좌석 번호(`SeatRegistry`, 0 = 좌석 1)를 `NetworkVariable`로 준다. 주인은 그 의자 뒤로 옮겨지고 그 의자에만 앉을 수 있다 |
| `LanSessionPanel` (메인 메뉴) | 플레이어 옆(진행자 반대쪽)의 메인 메뉴(`MainMenu`). 게임 이름(LastRound), 상태 문구, 방 만들기 / 참가하기 / 나가기 / 시작 / 마이크 / 음량 - + / 게임 종료 버튼. 로비에서만 보이고 게임 중에는 숨는다. 지금 누를 수 없는 버튼은 글자가 흐리다. 에디터·개발 빌드에서는 화면 왼쪽 위에도 접속 버튼이 뜬다. `BombDefuse > Set Up Room Network`가 만든다 |
| 퀴즈 동기화 | `LanQuizSync`가 호스트의 출제·퀴즈 종료·버튼 판정 색을 Named Message로 보낸다. 클라이언트는 받은 문제를 퀴즈 화면에 띄우고 남은 시간 줄을 자기 시계로 줄인다. 클라이언트가 자기 좌석 단말기를 누르면 답과 **누른 순간의 네트워크 시간**(`ServerTime`)을 호스트에 보내고, 호스트는 그 시각을 자기 시계로 바꿔 판정한다(4절 "먼저 누르기 판정") |
| 총 동기화 | `LanGunSync`. 약실과 판정은 호스트의 `Gun`만 믿는다. 호스트가 사수 앞에 총과 여분 총알을 꺼내거나 치우면 클라이언트도 똑같이 한다. 사수 기기의 총과 여분 총알만 잡을 수 있고, 사수 기기가 총 위치와 테이블에 남은 여분 총알 수를 초당 30번 보내 다른 기기가 따라간다. 클라이언트 사수가 총알을 넣고 실린더를 닫으면 넣은 수만 보내고 호스트가 약실에 넣고 돌린다. 클라이언트 사수가 쏘면 레이(총구 위치·방향)만 보내고 호스트가 약실을 당겨 판정한다. 호스트는 모든 발사 결과를 클라이언트에 보내 이펙트를 보여 준다 |
| 대사 동기화 | `LanDialogueSync`. 대사는 호스트의 `HostDialogue`가 고르고, 고른 대사(id, 글, 표시 시간, 총알 개수, 들을 좌석)를 클라이언트에 보낸다. 클라이언트는 받은 그대로 자막에 띄우고 같은 녹음을 재생한다 |
| 이벤트 동기화 | `LanEventSync`. 호스트에서 난 게임 이벤트(`GameEvents`)를 클라이언트에 보낸다. 총을 직접 만지는 이벤트(실린더 열기, 총알 넣기 등)는 사수 기기에서 나므로, 클라이언트 사수면 호스트에 보내고 호스트가 다른 기기에 전달한다. 이 기기에서만 나는 이벤트(버튼 클릭, 총 잡기)는 보내지 않는다. 그래서 효과음은 양쪽 기기가 각자 같은 이벤트로 재생한다 |
| 착석 동기화 | `LanSeatingSync`. 클라이언트는 자기 의자에 앉았는지가 바뀔 때마다 호스트에 알리고, 호스트는 **두 좌석이 모두 앉아야** 규칙 설명으로 넘어간다. 강제 착석할 때는 호스트가 그 좌석 기기에 알려 앉힌다. 클라이언트는 받은 상태로 의자 뒤에 서기(`Seating`), 고정(`Intro`), 풀기(`GameOver`)를 스스로 한다 |
| 피해 동기화 | `LanDamageSync`. 맞았는지는 호스트만 판정한다. 좌석의 몸이 맞으면 좌석과 부위를 보내고, 클라이언트는 같은 좌석의 몸(자기 좌석이면 XR Origin의 몸, 상대면 아바타의 몸)에 똑같이 적용한다. 새 게임에서 몸을 되돌릴 때도 알린다. 그래서 양쪽의 중상·사망 상태가 같다 |
| 좌석의 몸 | START 때 `LanGameStarter`가 마네킹을 숨기고, 진행 컨트롤러의 좌석 몸을 실제 플레이어로 바꾼다. 이 기기 사람은 XR Origin의 `PlayerBody`, 상대는 아바타(`NetworkPlayer` 프리팹)의 `AvatarBody`가 맞는다. 자기 아바타의 히트박스는 끈다 |
| 상태 동기화 | `GameStateSync`(GameFlow의 NetworkObject). 호스트 상태를 `NetworkVariable<GameState>`로 두고, 상태가 바뀔 때마다 RPC로도 보내 한 틱 안에 여러 번 바뀌어도 클라이언트 상태 머신이 같은 순서로 지나간다. 클라이언트의 `GameFlowController`는 `DrivesGame = false`로 상태만 비추고 진행은 하지 않는다. 조명·사운드는 양쪽 모두 `StateMachine.StateChanged`를 구독하면 된다 |
| 게임 시작 | 정원 2명이 차면 호스트의 START가 켜진다. 누르면 `LanSession`이 클라이언트에게 시작 메시지(Named Message `BombDefuse.StartGame`)를 보내고, 호스트의 `LanGameStarter`만 `GameFlowController.StartGame()`을 부른다. 게임 진행은 호스트에서만 돈다. RoomScene의 `GameFlowController`는 `Start On Play`를 꺼 둔다(혼자 테스트할 때는 켠다) |

- 보이스챗(Vivox)은 2주차에 붙인다. 템플릿의 `VoiceChatManager`를 그대로 쓸 수 있는지는 그때 정한다.
- 게임 진행은 호스트에서만 돈다. 클라이언트는 상태 머신을 호스트에 맞추고, 퀴즈 화면과 총도 호스트에 맞춰 보여 준다. 총은 NGO의 소유권 이전 대신 Named Message로 맞췄다(총을 껐다 켜는 방식이라 NetworkObject로 만들기 어렵다).
- 아직 맞추지 않은 것: 상대 손에 들린 총이 손을 따라 움직이는 모습(위치만 따라간다).
- 게임 중에 한 명이 나가도 진행은 멈추지 않는다. 다시 접속하면 START가 다시 켜지지만, 이미 시작한 쪽은 새로 시작하지 않는다.

- **asmdef와 단위 테스트는 지금 두지 않는다.** 스크립트는 전부 기본 묶음(Assembly-CSharp)으로 컴파일한다. "`Core`는 다른 폴더의 코드를 모른다"는 원칙은 코드 리뷰로 지킨다.
- 나중에 테스트가 필요해지면 asmdef 없이 `Assets/_Project/Tests/Editor/`에 두면 된다(NUnit이 자동 참조라 Test Runner에서 실행된다).
- `QuizRound`는 시각을 직접 읽지 않고 밖에서 받는다(`Submit(좌석, 선택지, 누른 시각)`, `Tick(현재 시각)`). 멀티에서는 누른 순간의 네트워크 시각을 넘긴다.
- `Gameplay/GameFlowController`가 `GameStateMachine`으로 한 판을 진행한다. 착석 → 규칙 설명 → (퀴즈 → 총 지급 → 사수 턴 → 사격 결과 → 결과 브리핑 → 사망 확인)을 반복한다. 진행자 대사가 있는 단계는 대사를 다 읽을 시간만큼 기다린다. 총은 이 컨트롤러가 `Gun.Present`로 꺼내고 `Gun.Withdraw`로 치운다.
- 자신 쏘기 판정: `Gun`은 실탄·공포탄 모두 레이캐스트해서 맞은 `Hitbox`를 알리고, 진행 컨트롤러가 그 몸이 사수의 몸(`PlayerBody`의 `Damageable`)인지로 구분한다. 레이는 총구보다 조금 뒤에서 쏴서, 총구를 머리에 댔을 때도 맞는다. 쏜 사람 리그의 히트박스가 아닌 콜라이더(이동용 캡슐 등)는 건너뛴다.
- `PlayerBody`는 XR Origin에 붙어 시작할 때 머리(카메라를 따라감)·몸통·양팔 히트박스를 만든다. 팔(`ArmHitboxes`)은 머리 위치와 고개 방향으로 어림한 어깨에서 손(손 추적 중이면 손, 아니면 컨트롤러)까지의 캡슐이다. 상대 기기의 `AvatarBody`도 같은 방식으로 아바타 손까지 잇는다.
- 팔을 맞으면(`BodyPart.LeftArm`/`RightArm`, `DamageOutcome.ArmDisabled`) `PlayerBody`가 그 팔을 늘어뜨리고(`ArmHitboxes.SetLimp`), 그쪽 컨트롤러·손 아래의 상호작용(`XRBaseInteractor`)과 그 표시, 손 모양을 매 프레임 끈다. 새 게임(`Revived`)에서 다시 켠다. 양팔을 다 못 쓰면 얼굴 앞 점(`FacePressPoint`, 눈에서 아래 8cm·앞 10cm)을 `QuizButton.AddPressPoint`로 더해 고개를 숙여 버튼을 누를 수 있다. 그런 사람이 정답을 맞히면 진행 쪽이 총을 꺼내지 않고 `shooter_no_hands` 대사로 사수 턴을 넘긴다. 상대 화면의 아바타는 `NetworkPlayer`(주인)가 못 쓰는 손을 몸 옆으로 늘어뜨려 보낸다. 죽으면 고개를 떨구고 양손을 늘어뜨린 자세로 멈춘다.
- 내 몸: XR Origin의 `AvatarModel`(1인칭)이 내 좌석의 전신 모델을 카메라와 컨트롤러·손에 맞춰 그린다. 머리와 팔은 숨기고(시야를 가리고 컨트롤러·손 모델과 겹침) 몸통·다리만 그린다. 몸은 고개의 좌우 방향만 따르고(고개를 숙여도 몸이 쏠려 가슴이 눈 밑으로 오지 않게), 눈보다 12cm 뒤·12cm 아래에 둔다. 이때 `PlayerBody`의 몸통·팔 캡슐은 숨기고 히트박스는 그대로 쓴다. 상대 기기의 내 아바타는 `NetworkPlayer`가 내 화면에서만 숨긴다.
- 단말기 버튼(`QuizButton`): 레이로 가리키고 트리거, 또는 손가락 끝(컨트롤러의 `Poke Point`)으로 직접 누른다. 단말기는 모델(60×26cm, 높이 약 19cm)을 책상 상판에 13cm 묻어 버튼만 튀어나오고, 버튼은 지름 약 12cm에 중심 간격 약 14cm, 플레이어 기준 왼쪽부터 빨강 A·파랑 B·노랑 C·초록 D다. 총 지급 위치(`GunSpawn_1/2`)는 단말기 오른쪽, 여분 총알 위치(`BulletSpawn_1/2`)는 왼쪽이다. 직접 누르기는 손가락이 버튼 위에서 내려와 윗면을 0.5cm 지나면 인정하고, 다시 1cm 위로 올라와야 다음 누르기가 된다. 옆에서 스치면 눌리지 않는다. 직접 누르는 범위(반지름·윗면 높이)는 버튼 아래의 켜진 렌더러, 곧 보이는 버튼 모델 크기로 잡는다. 버튼 사이가 좁아 가장자리 여유(`Poke Margin`)는 0이다. 누르면 그 손에 짧은 진동.
- 템포 기록: `TempoLog`(GameFlow 오브젝트)가 문제 한 바퀴마다 상태별로 걸린 시간을 `[Tempo]` 로그로 남기고, 게임이 끝나면 한 판 전체 시간을 남긴다. 기다리는 시간은 `GameFlowController`의 Timing 칸(대사 사이 0.4초, 규칙 설명 전후 1초, 문제 안내 뒤 1초, 퀴즈 결과 뒤 1초, 총 지급 전 0.5초, 재촉 7초·7초), 대사 표시 시간은 `HostDialogue`(기본 0.8초 + 글자당 0.08초, 최소 1.5초, 녹음이 있으면 녹음 길이)에서 정한다.
- 화면 효과: `ScreenEffects`가 시야에 붙인 캔버스(깊이 검사를 끈 `UIOverlay` 재질)로 그린다. 중상 비네팅(자기 좌석 `player_wounded`), 표적 비네팅(사수 턴 동안 `gun_handover`의 대상이 자기 좌석이면 가장자리가 어둡게 빨리 뜀), 사망 어두워짐(`player_died`), 결과 글자(`player_won`, 상대 이탈 표시), 새 게임 페이드 인(`Seating`), 사격 실눈(네 방향에서 좁혀 오는 타원 어둠 + 가운데 살짝 어둡게. 내 공격 턴이 되거나 총을 잡으면 효과 없음에서 가장 진할 때까지 5초에 걸쳐 차오른다: `Squint Close Time`, `Squint Grab Close Time`. 쏠 수 있는 시점은 `Gun`의 발사 대기 0.5초가 따로 정한다). 실눈의 흐림만 URP 렌더러 기능으로 그린다: `URP-Performant-Renderer`의 Full Screen Pass `SquintBlur`(재질 `Art/Material/SquintBlur`, 셰이더 `Art/Shaders/SquintBlur`)가 투명 물체 전에 화면을 12번 집어 흐리고(가운데 타원은 살짝, 바깥은 많이), 실눈일 때만 `ScreenEffects`가 켠다. 꺼져 있으면 부담이 없다. Quest 프레임은 헤드셋으로 확인한다. 카메라는 움직이지 않는다(6절 멀미). 자막보다 뒤에 그려서 자막은 항상 보인다.
- 착석 단계는 `GameFlowController`가 진행한다. 시작할 때 이 기기의 플레이어(`SeatedPlayer`)를 자기 의자 뒤에 세우고(이미 자기 의자에 앉아 있으면 그대로 둔다), 다른 좌석의 의자는 앉을 수 없게 막는다. 앉으면 `LockSeat`로 게임이 끝날 때까지 일어날 수 없게 하고, 게임 종료 때 푼다. 멀티에서는 `IsLocalSeat`가 정한 좌석을 쓰고(클라이언트가 시작 알림보다 `Seating` 상태를 먼저 받으면 접속 때 배정된 `AssignedSeat`로 좌석을 안다), 두 좌석이 모두 앉을 때까지 기다린다(경고·강제 착석은 안 앉은 좌석에만).
- 진행자 대사: `HostDialogue`가 대사 CSV를 불러와 `HostLinePool`로 이벤트별 대사를 고르고(직전 대사 제외), `HostSubtitle`(Main Camera 아래 자막)에 띄운다. 표시 시간은 글자 수로 정하고, `{bullets}`는 총알 개수로, `{order}`는 몇 번째 문제인지(첫 번째, 두 번째 …)로 바꾼다. 규칙 설명(`rules_intro`)은 무작위가 아니라 적힌 순서대로 모든 줄을 차례로 말한다(`SayAt`). 들을 좌석을 정한 대사(생존자에게만 하는 `player_won`)는 그 좌석의 기기에서만 띄운다. 자막은 깊이 검사를 끈 재질(`Project/UI Overlay` 셰이더, TMP Overlay 재질)이라 벽·의자에 가려지지 않는다. 대사 id에 녹음(`VoiceBank`, `{bullets}` 대사는 `id_숫자` 녹음을 먼저 찾음)이 있으면 진행자 모델 위치의 AudioSource로 재생하고, 녹음이 자막보다 길면 녹음 길이만큼 기다린다. 목소리 효과(`HostVoiceSettings`)는 Unity 오디오 필터로 걸고, 잡음만 게임 시작 때 녹음 사본에 미리 섞는다(`VoiceNoise`). 소리 처리를 C#으로 오디오 스레드에서 하지 않는다(`OnAudioFilterRead`): 메모리 정리(GC) 때 함께 멈춰 소리가 반복된다(에디터에서 0.5초 멈춤 확인).
- `Gun`이 `Revolver`를 직접 들고 있다. 멀티에서는 호스트의 총만 약실을 쓰고, 클라이언트의 총은 `ResolvesShotsRemotely`로 판정을 호스트에 맡긴다(약실 상태는 호스트만 안다).
- 게임 이벤트: `GameEvents.Raise`로 [07 문서](07_event_list.md) 3절의 이벤트를 낸다. 이벤트 목록과 함께 오는 정보는 `Core/GameEventCatalog`. 효과음은 `EventSoundPlayer`(GameFlow 오브젝트)가 받아 `SoundBank` 에셋(`Audio/SoundBank.asset`)에서 이벤트별 소리·위치·볼륨을 찾아 재생한다. 소리 위치는 의자·단말기·퀴즈 화면·총·진행자·맞은 지점 중에서 고른다.
- 사운드 연결 도구: 메뉴 **BombDefuse > Sound Hookup**. 효과음 표·목소리 표를 만들고 씬에 설치하며, `Audio/SFX`·`Audio/Voice` 폴더의 파일을 이름으로 자동 연결하고 빠진 소리를 보여 준다. 녹음 목록(CSV) 내보내기, Play 중 이벤트 시험 재생도 한다.
- `Presentation/GunEffects`(발사음·딸깍·공이치기 소리, 진동, 반동, 발사 궤적·총구 섬광·명중 표시, 공포탄 연기 표시)와 버튼 눌림·색 표시. 소리는 클립 칸에 넣은 효과음을 쓰고, 칸이 비면 그 소리는 나지 않는다. 반동은 총 모델을 흔든다.
- 총 모델은 에셋 스토어의 **Reichsrevolver M-1879**(`Assets/Reichsrevolver_M1879`, 쓰는 FBX·1024/256 텍스처만 저장소에 포함)다. `BombDefuse > Set Up Revolver Model` 메뉴가 `Prefabs/Pistol`의 임시 모양을 이 모델로 바꾸고, 패키지의 Standard 재질 대신 URP Lit 재질(`Art/Material/Revolver_*.mat`, 1024 텍스처)을 만든다. 패키지의 Animator와 데모 스크립트는 뺀다.
- `Presentation/RevolverModel`이 모델의 뼈를 직접 움직인다: 실린더 옆으로 열기(크레인 축으로 45도), 실린더 돌리기(반대 손으로 실린더 손잡이 `CylinderHandle`을 그립으로 잡고 실린더 축 둘레로 돌린 각도만큼. 방아쇠마다 60도. 모습만 바뀌고 약실은 그대로), 공이치기, 총알 수만큼 탄피 보이기. 판정과는 관계없는 모습이다. 탄피가 보이는 칸은 실제 약실 위치와 관계없다.
- 손목 스냅은 `Gun`이 총열 축 회전 속도로 잡는다(540도/초 이상이 두 프레임 이어지면). 왼쪽이면 열고 오른쪽이면 닫는다.
- 멀티: 사수 기기가 보내는 총 위치에 실린더 모습(열림, 돈 각도, 보이는 총알 수)을 함께 실어 상대 화면도 같은 모습을 보인다.
- 시연 모드: `GameFlowController`의 `Demo Mode`를 켜면 `Demo Questions Csv`(`questions_demo.csv`)를 파일 순서대로 내고(`QuizDeck`을 순서대로 만듦, 공포 단계 비율은 쓰지 않음), `Demo Live Shots`(코드 기본값 "4, 5, 8")에 적은 번째 발사만 실탄이 된다(그 사이는 공포탄, 마지막 번호 뒤로는 무작위). RoomScene 값은 "3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15"로, 계획대로면 6번째 발사로 끝나고([10 문서](10_demo_script.md)), 6번째가 빗나가도 그 뒤 발사가 모두 실탄이라 여분 문제 안에서 끝난다. 약실은 `Revolver.SetScript`로 발사마다 실탄 칸이나 빈 칸으로 실린더를 몰래 돌린 뒤 쏘므로 총알 개수와 진행자의 개수 안내는 그대로 맞는다. 게임을 새로 시작할 때마다 문제와 발사 순서가 처음부터다. 약실과 출제는 호스트만 하므로 호스트 기기의 빌드에서 켜져 있어야 한다. 지금 RoomScene은 켜져 있다(발표 준비). 무작위로 플레이테스트할 때는 끈다
- 문제 읽기 테스트: `Presentation/QuizReadTest`(GameFlow 오브젝트)가 `questions.csv`의 문제를 파일 순서(id 순)대로 한 문제씩 5초(`Seconds Per Question`) 동안 퀴즈 화면에 띄우고, 자막에 "읽기 테스트 10/53 · q810 · 57자"처럼 몇 번째인지·id·글자 수를 띄운다. 시간 줄도 5초 동안 줄어든다. Play 중 메뉴 **BombDefuse > Quiz Read Test**로 켜고 끄거나, `Run On Play`를 체크하고 Play. `Start Number`로 시작 번호를 정한다. 로비에서만 돌고 끝까지 보면 처음부터 다시 돈다. 게임을 시작하면 멈춘다.
- `Gameplay/TestMannequin`은 상대 자리의 테스트용 마네킹이다. 혼자 테스트할 때만 쓰고, 멀티에서 START를 누르면 숨긴다.
- **수치 읽기**: `TuningConfig` 에셋은 하나만 두고, 게임 진행 컨트롤러가 Inspector로 연결해서 필요한 값만 각 로직에 넘긴다. `Core` 클래스는 설정 파일을 모르고 숫자만 받는다(예: `new Revolver(약실 수, 총알 수)`).
- ScriptableObject는 Play 중에 Inspector에서 바꾼 값이 멈춘 뒤에도 남는다. 값을 바꿨으면 규칙서 수치 표도 같이 고친다.

## 4. 어려운 문제와 해결 방법

| 문제 | 위험 | 해결 |
|---|---|---|
| **먼저 누르기 판정** | 호스트는 지연이 0이라 항상 유리하다 | 클라이언트가 누른 순간의 **네트워크 시간**(NGO `ServerTime`)을 함께 보낸다. 호스트는 그 시간으로 비교한다. 아주 근소한 차이의 처리는 테스트 후 정한다 ([확장 E10](02_rules_extended.md#e10-동시-판정-)) |
| **머리 피하기와 명중 판정** | 사수가 보는 상대 머리 위치가 과거 위치다 | 판정은 **호스트가 자기 시점의 대상 위치로** 한다. 공이치기 1.5초 지연으로 대상에게 반응할 시간을 준다. 발표 환경(LAN)에서는 지연이 작아서 체감 문제가 거의 없다 |
| **총 잡기 동기화** | 물리 오브젝트를 네트워크로 동기화하면 떨림, 소유권 충돌이 생긴다 | 총은 **사수만 잡을 수 있게** 하고 그때 소유권을 넘긴다. 던지거나 떨어뜨리면 일정 시간(규칙서 수치 표) 뒤 테이블로 돌아온다. 물리 던지기는 지원하지 않는다 |
| **착석 유지** | 플레이어가 의자를 떠나면 판정이 깨진다 | 착석 이후 게임이 끝날 때까지 **두 사람 모두 일어날 수 없게** 한다. 손 입력은 막지 않는다. 총은 사수만 잡을 수 있다. 머리는 HMD를 따라간다 |
| **아바타** | 전신 IK는 시간이 많이 든다 | 필수 버전: **머리 + 손 + 머리를 따라가는 몸통**(목 아래로 오프셋). 앉아 있는 게임이라 이 정도로 충분하다 |
| **부위 판정** | 히트박스가 아바타와 어긋난다 | 머리(구)·몸통(캡슐)·양팔(캡슐) 히트박스를 아바타 본에 붙인다. 디버그 모드에서 히트박스가 보이게 한다 |
| **멀미** | 죽거나 맞을 때 카메라를 강제로 움직이면 멀미가 난다 | 사망은 페이드아웃 + 사운드로 연출한다. 화면 흔들림은 공포 단계가 오를 때의 지진 하나만 쓴다: 쿵 하는 순간과 벽이 다가오는 4초 동안 XR Origin의 카메라 오프셋을 1.2cm·0.8도 안에서 흔든다 (`DreadAtmosphere`의 `Quake View` 값, 0이면 끔). 헤드셋으로 멀미를 확인하고 세기를 정한다 |
| **진행자 목소리** | 실시간 변조는 튜닝이 어렵다 | 녹음 후 **DAW에서 미리 변조**해서 파일로 넣는다. 일관성이 생기고 런타임 비용도 없다 |
| **성능** | VR은 72~90fps를 유지해야 한다. 공포 조명은 실시간 그림자 때문에 무겁다 | 정적 조명은 베이크하고, 실시간 라이트는 2~3개로 제한한다. 깜빡임은 라이트 강도만 바꾼다. 매주 프로파일러로 확인한다 |

## 5. 협업 기술 규칙

- **씬 충돌 방지**: Unity 씬 파일은 병합이 거의 불가능하다. 메인 씬은 메인 개발자만 수정하고, 다른 사람은 **프리팹이나 개인 테스트 씬**에서 작업한다.
- **UnityYAMLMerge**: `.gitattributes`에 설정은 되어 있지만, **각자 로컬 git config에 merge 드라이버를 등록해야** 동작한다. 1주차에 전원 설정한다.
- **Git LFS**: `.gitattributes`에 모델·오디오·이미지가 LFS로 설정되어 있다. 전원 `git lfs install`을 해야 한다. 안 하면 파일이 깨진다.
- **브랜치**: main에서 기능별 브랜치를 따서 작업하고 main에 병합한다. main은 항상 빌드가 되는 상태를 유지한다. 두 가지를 자주 한다.
  1. **작업 전에 main을 가져온다.** GitHub Desktop에서 `Fetch origin` → `Branch > Update from main`.
  2. **작업한 내용은 자주 main에 병합한다.** 기능이 작게라도 동작하면 Pull Request를 올려 합친다. 오래 쌓아 두면 충돌이 커진다.
- **모델 규격**: 1 unit = 1m, Y-up, 피벗 위치 사전 합의 (총은 손잡이, 버튼은 바닥면).

## 6. 위험 요소 순위

| 순위 | 위험 | 대응 |
|---|---|---|
| 1 | 네트워크 통합이 3주차에 터진다 | 1주차에 "두 명이 접속해서 서로 머리와 손이 보이는" 상태를 반드시 만든다 |
| 2 | 폴리싱 기간에 확장 기능을 너무 많이 넣는다 | 5주차 말에 **기능 동결**. 6주차는 버그 수정과 발표 준비만 한다 |
| 3 | 에셋이 늦게 들어온다 | 1주차부터 **회색 박스(임시 도형)** 로 개발한다. 에셋은 나오는 대로 교체한다 |
| 4 | 발표 현장 네트워크 | LAN과 백업 빌드, 시연 영상까지 준비한다 |
| 5 | 보이스챗 품질·에코 | 2주차에 Vivox를 붙여서 일찍 테스트한다 |

## 7. Claude 활용 팁

- 이 `docs/` 폴더를 Claude에게 먼저 읽게 하면 규칙과 구조를 알고 시작한다.
- 요청은 **작게, 구체적으로** 한다. "게임 만들어줘"가 아니라 "`Revolver` 클래스: 6칸 약실, 방아쇠 당기면 한 칸 진행, 실탄 여부 반환".
- Claude가 만든 코드는 **반드시 직접 읽고 이해한 뒤** 병합한다. 발표에서 질문받았을 때 설명할 수 있어야 한다.
