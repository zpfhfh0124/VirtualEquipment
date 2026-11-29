namespace VirtualEquipment.Core.Motion.Simulation;

/// <summary>
/// 실제 모션보드 없이 축의 움직임을 흉내 내는 시뮬레이터.
///
/// 동작 방식
/// - 명령(HomeAsync, MoveAbsoluteAsync)은 "목표"만 기록하고 바로 Task를 돌려준다.
/// - 실제 움직임은 <see cref="Tick"/>이 주기적으로 호출될 때마다 조금씩 진행된다.
///   (실제 모션보드도 PC와 별개로 보드 안에서 펄스를 내보내며 움직인다. Tick이 그 역할.)
/// - 목표에 도착하면 그때 Task를 완료시킨다.
///
/// 스레드
/// - Tick은 컨트롤러의 백그라운드 스레드에서, 명령과 속성 읽기는 UI 스레드에서 호출된다.
///   그래서 모든 상태 접근을 _sync 락으로 보호한다.
/// </summary>
public sealed class SimulatedAxis : IAxis
{
    private readonly object _sync = new();

    private double _position;
    private double _speed;          // 속도의 크기(항상 0 이상)
    private int _direction;         // +1 또는 -1
    private AxisState _state = AxisState.Idle;
    private bool _isHomed;

    private double _target;
    private double _commandVelocity;
    private TaskCompletionSource? _pending;   // 진행 중인 명령의 완료 신호

    public SimulatedAxis(int index, AxisConfig config, double initialPosition)
    {
        Index = index;
        Config = config;
        // 전원을 켠 직후에는 축이 어디에 있는지 모른다고 가정한다. (그래서 원점복귀가 필요)
        _position = initialPosition;
    }

    public int Index { get; }
    public AxisConfig Config { get; }

    public double Position { get { lock (_sync) return _position; } }
    public double Velocity { get { lock (_sync) return _speed; } }
    public AxisState State { get { lock (_sync) return _state; } }
    public bool IsHomed { get { lock (_sync) return _isHomed; } }

    public Task HomeAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            EnsureIdle();
            _isHomed = false;                  // 원점복귀를 다시 시작하면 기존 원점은 무효
            _commandVelocity = Config.HomeVelocity;
            _direction = -1;                   // 원점 센서는 음(-)방향 끝에 있다
            _state = AxisState.Homing;
            return StartCommand(cancellationToken);
        }
    }

    public Task MoveAbsoluteAsync(double target, double? velocity = null, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            EnsureIdle();

            // 인터락: 원점을 모르면 현재 위치를 믿을 수 없으므로 이동 금지
            if (!_isHomed)
                throw new MotionException($"{Config.Name}: 원점복귀가 필요합니다.");

            // 소프트웨어 리밋: 기구 끝에 부딪히기 전에 소프트웨어에서 먼저 막는다
            if (target < Config.MinPosition || target > Config.MaxPosition)
                throw new MotionException(
                    $"{Config.Name}: 목표 위치 {target:F3}mm가 범위({Config.MinPosition}~{Config.MaxPosition}mm)를 벗어났습니다.");

            double v = velocity ?? Config.MaxVelocity;
            if (v <= 0 || v > Config.MaxVelocity)
                throw new MotionException($"{Config.Name}: 속도는 0 초과 {Config.MaxVelocity}mm/s 이하여야 합니다.");

            if (Math.Abs(target - _position) < 1e-9)
                return Task.CompletedTask;     // 이미 목표 위치

            _target = target;
            _commandVelocity = v;
            _direction = target > _position ? +1 : -1;
            _state = AxisState.Moving;
            return StartCommand(cancellationToken);
        }
    }

    public Task MoveRelativeAsync(double distance, double? velocity = null, CancellationToken cancellationToken = default)
    {
        double target;
        lock (_sync) target = _position + distance;
        return MoveAbsoluteAsync(target, velocity, cancellationToken);
    }

    public void Stop() => StopIfPending(null);

    public void EmergencyStop()
    {
        TaskCompletionSource? canceled;
        lock (_sync)
        {
            _speed = 0;                 // 감속 없이 즉시 정지 (서보 OFF)
            _state = AxisState.Alarm;
            _isHomed = false;           // 위치 기준을 잃었으므로 다시 원점복귀해야 한다
            canceled = _pending;
            _pending = null;
        }
        canceled?.TrySetCanceled();
    }

    public void ResetAlarm()
    {
        lock (_sync)
        {
            if (_state == AxisState.Alarm)
                _state = AxisState.Idle;
        }
    }

    /// <param name="expected">null이면 무조건 정지, 값이 있으면 그 명령이 진행 중일 때만 정지</param>
    private void StopIfPending(TaskCompletionSource? expected)
    {
        TaskCompletionSource? canceled = null;
        lock (_sync)
        {
            if (expected is not null && !ReferenceEquals(_pending, expected))
                return;

            if (_state is AxisState.Homing or AxisState.Moving)
            {
                _state = _speed > 0 ? AxisState.Stopping : AxisState.Idle;
                canceled = _pending;
                _pending = null;
            }
        }
        // Task 완료 처리는 락 밖에서 한다. (continuation이 이 락을 다시 잡으려 하면 꼬일 수 있음)
        canceled?.TrySetCanceled();
    }

    /// <summary>
    /// 시뮬레이션 시간을 dt초만큼 진행한다.
    /// 컨트롤러 루프가 주기적으로 호출하고, 단위 테스트에서는 직접 호출해서 시간을 원하는 만큼 돌린다.
    /// </summary>
    public void Tick(double dt)
    {
        TaskCompletionSource? completed = null;
        lock (_sync)
        {
            switch (_state)
            {
                case AxisState.Homing:
                    completed = TickHoming(dt);
                    break;
                case AxisState.Moving:
                    completed = TickMoving(dt);
                    break;
                case AxisState.Stopping:
                    TickStopping(dt);
                    break;
            }
        }
        completed?.TrySetResult();
    }

    // ---------------------------------------------------------------- 내부 구현

    private TaskCompletionSource? TickHoming(double dt)
    {
        Accelerate(_commandVelocity, dt);
        _position += _direction * _speed * dt;

        // 원점 센서 감지 (시뮬레이션에서는 MinPosition에 도달하면 감지된 것으로 본다)
        if (_position <= Config.MinPosition)
        {
            _position = Config.MinPosition;
            _isHomed = true;
            return FinishCommand();
        }
        return null;
    }

    /// <summary>
    /// 사다리꼴 속도 프로파일.
    /// 남은 거리 d에서 가감속도 a로 멈출 수 있는 최대 속도는 sqrt(2·a·d) 이다.
    /// 그 값과 명령 속도 중 작은 값을 넘지 않게 하면, 가속 → 등속 → 감속이 자연스럽게 나온다.
    /// </summary>
    private TaskCompletionSource? TickMoving(double dt)
    {
        double remaining = Math.Abs(_target - _position);
        double maxSpeedToStop = Math.Sqrt(2 * Config.Acceleration * remaining);
        double desired = Math.Min(_commandVelocity, maxSpeedToStop);

        if (desired > _speed)
            Accelerate(desired, dt);
        else
            _speed = desired;                  // 감속 구간: 멈출 수 있는 속도로 바로 맞춘다

        // 남은 거리가 아주 짧으면 sqrt 값이 0에 가까워져서 영원히 도착하지 못할 수 있다.
        // 그래서 최소 속도를 하나 둔다.
        _speed = Math.Max(_speed, 1.0);

        double step = _speed * dt;
        if (step >= remaining)
        {
            _position = _target;               // 도착 (목표를 넘어가지 않게 정확히 맞춘다)
            return FinishCommand();
        }

        _position += _direction * step;
        return null;
    }

    private void TickStopping(double dt)
    {
        _speed = Math.Max(0, _speed - Config.Acceleration * dt);
        _position += _direction * _speed * dt;
        if (_speed <= 0)
            _state = AxisState.Idle;
    }

    private void Accelerate(double toward, double dt)
        => _speed = Math.Min(toward, _speed + Config.Acceleration * dt);

    private Task StartCommand(CancellationToken cancellationToken)
    {
        // RunContinuationsAsynchronously: await 뒤의 코드가 Tick 스레드에서 바로 실행되지 않게 한다.
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = tcs;

        if (cancellationToken.CanBeCanceled)
        {
            // 호출자가 취소하면 감속 정지. 단, "이 명령"이 아직 진행 중일 때만.
            // (이미 끝나고 다음 명령이 시작된 뒤에 취소가 오면 다음 명령을 멈추면 안 된다)
            var registration = cancellationToken.Register(() => StopIfPending(tcs));
            tcs.Task.ContinueWith(_ => registration.Dispose(), TaskScheduler.Default);
        }

        return tcs.Task;
    }

    private TaskCompletionSource? FinishCommand()
    {
        _speed = 0;
        _state = AxisState.Idle;
        var tcs = _pending;
        _pending = null;
        return tcs;
    }

    private void EnsureIdle()
    {
        if (_state == AxisState.Alarm)
            throw new MotionException($"{Config.Name}: 알람 상태입니다. 리셋 후 다시 시도하세요.");
        if (_state != AxisState.Idle)
            throw new MotionException($"{Config.Name}: 이미 동작 중입니다. ({_state})");
    }
}
