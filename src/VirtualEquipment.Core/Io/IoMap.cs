namespace VirtualEquipment.Core.Io;

/// <summary>
/// 이 장비의 입력 접점 배치(IO 맵).
/// 실제 현장에서는 전장 도면의 IO 리스트를 보고 번호를 맞춘다.
/// </summary>
public enum DI
{
    /// <summary>비상정지 버튼이 눌림. (실제 장비는 단선에도 안전하도록 B접점을 쓰지만, 여기서는 눌림=ON으로 단순화)</summary>
    EmergencyStop = 0,

    /// <summary>안전 도어 닫힘.</summary>
    DoorClosed = 1,

    /// <summary>실린더 상승 끝 센서.</summary>
    CylinderUp = 2,

    /// <summary>실린더 하강 끝 센서.</summary>
    CylinderDown = 3,

    /// <summary>진공 압력 정상 (흡착 성공).</summary>
    VacuumOk = 4,

    /// <summary>로딩 스테이션에 자재 있음.</summary>
    WorkPresent = 5,
}

/// <summary>이 장비의 출력 접점 배치.</summary>
public enum DO
{
    /// <summary>실린더 하강 솔레노이드. ON=하강, OFF=상승 (스프링 복귀형 단동 밸브라고 가정)</summary>
    CylinderDown = 0,

    /// <summary>진공 발생기(흡착).</summary>
    Vacuum = 1,

    /// <summary>타워램프 적색 (알람).</summary>
    LampRed = 2,

    /// <summary>타워램프 황색 (정지·대기).</summary>
    LampYellow = 3,

    /// <summary>타워램프 녹색 (자동 운전 중).</summary>
    LampGreen = 4,

    /// <summary>부저.</summary>
    Buzzer = 5,
}

public static class IoMap
{
    public static string NameOf(DI input) => input switch
    {
        DI.EmergencyStop => "비상정지 눌림",
        DI.DoorClosed => "안전 도어 닫힘",
        DI.CylinderUp => "실린더 상승 센서",
        DI.CylinderDown => "실린더 하강 센서",
        DI.VacuumOk => "진공 정상",
        DI.WorkPresent => "로딩부 자재 감지",
        _ => input.ToString(),
    };

    public static string NameOf(DO output) => output switch
    {
        DO.CylinderDown => "실린더 하강 밸브",
        DO.Vacuum => "진공 ON",
        DO.LampRed => "타워램프 적색",
        DO.LampYellow => "타워램프 황색",
        DO.LampGreen => "타워램프 녹색",
        DO.Buzzer => "부저",
        _ => output.ToString(),
    };

    // 정수 번호 대신 이름으로 읽고 쓰기 위한 확장 메서드
    public static bool Read(this IIoModule io, DI input) => io.ReadInput((int)input);
    public static bool Read(this IIoModule io, DO output) => io.ReadOutput((int)output);
    public static void Write(this IIoModule io, DO output, bool on) => io.WriteOutput((int)output, on);
}
