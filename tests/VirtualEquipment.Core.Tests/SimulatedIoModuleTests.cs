using VirtualEquipment.Core.Io;
using VirtualEquipment.Core.Io.Simulation;

namespace VirtualEquipment.Core.Tests;

/// <summary>가상 IO의 센서 반응 검증. Tick(dt)로 시간을 직접 돌린다.</summary>
public class SimulatedIoModuleTests
{
    private const double Dt = 0.01;

    private static readonly SimulatedIoOptions Options = new()
    {
        CylinderTravelSeconds = 0.4,
        VacuumResponseSeconds = 0.1,
        SupplyIntervalSeconds = 1.0,
    };

    private static void Run(SimulatedIoModule io, double seconds)
    {
        for (double t = 0; t < seconds; t += Dt) io.Tick(Dt);
    }

    [Fact]
    public void 처음에는_실린더가_상승_상태다()
    {
        var io = new SimulatedIoModule(Options);

        Assert.True(io.Read(DI.CylinderUp));
        Assert.False(io.Read(DI.CylinderDown));
    }

    [Fact]
    public void 하강_밸브를_켜면_이동_시간이_지난_뒤에_하강_센서가_들어온다()
    {
        var io = new SimulatedIoModule(Options);
        io.Write(DO.CylinderDown, true);

        Run(io, 0.2);   // 이동 중간
        Assert.False(io.Read(DI.CylinderUp));
        Assert.False(io.Read(DI.CylinderDown));   // 중간에서는 두 센서 모두 OFF

        Run(io, 0.3);
        Assert.True(io.Read(DI.CylinderDown));
    }

    [Fact]
    public void 실린더_고장을_주입하면_센서가_바뀌지_않는다()
    {
        var io = new SimulatedIoModule(Options) { CylinderStuck = true };
        io.Write(DO.CylinderDown, true);

        Run(io, 2.0);

        Assert.True(io.Read(DI.CylinderUp));
        Assert.False(io.Read(DI.CylinderDown));
    }

    [Fact]
    public void 하강_상태에서_진공을_켜면_자재를_집고_로딩부가_비워진다()
    {
        var io = new SimulatedIoModule(Options) { AutoSupply = false };
        io.Write(DO.CylinderDown, true);
        Run(io, 0.5);

        io.Write(DO.Vacuum, true);
        Run(io, 0.2);

        Assert.True(io.Read(DI.VacuumOk));
        Assert.False(io.Read(DI.WorkPresent));
    }

    [Fact]
    public void 상승_상태에서_진공을_켜면_흡착되지_않는다()
    {
        var io = new SimulatedIoModule(Options);

        io.Write(DO.Vacuum, true);
        Run(io, 0.5);

        Assert.False(io.Read(DI.VacuumOk));
        Assert.True(io.Read(DI.WorkPresent));
    }

    [Fact]
    public void 자동_공급이_켜져_있으면_자재를_집어간_뒤_다시_공급된다()
    {
        var io = new SimulatedIoModule(Options);   // AutoSupply 기본 true
        io.Write(DO.CylinderDown, true);
        Run(io, 0.5);
        io.Write(DO.Vacuum, true);
        Run(io, 0.2);
        Assert.False(io.Read(DI.WorkPresent));

        Run(io, 1.1);

        Assert.True(io.Read(DI.WorkPresent));
    }
}
