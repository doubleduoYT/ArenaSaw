# UniBlocks for Unity

**v0.9.0** · `com.hgsoft.unity.blocks` · 바뀐 점은 [CHANGELOG.md](CHANGELOG.md)

엔트리처럼 블록을 조립해서 **유니티 MonoBehaviour C# 스크립트**를 만들고, 기존 C# 스크립트를 **블록으로 불러오는** 에디터 확장입니다. (Unity 2021.3 이상, 2022.3에서 확인)

## 설치

어느 Unity 프로젝트에나 넣을 수 있습니다 (Unity 2021.3 이상, 2022.3에서 확인). 셋 중 편한 방법을 고르세요.

1. **폴더 복사:** 이 폴더(`com.hgsoft.unity.blocks`)를 프로젝트의 `Packages/` 폴더에 그대로 복사합니다. 팀원도 같이 쓰려면 이 방법이 제일 쉽습니다 (버전 관리에 같이 들어감).
2. **디스크에서 추가:** `Window ▸ Package Manager ▸ + ▸ Add package from disk…`에서 이 폴더의 `package.json`을 고릅니다. 여러 프로젝트가 한 폴더를 같이 씁니다.
3. **압축 파일:** `Add package from tarball…`로 `com.hgsoft.unity.blocks-x.y.z.tgz`를 넣습니다 (`npm pack`으로 만들 수 있음).

- 렌더 파이프라인(Built-in / URP / HDRP)이나 스크립팅 백엔드와 상관없이 동작합니다.
- 에디터 전용이라 게임 빌드에는 `UniBlocks.RemoteInput`(아주 작은 정적 클래스)만 들어갑니다.
- **입력 블록:** `키를 누르고 있는가?` 같은 블록은 예전 입력 방식(`Input.GetKey`)으로 코드를 만듭니다. Player Settings의 **Active Input Handling**이
  `Input System Package (New)`만이면 실행할 때 오류가 나니 `Both`로 바꾸세요. 그런 프로젝트에서는 블록 창 위에 경고가 나옵니다.
- 지우려면 Package Manager에서 Remove 하거나 `Packages/com.hgsoft.unity.blocks` 폴더를 지웁니다. 프로젝트에 남는 것은
  `UserSettings/UniBlocksBridge.json`(원격 연결 설정)과 `ProjectSettings/UniBlocksControls.json`(실행 화면 버튼, 만든 경우)뿐입니다.

## 쓰는 법

- **새로 만들기:** `Window ▸ UniBlocks` 또는 프로젝트 창에서 우클릭 `Create ▸ UniBlocks Script`
- **기존 스크립트 열기:** 프로젝트 창에서 .cs 파일 우클릭 `Open with UniBlocks` (또는 창의 `열기` 버튼)
- **저장:** `저장` / Ctrl+S → 보통 .cs 파일이 만들어지고 유니티가 컴파일합니다. 클래스 이름은 파일 이름에 맞춰집니다.
- **오브젝트에 붙이기:** 하이어라키에서 오브젝트를 고르고 `선택한 오브젝트에 붙이기` (컴파일이 끝나면 자동으로 붙음)
- **변수:** 왼쪽 패널에서 만들기 → 필드가 됩니다 (public / [SerializeField] / private, 타입, 처음 값)
- **함수:** `+ 함수 만들기` → `Jump(float power)` 처럼 입력. 안에 기다리기 블록이 있으면 코루틴이 됩니다.
- **일반 C#:** `코드` 카테고리에 지역 변수, 대입(`=`, `+=` …), 메서드 호출, `new`, `foreach`, `for`, `?:`, 형 변환, 배열/리스트 인덱스, `return 값` 블록이 있습니다.
- **블록이 없는 코드:** `C# 직접` 카테고리의 블록에 코드를 그대로 쓰세요.
- **언어:** 툴바의 `English` / `한국어` 버튼 (처음에는 시스템 언어). 생성되는 파일 맨 위에는 `// Coded with HGSoft UniBlocks`가 붙습니다.
- **테마:** 툴바의 `테마` 버튼으로 자동(에디터 스킨 / 폰 설정) → 라이트 → 다크를 바꿉니다.
- 블록 우클릭(또는 길게 누르기): 복사·삭제·함수 고치기·충돌 매개변수 이름 바꾸기
- 블록을 팔레트로 끌어다 놓으면 삭제됩니다.

## 블록 ↔ C#

- 같은 이벤트 블록(예: `매 프레임마다`)이 여러 개면 한 메서드로 합쳐집니다.
- `기다리기`, `계속 반복하기`가 있으면 자동으로 코루틴(`IEnumerator`)이 됩니다.
- 저장한 파일 끝 주석(`UNIBLOCKS-DATA`, v0.2.0 전에는 `BLOCKCODING-DATA`)에 블록 배치가 들어 있어 그대로 다시 열립니다.
  파일을 다른 편집기에서 고치면, 다음에 열 때 C# 코드를 다시 블록으로 바꿉니다.
- 블록으로 바꿀 수 없는 문장(switch, try, 이름 붙인 인자, `out var` 등)과 멤버(프로퍼티 등)는 `C#` 블록에 원문 그대로 들어갑니다.
  실제 게임 스크립트 495개 기준으로 블록의 2.9%만 `C#` 블록입니다 (v0.1.0: 43.1%). 다시 만든 C#은 504개 파일 모두 원본과 뜻이 같습니다.
- **주석은 블록으로 바꿀 때 사라집니다.**

## 블록 추가하기

`Runtime/Library/UnityBlocks.cs`에 한 줄을 추가합니다. C# 템플릿 하나가 코드 생성과 역변환에 모두 쓰입니다.

```csharp
Cmd("jump", Physics, "위쪽으로 %1 만큼 튀어오르기",
    "GetComponent<Rigidbody>().AddForce(Vector3.up * _0_, ForceMode.Impulse);", Num(5));
```

`_0_`, `_1_` … 인자, `_S0_;` 안쪽 블록 자리, `_op1_` 드롭다운 연산자, `_L_` 반복 변수, `_P_` 충돌 이벤트 매개변수.

## 원격으로 코딩하기 (Tailscale / 같은 Wi-Fi)

서버 PC의 Unity 프로젝트를 휴대폰 등 다른 기기의 "UniBlocks" 앱에서 블록으로 편집합니다.
블록 편집은 앱에서 하고, 파일 저장과 컴파일은 서버의 Unity가 합니다.

**서버 PC**
1. 프로젝트를 Unity 에디터로 열어 둡니다. 배치 모드가 아닌 일반 실행이어야 합니다.
2. `Window ▸ UniBlocks Remote`에서 **연결 방식**을 고르고 **원격 연결 켜기**를 누릅니다.
   - **Tailscale** (기본): 어디서나 연결되고 암호화됩니다. 서버 PC와 휴대폰 모두 Tailscale에 로그인해 두세요.
   - **같은 Wi-Fi / LAN**: Tailscale 없이 같은 공유기에 붙은 기기끼리 연결합니다. 암호화되지 않으니 믿을 수 있는 네트워크에서만 쓰세요.
   - **이 PC에서만**: 같은 PC에서 시험할 때.
3. 창에 나온 **주소**(예: 100.x.x.x:7878 또는 192.168.x.x:7878)와 **토큰**을 앱에 넣습니다. 한 번 연결된 서버는 앱의 **저장된 서버** 목록에 남아서 다음부터는 누르기만 하면 되고, 앱을 열면 마지막 서버에 자동으로 연결됩니다.
   토큰은 바꾸지 않는 한 그대로입니다. 원격 연결 창의 **토큰 직접 정하기**로 원하는 토큰을 쓸 수 있고, **이 PC의 새 프로젝트에도 이 토큰 쓰기**를 켜면 새 프로젝트도 같은 토큰으로 시작합니다.
   - 처음 켤 때 Windows 방화벽 창이 뜨면 허용합니다.

**앱**
- Android APK는 아래 개발용 프로젝트에서 만듭니다.
  - 프로젝트: `BlockCodingUnity`
  - 메뉴: `UniBlocks 앱 ▸ Android APK 빌드`
  - 결과 파일: `Build/UniBlocksMobile-ARM64-v<버전>.apk`
- 앱에서 할 수 있는 일: 연결, 스크립트 목록에서 열기, 블록 편집, 저장.
- 저장하면 서버가 컴파일을 마칠 때까지 기다린 뒤, 결과(성공 또는 오류 줄)를 보여 줍니다.
- **실행 화면:** 서버 게임의 카메라 화면을 실시간으로 봅니다 (최대 20fps, 화면 위 UI/OnGUI는 안 보임). 실행 / 일시정지 / 정지, 콘솔 로그(오류를 누르면 그 스크립트를 엶),
  터치 조작(왼쪽 스틱, 오른쪽 끌어서 둘러보기, 버튼).
  - **버튼은 프로젝트마다 정합니다:** `Window ▸ UniBlocks Remote ▸ 실행 화면 조작 버튼`에서 id(게임이 읽을 이름), 글자, 켜고 끄기(토글) 여부를 정합니다.
    `ProjectSettings/UniBlocksControls.json`에 저장되어 팀원과 같이 씁니다. 처음에는 발사·점프·달리기(토글)입니다.
  - 게임에서 터치 조작을 받으려면 `UniBlocks.Input.RemoteInput`을 읽으세요 (`Move`, `LookDelta`, `GetButton("jump")`, `GetButtonDown("jump")`). 앱이 없거나 빌드에서는 0입니다.
    게임 코드가 자체 asmdef 안에 있으면 그 asmdef의 References에 `UniBlocks.RemoteInput`을 추가하세요.
- **빌드:** 서버 Unity에서 Android(APK) 또는 Windows(zip)로 빌드하고 로그를 봅니다. 끝나면 받을 수 있고, Android 앱에서는 받은 APK의 설치 화면이 바로 열립니다.
  - **진행바:** 빌드 로그의 실제 단계(스크립트 컴파일 → 장면 → 셰이더 → 플레이어/APK)를 읽어 퍼센트와 남은 시간을 보여 줍니다.
    단계마다 걸린 시간을 `Library/UniBlocks/BuildTimes-<대상>.json`에 기억해서 두 번째 빌드부터 더 정확해집니다.
  - **파일 이름:** `<제품이름>Mobile-<CPU>-v<버전>.apk` (예: `MyGameMobile-ARM64-v1.2.3.apk`), `<제품이름>-Windows-x64-v<버전>.zip`.
    제품 이름과 버전은 Player Settings의 Product Name / Version을 씁니다. 버전은 `1.2.3` 또는 `1.2.3-alpha`, `1.2.3-beta.2` 같은 형식을 권장합니다.
  - 빌드 설정은 서버 프로젝트의 Build Settings / Player Settings를 씁니다. 결과는 `Builds/UniBlocks/<대상>/`에 최신 것 하나만 남습니다. 디스크가 Android는 3 GB, Windows는 1.5 GB 안 남았으면 빌드하지 않습니다.

**안전장치**
- **접속 범위:** 고른 주소 하나(Tailscale, LAN 또는 127.0.0.1)에만 열리고, 토큰이 맞는 요청만 받습니다. Tailscale에서는 Tailscale이 연결 암호화와 기기 인증을 맡습니다.
- **파일 범위:** `Assets/` 안의 `.cs` 파일만 읽고 쓸 수 있습니다.
- **덮어쓰기 방지:** 앱이 파일을 연 뒤 서버에서 그 파일이 바뀌었으면, 바로 덮어쓰지 않고 먼저 물어봅니다.
- **설정 위치:** `UserSettings/UniBlocksBridge.json`에 저장됩니다. Unity가 git에서 빼는 폴더라서 토큰이 커밋되지 않습니다.

**게임 빌드에 미치는 영향**
- 패키지의 `Runtime` 어셈블리는 에디터에서만 컴파일됩니다.
- `UniBlocks.RemoteInput` 어셈블리(작은 정적 클래스 하나)만 빌드에 들어가며, 빌드에서는 늘 0을 돌려줍니다.
- 플레이어 빌드에는 `UNIBLOCKS_RUNTIME` 심볼이 있을 때만 들어갑니다. 이 심볼은 원격 앱 프로젝트에서만 정의합니다.

**브리지 API** (`Editor/Bridge/BlockBridge.cs`): `X-UniBlocks-Token` 헤더 필요
- `GET /api/hello`
- `GET /api/files`
- `GET|PUT /api/file?path=`: PUT은 `&base=<해시>`로 충돌을 확인
- `GET /api/status`
- `POST /api/play?on=1|0`, `POST /api/pause?on=1|0`
- `GET /api/frame?w=&q=&after=` (JPEG), `GET /api/logs?after=`, `POST /api/input`
- `POST /api/build?target=android|windows`, `GET /api/build` (진행률 `progress`, 남은 시간 `eta`, 단계 `stage`), `GET /api/build/download`
- `GET /api/controls`: 실행 화면 버튼 배치

## 테스트

- `Tools ▸ UniBlocks ▸ Run Self Test` — 블록→C#, C#→블록 왕복과 예제 스크립트 변환을 확인하고 결과 스크립트를 `Assets/BlockCodingTests`에 씁니다.
- 원격 앱 전체 흐름: `UniBlocks 앱 ▸ Windows 빌드 (시험용)` 후 `UniBlocks.exe -bcauto <주소> <토큰> Assets/x.cs <스크린샷 폴더>`
  - 연결, 열기, 수정 후 저장(컴파일 성공), 일부러 낸 오류 표시, 복구 순서로 확인합니다.
  - `-bclive`를 붙이면 실행 화면(실시간 화면, 터치 조작, 로그)과 빌드 화면도 확인합니다.
- `UniBlocks.Tests.RawStats.Run -bcin <폴더>`: 어떤 C#이 `C#` 블록으로 남는지 종류별로 셉니다.
- `UniBlocks.Tests.WindowShot.Run -bcshot out.png -bctheme dark|light`: 블록 창을 그림으로 저장합니다 (일반 실행 에디터).
