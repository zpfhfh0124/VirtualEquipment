using VirtualEquipment.Core.Alarms;
using VirtualEquipment.Core.Io;

namespace VirtualEquipment.Core.Devices;

/// <summary>
/// 공압 실린더 하나 (밸브 출력 1개 + 상승/하강 센서 2개).
///
/// 출력만 켜고 끝내면 안 되고, 반드시 끝 센서로 "실제로 도착했는지" 확인해야 한다.
/// 정해진 시간 안에 센서가 안 들어오면 공압 부족·고장으로 보고 알람을 낸다.
/// </summary>
public sealed class Cylinder
{
    private readonly IIoModule _io;

    public Cylinder(IIoModule io, TimeSpan timeout)
    {
        _io = io;
        Timeout = timeout;
    }

    public TimeSpan Timeout { get; }

    public bool IsUp => _io.Read(DI.CylinderUp) && !_io.Read(DI.CylinderDown);
    public bool IsDown => _io.Read(DI.CylinderDown) && !_io.Read(DI.CylinderUp);

    /// <exception cref="AlarmException">타임아웃</exception>
    public async Task DownAsync(CancellationToken cancellationToken)
    {
        _io.Write(DO.CylinderDown, true);
        if (!await IoWait.UntilAsync(() => IsDown, Timeout, cancellationToken).ConfigureAwait(false))
            throw new AlarmException(AlarmCode.CylinderDownTimeout,
                $"실린더 하강 타임아웃 ({Timeout.TotalSeconds:F1}초 안에 하강 센서가 들어오지 않음)");
    }

    /// <exception cref="AlarmException">타임아웃</exception>
    public async Task UpAsync(CancellationToken cancellationToken)
    {
        _io.Write(DO.CylinderDown, false);
        if (!await IoWait.UntilAsync(() => IsUp, Timeout, cancellationToken).ConfigureAwait(false))
            throw new AlarmException(AlarmCode.CylinderUpTimeout,
                $"실린더 상승 타임아웃 ({Timeout.TotalSeconds:F1}초 안에 상승 센서가 들어오지 않음)");
    }
}
