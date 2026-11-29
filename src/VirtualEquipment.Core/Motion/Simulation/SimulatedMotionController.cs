using System.Diagnostics;

namespace VirtualEquipment.Core.Motion.Simulation;

/// <summary>
/// 가상 모션보드. Open하면 백그라운드 루프가 돌면서 모든 축의 <see cref="SimulatedAxis.Tick"/>을 호출한다.
/// </summary>
public sealed class SimulatedMotionController : IMotionController
{
    /// <summary>시뮬레이션 주기. 10ms면 화면 표시용으로 충분히 부드럽다.</summary>
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(10);

    private readonly SimulatedAxis[] _axes;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;

    public SimulatedMotionController(IEnumerable<AxisConfig> configs)
    {
        var random = new Random();
        _axes = configs
            .Select((config, index) =>
            {
                // 전원 투입 직후의 "알 수 없는 위치"를 범위 안의 임의 값으로 흉내 낸다
                double start = config.MinPosition + random.NextDouble() * (config.MaxPosition - config.MinPosition);
                return new SimulatedAxis(index, config, Math.Round(start, 3));
            })
            .ToArray();
    }

    public IReadOnlyList<IAxis> Axes => _axes;

    public bool IsOpen => _loopTask is not null;

    public void Open()
    {
        if (IsOpen) return;

        _loopCts = new CancellationTokenSource();
        var token = _loopCts.Token;
        _loopTask = Task.Run(() => RunLoopAsync(token));
    }

    public void Close()
    {
        if (!IsOpen) return;

        foreach (var axis in _axes)
            axis.Stop();

        _loopCts!.Cancel();
        try { _loopTask!.Wait(TimeSpan.FromSeconds(1)); }
        catch (AggregateException) { /* 취소로 끝난 경우 무시 */ }

        _loopCts.Dispose();
        _loopCts = null;
        _loopTask = null;
    }

    public void Dispose() => Close();

    private async Task RunLoopAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TickInterval);
        var stopwatch = Stopwatch.StartNew();
        var last = stopwatch.Elapsed;

        // 타이머는 정확히 10ms마다 깨지 않으므로, 실제로 흐른 시간(dt)을 재서 넘긴다
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            var now = stopwatch.Elapsed;
            double dt = (now - last).TotalSeconds;
            last = now;

            foreach (var axis in _axes)
                axis.Tick(dt);
        }
    }
}
