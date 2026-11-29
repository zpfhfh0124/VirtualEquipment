using VirtualEquipment.Core.Alarms;
using VirtualEquipment.Core.Io;

namespace VirtualEquipment.Core.Devices;

/// <summary>진공 흡착 패드 (진공 출력 1개 + 진공 압력 센서 1개).</summary>
public sealed class VacuumPad
{
    private readonly IIoModule _io;

    public VacuumPad(IIoModule io, TimeSpan timeout)
    {
        _io = io;
        Timeout = timeout;
    }

    public TimeSpan Timeout { get; }

    /// <summary>자재를 흡착하고 있는지 (진공 압력 정상).</summary>
    public bool IsHolding => _io.Read(DI.VacuumOk);

    /// <exception cref="AlarmException">흡착 실패</exception>
    public async Task PickAsync(CancellationToken cancellationToken)
    {
        _io.Write(DO.Vacuum, true);
        if (!await IoWait.UntilAsync(() => IsHolding, Timeout, cancellationToken).ConfigureAwait(false))
        {
            _io.Write(DO.Vacuum, false);
            throw new AlarmException(AlarmCode.VacuumOnTimeout,
                "진공 흡착 실패 (자재 없음 또는 흡착 패드 이상)");
        }
    }

    /// <exception cref="AlarmException">진공 해제 실패</exception>
    public async Task ReleaseAsync(CancellationToken cancellationToken)
    {
        _io.Write(DO.Vacuum, false);
        if (!await IoWait.UntilAsync(() => !IsHolding, Timeout, cancellationToken).ConfigureAwait(false))
            throw new AlarmException(AlarmCode.VacuumOffTimeout, "진공 해제 실패 (압력 센서가 꺼지지 않음)");
    }
}
