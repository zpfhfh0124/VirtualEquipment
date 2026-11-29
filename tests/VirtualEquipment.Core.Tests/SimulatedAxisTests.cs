using VirtualEquipment.Core.Motion;
using VirtualEquipment.Core.Motion.Simulation;

namespace VirtualEquipment.Core.Tests;

/// <summary>
/// 시뮬레이터 축의 동작 검증.
/// 실제 시간을 기다리지 않고 Tick(dt)을 직접 호출해서 시간을 돌리므로, 테스트가 빠르고 항상 같은 결과가 나온다.
/// </summary>
public class SimulatedAxisTests
{
    private const double Dt = 0.01;   // 10ms

    private static readonly AxisConfig Config = new()
    {
        Name = "X",
        MinPosition = 0,
        MaxPosition = 500,
        MaxVelocity = 200,
        Acceleration = 800,
        HomeVelocity = 50,
    };

    private static SimulatedAxis CreateAxis(double start = 123.4) => new(0, Config, start);

    /// <summary>Task가 끝나거나 최대 시간이 될 때까지 시뮬레이션을 돌린다.</summary>
    private static void RunUntil(SimulatedAxis axis, Task task, double maxSeconds = 20)
    {
        for (double t = 0; t < maxSeconds && !task.IsCompleted; t += Dt)
            axis.Tick(Dt);
    }

    private static void RunFor(SimulatedAxis axis, double seconds)
    {
        for (double t = 0; t < seconds; t += Dt)
            axis.Tick(Dt);
    }

    [Fact]
    public void 원점복귀_전에는_이동할_수_없다()
    {
        var axis = CreateAxis();

        Assert.False(axis.IsHomed);
        Assert.Throws<MotionException>(() => { _ = axis.MoveAbsoluteAsync(100); });
    }

    [Fact]
    public void 원점복귀하면_위치가_0이_되고_Homed가_된다()
    {
        var axis = CreateAxis(start: 250);

        var task = axis.HomeAsync();
        RunUntil(axis, task);

        Assert.True(task.IsCompletedSuccessfully);
        Assert.True(axis.IsHomed);
        Assert.Equal(0, axis.Position);
        Assert.Equal(AxisState.Idle, axis.State);
    }

    [Fact]
    public void 절대이동은_목표에_정확히_도착하고_최대속도를_넘지_않는다()
    {
        var axis = CreateAxis();
        RunUntil(axis, axis.HomeAsync());

        var task = axis.MoveAbsoluteAsync(300);
        double peak = 0;
        for (double t = 0; t < 20 && !task.IsCompleted; t += Dt)
        {
            axis.Tick(Dt);
            peak = Math.Max(peak, axis.Velocity);
        }

        Assert.True(task.IsCompletedSuccessfully);
        Assert.Equal(300, axis.Position);
        Assert.True(peak <= Config.MaxVelocity + 1e-9, $"최고 속도 {peak}");
        Assert.Equal(0, axis.Velocity);
    }

    [Fact]
    public void 가속은_설정한_가속도를_넘지_않는다()
    {
        var axis = CreateAxis();
        RunUntil(axis, axis.HomeAsync());

        var task = axis.MoveAbsoluteAsync(400);
        double previous = 0;
        for (double t = 0; t < 20 && !task.IsCompleted; t += Dt)
        {
            axis.Tick(Dt);
            double increase = axis.Velocity - previous;
            Assert.True(increase <= Config.Acceleration * Dt + 1e-9, $"한 주기 속도 증가 {increase}");
            previous = axis.Velocity;
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(500.001)]
    public void 소프트리밋을_벗어난_목표는_거부한다(double target)
    {
        var axis = CreateAxis();
        RunUntil(axis, axis.HomeAsync());

        Assert.Throws<MotionException>(() => { _ = axis.MoveAbsoluteAsync(target); });
    }

    [Fact]
    public void 상대이동은_현재_위치_기준으로_움직인다()
    {
        var axis = CreateAxis();
        RunUntil(axis, axis.HomeAsync());
        RunUntil(axis, axis.MoveAbsoluteAsync(100));

        var task = axis.MoveRelativeAsync(-30);
        RunUntil(axis, task);

        Assert.Equal(70, axis.Position, precision: 9);
    }

    [Fact]
    public void 이동_중에는_새_이동_명령을_거부한다()
    {
        var axis = CreateAxis();
        RunUntil(axis, axis.HomeAsync());

        _ = axis.MoveAbsoluteAsync(400);
        RunFor(axis, 0.2);

        Assert.Equal(AxisState.Moving, axis.State);
        Assert.Throws<MotionException>(() => { _ = axis.MoveAbsoluteAsync(100); });
    }

    [Fact]
    public void 정지하면_감속해서_멈추고_진행중이던_Task는_취소된다()
    {
        var axis = CreateAxis();
        RunUntil(axis, axis.HomeAsync());

        var task = axis.MoveAbsoluteAsync(400);
        RunFor(axis, 0.3);
        axis.Stop();

        Assert.True(task.IsCanceled);
        Assert.Equal(AxisState.Stopping, axis.State);

        RunFor(axis, 1.0);
        Assert.Equal(AxisState.Idle, axis.State);
        Assert.Equal(0, axis.Velocity);
        Assert.True(axis.Position < 400);
    }

    [Fact]
    public void CancellationToken으로_취소해도_정지한다()
    {
        var axis = CreateAxis();
        RunUntil(axis, axis.HomeAsync());

        using var cts = new CancellationTokenSource();
        var task = axis.MoveAbsoluteAsync(400, cancellationToken: cts.Token);
        RunFor(axis, 0.2);
        cts.Cancel();
        RunFor(axis, 1.0);

        Assert.True(task.IsCanceled);
        Assert.Equal(AxisState.Idle, axis.State);
    }

    [Fact]
    public void 끝난_명령의_토큰을_나중에_취소해도_다음_명령에는_영향이_없다()
    {
        var axis = CreateAxis();
        RunUntil(axis, axis.HomeAsync());

        using var cts = new CancellationTokenSource();
        var first = axis.MoveAbsoluteAsync(50, cancellationToken: cts.Token);
        RunUntil(axis, first);

        var second = axis.MoveAbsoluteAsync(300);
        RunFor(axis, 0.2);
        cts.Cancel();                 // 첫 번째 명령의 토큰
        RunUntil(axis, second);

        Assert.True(first.IsCompletedSuccessfully);
        Assert.True(second.IsCompletedSuccessfully);
        Assert.Equal(300, axis.Position);
    }
}
