namespace MemeManager.Infrastructure;

/// <summary>
/// 滚动静默轻量 GC 的触发参数。
/// </summary>
/// <param name="ReleaseThreshold">累计释放多少张缩略图后才允许安排一次轻量 GC（&lt;= 0 禁用）。</param>
/// <param name="IdleDelay">滚动静止后等待多久再执行（&lt;= TimeSpan.Zero 禁用）。</param>
public sealed record ScrollIdleReclaimOptions(int ReleaseThreshold, TimeSpan IdleDelay)
{
    public static ScrollIdleReclaimOptions FromAppConstants()
        => new(AppConstants.ScrollIdleGcReleaseThreshold, AppConstants.ScrollIdleGcDelay);
}

/// <summary>
/// 前台滚动场景的轻量内存回收门控：
/// 1) 计数门控：累计释放缩略图达到阈值才触发；
/// 2) 静默防抖：滚动期间不断重置计时，仅在停止滚动超过 IdleDelay 后于后台线程执行非阻塞 Optimized GC。
/// </summary>
public sealed class ScrollIdleReclaimer
{
    private readonly ScrollIdleReclaimOptions _options;
    private readonly Action _collectAction;
    private readonly AsyncDebouncer _debouncer;
    private readonly Lock _lock = new();
    private int _pendingReleasedCount;

    public ScrollIdleReclaimer(ScrollIdleReclaimOptions options, Action? collectAction = null)
    {
        _options = options;
        _collectAction = collectAction ?? MemoryDiagnostics.CollectOptimizedNonBlocking;
        _debouncer = new AsyncDebouncer(options.IdleDelay, OnIdleAsync);
    }

    public int PendingReleasedCount
    {
        get
        {
            lock (_lock)
                return _pendingReleasedCount;
        }
    }

    public static bool ShouldSchedule(int pendingReleasedCount, ScrollIdleReclaimOptions options)
        => options.ReleaseThreshold > 0
        && options.IdleDelay > TimeSpan.Zero
        && pendingReleasedCount >= options.ReleaseThreshold;

    public void NotifyReleased(int count = 1)
    {
        if (count <= 0)
            return;

        bool shouldTrigger;
        lock (_lock)
        {
            _pendingReleasedCount += count;
            shouldTrigger = ShouldSchedule(_pendingReleasedCount, _options);
        }

        if (shouldTrigger)
            _debouncer.Trigger();
    }

    public void NotifyActivity()
    {
        bool shouldReschedule;
        lock (_lock)
        {
            shouldReschedule = ShouldSchedule(_pendingReleasedCount, _options);
        }

        if (shouldReschedule)
            _debouncer.Trigger();
    }

    public void Reset()
    {
        lock (_lock)
        {
            _pendingReleasedCount = 0;
        }
        _debouncer.CancelPending();
    }

    private Task OnIdleAsync(CancellationToken token)
    {
        if (token.IsCancellationRequested)
            return Task.CompletedTask;

        int releasedCount;
        lock (_lock)
        {
            if (!ShouldSchedule(_pendingReleasedCount, _options))
                return Task.CompletedTask;

            releasedCount = _pendingReleasedCount;
            _pendingReleasedCount = 0;
        }

        _collectAction();
        Logger.Log($"[Memory] 滚动静默轻量GC已触发 (释放缩略图数={releasedCount})");
        return Task.CompletedTask;
    }
}
