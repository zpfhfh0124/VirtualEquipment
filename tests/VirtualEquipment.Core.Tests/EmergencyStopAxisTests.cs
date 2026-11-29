using VirtualEquipment.Core.Motion;
using VirtualEquipment.Core.Motion.Simulation;

namespace VirtualEquipment.Core.Tests;

/// <summary>축 비상정지·알람 리셋 동작 검증.</summary>
public class EmergencyStopAxisTests
{
    private const double Dt = 0.01;

    private static readonly AxisConfig Config = new()
    {
        Name = "X", MinPosition = 0, MaxPosition = 500,
        MaxVelocity = 200, Acceleration = 800, HomeVelocity = 50,
    };

    private static SimulatedAxis CreateHomedAxis()
    {
        var axis = new SimulatedAxis(0, Config, 10);
        var home = axis.HomeAsync();
        for (int i = 0; i < 2000 && !home.IsCompleted; i++) axis.Tick(Dt);
        Assert.True(axis.IsHomed);
        return axis;
    }

    [Fact]
    public void 비상정지하면_감속없이_즉시_멈추고_알람이_된다()
    {
        var axis = CreateHomedAxis();
        var move = axis.MoveAbsoluteAsync(400);
        for (int i = 0; i < 50; i++) axis.Tick(Dt);   // 0.5초 이동 → 최고 속도 근처
        Assert.True(axis.Velocity > 0);

        axis.EmergencyStop();
        double stoppedAt = axis.Position;
        for (int i = 0; i < 50; i++) axis.Tick(Dt);

        Assert.Equal(AxisState.Alarm, axis.State);
        Assert.Equal(0, axis.Velocity);
        Assert.Equal(stoppedAt, axis.Position);       // 감속 정지와 달리 더 밀려가지 않는다
        Assert.True(move.IsCanceled);
    }

    [Fact]
    public void 비상정지하면_원점복귀_완료가_해제된다()
    {
        var axis = CreateHomedAxis();

        axis.EmergencyStop();

        Assert.False(axis.IsHomed);
    }

    [Fact]
    public void 알람_상태에서는_명령을_거부하고_리셋하면_다시_받는다()
    {
        var axis = CreateHomedAxis();
        axis.EmergencyStop();

        Assert.Throws<MotionException>(() => { _ = axis.HomeAsync(); });

        axis.ResetAlarm();
        Assert.Equal(AxisState.Idle, axis.State);

        var home = axis.HomeAsync();
        for (int i = 0; i < 2000 && !home.IsCompleted; i++) axis.Tick(Dt);
        Assert.True(home.IsCompletedSuccessfully);
    }
}
