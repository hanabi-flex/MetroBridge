# 요구사항 및 아키텍처

## 구성

| 프로젝트 | 내용 |
|---|---|
| `src/MetroBridge.Core` | 입력, 노치 판별, 두 게임 연결. 화면에 의존하지 않는다 |
| `src/MetroBridge.App` | WinUI 3 + DevWinUI 화면, 설정 저장, 이벤트 기록 (`MetroBridge.exe`) |
| `tests/MetroBridge.Tests` | 자동 테스트와 진단 명령 |

`build.ps1`이 게시한 `dist\MetroBridge`에는 `MetroBridge.exe`, `bin`, `lang`, `licenses`만 있다. `MetroBridge.exe`가 `bin\MetroBridge.dll`을 같은 프로세스에서 실행하고, .NET과 Windows App SDK도 `bin`에서 불러온다. `MetroBridge.App.csproj`의 `ArrangePublishFolder`가 이렇게 나누며 SDK 내부 동작에 기대므로, .NET SDK나 Windows App SDK를 바꾸면 게시한 프로그램이 실행되는지 확인한다. 코드에서 `AppContext.BaseDirectory`는 `bin`이고 `Environment.ProcessPath`는 맨 위의 `MetroBridge.exe`다.

`BridgeHost`의 작업 스레드 하나가 컨트롤러를 읽고, 선택한 게임의 `IGameLink`에 입력을 넘긴다.

- `HmmsimLink`: `Engine`으로 시리얼 프레임을 만들어 COM 포트나 [내장 COM 포트](#내장-com-포트)로 보낸다.
- `JretsLink`: `NotchController`로 단수 변화를 계산해 가상 Xbox 360 컨트롤러를 조작한다.

한 번에 한 게임만 연결하며 연결된 동안에는 설정을 바꿀 수 없다. 장치, 시리얼 포트와 가상 컨트롤러는 생성자로 바꿔 넣을 수 있어 실물 없이 전체 흐름을 시험한다.

JRETS의 가상 컨트롤러에는 관리자 권한이 필요하다. 프로그램은 일반 권한으로 시작하고 JRETS에 연결할 때만 관리자 권한으로 자신을 다시 시작한다.

## 내장 COM 포트

운전 화면의 시리얼 포트에서 **MetroBridge 내장 포트**를 고르면 게임이 열 COM 포트를 MetroBridge가 직접 만든다. 포트 쌍과 SerialLoom을 실행할 필요는 없지만 usbip-win2 드라이버는 설치되어 있어야 한다. 설정에는 포트 이름 대신 `MetroBridge`로 저장한다. 드라이버의 특징과 시험 결과는 [조사 문서](DRIVERS.md#serialloom)에 있다.

| 파일 (`src/MetroBridge.Core/GamePort`) | 역할 |
|---|---|
| `IGamePort` | `HmmsimLink`가 쓰는 인터페이스. 테스트는 가짜 포트로 바꿔 넣는다 |
| `VirtualPort` | 서버와 드라이버 연결을 묶고 순서를 지킨다 |
| `UsbipServer`, `SerialDevice`, `CdcDescriptors` | 127.0.0.1의 TCP 18540번에서 USB 시리얼 장치를 흉내 낸다 |
| `UsbipController` | usbip-win2 드라이버에 꽂기와 분리를 요청한다. 자신의 서버에 연결된 장치만 분리한다 |

- Hmmsim Metro와 내장 포트를 고른 동안에는 연결하지 않아도 꽂아 둔다. 연결을 해제할 때 뽑으면 게임에서 포트를 다시 골라야 하기 때문이다. JRETS나 다른 포트를 고르거나 프로그램을 끝내면 뽑는다.
- 게임이 포트를 열었는지는 드라이버의 읽기 요청과 통신 설정(115200 8N1)으로 판단한다. 다른 프로그램이 새 포트를 잠깐 열어 보는 것과 구분하기 위해서다.
- 포트를 만들지 못하면 5초마다 다시 시도한다. 연결 버튼을 누르면 바로 시도한다.
- 끝낼 때 마지막 프레임을 게임이 읽도록 0.2초 기다린 뒤 뽑는다.

배포판은 `CdcDescriptors.MayBeUsed`가 `false`라서 목록에 내장 포트가 없고, 설정 파일에 적어도 장치를 꽂지 않는다. 시험용 ID를 쓰는 빌드는 `-p:TestUsbId=true`로만 만들 수 있으며 다른 사람에게 주지 않는다. `build.ps1`은 이 값을 항상 끈다.

## HidHide 자동 설정

`HidHideSetup`이 설정을 읽고 다른 것만 쓴다. 드라이버는 `IHidHideControl`로 분리되어 있어 테스트는 실제 HidHide를 열지 않는다. 드라이버가 받은 값을 검사하지 않고 저장하므로 다음 규칙을 지킨다.

- `\\.\HidHide`는 한 번에 한 프로그램만 열 수 있다. 읽기부터 쓰기까지 열어 두어 그 사이에 다른 프로그램이 바꾸지 못하게 한다.
- 드라이버는 목록의 실제 길이보다 약 두 배 큰 크기를 알려 준다. 빈 문자열이 나오면 목록이 끝난 것으로 보고 뒤는 버린다. 읽은 버퍼를 다시 쓰지 않고 `MultiString`으로 새로 만든다.
- 허용할 프로그램, 숨길 장치, 숨기기 순서로 쓴다. 목록을 쓴 뒤 다시 읽어 다르면 멈추므로 숨기기를 켜지 않는다.
- 프로그램 경로는 `QueryFullProcessImageName`이 알려 주는 `\Device\HarddiskVolumeN\...` 형식이다. 비교할 때 대소문자를 구분하지 않는다.
- 변환기를 꽂거나 뽑는 것은 `DeviceWatcher`로 직접 감시한다. Hmmsim을 선택한 동안 `BridgeHost`는 등록된 장치만 기다리고 장치 목록을 다시 찾지 않는다.
- 직접 추가한 항목만 preferences.json의 `HidHideEntries`에 적어 두고, 지울 때 이 항목만 지운다.

`MetroBridge.Tests.exe hidhide`는 실제 설정을 읽어 무엇을 바꿀지 보여 주고 쓰지는 않는다.

## 언어

화면 문구는 `src/lang`의 `ko-KR.json`, `en-US.json`, `ja-JP.json`에 있다. `LanguageCatalog`가 프로그램의 `lang` 폴더와 `%LocalAppData%\MetroBridge\lang`을 차례로 읽고, 같은 언어가 있으면 뒤의 파일을 사용한다. 파일 형식과 규칙은 [번역 파일 만들기](guide/translate.md)에 있다.

- 화면을 바꾸지 않고 언어를 바꿀 수 있도록 `Strings`가 바인딩에 변경을 알린다.
- 문구가 없거나 중괄호 이름이 영어와 다르면 영어로 표시한다.
- 설정은 기능의 이름이 아니라 키로 저장하므로 언어와 관계없이 같은 파일을 쓴다. 기본 프로필의 이름은 사용자가 바꾸지 않았을 때만 번역한다.

## 업데이트 확인

`Updates`는 시작할 때 `https://github.com/hanabi-flex/MetroBridge/releases/latest`가 이동하는 주소에서 버전을 읽는다. 이 주소는 초안과 시험판을 제외한 최신 정식 릴리즈를 가리킨다. GitHub API는 IP당 요청 제한에 걸릴 수 있어 사용하지 않는다. 태그는 `vX.Y.Z` 형식이어야 한다.

## 배포 형식

`build.ps1`은 포터블형 ZIP과 설치형 MSIX를 함께 만든다. 설치형은 `MetroBridge.App.csproj`를 `Msix=true`로 다시 빌드한 것이며 중간 파일은 `bin\msix`와 `obj\msix`에 따로 둔다.

- `Package.appxmanifest`에서 파일과 레지스트리 가상화를 끄므로 두 형식이 `%LocalAppData%\MetroBridge`의 설정을 공유한다.
- 게시자 이름은 서명 인증서의 주체와 같아야 한다. 공개한 뒤 바꾸면 다른 프로그램으로 취급되어 업데이트되지 않는다.
- 릴리즈할 때 `Directory.Build.props`와 `Package.appxmanifest`의 버전을 함께 바꾼다. 다르면 `build.ps1`이 멈춘다.
- 관리자 권한으로 다시 시작할 때 설치형은 `shell:AppsFolder` 주소로 실행한다.

### 자동 빌드

`.github/workflows/build.yml`은 `main`이나 PR에 변경을 올릴 때마다 GitHub가 제공하는 Windows PC에서 `build.ps1`을 실행한다. 만든 ZIP과 MSIX는 서명하지 않은 채로 실행 기록에 14일 동안 보관하며, GitHub에 로그인한 사람은 누구나 받을 수 있다. 릴리즈는 만들지 않는다.

- `global.json`은 더 새로운 .NET이 설치된 PC에서도 .NET 10 SDK로 빌드하게 한다. 자동 빌드의 정확한 SDK 버전은 GitHub가 설치해 둔 것에 따라 바뀔 수 있으며 실행 기록에 남는다.
- 액션은 태그가 아니라 커밋으로 고정한다. 버전을 올릴 때는 커밋과 주석의 버전을 함께 바꾼다.
- 이전 빌드의 파일이 섞이지 않도록 캐시를 쓰지 않는다.

## Hmmsim Metro 처리 흐름

1. Joystick: Windows HID 인터페이스를 열거하여 VID_0925&PID_8888의 8바이트 보고서를 직접 읽는다. 프로그램은 500ms 읽기 타임아웃과 오류 후 핸들 재개방을 지원한다. IInput 인터페이스를 통해 교체할 수 있다.
2. Calibration: 기준점과 고정된 상대 핸들 조건에서 입력 변화 비트를 수집하여 역행, 제동 및 물리 버튼의 마스크를 독립 계산한다. 예상된 P0/P4 중복 외의 중복, 그룹 간 겹침, 기준 불일치가 있으면 연결을 차단한다.
3. Stable: 설정된 시간 동안 동일한 후보값이 유지될 때 확정하는 안정화 필터다. 과도기에는 이전 확정값을 유지하며 새 정규 위치의 연속 관측 시간이 필터를 충족해야 출력값을 변경한다. 판별 불확실 시 노치 프레임 전송을 중지한다.
4. Profile: 물리 핸들을 출력 노치로 변환한다. 원핸들은 물리 제동 단계가 B0이 아니면 역행 0을 출력한다.
5. ButtonState: 버튼의 상승 에지 및 유지 상태를 처리한다. Hold, Toggle, Pulse를 지원한다. Pulse는 한 송신 주기의 활성값 후 비활성값을 출력한다.
6. Protocol: 공식 키 및 값 범위, 구분자, 중복 키를 검증하고 불변 문화권 소수점 표현을 사용한다.
7. SerialOutput: IOutput을 구현하며 SerialPort의 115200/8/N/1, ASCII 설정을 사용한다. 제한된 송신 타임아웃과 예외 처리를 사용한다.
8. Engine: 위 구성 요소로 하나의 입력-출력 처리 흐름을 구성한다.
9. BridgeService: 설정 저장, 이벤트 기록과 100ms 화면 갱신을 맡는다. 입력은 장치 보고서가 도착하는 즉시 처리하고, 통신은 설정된 50~100ms 주기다.

## 입력 등록

P0/B0, 버튼 해제를 기준으로 21개 위치를 저장한다. 등록 과정에서 단독 조작의 비트 패턴을 기록하므로 변환기의 버튼 번호를 추측하지 않는다. 역행·제동은 마스크로 분리하며 버튼은 변화 마스크가 모두 충족되어야 활성화한다. 실측 원시 HID의 필드를 사용한다. 역행은 byte[1] bit 0 및 byte[3], 제동은 byte[1] 상위 4비트, 버튼은 byte[1] bit 1\~3 및 byte[2] bit 0\~1로 구분한다. 실측 프로필은 자동 적용되며 다시 등록할 수 있다.

## 설정과 안전성

Hmmsim 설정과 연결 설정은 사용자별 LocalAppData/MetroBridge/settings.json, JRETS 버튼은 같은 폴더의 jrets-buttons.json, 언어와 업데이트 확인은 preferences.json에 저장한다. 앞의 두 파일은 읽을 수 없으면 `*.invalid.json`으로 복사한 뒤 기본값으로 시작하고, preferences.json은 복사하지 않고 기본값을 쓴다. preferences.json은 연결 중에도 바꿀 수 있고 내보내기에 포함하지 않는다. 테마는 DevWinUI가 Windows 앱 저장소(포터블형은 레지스트리)에 따로 저장한다. 파일 교체로 기존 설정을 보존하며 유효성 검사를 수행한다. 설정 화면에서 JSON 내보내기 및 가져오기를 지원한다.

DSD 및 역전기는 처음에 미전송 상태이며 명시적 선택 또는 버튼 매핑으로 변경한다. 버튼에 해당 키가 할당된 경우 버튼 설정이 우선한다. 미등록 장치는 자동 연결하지 않는다. 연결 해제 시 지정 노치 전송은 선택 사항이며 연결이 이미 끊긴 경우 전송 실패 가능성이 있다. 통신 실패나 장치 연결 해제 시 송신 리소스를 정리하고, 재연결 선택 시 다시 시도한다.

## 조사

- Hmmsim 공식 Arduino 안내: https://www.jeminie.kr/Arduino (역행/제동 값, 메시지 문법, 소수점 샘플)
- 컨트롤러 관련 자료: https://autotraintas.hariko.com/ , https://traincontrollerdb.marcriera.cat/ , https://www.konkyu.net/DenGoControllerInterface (실제 변환기 매핑 근거로 사용하지 않음. 일부 페이지는 문자 인코딩 또는 JavaScript 때문에 상세 내용을 확인하지 못함.)
- DevWinUI: https://github.com/ghost1372/DevWinUI
- Windows App SDK 자체 포함 배포: https://learn.microsoft.com/windows/apps/package-and-deploy/self-contained-deploy/deploy-self-contained-apps
- SerialLoom 제품 문서: https://www.serialloom.com/docs/


## P0/P4 보정

연속 두 보고서로 입력 후보를 확인하고 이전 위치와 진입 방향을 유지한다. 알려진 역행 무단 코드(byte[1] bit0=0, byte[3]=7F)는 위치 이력을 변경하지 않는다. P1에서 공통값은 P0, P3/P5에서 공통값은 P4, P2에서 공통값은 이전 이동 방향으로 보정한다. 방향 근거가 없는 경우 출력 차단 및 P0 동기화를 요청한다. 시작 또는 USB 재연결 시 공통값만으로는 위치를 확정할 수 없다. 너무 빠른 이동으로 중간 보고서가 누락되면 실제 P0을 P4로 오판할 수 있으며 Denconv 4.18에도 동일한 한계가 실측되었다. GUI의 P0 동기화 버튼으로 복구한다. 진단 및 실측 결과는 ../measurements/hid-live-results.md 참조.

컨트롤러만 빠지면 변환기는 계속 보고서를 보내며 byte[4]가 00이 아니다. 작업 스레드는 이때 컨트롤러가 분리된 것으로 처리하고, 다시 연결되거나 장치를 새로 연 뒤 500ms 동안은 보고서를 해석하지 않는다. 분리되면 위치 이력을 버린다. Hmmsim에는 분리된 동안 비상제동 프레임을 보내고, JRETS에는 비상제동 명령을 한 번 보낸다. 이후 P0을 다시 동기화할 때까지 출력을 차단한다. 근거는 ../measurements/hid-reattach.md 참조.

프로필 편집 화면은 물리 버튼별 기능의 표시명, 동작 및 프로토콜 허용값을 드롭다운으로 제공한다. 저장 데이터는 기존 Key, Mode, Active, Inactive 형식을 유지한다.
