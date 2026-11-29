using System.Diagnostics;
using VirtualEquipment.Core.Alarms;
using VirtualEquipment.Core.Devices;
using VirtualEquipment.Core.Io;
using VirtualEquipment.Core.Motion;

namespace VirtualEquipment.Core.Sequence;

/// <summary>
/// 상태머신 기반 자동 운전 시퀀스.
///
/// 구조
/// - 현재 단계(<see cref="SequenceStep"/>) 하나를 실행하고, "다음 단계"를 돌려받는 것을 반복한다.
///   → 단계마다 하는 일이 switch 한 곳에 모여 있어서, 흐름을 읽고 단계를 추가하기 쉽다.
/// - 축 이동·실린더·진공은 모두 Task를 돌려주므로 각 단계를 await로 순서대로 쓸 수 있다.
///
/// 멈추는 방법 세 가지
/// - 사이클 정지: 지금 사이클을 끝까지 마치고 자재 대기 단계에서 멈춘다. (자재를 들고 멈추지 않게)
/// - 중단(Abort): 비상정지·도어 열림처럼 즉시 멈춰야 할 때. CancellationToken으로 모든 대기를 깨운다.
/// - 알람: 단계 안에서 타임아웃 등이 나면 AlarmException → 알람 등록 후 정지.
/// </summary>
public sealed class AutoSequence
{
    private readonly Machine _machine;
    private readonly SequenceOptions _options;
    private readonly Random _random;
    private readonly object _sync = new();

    private CancellationTokenSource? _cts;
    private Task _completion = Task.CompletedTask;

    // 상태 (lock으로 보호, 화면은 GetStatus()로 한 번에 읽는다)
    private bool _isRunning;
    private SequenceStep _step = SequenceStep.Idle;
    private bool _cycleStopRequested;
    private int _cycleCount, _okCount, _ngCount;
    private TimeSpan? _lastCycleTime;
    private bool? _lastResultOk;

    // 한 사이클 안에서만 쓰는 값 (시퀀스 스레드에서만 접근)
    private bool _currentResultOk;
    private readonly Stopwatch _cycleWatch = new();

    internal AutoSequence(Machine machine, SequenceOptions options)
    {
        _machine = machine;
        _options = options;
        _random = options.RandomSeed is int seed ? new Random(seed) : new Random();
    }

    public SequenceOptions Options => _options;

    public bool IsRunning { get { lock (_sync) return _isRunning; } }

    /// <summary>실행 중인 시퀀스 Task. 끝날 때까지 기다릴 때(테스트, 종료) 쓴다.</summary>
    public Task Completion { get { lock (_sync) return _completion; } }

    public SequenceStatus GetStatus()
    {
        lock (_sync)
            return new SequenceStatus(_isRunning, _step, _cycleStopRequested,
                _cycleCount, _okCount, _ngCount, _lastCycleTime, _lastResultOk);
    }

    /// <summary>자동 운전을 시작한다.</summary>
    /// <returns>시작할 수 없으면 그 이유, 시작했으면 null</returns>
    public string? Start()
    {
        lock (_sync)
        {
            if (_isRunning) return "이미 자동 운전 중입니다.";

            string? reason = _machine.CheckAutoStartCondition();
            if (reason is not null) return reason;

            _isRunning = true;
            _cycleStopRequested = false;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _completion = Task.Run(() => RunAsync(token));
        }
        _machine.Log("[자동] 자동 운전 시작");
        return null;
    }

    /// <summary>현재 사이클을 마친 뒤 정지한다.</summary>
    public void RequestCycleStop()
    {
        lock (_sync)
        {
            if (!_isRunning || _cycleStopRequested) return;
            _cycleStopRequested = true;
        }
        _machine.Log("[자동] 사이클 정지 요청 — 현재 사이클을 마치고 정지합니다");
    }

    /// <summary>즉시 중단한다. 진행 중인 대기·이동이 모두 취소된다.</summary>
    public void Abort()
    {
        CancellationTokenSource? cts;
        lock (_sync) cts = _cts;
        // Cancel은 락 밖에서: 취소 콜백(축 정지, 대기 해제)이 이 스레드에서 바로 실행될 수 있기 때문
        cts?.Cancel();
    }

    /// <summary>통계(사이클 수, OK/NG 수)를 0으로 되돌린다.</summary>
    public void ResetCounters()
    {
        lock (_sync)
        {
            _cycleCount = _okCount = _ngCount = 0;
            _lastCycleTime = null;
            _lastResultOk = null;
        }
    }

    // ------------------------------------------------------------ 상태머신 루프

    private async Task RunAsync(CancellationToken ct)
    {
        var step = SequenceStep.Initialize;
        try
        {
            while (step != SequenceStep.Idle)
            {
                ct.ThrowIfCancellationRequested();
                SetStep(step);
                step = await ExecuteStepAsync(step, ct).ConfigureAwait(false);
            }
            _machine.Log("[자동] 사이클 정지 완료");
        }
        catch (OperationCanceledException)
        {
            _machine.Log($"[자동] 자동 운전 중단 ({SequenceStepText.Describe(step)} 단계에서)");
        }
        catch (AlarmException ex)
        {
            RaiseAndStop(ex.Code, ex.Message, step);
        }
        catch (MotionException ex)
        {
            RaiseAndStop(AlarmCode.AxisMotionFailed, ex.Message, step);
        }
        catch (Exception ex)
        {
            // 예상 못 한 오류도 알람으로 남기고 멈춘다. (조용히 죽으면 현장에서 원인을 못 찾는다)
            RaiseAndStop(AlarmCode.SequenceError, $"시퀀스 오류: {ex.Message}", step);
        }
        finally
        {
            lock (_sync)
            {
                _isRunning = false;
                _cycleStopRequested = false;
                _step = SequenceStep.Idle;
                // Dispose하지 않고 참조만 끊는다. 다른 스레드가 아직 Cancel()을 부르는 중일 수 있기 때문
                // (타이머를 쓰지 않는 CancellationTokenSource는 Dispose하지 않아도 새는 자원이 없다)
                _cts = null;
            }
        }
    }

    /// <summary>단계 하나를 실행하고 다음 단계를 돌려준다. 상태 전이는 전부 여기에 있다.</summary>
    private async Task<SequenceStep> ExecuteStepAsync(SequenceStep step, CancellationToken ct)
    {
        switch (step)
        {
            case SequenceStep.Initialize:
                await _machine.Cylinder.UpAsync(ct).ConfigureAwait(false);
                if (_machine.Vacuum.IsHolding)
                {
                    // 이전에 중단되면서 자재를 잡은 채로 남아 있으면, 상태를 믿을 수 없으므로 NG로 배출한다
                    _machine.Log("[자동] 자재를 잡은 상태로 시작 — NG 배출부로 보냅니다");
                    _currentResultOk = false;
                    _cycleWatch.Restart();
                    return SequenceStep.MoveToUnload;
                }
                _machine.Io.Write(DO.Vacuum, false);
                return SequenceStep.WaitWork;

            case SequenceStep.WaitWork:
                // 자재가 들어오거나 사이클 정지 요청이 올 때까지 기다린다 (타임아웃 없음)
                await IoWait.UntilAsync(() => _machine.Io.Read(DI.WorkPresent) || IsCycleStopRequested(),
                                        Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
                if (IsCycleStopRequested())
                    return SequenceStep.Idle;
                _cycleWatch.Restart();
                return SequenceStep.MoveToLoad;

            case SequenceStep.MoveToLoad:
                await MoveXyAsync(_options.LoadPosition, ct).ConfigureAwait(false);
                return SequenceStep.PickDown;

            case SequenceStep.PickDown:
                await _machine.Cylinder.DownAsync(ct).ConfigureAwait(false);
                return SequenceStep.VacuumOn;

            case SequenceStep.VacuumOn:
                await _machine.Vacuum.PickAsync(ct).ConfigureAwait(false);
                return SequenceStep.PickUp;

            case SequenceStep.PickUp:
                await _machine.Cylinder.UpAsync(ct).ConfigureAwait(false);
                return SequenceStep.MoveToInspect;

            case SequenceStep.MoveToInspect:
                await MoveXyAsync(_options.InspectPosition, ct).ConfigureAwait(false);
                return SequenceStep.Inspect;

            case SequenceStep.Inspect:
                await Task.Delay(_options.InspectTime, ct).ConfigureAwait(false);
                _currentResultOk = _random.NextDouble() >= _options.NgRate;
                return SequenceStep.MoveToUnload;

            case SequenceStep.MoveToUnload:
                // 검사 결과에 따라 다음 위치가 갈린다 (상태머신의 분기)
                await MoveXyAsync(_currentResultOk ? _options.OkUnloadPosition : _options.NgUnloadPosition, ct)
                    .ConfigureAwait(false);
                return SequenceStep.PlaceDown;

            case SequenceStep.PlaceDown:
                await _machine.Cylinder.DownAsync(ct).ConfigureAwait(false);
                return SequenceStep.VacuumOff;

            case SequenceStep.VacuumOff:
                await _machine.Vacuum.ReleaseAsync(ct).ConfigureAwait(false);
                return SequenceStep.PlaceUp;

            case SequenceStep.PlaceUp:
                await _machine.Cylinder.UpAsync(ct).ConfigureAwait(false);
                return SequenceStep.CycleEnd;

            case SequenceStep.CycleEnd:
                CompleteCycle();
                return SequenceStep.WaitWork;

            default:
                throw new InvalidOperationException($"처리하지 않는 단계: {step}");
        }
    }

    // ------------------------------------------------------------ 보조

    /// <summary>X, Y축을 동시에 출발시키고 둘 다 도착할 때까지 기다린다.</summary>
    private async Task MoveXyAsync(StagePosition target, CancellationToken ct)
    {
        // 시퀀스도 수동 조작과 같은 인터락을 거친다 (실린더가 내려간 채로 이동하면 충돌)
        if (!_machine.Cylinder.IsUp)
            throw new AlarmException(AlarmCode.SequenceError, "실린더가 상승 위치가 아닌 상태에서 이동 명령 — 충돌 위험");

        await Task.WhenAll(
            _machine.AxisX.MoveAbsoluteAsync(target.X, _options.Velocity, ct),
            _machine.AxisY.MoveAbsoluteAsync(target.Y, _options.Velocity, ct)).ConfigureAwait(false);
    }

    private void CompleteCycle()
    {
        var elapsed = _cycleWatch.Elapsed;
        int count;
        lock (_sync)
        {
            count = ++_cycleCount;
            if (_currentResultOk) _okCount++; else _ngCount++;
            _lastCycleTime = elapsed;
            _lastResultOk = _currentResultOk;
        }
        _machine.Log($"[자동] {count}번째 사이클 완료 — {(_currentResultOk ? "OK" : "NG")}, {elapsed.TotalSeconds:F2}초");
    }

    private bool IsCycleStopRequested() { lock (_sync) return _cycleStopRequested; }

    private void SetStep(SequenceStep step) { lock (_sync) _step = step; }

    private void RaiseAndStop(AlarmCode code, string message, SequenceStep step)
    {
        _machine.StopAllAxes();
        _machine.Alarms.Raise(code, $"{message} [{SequenceStepText.Describe(step)}]");
        _machine.Log($"[알람] {(int)code} {message}");
    }
}
