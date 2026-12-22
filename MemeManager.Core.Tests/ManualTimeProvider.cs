namespace MemeManager.Tests;

internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<ManualTimer> _timers = [];
    private long _nowTicks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Volatile.Read(ref _nowTicks);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        lock (_lock)
            _timers.Add(timer);
        return timer;
    }

    public int ActiveTimerCount
    {
        get
        {
            lock (_lock)
                return _timers.Count(t => t.HasDueTime);
        }
    }

    public void Advance(TimeSpan delta)
    {
        if (delta < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(delta));

        long targetTicks;
        List<(TimerCallback Callback, object? State)> due = [];
        lock (_lock)
        {
            targetTicks = _nowTicks + delta.Ticks;
            _nowTicks = targetTicks;
            foreach (var timer in _timers)
            {
                if (timer.TryTakeDue(targetTicks, out var cb, out var state))
                    due.Add((cb, state));
            }
        }

        foreach (var (cb, state) in due)
            cb(state);
    }

    private void Remove(ManualTimer timer)
    {
        lock (_lock)
            _timers.Remove(timer);
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private bool _disposed;
        private long? _dueTicks;

        public bool HasDueTime => !_disposed && _dueTicks.HasValue;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner._lock)
            {
                if (_disposed)
                    return false;
                if (dueTime == Timeout.InfiniteTimeSpan)
                {
                    _dueTicks = null;
                    return true;
                }
                _dueTicks = owner._nowTicks + Math.Max(0, dueTime.Ticks);
                return true;
            }
        }

        public bool TryTakeDue(long nowTicks, out TimerCallback cb, out object? st)
        {
            if (!_disposed && _dueTicks is { } due && due <= nowTicks)
            {
                _dueTicks = null;
                cb = callback;
                st = state;
                return true;
            }
            cb = null!;
            st = null;
            return false;
        }

        public void Dispose()
        {
            lock (owner._lock)
            {
                _disposed = true;
                _dueTicks = null;
            }
            owner.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
