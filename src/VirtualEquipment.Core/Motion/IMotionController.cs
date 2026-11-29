namespace VirtualEquipment.Core.Motion;

/// <summary>
/// 모션 컨트롤러(모션보드) 하나를 나타낸다. 여러 축을 가진다.
/// 실제 보드라면 Open/Close에서 보드 초기화·해제 API를 호출한다.
/// </summary>
public interface IMotionController : IDisposable
{
    IReadOnlyList<IAxis> Axes { get; }

    bool IsOpen { get; }

    /// <summary>컨트롤러를 연결(초기화)한다.</summary>
    void Open();

    /// <summary>모든 축을 정지하고 연결을 해제한다.</summary>
    void Close();
}
