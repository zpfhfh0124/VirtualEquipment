namespace VirtualEquipment.Core.Motion;

/// <summary>
/// 축 하나에 대한 제어 인터페이스.
///
/// 상위 코드(UI, 시퀀스)는 이 인터페이스만 알고, 실제 모션보드인지 시뮬레이터인지는 모른다.
/// 실제 보드(예: 벤더가 제공하는 C DLL)를 쓰게 되면 P/Invoke로 DLL 함수를 감싼
/// 구현 클래스만 새로 만들면 되고, UI·시퀀스 코드는 바꿀 필요가 없다.
/// </summary>
public interface IAxis
{
    /// <summary>축 번호 (0부터 시작).</summary>
    int Index { get; }

    AxisConfig Config { get; }

    /// <summary>현재 위치(mm).</summary>
    double Position { get; }

    /// <summary>현재 속도(mm/s). 방향과 관계없이 크기만 나타낸다.</summary>
    double Velocity { get; }

    AxisState State { get; }

    /// <summary>원점복귀가 완료되었는지 여부. false면 위치 이동 명령을 거부한다.</summary>
    bool IsHomed { get; }

    /// <summary>
    /// 원점복귀. 원점 센서(MinPosition)를 찾을 때까지 음(-)방향으로 이동하고,
    /// 찾으면 위치를 0으로 맞춘다.
    /// </summary>
    Task HomeAsync(CancellationToken cancellationToken = default);

    /// <summary>절대 위치로 이동. 이동이 끝나면 Task가 완료된다.</summary>
    /// <param name="target">목표 위치(mm)</param>
    /// <param name="velocity">이동 속도(mm/s). null이면 설정의 최대 속도.</param>
    Task MoveAbsoluteAsync(double target, double? velocity = null, CancellationToken cancellationToken = default);

    /// <summary>현재 위치 기준 상대 이동.</summary>
    Task MoveRelativeAsync(double distance, double? velocity = null, CancellationToken cancellationToken = default);

    /// <summary>감속 정지. 진행 중이던 이동/원점복귀 Task는 취소(OperationCanceledException)로 끝난다.</summary>
    void Stop();

    /// <summary>
    /// 비상정지. 감속 없이 즉시 멈추고 알람 상태가 된다.
    /// 실제 장비에서는 서보 전원이 끊겨 위치 기준을 잃으므로, 원점복귀 완료 상태도 해제된다.
    /// 진행 중이던 명령 Task는 취소로 끝난다.
    /// </summary>
    void EmergencyStop();

    /// <summary>알람 해제. 알람 상태일 때만 정지(Idle) 상태로 돌아간다.</summary>
    void ResetAlarm();
}
