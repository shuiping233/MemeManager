using MemeManager.Infrastructure;
using Xunit;

namespace MemeManager.Tests;

public class DebouncerTests
{
    [Fact]
    public void Trigger_CoalescesRapidCalls_ExecutesOnlyLatestValue()
    {
        var time = new ManualTimeProvider();
        using var done = new ManualResetEventSlim(false);
        var received = new List<string>();
        var debouncer = new Debouncer<string>(TimeSpan.FromMilliseconds(50), value =>
        {
            lock (received)
                received.Add(value);
            done.Set();
        }, time);

        debouncer.Trigger("first");
        debouncer.Trigger("second");
        debouncer.Trigger("third");

        time.Advance(TimeSpan.FromMilliseconds(50));
        Assert.True(done.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        time.Advance(TimeSpan.FromMilliseconds(80));

        lock (received)
            Assert.Equal(["third"], received);
    }

    [Fact]
    public void Trigger_DoesNotExecuteBeforeDelay()
    {
        var time = new ManualTimeProvider();
        using var done = new ManualResetEventSlim(false);
        int calls = 0;
        var debouncer = new Debouncer(TimeSpan.FromMilliseconds(120), () =>
        {
            Interlocked.Increment(ref calls);
            done.Set();
        }, time);

        debouncer.Trigger();
        time.Advance(TimeSpan.FromMilliseconds(119));
        Assert.Equal(0, Volatile.Read(ref calls));

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(done.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(1, Volatile.Read(ref calls));
    }

    [Fact]
    public void CancelPending_PreventsExecution_AndAllowsSubsequentTrigger()
    {
        var time = new ManualTimeProvider();
        using var done = new ManualResetEventSlim(false);
        int calls = 0;
        var debouncer = new Debouncer(TimeSpan.FromMilliseconds(70), () =>
        {
            Interlocked.Increment(ref calls);
            done.Set();
        }, time);

        debouncer.Trigger();
        debouncer.CancelPending();
        time.Advance(TimeSpan.FromMilliseconds(140));
        Assert.Equal(0, Volatile.Read(ref calls));

        debouncer.Trigger();
        time.Advance(TimeSpan.FromMilliseconds(70));
        Assert.True(done.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(1, Volatile.Read(ref calls));
    }

    [Fact]
    public void AsyncDebouncer_CancelsInFlightTask_WhenRetriggered()
    {
        var time = new ManualTimeProvider();
        using var firstStarted = new ManualResetEventSlim(false);
        using var firstCanceled = new ManualResetEventSlim(false);
        using var secondCompleted = new ManualResetEventSlim(false);
        int completedValue = -1;

        var debouncer = new AsyncDebouncer<int>(TimeSpan.FromMilliseconds(25), async (value, token) =>
        {
            if (value == 1)
            {
                firstStarted.Set();
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                catch (OperationCanceledException)
                {
                    firstCanceled.Set();
                    throw;
                }
            }
            else
            {
                Volatile.Write(ref completedValue, value);
                secondCompleted.Set();
            }
        }, time);

        debouncer.Trigger(1);
        time.Advance(TimeSpan.FromMilliseconds(25));
        Assert.True(firstStarted.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

        debouncer.Trigger(2);
        Assert.True(firstCanceled.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        time.Advance(TimeSpan.FromMilliseconds(25));
        Assert.True(secondCompleted.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(2, Volatile.Read(ref completedValue));
    }

    [Fact]
    public void AsyncDebouncer_CancelsInFlightTask_OnCancelPending()
    {
        var time = new ManualTimeProvider();
        using var started = new ManualResetEventSlim(false);
        using var canceled = new ManualResetEventSlim(false);

        var debouncer = new AsyncDebouncer(TimeSpan.FromMilliseconds(20), async token =>
        {
            started.Set();
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            catch (OperationCanceledException)
            {
                canceled.Set();
                throw;
            }
        }, time);

        debouncer.Trigger();
        time.Advance(TimeSpan.FromMilliseconds(20));
        Assert.True(started.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

        debouncer.CancelPending();
        Assert.True(canceled.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void AsyncDebouncer_IsolatesException_AndAllowsSubsequentTriggers()
    {
        var time = new ManualTimeProvider();
        using var firstFailed = new ManualResetEventSlim(false);
        using var secondDone = new ManualResetEventSlim(false);
        int attempt = 0;

        var debouncer = new AsyncDebouncer<int>(TimeSpan.FromMilliseconds(25), _ =>
        {
            if (Interlocked.Increment(ref attempt) == 1)
            {
                firstFailed.Set();
                throw new InvalidOperationException("simulated failure");
            }

            secondDone.Set();
            return Task.CompletedTask;
        }, time);

        debouncer.Trigger(1);
        time.Advance(TimeSpan.FromMilliseconds(25));
        Assert.True(firstFailed.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

        debouncer.Trigger(2);
        time.Advance(TimeSpan.FromMilliseconds(25));
        Assert.True(secondDone.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Equal(2, Volatile.Read(ref attempt));
    }
}
