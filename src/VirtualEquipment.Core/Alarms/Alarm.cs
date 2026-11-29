namespace VirtualEquipment.Core.Alarms;

/// <summary>
/// 알람 코드. 현장에서는 코드 번호로 매뉴얼의 조치 방법을 찾기 때문에 번호를 고정해 둔다.
/// 1xx = 안전, 2xx = 공압·진공, 3xx = 모션, 9xx = 시퀀스
/// </summary>
public enum AlarmCode
{
    EmergencyStop = 100,
    DoorOpen = 101,

    CylinderDownTimeout = 200,
    CylinderUpTimeout = 201,
    VacuumOnTimeout = 210,
    VacuumOffTimeout = 211,

    AxisMotionFailed = 300,

    SequenceError = 900,
}

/// <summary>발생한 알람 하나. ClearedAt이 null이면 아직 해제되지 않은 알람이다.</summary>
public sealed record Alarm(AlarmCode Code, string Message, DateTime OccurredAt, DateTime? ClearedAt = null)
{
    public bool IsActive => ClearedAt is null;
}

/// <summary>
/// 시퀀스·장치 코드에서 "이 상황은 알람이다"를 알리는 예외.
/// 시퀀스가 잡아서 <see cref="AlarmManager"/>에 등록하고 운전을 멈춘다.
/// </summary>
public sealed class AlarmException : Exception
{
    public AlarmException(AlarmCode code, string message) : base(message) => Code = code;

    public AlarmCode Code { get; }
}
