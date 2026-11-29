namespace VirtualEquipment.Core.Motion;

/// <summary>
/// 축의 현재 동작 상태.
/// 실제 모션보드도 축마다 "정지 / 원점복귀 중 / 이동 중 / 알람" 같은 상태 비트를 제공한다.
/// </summary>
public enum AxisState
{
    /// <summary>정지 상태. 새 명령을 받을 수 있다.</summary>
    Idle,

    /// <summary>원점복귀(Homing) 동작 중.</summary>
    Homing,

    /// <summary>위치 이동 동작 중.</summary>
    Moving,

    /// <summary>감속 정지 중 (Stop 명령 후 속도가 0이 될 때까지).</summary>
    Stopping,

    /// <summary>알람 상태. 리셋 전까지 동작 명령을 받지 않는다.</summary>
    Alarm,
}
