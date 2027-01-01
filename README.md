# Hmmsim Metro 컨트롤러 브리지

TAITO SLPH-00051 + ELECOM JC-PS101USV용 Windows x64 컨트롤러 브리지. 프로그램 하나에서 Hmmsim Metro의 Arduino 인터페이스와 JR EAST Train Simulator(JRETS) 211계를 골라 연결한다. 화면은 WinUI 3와 [DevWinUI](https://github.com/ghost1372/DevWinUI)로 만들었다.

## 다운로드

[GitHub Releases](https://github.com/hanabi-flex/hmmsim-controller-bridge/releases/latest)에서 Windows x64 배포 ZIP을 내려받을 수 있습니다.

## 실행

1. Windows 10 2004 이상의 x64 PC를 준비한다. .NET과 Windows App SDK는 프로그램 폴더에 들어 있어 따로 설치하지 않는다.
2. 배포 ZIP을 풀고 `MetroBridge.exe`를 실행한다. 직접 빌드했다면 `dist\MetroBridge\MetroBridge.exe`를 실행한다. `bin` 폴더에는 실행에 필요한 구성 요소가 들어 있으므로 실행 파일만 따로 옮기지 말고 폴더를 통째로 사용한다.
3. **운전** 화면에서 게임을 고른다. Hmmsim Metro는 [사용 설명서](docs/USER.md), JRETS는 [JRETS 211계 실험 모드](docs/JRETS-211.md)를 따른다.

실제 SLPH-00051 + JC-PS101USV에서 HID 입력과 정규 노치, 버튼, USB 탈착을 확인했다. P0/P4는 동일 보고서로 매우 빠른 이동에서 오판할 수 있으며 실제 P0에 놓고 수동 동기화한다. SerialLoom 0.5.2 COM10↔COM11 및 311025 차량의 정차 상태에서 정수·소수점 역행 및 제동 연동을 실제 확인했다. 311070 차량에서 사용자 설정 버튼과 실제 저속 가속, 제동, 정차도 확인했다. 다른 차종 및 고속·장시간 운전은 미검증이다.

위 결과는 v0.2.0 이하의 프로그램으로 얻었다. 통합 프로그램(v0.3.0)도 실제 컨트롤러로 Hmmsim Metro와 JRETS 211계에 연결해 정상 동작을 확인했다. 시험 범위는 [시험 결과](docs/TESTS.md#v030-통합-프로그램-실기-시험)에 적었다.

## 빌드 및 검사

.NET 10 SDK를 설치하고 Windows PowerShell에서 `.\build.ps1`을 실행한다. 처음에는 NuGet 패키지와 HIDMaestro v2.4.2를 내려받으므로 인터넷 연결이 필요하다. 빌드 후 자동 테스트와 GUI 시험까지 실행한다.

- `dist\MetroBridge`: 프로그램
- `dist\tools`: 자동 테스트와 진단 명령 (.NET 10 Runtime 필요)

## 문서

- [JRETS 211계 실험 모드](docs/JRETS-211.md)
- [아키텍처 및 요구사항](docs/ARCHITECTURE.md)
- [프로토콜](docs/PROTOCOL.md)
- [가상 COM 및 사용자 설명서](docs/USER.md)
- [시험 절차와 결과](docs/TESTS.md)
- [의존성 및 알려진 제한](docs/LIMITATIONS.md)

소스 코드는 `src`, 테스트 코드는 `tests`, 빌드 결과는 `dist`에 있다.

- [HID 실제 컨트롤러 검사 결과](measurements/hid-live-results.md)

- [SerialLoom 및 Hmmsim Metro 실제 연동 결과](measurements/hmmsim-serial-integration-results.md)

- [사용자 버튼 매핑 및 실제 주행 검증](measurements/hmmsim-button-driving-results.md)

## 라이선스

[MIT](LICENSE). 변경 기록은 [CHANGELOG.md](CHANGELOG.md)를 참고하세요.

