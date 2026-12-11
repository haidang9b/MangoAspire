using System.Threading.Channels;

namespace Mango.Infrastructure.Tests.Sync;

/// <summary>
/// A clock whose time and timers move only when the test calls <see cref="Advance"/>. Every timer the
/// code under test starts is reported to <see cref="WaitForTimerAsync"/>, so a test waits until a
/// background loop is idle before it moves time on, and never sleeps.
/// </summary>
/// <remarks>One-shot timers only, which is what <c>Task.Delay</c> uses.</remarks>
public sealed class ManualTimeProvider : TimeProvider
{
    // Generous: reached only when the code under test never starts the timer the test expects.
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private readonly Channel<TimeSpan> _started = Channel.CreateUnbounded<TimeSpan>();
    private DateTimeOffset _now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _now;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (period != Timeout.InfiniteTimeSpan)
        {
            throw new NotSupportedException("ManualTimeProvider supports one-shot timers only.");
        }

        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        _started.Writer.TryWrite(dueTime);

        return timer;
    }

    /// <summary>Waits until the code under test starts its next timer, and returns that timer's due time.</summary>
    public async Task<TimeSpan> WaitForTimerAsync()
    {
        using var timeout = new CancellationTokenSource(WaitTimeout);
        return await _started.Reader.ReadAsync(timeout.Token);
    }

    /// <summary>Moves the clock on by <paramref name="by"/>, firing the timers that fall due in order.</summary>
    public void Advance(TimeSpan by)
    {
        DateTimeOffset target;
        lock (_gate)
        {
            target = _now + by;
        }

        while (true)
        {
            ManualTimer? due;
            lock (_gate)
            {
                due = _timers.Where(t => t.DueAt <= target).MinBy(t => t.DueAt);
                if (due is null)
                {
                    _now = target;
                    return;
                }

                _now = due.DueAt;
                _timers.Remove(due);
            }

            // Outside the lock: the callback may start another timer.
            due.Fire();
        }
    }

    private sealed class ManualTimer(ManualTimeProvider clock, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset DueAt { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (clock._gate)
            {
                clock._timers.Remove(this);

                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    DueAt = clock._now + dueTime;
                    clock._timers.Add(this);
                }
            }

            return true;
        }

        public void Fire() => callback(state);

        public void Dispose()
        {
            lock (clock._gate)
            {
                clock._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
