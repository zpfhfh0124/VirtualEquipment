# Virtual Equipment — WPF 가상 장비 제어 프로그램

실제 모션보드 없이 장비 PC 제어 소프트웨어의 구조를 구현한 포트폴리오 프로젝트입니다.
C# / WPF / MVVM으로 축 제어, IO, 시퀀스(자동 운전), 알람을 단계적으로 만들어 갑니다.

> 개발 기간: 2026.11 ~ (진행 중) · 1인 개발 · .NET 8 / WPF

## 주요 기능

### 모션 (1주차)

- **가상 모션 축 2개 (X, Y)**: 원점복귀, 절대 이동, 조그(상대 이동), 감속 정지
- **사다리꼴 속도 프로파일**: 가속 → 등속 → 감속 (`a`, `v_max` 설정값 기반)
- **인터락**: 원점복귀 전 이동 금지, 소프트웨어 리밋 초과 금지, 동작 중 중복 명령 금지
  - 버튼 비활성화(UI) + 모델 예외(Core)로 **이중 확인**
- **실시간 상태 표시**: 위치·속도·상태 배지·레일 그림을 50ms 주기로 갱신
- **이벤트 로그**: 명령 시작/완료/중단/오류를 시간순으로 기록
- **단위 테스트**: 시뮬레이션 시간을 직접 돌려(`Tick(dt)`) 동작을 검증

### IO · 시퀀스 · 알람 (2주차)

- **가상 DIO**: 입력 6점(비상정지, 도어, 실린더 상승/하강 센서, 진공, 자재 감지) / 출력 6점(실린더 밸브, 진공, 타워램프 3색, 부저)
  - 실린더는 이동 시간 동안 두 센서가 모두 OFF, 진공은 응답 지연 — 실제 센서 반응을 흉내
- **장치 클래스**: `Cylinder`, `VacuumPad` — 출력 → 센서 확인 → **타임아웃 알람** 패턴
- **상태머신 자동 운전**: 로딩 → 집기 → 검사(OK/NG 분기) → 배출, 13단계
  - 사이클 정지(사이클 마치고 정지) / 즉시 정지 / 비상정지 세 가지 정지 방식
  - 자재를 잡은 채 중단된 경우 재시작 시 NG로 배출
  - 생산 수량, OK/NG, 수율, 택트타임 표시
- **안전 감시 루프(10ms)**: 비상정지 → 축 즉시 정지·원점 해제·시퀀스 중단 / 운전 중 도어 열림 → 감속 정지
- **인터락**: 실린더 하강 중 축 이동 금지, 축 이동 중 실린더 하강 금지, 알람·자동 운전 중 수동 조작 금지 — 화면과 Core가 같은 함수로 확인
- **알람**: 코드 체계(1xx 안전, 2xx 공압, 3xx 모션, 9xx 시퀀스), 중복 방지, 발생·해제 이력, 타워램프·부저 연동
- **고장 주입**: 실린더 고착, 진공 불량을 켜서 알람 동작을 시연·테스트
- **테스트 30개**: 축·IO 단위 테스트(시간 직접 제어) + 장비 통합 테스트(사이클, 타임아웃 알람, 비상정지, 인터락)

## 구조

```
VirtualEquipment.sln
├─ src/
│  ├─ VirtualEquipment.Core/          ← UI와 무관한 장비 로직 (net8.0)
│  │  ├─ Machine.cs                   ← 장비 전체: 안전 감시 루프, 인터락, 타워램프
│  │  ├─ Motion/
│  │  │  ├─ IAxis, IMotionController  ← 모션보드 추상화 인터페이스
│  │  │  ├─ AxisConfig, AxisState, MotionException
│  │  │  └─ Simulation/               ← 가상 보드 (가감속 시뮬레이션, 10ms 루프)
│  │  ├─ Io/
│  │  │  ├─ IIoModule, IoMap          ← DIO 추상화, IO 맵(DI/DO)
│  │  │  └─ Simulation/SimulatedIoModule ← 센서 반응·고장 주입
│  │  ├─ Devices/                     ← Cylinder, VacuumPad, IoWait(대기+타임아웃)
│  │  ├─ Alarms/                      ← AlarmCode, AlarmManager(발생·해제·이력)
│  │  └─ Sequence/                    ← AutoSequence(상태머신), 단계·설정 정의
│  └─ VirtualEquipment.App/           ← WPF 화면 (net8.0-windows)
│     ├─ Mvvm/                        ← ObservableObject, RelayCommand, AsyncRelayCommand
│     ├─ ViewModels/                  ← Main, Axis, Io, Sequence, Alarm
│     ├─ Converters/                  ← 상태→색/문자열, 비율→픽셀, bool→램프색
│     └─ MainWindow.xaml
└─ tests/
   └─ VirtualEquipment.Core.Tests/    ← 축·IO·알람 단위 테스트, 장비 통합 테스트
```

```
 [View]  MainWindow.xaml
    │  바인딩 (Command / Property)
 [ViewModel]  MainViewModel ─ Axis / Io / Sequence / Alarm ViewModel   ← DispatcherTimer 50ms 폴링
    │
 [Model]  Machine ─ AutoSequence (상태머신)      ← 백그라운드: async/await
    │        ├─ 안전 감시 루프 10ms              ← 백그라운드: 비상정지·도어·램프
    │        ├─ Cylinder, VacuumPad ─ IIoModule
    │        ├─ AlarmManager
    │        └─ IMotionController ─ IAxis
    │
 [Board]  Simulated... (지금)  /  실제 보드 구현 (P/Invoke로 벤더 DLL 래핑, 교체 가능)
```

### 설계 포인트

| 결정 | 이유 |
|---|---|
| 모션보드를 `IAxis` 인터페이스로 추상화 | 실제 보드 DLL로 바꿔도 UI·시퀀스 코드는 그대로. 보드 없이 개발·테스트 가능 |
| 시뮬레이터는 명령만 받고, 움직임은 `Tick`에서 진행 | 실제 보드처럼 PC와 독립적으로 "움직이는" 구조. 테스트에서 시간을 직접 제어 가능 |
| 명령 완료를 `Task`로 반환 | 시퀀스에서 `await axis.MoveAbsoluteAsync(...)`처럼 순서대로 작성 가능 (2주차 자동 운전) |
| 상태 접근을 `lock`으로 보호 | `Tick`은 백그라운드 스레드, 명령·조회는 UI 스레드에서 호출되기 때문 |
| UI 갱신은 폴링(DispatcherTimer) | 장비 SW에서 흔한 방식. 모델이 UI 스레드를 몰라도 됨 |
| MVVM 기반 클래스를 직접 구현 | 라이브러리 없이 INotifyPropertyChanged·ICommand 동작 원리를 이해하기 위해 |
| 시퀀스를 "단계 실행 → 다음 단계 반환" 상태머신으로 | 흐름이 한 곳에 모여 읽기 쉽고, 현재 단계를 항상 알 수 있어 화면·알람에 표시 가능 |
| 안전 감시를 시퀀스와 별도 루프로 | 시퀀스가 센서 대기 중이어도 비상정지를 10ms 안에 처리 |
| 인터락 판단을 `Machine` 한 곳에 | 버튼 비활성화·실행 직전 확인·시퀀스가 같은 규칙을 쓰므로 어긋나지 않음 |
| 비상정지 시 원점 해제 + 버튼 눌린 채 리셋 거부 | 서보 전원 차단으로 위치를 믿을 수 없음, 원인이 남은 채 알람만 지우는 것 방지 |
| 고장 주입 기능 | 실제 장비 없이 알람 처리 경로를 테스트·시연 |

## 실행 방법

1. Visual Studio 2022 (".NET 데스크톱 개발" 워크로드)로 `VirtualEquipment.sln` 열기
2. 시작 프로젝트가 `VirtualEquipment.App`인지 확인 → F5
3. **전체 원점복귀** → 수동 조작 탭에서 이동 / 조그 / 정지
4. **자동 운전** 탭 → 시작 → 흐름도와 IO 모니터에서 동작 확인
5. IO 모니터 탭의 **고장 주입**이나 상단 **비상정지**로 알람 동작 확인 → 알람 리셋 → 원점복귀

테스트: `dotnet test` 또는 Visual Studio 테스트 탐색기

## 로드맵

- [x] **1주차**: WPF + MVVM 기본 구조, 가상 모션 축(원점복귀·이동·정지), 단위 테스트
- [x] **2주차**: 가상 IO(센서·실린더) + 인터락, 상태머신 기반 자동 운전 시퀀스, 알람·비상정지
- [ ] **3주차**: TCP 통신(외부 시뮬레이터와 명령/응답), 로그·알람 이력 DB(SQLite), 데모 GIF
- [ ] **확장**: OpenCvSharp 비전 검사 단계
