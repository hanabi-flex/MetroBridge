# 변경 기록

## v0.3.0 (미출시)

- Hmmsim Metro 브리지와 JRETS 211계 브리지를 `MetroBridge.exe` 하나로 합쳤다. 운전 화면에서 게임을 골라 연결하며 한 번에 한 게임만 연결한다.
- 화면을 WinUI 3와 DevWinUI로 새로 만들었다. 밝은 테마와 어두운 테마를 지원한다.
- JRETS 연결 상태, 게임 목표 노치와 가상 컨트롤러 상태를 화면에 표시한다. 관리자 권한은 JRETS에 연결할 때만 요청한다.
- .NET 10으로 옮겼다. 배포 폴더에 필요한 런타임이 들어 있어 .NET을 따로 설치하지 않는다.
- v0.2.0의 `settings.json`과 `jrets-buttons.json`을 그대로 사용한다.
- 프로그램은 하나만 실행된다. 게임을 바꾸면 Hmmsim의 P0을 다시 동기화해야 한다.
- `Jrets211Bridge.exe`, `Jrets211Settings.cmd`, `HidProbe.exe`와 `build-jrets.ps1`을 없앴다. 원시 입력 확인은 `MetroBridge.Tests.exe probe`로 한다.
- 실제 컨트롤러로 Hmmsim Metro와 JRETS 211계 연결을 확인했다.
- HidHide를 쓴다면 새 `MetroBridge.exe` 경로를 허용 목록에 추가해야 한다.

## v0.2.0

- JR EAST Train Simulator 211계 투핸들 연동을 실험 기능으로 추가했다. 가상 Xbox 360과 Steam Input으로 역행 P0~P5, 완해, HB, B1~B7, EB를 제어한다.
- JRETS 버튼 설정 창에서 다섯 물리 버튼에 경적, EB 리셋, ATS 확인, 경보지속, 정속/억속 2를 지정하고 저장할 수 있다.
- 실기 시험 중 연결을 끊었던 HID 읽기 오류를 수정했다.
- 211계 실제 가속·제동·정차, 공기경적 동시 입력, 주행 중 EB 리셋을 확인했다. 자동 제동 등으로 게임과 물리 노치가 달라지면 다시 동기화한다.

## v0.1.0

- TAITO SLPH-00051 및 ELECOM JC-PS101USV용 Windows x64 HID 입력.
- P0/P4 공통 입력의 위치·이동 방향 이력 기반 보정 및 수동 P0 동기화.
- 사용자별 캘리브레이션과 투핸들/원핸들 차량 프로필.
- A, B, C, SELECT, START 기능·동작·값 선택 UI.
- Hmmsim Metro 공식 Arduino 시리얼 프로토콜 출력. SerialLoom COM 쌍을 통해 연결.
- 자동 테스트 23개 통과. 311025 정차 노치 검증 및 311070 저속 실제 주행, 버튼과 제동 시험 완료.
- 제동 추가 위치 및 전환 기록을 별도 보존.
- 알려진 제한: 극단적으로 빠른 역행 조작 중 중간 입력이 누락되면 P0/P4 판별이 잘못될 수 있다. 실제 P0에서 수동 동기화가 필요하다. 다른 차량 및 고속·장시간 운전은 미검증.
