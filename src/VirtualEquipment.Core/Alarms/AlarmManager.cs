namespace VirtualEquipment.Core.Alarms;

/// <summary>
/// 알람 발생·해제와 이력을 관리한다.
/// 시퀀스(백그라운드), 안전 감시 루프(백그라운드), 화면(UI 스레드)이 동시에 쓰기 때문에 lock으로 보호한다.
/// </summary>
public sealed class AlarmManager
{
    private const int MaxHistory = 500;

    private readonly object _sync = new();
    private readonly List<Alarm> _active = new();
    private readonly List<Alarm> _history = new();   // 최신이 앞
    private readonly Func<DateTime> _now;
    private int _version;

    public AlarmManager(Func<DateTime>? now = null) => _now = now ?? (() => DateTime.Now);

    /// <summary>알람이 새로 발생했을 때. 발생시킨 스레드에서 호출된다.</summary>
    public event Action<Alarm>? Raised;

    public bool HasActive { get { lock (_sync) return _active.Count > 0; } }

    /// <summary>알람 목록이 바뀔 때마다 1씩 증가. 화면은 이 값이 바뀌었을 때만 목록을 다시 그린다.</summary>
    public int Version { get { lock (_sync) return _version; } }

    public bool IsActive(AlarmCode code)
    {
        lock (_sync) return _active.Exists(a => a.Code == code);
    }

    /// <summary>
    /// 알람을 발생시킨다. 같은 코드가 이미 발생 중이면 무시한다.
    /// (안전 감시 루프가 10ms마다 같은 알람을 중복으로 쌓지 않게)
    /// </summary>
    /// <returns>새로 등록되었으면 true</returns>
    public bool Raise(AlarmCode code, string message)
    {
        Alarm alarm;
        lock (_sync)
        {
            if (_active.Exists(a => a.Code == code))
                return false;

            alarm = new Alarm(code, message, _now());
            _active.Add(alarm);
            _history.Insert(0, alarm);
            if (_history.Count > MaxHistory)
                _history.RemoveAt(_history.Count - 1);
            _version++;
        }
        Raised?.Invoke(alarm);   // 이벤트는 락 밖에서 (구독자가 다시 이 객체를 호출해도 안전하게)
        return true;
    }

    /// <summary>발생 중인 알람을 모두 해제하고 이력에 해제 시각을 남긴다.</summary>
    /// <returns>해제한 알람 수</returns>
    public int ClearAll()
    {
        lock (_sync)
        {
            if (_active.Count == 0) return 0;

            var clearedAt = _now();
            for (int i = 0; i < _history.Count; i++)
            {
                if (_history[i].IsActive)
                    _history[i] = _history[i] with { ClearedAt = clearedAt };
            }
            int count = _active.Count;
            _active.Clear();
            _version++;
            return count;
        }
    }

    public IReadOnlyList<Alarm> GetActive() { lock (_sync) return _active.ToArray(); }

    public IReadOnlyList<Alarm> GetHistory() { lock (_sync) return _history.ToArray(); }
}
