using VirtualEquipment.Core.Alarms;
using VirtualEquipment.Core.Devices;
using VirtualEquipment.Core.Io;
using VirtualEquipment.Core.Motion;
using VirtualEquipment.Core.Sequence;

namespace VirtualEquipment.Core;

/// <summary>장비 전체 설정.</summary>
public sealed record MachineOptions
{
    public TimeSpan CylinderTimeout { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan VacuumTimeout { get; init; } = TimeSpan.FromSeconds(1);
    public SequenceOptions Sequence { get; init; } = new();
}

/// <summary>
/// 장비 한 대. 모션·IO·알람·시퀀스를 묶고, 장비 전체에 걸린 규칙을 한 곳에서 관리한다.
///
/// - 안전 감시: 10ms마다 비상정지·도어를 확인하고, 타워램프·부저를 갱신한다.
/// - 인터락: "지금 이 조작을 해도 되는가"를 수동 조작(화면)과 자동 운전이 같은 함수로 확인한다.
///
/// 화면(ViewModel)은 이 클래스만 알면 된다.
/// </summary>
public sealed class Machine : IDisposable
{
    private static readonly TimeSpan MonitorInterval = TimeSpan.FromMilliseconds(10);

    private readonly IMotionController _motion;
    private readonly Action<string> _log;
    private CancellationTokenSource? _monitorCts;
    private Task? _monitorTask;
    private volatile bool _buzzerMuted;

    public Machine(IMotionController motion, IIoModule io, MachineOptions? options = null, Action<string>? log = null)
    {
        if (motion.Axes.Count < 2)
            throw new ArgumentException("이 장비는 X, Y 두 축이 필요합니다.", nameof(motion));

        options ??= new MachineOptions();
        _motion = motion;
        _log = log ?? (_ => { });
        Io = io;
        Alarms = new AlarmManager();
        Cylinder = new Cylinder(io, options.CylinderTimeout);
        Vacuum = new VacuumPad(io, options.VacuumTimeout);
        Sequence = new AutoSequence(this, options.Sequence);
    }

    public IReadOnlyList<IAxis> Axes => _motion.Axes;
    public IAxis AxisX => _motion.Axes[0];
    public IAxis AxisY => _motion.Axes[1];
    public IIoModule Io { get; }
    public AlarmManager Alarms { get; }
    public Cylinder Cylinder { get; }
    public VacuumPad Vacuum { get; }
    public AutoSequence Sequence { get; }

    public bool IsEmergencyStopPressed => Io.Read(DI.EmergencyStop);
    public bool IsBuzzerMuted => _buzzerMuted;

    public void Log(string message) => _log(message);

    // ------------------------------------------------------------ 시작 / 종료

    /// <summary>모션·IO를 연결하고 안전 감시 루프를 시작한다.</summary>
    public void Start()
    {
        if (_monitorTask is not null) return;
        _motion.Open();
        Io.Open();

        _monitorCts = new CancellationTokenSource();
        var token = _monitorCts.Token;
        _monitorTask = Task.Run(() => MonitorLoopAsync(token));
    }

    public void Dispose()
    {
        Sequence.Abort();
        try { Sequence.Completion.Wait(TimeSpan.FromSeconds(1)); } catch (AggregateException) { }

        if (_monitorTask is not null)
        {
            _monitorCts!.Cancel();
            try { _monitorTask.Wait(TimeSpan.FromSeconds(1)); } catch (AggregateException) { }
            _monitorCts.Dispose();
            _monitorTask = null;
        }

        // 종료할 때는 출력을 안전한 상태로 (실린더 상승, 램프 끔)
        foreach (DO output in Enum.GetValues<DO>())
            Io.Write(output, false);

        _motion.Dispose();
        Io.Dispose();
    }

    // ------------------------------------------------------------ 안전 감시

    private async Task MonitorLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(MonitorInterval);
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            MonitorOnce();
    }

    /// <summary>안전 감시 한 주기. 테스트에서는 직접 호출한다.</summary>
    public void MonitorOnce()
    {
        // 1) 비상정지: 무엇을 하고 있든 즉시 모든 축을 멈춘다
        if (IsEmergencyStopPressed && !Alarms.IsActive(AlarmCode.EmergencyStop))
        {
            Sequence.Abort();
            foreach (var axis in Axes)
                axis.EmergencyStop();
            Alarms.Raise(AlarmCode.EmergencyStop, "비상정지 버튼이 눌렸습니다. 원인 확인 후 버튼 해제 → 알람 리셋 → 원점복귀하세요.");
            _buzzerMuted = false;
            Log("[알람] 100 비상정지");
        }

        // 2) 자동 운전 중 안전 도어 열림: 감속 정지 (사람이 손을 넣을 수 있으므로)
        if (Sequence.IsRunning && !Io.Read(DI.DoorClosed))
        {
            Sequence.Abort();
            StopAllAxes();
            if (Alarms.Raise(AlarmCode.DoorOpen, "자동 운전 중 안전 도어가 열렸습니다."))
            {
                _buzzerMuted = false;
                Log("[알람] 101 안전 도어 열림");
            }
        }

        UpdateTowerLamp();
    }

    /// <summary>
    /// 타워램프 규칙: 적색 = 알람, 녹색 = 자동 운전 중, 황색 = 그 외(정지·대기).
    /// 부저는 알람이 있고 작업자가 부저 정지를 누르지 않았을 때 울린다.
    /// </summary>
    private void UpdateTowerLamp()
    {
        bool alarm = Alarms.HasActive;
        bool running = Sequence.IsRunning && !alarm;
        Io.Write(DO.LampRed, alarm);
        Io.Write(DO.LampGreen, running);
        Io.Write(DO.LampYellow, !alarm && !running);
        Io.Write(DO.Buzzer, alarm && !_buzzerMuted);
    }

    // ------------------------------------------------------------ 인터락

    /// <summary>수동으로 축을 움직여도 되는지 확인한다.</summary>
    /// <returns>안 되면 그 이유, 되면 null</returns>
    public string? CheckManualMotionInterlock()
    {
        if (IsEmergencyStopPressed) return "비상정지 중입니다.";
        if (Sequence.IsRunning) return "자동 운전 중에는 수동 조작할 수 없습니다.";
        if (Alarms.HasActive) return "알람이 발생해 있습니다. 알람 리셋 후 조작하세요.";
        if (!Cylinder.IsUp) return "실린더가 상승 위치가 아닙니다. (하강 상태로 이동하면 충돌)";
        return null;
    }

    /// <summary>수동으로 실린더를 내려도 되는지 확인한다.</summary>
    public string? CheckManualCylinderDownInterlock()
    {
        if (IsEmergencyStopPressed) return "비상정지 중입니다.";
        if (Sequence.IsRunning) return "자동 운전 중에는 수동 조작할 수 없습니다.";
        if (Axes.Any(a => a.State is AxisState.Moving or AxisState.Homing or AxisState.Stopping))
            return "축이 움직이는 중에는 실린더를 내릴 수 없습니다.";
        return null;
    }

    /// <summary>자동 운전을 시작해도 되는지 확인한다.</summary>
    public string? CheckAutoStartCondition()
    {
        if (IsEmergencyStopPressed) return "비상정지 버튼을 해제하세요.";
        if (Alarms.HasActive) return "알람을 먼저 리셋하세요.";
        if (!Io.Read(DI.DoorClosed)) return "안전 도어를 닫으세요.";
        if (Axes.Any(a => !a.IsHomed)) return "모든 축을 원점복귀하세요.";
        if (Axes.Any(a => a.State != AxisState.Idle)) return "축이 정지 상태가 아닙니다.";
        return null;
    }

    /// <summary>
    /// 수동으로 출력을 켜고 끈다. 실린더·진공만 허용하고, 램프·부저는 감시 루프가 관리한다.
    /// </summary>
    /// <returns>안 되면 그 이유, 되면 null</returns>
    public string? SetOutputManual(DO output, bool on)
    {
        if (Sequence.IsRunning) return "자동 운전 중에는 출력을 직접 바꿀 수 없습니다.";

        switch (output)
        {
            case DO.CylinderDown:
                if (on && CheckManualCylinderDownInterlock() is string reason) return reason;
                break;
            case DO.Vacuum:
                break;
            default:
                return $"{IoMap.NameOf(output)}은(는) 장비가 자동으로 제어합니다.";
        }

        Io.Write(output, on);
        Log($"[수동] {IoMap.NameOf(output)} {(on ? "ON" : "OFF")}");
        return null;
    }

    // ------------------------------------------------------------ 알람 처리

    /// <summary>알람을 리셋한다. 비상정지 버튼이 눌려 있으면 리셋할 수 없다.</summary>
    /// <returns>안 되면 그 이유, 되면 null</returns>
    public string? ResetAlarms()
    {
        if (IsEmergencyStopPressed)
            return "비상정지 버튼이 눌려 있습니다. 버튼을 먼저 해제하세요.";

        int count = Alarms.ClearAll();
        foreach (var axis in Axes)
            axis.ResetAlarm();
        _buzzerMuted = false;

        Log(count > 0 ? $"알람 리셋 ({count}건)" : "알람 리셋 (발생 중인 알람 없음)");
        if (Axes.Any(a => !a.IsHomed))
            Log("원점복귀가 필요한 축이 있습니다.");
        return null;
    }

    public void MuteBuzzer()
    {
        if (!_buzzerMuted && Alarms.HasActive)
            Log("부저 정지");
        _buzzerMuted = true;
    }

    public void StopAllAxes()
    {
        foreach (var axis in Axes)
            axis.Stop();
    }
}
