# 1주차 학습 노트 (비공개 — GitHub에 올릴 때는 빼도 됨)

면접에서 "이거 직접 짠 거 맞아요?" 하고 코드를 짚으면 설명할 수 있어야 한다.
아래 순서대로 코드를 읽고, 체크 질문에 **말로** 답해 보기. 막히면 Claude에게 그 부분만 물어보기.

---

## 읽는 순서

1. `Core/Motion/IAxis.cs` → 축이 할 수 있는 일 (계약)
2. `Core/Motion/Simulation/SimulatedAxis.cs` → 핵심. 특히 `TickMoving`
3. `Core/Motion/Simulation/SimulatedMotionController.cs` → 백그라운드 루프
4. `tests/.../SimulatedAxisTests.cs` → 위 동작을 어떻게 검증하는지
5. `App/Mvvm/*` → MVVM 뼈대
6. `App/ViewModels/AxisViewModel.cs` → 모델과 화면 사이 다리
7. `App/MainWindow.xaml` → 바인딩
8. `App/App.xaml.cs` → 조립 (어디서 무엇을 new 하는가)

---

## 핵심 개념 정리

### 1. 왜 인터페이스(IAxis)로 감쌌나
- 실제 장비에서는 모션보드 벤더(아진, 커미조아 등)가 C 함수 DLL을 준다.
- C#에서는 `[DllImport]`(P/Invoke)로 그 함수를 불러서 `IAxis`를 구현하는 클래스를 만들면 된다.
- 탈리온 때 Android SDK를 JNI로 감싼 것과 같은 구조: **네이티브 API → 래퍼 → 상위 코드는 래퍼만 앎**.

### 2. 사다리꼴 속도 프로파일 (`TickMoving`)
- 남은 거리 d에서 가속도 a로 멈추려면 속도가 `√(2·a·d)` 이하여야 한다. (v² = 2ad)
- 매 주기 목표 속도 = min(명령 속도, √(2·a·d))
  - 목표가 현재보다 크면 → a·dt만큼만 올림 (가속 구간)
  - 작으면 → 바로 맞춤 (감속 구간)
- 결과: 가속 → 등속 → 감속. 거리가 짧으면 등속 없이 삼각형.
- 최소 속도 1mm/s: 도착 직전에 √ 값이 0에 가까워져 영원히 못 가는 것을 방지.

### 3. 명령은 Task, 완료는 TaskCompletionSource
- `MoveAbsoluteAsync`는 목표만 저장하고 **즉시** `Task`를 반환.
- 실제 도착은 `Tick`이 판단하고 그때 `tcs.TrySetResult()`.
- `Stop()`이면 `TrySetCanceled()` → await 하던 쪽에서 `OperationCanceledException`.
- `RunContinuationsAsynchronously`: await 뒤 코드가 Tick 스레드(락 안)에서 실행되는 걸 막음.

### 4. 스레드
- Tick = 백그라운드 스레드(Task.Run 루프), 버튼 명령/화면 갱신 = UI 스레드.
- 그래서 `SimulatedAxis`의 모든 필드 접근은 `lock (_sync)`.
- Task 완료 처리는 **락 밖에서** (continuation이 같은 락을 잡으려 할 때 데드락·순서 꼬임 방지).
- 화면 갱신은 `DispatcherTimer` → Tick이 UI 스레드에서 돌아서 ViewModel 속성을 바로 바꿔도 됨.

### 5. MVVM
- View(XAML)는 ViewModel의 속성·명령에 **바인딩**만 한다. 코드 비하인드는 비어 있다.
- `INotifyPropertyChanged`: 속성이 바뀌었다고 알리면 바인딩이 화면을 다시 그림.
- `ICommand.CanExecute`: false면 버튼 자동 비활성화. 상태가 바뀔 때 `CommandManager.InvalidateRequerySuggested()`로 재확인.
- `AsyncRelayCommand`는 `async void` → 예외가 새면 앱이 죽음 → `RunMotionAsync`에서 전부 catch.

### 6. 이중 인터락
- UI: 원점 미완료면 이동 버튼 비활성화 (`CanMove`)
- Core: 그래도 호출되면 `MotionException` (나중에 시퀀스·통신에서 호출될 수도 있으니까)

---

## 체크 질문 (말로 답해 보기)

1. 실제 아진 보드로 바꾸려면 어떤 파일을 새로 만들고, 어떤 파일을 고쳐야 하나?
2. X축 목표 300mm, 최대속도 200mm/s, 가속도 800mm/s²일 때 가속 구간은 몇 초, 몇 mm인가?
3. 이동 중에 정지 버튼을 누르면 어떤 순서로 무슨 일이 일어나나? (State 변화, Task 결과, 로그)
4. `lock`을 빼면 어떤 문제가 생길 수 있나?
5. `RunContinuationsAsynchronously`를 빼면 어떤 위험이 있나?
6. 왜 UI 갱신을 이벤트 대신 폴링으로 했나? 장단점은?
7. 단위 테스트에서 실제 시간을 기다리지 않고 어떻게 10초짜리 이동을 검증하나?
8. `AsyncRelayCommand.Execute`가 `async void`인 이유와 위험은?
9. 끝난 명령의 CancellationToken을 나중에 취소해도 다음 명령이 안 멈추는 이유는? (`StopIfPending`)
10. 원점복귀를 실제 장비처럼 만들려면 무엇이 더 필요할까? (힌트: 센서 감지 후 감속·역방향 저속 재탐색)

---

## 직접 해볼 과제 (1주차 마무리)

- [ ] 빌드·실행해서 원점복귀 → 이동 → 정지 해보기
- [ ] 테스트 탐색기에서 테스트 11개 실행
- [ ] **직접 수정 1**: Z축을 하나 더 추가해 보기 (어느 파일만 고치면 되는지 확인)
- [ ] **직접 수정 2**: 위치 표시 옆에 "목표까지 남은 거리" 표시 추가하기
- [ ] **직접 수정 3**: 테스트 하나 추가 — "원점복귀 중 정지하면 IsHomed가 false로 남는다"
- [ ] 체크 질문 1~10 답 적어 보고 Claude에게 맞는지 확인받기
