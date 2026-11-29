namespace VirtualEquipment.Core.Motion;

/// <summary>
/// 모션 명령을 수행할 수 없을 때 던지는 예외.
/// (원점복귀 전 이동, 소프트 리밋 초과, 알람 상태에서 명령 등)
/// </summary>
public sealed class MotionException : Exception
{
    public MotionException(string message) : base(message) { }
}
