# MetroBridge

**한국어** | [English](README.en.md) | [日本語](README.ja.md)

PlayStation용 전차로GO! 컨트롤러 TAITO SLPH-00051로 Hmmsim Metro와 JR EAST Train Simulator(JRETS)를 운전할 수 있게 해 주는 Windows 프로그램입니다. 컨트롤러의 역행·제동 핸들과 버튼을 읽어 게임이 받는 신호로 바꿉니다.

![운전 화면](docs/images/ko/drive.png)

그림은 가상 컨트롤러로 찍은 예시입니다.

## 주요 기능

- **두 게임 지원**: 프로그램 하나에서 Hmmsim Metro와 JRETS 211계(실험 기능)를 골라 연결합니다.
- **핸들 위치 그대로**: 역행 P0\~P5와 제동 B0\~B8, EB를 게임 노치에 맞추고, 지금 어떤 값을 보내는지 화면에 보여 줍니다.
- **차량별 프로필**: 차량마다 노치 값과 다섯 버튼의 기능을 바꿀 수 있습니다. 소수점 노치도 보낼 수 있습니다.
- **분리 시 비상제동**: 운전 중 컨트롤러가 빠지면 비상제동을 보내고, 다시 동기화할 때까지 역행을 보내지 않습니다.
- **한국어, 영어, 일본어**: [번역 파일](docs/guide/translate.md)을 추가하면 다른 언어로도 표시할 수 있습니다.
- **업데이트 알림**: 새 정식 릴리즈가 있으면 시작할 때 알려 줍니다.

## 지원 환경

| 구분 | 필요한 것 |
| --- | --- |
| PC | Windows 10 2004 이상 또는 Windows 11, x64 |
| 컨트롤러 | TAITO SLPH-00051 + ELECOM JC-PS101USV USB 변환기 |
| Hmmsim Metro | 가상 COM 포트 쌍([SerialLoom](https://www.serialloom.com/download/) 등) |
| JRETS 211계 (실험 기능) | USB/IP 드라이버(SerialLoom에 포함), Steam Input, 관리자 권한 |

실제 컨트롤러로 두 게임을 확인했지만 시험한 차량은 많지 않습니다. 다른 차량과 고속·장시간 운전은 확인하지 않았습니다. 시험한 범위는 [시험 결과](docs/TESTS.md)에 있습니다.

## 다운로드와 사용 안내

[GitHub Releases](https://github.com/hanabi-flex/MetroBridge/releases/latest)에서 받을 수 있습니다.

| 종류 | 설명 |
| --- | --- |
| 포터블형 (`.zip`) | 압축을 풀고 `MetroBridge.exe`를 실행합니다. |
| 설치형 (`.msix`) | 시작 메뉴에 등록됩니다. v0.4.0부터 제공합니다. |

- [사용 안내](docs/guide/usage.md): 설치, 게임 연결, 문제 해결
- [번역 파일 만들기](docs/guide/translate.md)
- [변경 기록](CHANGELOG.md)
- [알려진 제한](docs/LIMITATIONS.md)

버그 신고와 기능 제안은 [GitHub 이슈](https://github.com/hanabi-flex/MetroBridge/issues)에 남겨 주세요.

## 빌드

[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)를 설치하고 Windows PowerShell에서 실행합니다. Visual Studio는 필요하지 않습니다. 처음에는 NuGet 패키지와 HIDMaestro를 내려받으므로 인터넷 연결이 필요합니다.

```powershell
.\build.ps1
```

자동 테스트와 화면 시험까지 마치면 `dist`에 다음 파일이 만들어집니다.

- `MetroBridge`: 바로 실행할 수 있는 프로그램 폴더
- `MetroBridge-v버전-win-x64.zip`: 포터블형
- `MetroBridge-v버전-win-x64.msix`: 설치형. 서명하려면 `-CertificateThumbprint`와 `-TimestampUrl`을 지정합니다. 자체 서명 인증서라면 사용자가 등록할 `MetroBridge.cer`도 만들어집니다. 서명하지 않은 파일은 Windows에 설치되지 않습니다.
- `tools`: 자동 테스트와 [진단 명령](docs/TESTS.md#진단-명령)

## 개발 문서

- [요구사항 및 아키텍처](docs/ARCHITECTURE.md)
- [Hmmsim Metro 프로토콜](docs/PROTOCOL.md)
- [JRETS 211계 실험 모드](docs/JRETS-211.md)
- [SerialLoom과 HidHide를 대신할 방법 조사](docs/DRIVERS.md)
- [시험 절차와 결과](docs/TESTS.md), [실측 기록](measurements/README.md)

## 라이선스

[MIT](LICENSE). 함께 배포하는 구성 요소의 라이선스는 프로그램 폴더의 `licenses`에 있습니다.

MetroBridge는 개인이 만든 비공식 프로그램이며 게임 개발사, TAITO, ELECOM과 관련이 없습니다.
