namespace VirtualEquipment.Core.Sequence;

/// <summary>XY 스테이지 위의 위치(mm).</summary>
public readonly record struct StagePosition(double X, double Y)
{
    public override string ToString() => $"({X:F1}, {Y:F1})";
}

/// <summary>
/// 자동 운전 한 사이클의 단계(상태머신의 상태).
/// 로딩부에서 자재를 집어 → 검사 위치에서 검사하고 → 결과에 따라 OK/NG 배출부에 내려놓는다.
/// </summary>
public enum SequenceStep
{
    Idle,
    Initialize,
    WaitWork,
    MoveToLoad,
    PickDown,
    VacuumOn,
    PickUp,
    MoveToInspect,
    Inspect,
    MoveToUnload,
    PlaceDown,
    VacuumOff,
    PlaceUp,
    CycleEnd,
}

public static class SequenceStepText
{
    public static string Describe(SequenceStep step) => step switch
    {
        SequenceStep.Idle => "정지",
        SequenceStep.Initialize => "초기화 (실린더 상승 확인)",
        SequenceStep.WaitWork => "자재 투입 대기",
        SequenceStep.MoveToLoad => "로딩 위치로 이동",
        SequenceStep.PickDown => "실린더 하강 (집기)",
        SequenceStep.VacuumOn => "진공 흡착",
        SequenceStep.PickUp => "실린더 상승",
        SequenceStep.MoveToInspect => "검사 위치로 이동",
        SequenceStep.Inspect => "검사",
        SequenceStep.MoveToUnload => "배출 위치로 이동",
        SequenceStep.PlaceDown => "실린더 하강 (내려놓기)",
        SequenceStep.VacuumOff => "진공 해제",
        SequenceStep.PlaceUp => "실린더 상승",
        SequenceStep.CycleEnd => "사이클 완료",
        _ => step.ToString(),
    };
}

/// <summary>자동 운전 설정 (티칭 위치, 검사 조건).</summary>
public sealed record SequenceOptions
{
    public StagePosition LoadPosition { get; init; } = new(50, 50);
    public StagePosition InspectPosition { get; init; } = new(250, 150);
    public StagePosition OkUnloadPosition { get; init; } = new(450, 250);
    public StagePosition NgUnloadPosition { get; init; } = new(450, 50);

    /// <summary>이동 속도(mm/s). null이면 각 축 최대 속도.</summary>
    public double? Velocity { get; init; }

    /// <summary>검사에 걸리는 시간 (비전 검사를 흉내 낸 대기 시간).</summary>
    public TimeSpan InspectTime { get; init; } = TimeSpan.FromSeconds(0.6);

    /// <summary>NG 판정 확률 (0~1). 시뮬레이션용.</summary>
    public double NgRate { get; init; } = 0.1;

    /// <summary>난수 시드. 테스트에서 결과를 고정할 때 쓴다.</summary>
    public int? RandomSeed { get; init; }
}

/// <summary>화면에 보여줄 자동 운전 상태 스냅샷.</summary>
public sealed record SequenceStatus(
    bool IsRunning,
    SequenceStep Step,
    bool CycleStopRequested,
    int CycleCount,
    int OkCount,
    int NgCount,
    TimeSpan? LastCycleTime,
    bool? LastResultOk);
