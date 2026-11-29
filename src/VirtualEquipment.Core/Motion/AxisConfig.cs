namespace VirtualEquipment.Core.Motion;

/// <summary>
/// 축 하나의 설정값. 실제 장비에서는 보통 설정 파일(ini/json)에서 읽어온다.
/// 단위는 mm, mm/s, mm/s² 로 통일한다.
/// </summary>
public sealed record AxisConfig
{
    /// <summary>화면에 표시할 축 이름 (예: "X축").</summary>
    public required string Name { get; init; }

    /// <summary>소프트웨어 리밋 최솟값(mm). 원점(0)이 보통 여기에 있다.</summary>
    public double MinPosition { get; init; } = 0.0;

    /// <summary>소프트웨어 리밋 최댓값(mm).</summary>
    public double MaxPosition { get; init; } = 500.0;

    /// <summary>이동 최대 속도(mm/s).</summary>
    public double MaxVelocity { get; init; } = 200.0;

    /// <summary>가감속도(mm/s²). 사다리꼴 속도 프로파일의 기울기.</summary>
    public double Acceleration { get; init; } = 800.0;

    /// <summary>원점복귀 속도(mm/s). 센서를 안전하게 찾기 위해 느리게 잡는다.</summary>
    public double HomeVelocity { get; init; } = 50.0;
}
