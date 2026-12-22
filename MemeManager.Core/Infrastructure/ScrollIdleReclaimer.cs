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
/// 2) 静默防抖：用原子时间戳记录最近滚动时间，单等待循环按剩余静默时间休眠，避免高频取消 Task.Delay 产生异常风暴。
/// </summary>
public sealed class ScrollIdleReclaimer
{
    private readonly ScrollIdleReclaimOptions _options;
    private readonly Action _collectAction;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _lock = new();
    private int _pendingReleasedCount;
    private long _lastActivityTimestamp;
    private CancellationTokenSource? _activeCts;

    public ScrollIdleReclaimer(ScrollIdleReclaimOptions options, Action? collectAction = null, TimeProvider? timeProvider = null)
    {
        _options = options;
        _collectAction = collectAction ?? MemoryDiagnostics.CollectOptimizedNonBlocking;
        _timeProvider = timeProvider ?? TimeProvider.System;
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

        Volatile.Write(ref _lastActivityTimestamp, _timeProvider.GetTimestamp());

        CancellationTokenSource? ctsToStart = null;
        lock (_lock)
        {
            _pendingReleasedCount += count;
            if (_activeCts is null && ShouldSchedule(_pendingReleasedCount, _options))
            {
                _activeCts = new CancellationTokenSource();
                ctsToStart = _activeCts;
            }
        }

        if (ctsToStart != null)
            _ = WaitAndCollectAsync(ctsToStart);
    }

    public void NotifyActivity()
    {
        Volatile.Write(ref _lastActivityTimestamp, _timeProvider.GetTimestamp());
    }

    public void Reset()
    {
        CancellationTokenSource? ctsToCancel;
        lock (_lock)
        {
            _pendingReleasedCount = 0;
            ctsToCancel = _activeCts;
            _activeCts = null;
        }

        if (ctsToCancel != null)
            ctsToCancel.Cancel();
    }

    private async Task WaitAndCollectAsync(CancellationTokenSource myCts)
    {
        var token = myCts.Token;

        try
        {
            while (!token.IsCancellationRequested)
            {
                var remaining = _options.IdleDelay - _timeProvider.GetElapsedTime(Volatile.Read(ref _lastActivityTimestamp));
                if (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining, _timeProvider, token).ConfigureAwait(false);
                    continue;
                }

                int releasedCount = 0;
                lock (_lock)
                {
                    if (!ReferenceEquals(_activeCts, myCts) || token.IsCancellationRequested)
                        return;

                    var recheckRemaining = _options.IdleDelay - _timeProvider.GetElapsedTime(Volatile.Read(ref _lastActivityTimestamp));
                    if (recheckRemaining > TimeSpan.Zero)
                        continue;

                    if (ShouldSchedule(_pendingReleasedCount, _options))
                    {
                        releasedCount = _pendingReleasedCount;
                        _pendingReleasedCount = 0;
                    }
                    _activeCts = null;
                }

                if (releasedCount > 0)
                {
                    _collectAction();
                    Logger.Log($"[Memory] 滚动静默轻量GC已触发 (释放缩略图数={releasedCount})");
                }
                return;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.Log($"[Memory] 滚动静默轻量GC异常: {ex.Message}");
        }
        finally
        {
            lock (_lock)
            {
                if (ReferenceEquals(_activeCts, myCts))
                    _activeCts = null;
            }
            myCts.Dispose();
        }
    }
}
