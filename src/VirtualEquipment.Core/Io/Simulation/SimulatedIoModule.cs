using System.Diagnostics;

namespace VirtualEquipment.Core.Io.Simulation;

/// <summary>시뮬레이터의 동작 시간 설정.</summary>
public sealed record SimulatedIoOptions
{
    /// <summary>실린더가 끝에서 끝까지 움직이는 데 걸리는 시간(초).</summary>
    public double CylinderTravelSeconds { get; init; } = 0.4;

    /// <summary>진공 ON/OFF 후 압력 센서가 반응하기까지 걸리는 시간(초).</summary>
    public double VacuumResponseSeconds { get; init; } = 0.15;

    /// <summary>자동 공급이 켜져 있을 때, 자재를 집어 간 뒤 다음 자재가 들어오기까지 걸리는 시간(초).</summary>
    public double SupplyIntervalSeconds { get; init; } = 1.0;
}

/// <summary>
/// 실제 IO 보드 없이 센서 반응을 흉내 내는 시뮬레이터.
///
/// - 출력(밸브, 진공)을 켜면 <see cref="Tick"/>이 돌면서 시간이 지난 뒤 해당 센서가 바뀐다.
///   (실린더는 공기압으로 움직이는 데 시간이 걸리고, 그동안은 상승·하강 센서가 둘 다 OFF)
/// - 비상정지 버튼, 도어, 자재 투입처럼 "사람이 하는 일"은 Set... 메서드로 흉내 낸다.
/// - 고장 주입(CylinderStuck, VacuumFault)으로 타임아웃 알람을 일부러 만들어 볼 수 있다.
///
/// 단순화한 부분: 시뮬레이터는 축 위치를 모르기 때문에, 실린더 하강 + 진공 ON이면
/// 어디서든 로딩부의 자재를 집은 것으로 본다. 위치 확인은 시퀀스가 책임진다.
/// </summary>
public sealed class SimulatedIoModule : IIoModule
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(10);

    private readonly object _sync = new();
    private readonly SimulatedIoOptions _options;
    private readonly bool[] _inputs = new bool[Enum.GetValues<DI>().Length];
    private readonly bool[] _outputs = new bool[Enum.GetValues<DO>().Length];

    private double _cylinderStroke;     // 0 = 상승 끝, 1 = 하강 끝
    private double _vacuumTimer;        // 진공 출력이 바뀐 뒤 흐른 시간
    private bool _lastVacuumOutput;
    private bool _holdingWork;          // 자재를 흡착하고 있는지
    private double _supplyTimer;

    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;

    public SimulatedIoModule(SimulatedIoOptions? options = null)
    {
        _options = options ?? new SimulatedIoOptions();
        _inputs[(int)DI.DoorClosed] = true;
        _inputs[(int)DI.WorkPresent] = true;
        UpdateCylinderSensors();
    }

    public int InputCount => _inputs.Length;
    public int OutputCount => _outputs.Length;

    // ------------------------------------------------------------ 고장 주입 / 자동 공급 설정

    /// <summary>true면 실린더가 움직이지 않는다. (공압 누설, 밸브 고장 흉내)</summary>
    public bool CylinderStuck { get; set; }

    /// <summary>true면 진공을 켜도 압력이 올라오지 않는다. (흡착 패드 파손 흉내)</summary>
    public bool VacuumFault { get; set; }

    /// <summary>true면 자재를 집어 간 뒤 일정 시간 후 다음 자재가 자동으로 들어온다.</summary>
    public bool AutoSupply { get; set; } = true;

    /// <summary>지금까지 내려놓은(진공 해제한) 자재 수.</summary>
    public int ReleasedWorkCount { get { lock (_sync) return _releasedWorkCount; } }
    private int _releasedWorkCount;

    // ------------------------------------------------------------ IIoModule

    public bool ReadInput(int index) { lock (_sync) return _inputs[index]; }
    public bool ReadOutput(int index) { lock (_sync) return _outputs[index]; }

    public void WriteOutput(int index, bool on)
    {
        lock (_sync) _outputs[index] = on;
    }

    public void Open()
    {
        if (_loopTask is not null) return;
        _loopCts = new CancellationTokenSource();
        var token = _loopCts.Token;
        _loopTask = Task.Run(() => RunLoopAsync(token));
    }

    public void Close()
    {
        if (_loopTask is null) return;
        _loopCts!.Cancel();
        try { _loopTask.Wait(TimeSpan.FromSeconds(1)); }
        catch (AggregateException) { }
        _loopCts.Dispose();
        _loopCts = null;
        _loopTask = null;
    }

    public void Dispose() => Close();

    // ------------------------------------------------------------ 사람이 하는 조작 흉내

    public void SetEmergencyStop(bool pressed) { lock (_sync) _inputs[(int)DI.EmergencyStop] = pressed; }
    public void SetDoorClosed(bool closed) { lock (_sync) _inputs[(int)DI.DoorClosed] = closed; }
    public void SetWorkPresent(bool present) { lock (_sync) _inputs[(int)DI.WorkPresent] = present; }

    // ------------------------------------------------------------ 시뮬레이션

    /// <summary>시뮬레이션 시간을 dt초 진행한다. 테스트에서는 직접 호출한다.</summary>
    public void Tick(double dt)
    {
        lock (_sync)
        {
            TickCylinder(dt);
            TickVacuum(dt);
            TickSupply(dt);
        }
    }

    private void TickCylinder(double dt)
    {
        if (!CylinderStuck)
        {
            double target = _outputs[(int)DO.CylinderDown] ? 1.0 : 0.0;
            double step = dt / _options.CylinderTravelSeconds;
            _cylinderStroke = _cylinderStroke < target
                ? Math.Min(target, _cylinderStroke + step)
                : Math.Max(target, _cylinderStroke - step);
        }
        UpdateCylinderSensors();
    }

    private void UpdateCylinderSensors()
    {
        // 중간 위치에서는 두 센서 모두 OFF (실제 리드 스위치와 같다)
        _inputs[(int)DI.CylinderUp] = _cylinderStroke <= 0.0;
        _inputs[(int)DI.CylinderDown] = _cylinderStroke >= 1.0;
    }

    private void TickVacuum(double dt)
    {
        bool vacuumOn = _outputs[(int)DO.Vacuum];
        if (vacuumOn != _lastVacuumOutput)
        {
            _lastVacuumOutput = vacuumOn;
            _vacuumTimer = 0;
        }
        _vacuumTimer += dt;
        if (_vacuumTimer < _options.VacuumResponseSeconds)
            return;     // 아직 압력이 반응하지 않음

        if (vacuumOn)
        {
            // 하강 끝에서 진공을 켰고 자재가 있으면 흡착 성공
            if (!_holdingWork && !VacuumFault && _inputs[(int)DI.CylinderDown] && _inputs[(int)DI.WorkPresent])
            {
                _holdingWork = true;
                _inputs[(int)DI.WorkPresent] = false;   // 자재가 로딩부를 떠남
                _supplyTimer = 0;
            }
            _inputs[(int)DI.VacuumOk] = _holdingWork && !VacuumFault;
        }
        else
        {
            if (_holdingWork)
                _releasedWorkCount++;
            _holdingWork = false;
            _inputs[(int)DI.VacuumOk] = false;
        }
    }

    private void TickSupply(double dt)
    {
        if (!AutoSupply || _inputs[(int)DI.WorkPresent])
            return;

        _supplyTimer += dt;
        if (_supplyTimer >= _options.SupplyIntervalSeconds)
        {
            _inputs[(int)DI.WorkPresent] = true;
            _supplyTimer = 0;
        }
    }

    private async Task RunLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TickInterval);
        var stopwatch = Stopwatch.StartNew();
        var last = stopwatch.Elapsed;
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            var now = stopwatch.Elapsed;
            Tick((now - last).TotalSeconds);
            last = now;
        }
    }
}
