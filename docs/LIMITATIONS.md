# 외부 의존성 및 알려진 제한

## 라이선스와 배포

- MetroBridge 자체 소스 및 문서: MIT (LICENSE 참조).

- 배포 폴더에 포함하는 구성 요소:
  - .NET 10 런타임, System.IO.Ports, CsWinRT (MIT, `licenses` 폴더)
  - Windows App SDK / WinUI 3, WebView2, Win2D (Microsoft 재배포 조건, `licenses` 폴더)
  - [DevWinUI 12.1.0](https://github.com/ghost1372/DevWinUI) (MIT, `licenses` 폴더)
  - [HIDMaestro v2.4.2](https://github.com/hifihedgehog/HIDMaestro) (MIT, `licenses` 폴더에 제3자 고지 포함)
  - Windows SDK 프로젝션 (Microsoft 재배포 조건, `licenses` 폴더)
  - DevWinUI와 함께 들어가는 Humanizer, Microsoft.CodeAnalysis, System.Composition (MIT, `licenses` 폴더)
- WinMM, HID 및 SetupAPI는 Windows 기본 구성 요소다.
- SerialLoom: 별도로 사용자가 설치하는 MIT 라이선스 프로젝트. 프로그램 배포물에 포함하지 않는다. https://github.com/RahulP5/SerialLoom
- Microsoft-signed usbip-win2 드라이버는 SerialLoom 설치 프로그램의 구성 요소다. 이 배포물에 포함하지 않는다.

## 제한

- Windows SetupAPI와 HID API를 직접 사용한다. 실측 VID_0925&PID_8888, 조이스틱 8바이트 입력 보고서 형식에 한정하여 지원한다.
- P0/P4는 완전히 동일한 정지 보고서를 가진다. 관측된 위치 및 이동 이력으로 보정한다. 매우 빠른 왕복 최종 시험 5회 중 4회에서 복귀 P0가 P4로 판별되었고, Denconv PSFake ON도 같은 최종 상태에서 SIG 4를 표시했다. P0 동기화로 복구할 수 있으나 입력이 누락된 경우의 정확한 절대 위치는 보장되지 않는다.
- 제동 추가 코드 C0, 80, 50, 10, 40 및 공통 F0은 Hmmsim Metro 노치에 직접 배정하지 않고 이전 확정 제동 위치를 유지한다. 직통제동용 추가 실측은 measurements/brake-extended.json에 보존되어 있다.
- 버튼과 역전기 등 값은 공식 허용 범위만 검증한다. 게임의 수용 및 반복 문맥은 실기 검증 대상이다.
- 연결 해제 송신은 물리 시리얼 연결이 유지되어 있을 때만 시도할 수 있다. 결과를 보장할 수 없다.
- 진단 이벤트 로그는 실행 중 UI에 표시하고 LocalAppData/MetroBridge/events.log에 기록한다. 약 1MiB에서 events.previous.log로 순환 보관한다.
- 실제 HID GUI 입력, P0 동기화, USB 분리/재연결은 확인했다. 가상 COM 및 311025 차량 정차 상태의 실제 게임 연동은 검증했다. 311070 차량에서 저속 실제 출발, 가속, 타행과 상용제동 후 정차까지 확인했다. 다른 차량과 고속·장시간 운전은 미검증이다.

- 한 번에 한 게임만 연결할 수 있다. 프로그램은 하나만 실행되며 다시 실행하면 이미 열린 창을 보여 준다.
- 자동 연결은 저장된 장치와 포트가 시작할 때 있어야 동작한다. 나중에 꽂은 컨트롤러는 자동으로 찾지만 연결은 직접 눌러야 한다.
- JRETS 자동 연결은 관리자 권한으로 실행했을 때만 동작한다.
- 연결 중에 컨트롤러 플러그가 USB 변환기에서 잠깐이라도 빠지면 비상제동을 송신하고 동기화를 해제한다. 다시 꽂은 뒤 약 0.5초 동안은 입력을 무시하며, 실제 P0에서 다시 동기화해야 송신한다. JRETS는 게임 창이 활성 상태일 때만 비상제동을 송신할 수 있다. USB 변환기 자체를 뽑으면 비상제동을 보내지 않는다. 두 게임에서 역행 중 분리를 포함해 실제로 확인했다.
- 위와 아래의 차량별 실기 결과는 v0.2.0 이하에서 얻었다. 통합 프로그램(v0.3.0)의 시험 범위는 TESTS.md 참고.
- 311025 차량에 시간표등이 없어 TLS의 실제 반응은 311070 차량에서 확인했다. 교직절환과 회생제동차단 버튼은 정차 상태에서 검증했다.

