namespace VirtualEquipment.Core.Io;

/// <summary>
/// 디지털 입출력(DIO) 보드 하나를 나타낸다.
///
/// 입력(DI) = 센서, 버튼처럼 장비 → PC로 들어오는 신호 (PC는 읽기만 한다)
/// 출력(DO) = 솔레노이드 밸브, 램프, 부저처럼 PC → 장비로 나가는 신호
///
/// 모션보드와 마찬가지로 상위 코드는 이 인터페이스만 알고,
/// 실제 IO 보드(벤더 DLL)인지 시뮬레이터인지는 모른다.
/// </summary>
public interface IIoModule : IDisposable
{
    int InputCount { get; }
    int OutputCount { get; }

    /// <summary>입력 접점 상태를 읽는다.</summary>
    bool ReadInput(int index);

    /// <summary>출력 접점의 현재 상태(마지막으로 쓴 값)를 읽는다.</summary>
    bool ReadOutput(int index);

    /// <summary>출력 접점을 켜거나 끈다.</summary>
    void WriteOutput(int index, bool on);

    void Open();
    void Close();
}
