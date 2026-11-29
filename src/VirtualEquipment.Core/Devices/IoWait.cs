namespace VirtualEquipment.Core.Devices;

/// <summary>
/// "센서가 바뀔 때까지 기다리되, 너무 오래 걸리면 실패" — 장비 시퀀스에서 가장 많이 쓰는 패턴.
/// </summary>
public static class IoWait
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(5);

    /// <summary>
    /// condition이 true가 될 때까지 기다린다.
    /// </summary>
    /// <returns>시간 안에 true가 되면 true, 타임아웃이면 false</returns>
    /// <exception cref="OperationCanceledException">기다리는 중에 취소됨(비상정지 등)</exception>
    public static async Task<bool> UntilAsync(Func<bool> condition, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                return condition();     // 마지막으로 한 번 더 확인
            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }
        return true;
    }
}
