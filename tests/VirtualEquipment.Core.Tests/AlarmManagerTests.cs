using VirtualEquipment.Core.Alarms;

namespace VirtualEquipment.Core.Tests;

public class AlarmManagerTests
{
    [Fact]
    public void 같은_코드의_알람은_중복으로_쌓이지_않는다()
    {
        var alarms = new AlarmManager();

        Assert.True(alarms.Raise(AlarmCode.DoorOpen, "도어 열림"));
        Assert.False(alarms.Raise(AlarmCode.DoorOpen, "도어 열림"));

        Assert.Single(alarms.GetActive());
        Assert.Single(alarms.GetHistory());
    }

    [Fact]
    public void 리셋하면_발생_목록은_비고_이력에는_해제_시각이_남는다()
    {
        var alarms = new AlarmManager();
        alarms.Raise(AlarmCode.CylinderDownTimeout, "하강 타임아웃");
        alarms.Raise(AlarmCode.VacuumOnTimeout, "흡착 실패");

        int cleared = alarms.ClearAll();

        Assert.Equal(2, cleared);
        Assert.False(alarms.HasActive);
        Assert.Equal(2, alarms.GetHistory().Count);
        Assert.True(alarms.GetHistory().All(a => a.ClearedAt is not null));
    }

    [Fact]
    public void 알람이_발생하면_이벤트가_한_번_온다()
    {
        var alarms = new AlarmManager();
        int count = 0;
        alarms.Raised += _ => count++;

        alarms.Raise(AlarmCode.EmergencyStop, "비상정지");
        alarms.Raise(AlarmCode.EmergencyStop, "비상정지");

        Assert.Equal(1, count);
    }
}
