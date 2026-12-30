namespace Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

/// <summary>
/// A <see cref="TimeProvider"/> whose waits pass at once (about a millisecond of real time each) while its clock moves
/// forward by the time each wait asked for. Lets a test run the outbox relay's loop through many polls and backoffs
/// quickly, and still see how long the relay meant to wait: <see cref="TimeProvider.GetUtcNow"/> read at two points
/// (ex. two publish attempts) differs by the waits between them. Anything that waits through this provider works,
/// <c>Task.Delay(delay, timeProvider, token)</c> and <c>PeriodicTimer</c> alike.
/// </summary>
internal sealed class FastForwardTime(DateTimeOffset start) : TimeProvider
{
    private static readonly TimeSpan RealWait = TimeSpan.FromMilliseconds(1);

    private readonly Lock sync = new();
    private DateTimeOffset now = start;
    private TaskCompletionSource fired = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override DateTimeOffset GetUtcNow()
    {
        lock (sync)
            return now;
    }

    public override long GetTimestamp() => GetUtcNow().UtcTicks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        new FastTimer(this, callback, state, dueTime, period);

    /// <summary>Completes when the next timer fires, ex. when the relay finishes a wait and goes on to its next pass.</summary>
    public Task NextFireAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        lock (sync)
            return fired.Task.WaitAsync(timeout, cancellationToken);
    }

    private void Reach(DateTimeOffset dueAt)
    {
        lock (sync)
        {
            if (dueAt > now)
                now = dueAt;
        }
    }

    private void SignalFired()
    {
        TaskCompletionSource done;
        lock (sync)
        {
            done = fired;
            fired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        done.TrySetResult();
    }

    private sealed class FastTimer : ITimer
    {
        private readonly FastForwardTime owner;
        private readonly TimerCallback callback;
        private readonly object? state;
        private readonly Timer real;
        private readonly Lock sync = new();
        private DateTimeOffset dueAt;
        private TimeSpan period;
        private bool disposed;

        public FastTimer(FastForwardTime owner, TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            this.owner = owner;
            this.callback = callback;
            this.state = state;
            real = new Timer(_ => Fire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            Change(dueTime, period);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (sync)
            {
                if (disposed)
                    return false;
                this.period = period;
                if (dueTime == Timeout.InfiniteTimeSpan)
                {
                    real.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                    return true;
                }
                dueAt = owner.GetUtcNow() + dueTime;
                real.Change(dueTime <= TimeSpan.Zero ? TimeSpan.Zero : RealWait, Timeout.InfiniteTimeSpan);
                return true;
            }
        }

        private void Fire()
        {
            TimeSpan next;
            lock (sync)
            {
                if (disposed)
                    return;
                owner.Reach(dueAt);
                next = period;
            }
            callback(state);
            owner.SignalFired();
            if (next != Timeout.InfiniteTimeSpan && next > TimeSpan.Zero)
                Change(next, next);
        }

        public void Dispose()
        {
            lock (sync)
                disposed = true;
            real.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
