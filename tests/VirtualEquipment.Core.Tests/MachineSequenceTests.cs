using VirtualEquipment.Core.Alarms;
using VirtualEquipment.Core.Io;
using VirtualEquipment.Core.Io.Simulation;
using VirtualEquipment.Core.Motion;
using VirtualEquipment.Core.Motion.Simulation;
using VirtualEquipment.Core.Sequence;

namespace VirtualEquipment.Core.Tests;

/// <summary>
/// 장비 전체(모션 + IO + 안전 감시 + 시퀀스)를 실제 시간으로 돌려 보는 통합 테스트.
/// 축·실린더를 아주 빠르게 설정해서 한 사이클이 1초 안에 끝나게 한다.
/// </summary>
public class MachineSequenceTests
{
    private static (Machine Machine, SimulatedIoModule Io) CreateMachine(double ngRate = 0)
    {
        var axes = new[]
        {
            new AxisConfig { Name = "X", MaxPosition = 500, MaxVelocity = 5000, Acceleration = 50000, HomeVelocity = 5000 },
            new AxisConfig { Name = "Y", MaxPosition = 300, MaxVelocity = 5000, Acceleration = 50000, HomeVelocity = 5000 },
        };
        var io = new SimulatedIoModule(new SimulatedIoOptions
        {
            CylinderTravelSeconds = 0.03,
            VacuumResponseSeconds = 0.02,
            SupplyIntervalSeconds = 0.05,
        });
        var options = new MachineOptions
        {
            CylinderTimeout = TimeSpan.FromSeconds(0.3),
            VacuumTimeout = TimeSpan.FromSeconds(0.3),
            Sequence = new SequenceOptions { InspectTime = TimeSpan.FromMilliseconds(200), NgRate = ngRate, RandomSeed = 1 },
        };
        var machine = new Machine(new SimulatedMotionController(axes), io, options);
        machine.Start();
        return (machine, io);
    }

    private static async Task HomeAllAsync(Machine machine)
        => await Task.WhenAll(machine.Axes.Select(a => a.HomeAsync())).WaitAsync(TimeSpan.FromSeconds(5));

    private static async Task WaitUntilAsync(Func<bool> condition, double seconds = 5)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("조건이 시간 안에 만족되지 않음");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task 원점복귀_전에는_자동_운전을_시작할_수_없다()
    {
        var (machine, _) = CreateMachine();
        using var _m = machine;

        string? reason = machine.Sequence.Start();

        Assert.NotNull(reason);
        Assert.False(machine.Sequence.IsRunning);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task 자동_운전을_하면_사이클이_완료되고_사이클_정지로_멈춘다()
    {
        var (machine, io) = CreateMachine();
        using var _m = machine;
        await HomeAllAsync(machine);

        Assert.Null(machine.Sequence.Start());
        await WaitUntilAsync(() => machine.Sequence.GetStatus().CycleCount >= 2);

        machine.Sequence.RequestCycleStop();
        await machine.Sequence.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        var status = machine.Sequence.GetStatus();
        Assert.False(status.IsRunning);
        Assert.Equal(SequenceStep.Idle, status.Step);
        Assert.True(status.OkCount >= 2);
        Assert.Equal(status.CycleCount, io.ReleasedWorkCount);   // 사이클 수 = 내려놓은 자재 수
        Assert.False(machine.Alarms.HasActive);
        Assert.True(machine.Cylinder.IsUp);                       // 자재를 든 채로 멈추지 않는다
    }

    [Fact]
    public async Task 실린더가_고장나면_타임아웃_알람이_나고_운전이_멈춘다()
    {
        var (machine, io) = CreateMachine();
        using var _m = machine;
        await HomeAllAsync(machine);
        io.CylinderStuck = true;

        Assert.Null(machine.Sequence.Start());
        await machine.Sequence.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(machine.Alarms.IsActive(AlarmCode.CylinderDownTimeout));
        Assert.False(machine.Sequence.IsRunning);
        await WaitUntilAsync(() => io.Read(DO.LampRed) && io.Read(DO.Buzzer));   // 적색 램프 + 부저
    }

    [Fact]
    public async Task 비상정지를_누르면_축이_알람이_되고_버튼을_풀기_전에는_리셋할_수_없다()
    {
        var (machine, io) = CreateMachine();
        using var _m = machine;
        await HomeAllAsync(machine);
        Assert.Null(machine.Sequence.Start());
        await WaitUntilAsync(() => machine.Sequence.GetStatus().Step == SequenceStep.Inspect);

        io.SetEmergencyStop(true);
        await machine.Sequence.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(machine.Alarms.IsActive(AlarmCode.EmergencyStop));
        Assert.All(machine.Axes, a => Assert.Equal(AxisState.Alarm, a.State));
        Assert.NotNull(machine.ResetAlarms());       // 버튼이 눌려 있으면 리셋 거부

        io.SetEmergencyStop(false);
        Assert.Null(machine.ResetAlarms());
        Assert.All(machine.Axes, a => Assert.False(a.IsHomed));   // 다시 원점복귀해야 한다
        Assert.NotNull(machine.Sequence.Start());
    }

    [Fact]
    public async Task 자재를_잡은_채로_중단된_뒤_다시_시작하면_NG로_배출한다()
    {
        var (machine, io) = CreateMachine();
        using var _m = machine;
        await HomeAllAsync(machine);
        Assert.Null(machine.Sequence.Start());
        await WaitUntilAsync(() => machine.Sequence.GetStatus().Step == SequenceStep.Inspect);

        machine.Sequence.Abort();
        await machine.Sequence.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(machine.Vacuum.IsHolding);

        Assert.Null(machine.Sequence.Start());
        await WaitUntilAsync(() => machine.Sequence.GetStatus().CycleCount >= 1);
        machine.Sequence.Abort();

        // NG 확률을 0으로 설정했으므로, NG가 1건 있다면 그건 "잡은 채로 시작" 경로에서 나온 것이다
        Assert.Equal(1, machine.Sequence.GetStatus().NgCount);
    }

    [Fact]
    public void 실린더가_내려가_있으면_수동_이동_인터락이_걸린다()
    {
        var (machine, io) = CreateMachine();
        using var _m = machine;
        Assert.Null(machine.CheckManualMotionInterlock());

        io.Write(DO.CylinderDown, true);
        for (int i = 0; i < 10; i++) io.Tick(0.01);   // 백그라운드 루프와 별개로 확실히 내려가게

        Assert.NotNull(machine.CheckManualMotionInterlock());
    }

    [Fact]
    public async Task 축이_움직이는_중에는_실린더를_내릴_수_없다()
    {
        var (machine, io) = CreateMachine();
        using var _m = machine;
        // 원점복귀 중(축 이동 중)에 확인
        var homing = Task.WhenAll(machine.Axes.Select(a => a.HomeAsync()));

        string? reason = machine.SetOutputManual(DO.CylinderDown, true);

        Assert.NotNull(reason);
        Assert.False(io.Read(DO.CylinderDown));
        await homing.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
