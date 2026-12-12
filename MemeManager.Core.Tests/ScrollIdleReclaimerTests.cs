using MemeManager.Infrastructure;
using Xunit;

namespace MemeManager.Tests;

public class ScrollIdleReclaimerTests
{
    private static readonly ScrollIdleReclaimOptions EnabledOptions = new(32, TimeSpan.FromMilliseconds(40));

    [Fact]
    public void ShouldSchedule_True_WhenCountReachesThresholdAndOptionsValid()
        => Assert.True(ScrollIdleReclaimer.ShouldSchedule(32, EnabledOptions));

    [Fact]
    public void ShouldSchedule_False_WhenBelowThreshold()
        => Assert.False(ScrollIdleReclaimer.ShouldSchedule(31, EnabledOptions));

    [Theory]
    [InlineData(0, 40)]
    [InlineData(-1, 40)]
    [InlineData(32, 0)]
    [InlineData(32, -10)]
    public void ShouldSchedule_False_WhenThresholdOrDelayDisabled(int threshold, int delayMs)
        => Assert.False(ScrollIdleReclaimer.ShouldSchedule(
            100,
            new ScrollIdleReclaimOptions(threshold, TimeSpan.FromMilliseconds(delayMs))));

    [Fact]
    public void FromAppConstants_MirrorsAppConstants()
    {
        var options = ScrollIdleReclaimOptions.FromAppConstants();
        Assert.Equal(AppConstants.ScrollIdleGcReleaseThreshold, options.ReleaseThreshold);
        Assert.Equal(AppConstants.ScrollIdleGcDelay, options.IdleDelay);
    }

    [Fact]
    public void NotifyReleased_DoesNotTrigger_WhenBelowThreshold()
    {
        int calls = 0;
        var reclaimer = new ScrollIdleReclaimer(new(3, TimeSpan.FromMilliseconds(30)), () => Interlocked.Increment(ref calls));

        reclaimer.NotifyReleased(2);
        Thread.Sleep(100);

        Assert.Equal(0, Volatile.Read(ref calls));
        Assert.Equal(2, reclaimer.PendingReleasedCount);
    }

    [Fact]
    public void NotifyReleased_TriggersOnceAfterIdle_AndClearsPendingCount()
    {
        using var done = new ManualResetEventSlim(false);
        int calls = 0;
        var reclaimer = new ScrollIdleReclaimer(new(3, TimeSpan.FromMilliseconds(30)), () =>
        {
            Interlocked.Increment(ref calls);
            done.Set();
        });

        reclaimer.NotifyReleased(3);

        Assert.True(done.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(1, Volatile.Read(ref calls));
        Assert.Equal(0, reclaimer.PendingReleasedCount);
    }

    [Fact]
    public void NotifyActivity_PushesOutIdleTrigger_WhileScrollingContinues()
    {
        using var done = new ManualResetEventSlim(false);
        int calls = 0;
        var reclaimer = new ScrollIdleReclaimer(new(2, TimeSpan.FromMilliseconds(80)), () =>
        {
            Interlocked.Increment(ref calls);
            done.Set();
        });

        reclaimer.NotifyReleased(2);
        for (int i = 0; i < 4; i++)
        {
            Thread.Sleep(35);
            reclaimer.NotifyActivity();
        }

        Assert.Equal(0, Volatile.Read(ref calls));
        Assert.True(done.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(1, Volatile.Read(ref calls));
    }

    [Fact]
    public void Reset_CancelsPendingCollectAndZeroesCount()
    {
        int calls = 0;
        var reclaimer = new ScrollIdleReclaimer(new(2, TimeSpan.FromMilliseconds(60)), () => Interlocked.Increment(ref calls));

        reclaimer.NotifyReleased(5);
        reclaimer.Reset();
        Thread.Sleep(140);

        Assert.Equal(0, Volatile.Read(ref calls));
        Assert.Equal(0, reclaimer.PendingReleasedCount);
    }

    [Fact]
    public void NotifyReleased_CanTriggerAgain_AfterResetAndAfterCompletion()
    {
        using var firstDone = new ManualResetEventSlim(false);
        using var secondDone = new ManualResetEventSlim(false);
        int calls = 0;
        var reclaimer = new ScrollIdleReclaimer(new(2, TimeSpan.FromMilliseconds(30)), () =>
        {
            int c = Interlocked.Increment(ref calls);
            if (c == 1) firstDone.Set();
            else if (c == 2) secondDone.Set();
        });

        reclaimer.NotifyReleased(2);
        reclaimer.Reset();

        reclaimer.NotifyReleased(2);
        Assert.True(firstDone.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

        reclaimer.NotifyReleased(2);
        Assert.True(secondDone.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(2, Volatile.Read(ref calls));
    }
}
