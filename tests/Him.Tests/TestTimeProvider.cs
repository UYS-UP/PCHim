namespace Him.Tests;

internal sealed class TestTimeProvider : TimeProvider
{
    private readonly object _sync = new();
    private readonly List<TestTimer> _timers = new();
    private DateTimeOffset _utcNow;

    public TestTimeProvider(DateTimeOffset? startUtc = null)
    {
        _utcNow = startUtc ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_sync)
        {
            return _utcNow;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new TestTimer(this, callback, state);
        lock (_sync)
        {
            _timers.Add(timer);
            timer.SetSchedule(dueTime, period, _utcNow);
        }

        return timer;
    }

    public void Advance(TimeSpan delta)
    {
        if (delta < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delta));
        }

        DateTimeOffset target;
        lock (_sync)
        {
            target = _utcNow + delta;
        }

        while (true)
        {
            TestTimer? timer;
            lock (_sync)
            {
                timer = null;
                DateTimeOffset? earliest = null;
                foreach (var candidate in _timers)
                {
                    if (!candidate.Disposed && candidate.DueAt.HasValue &&
                        candidate.DueAt.Value <= target &&
                        (!earliest.HasValue || candidate.DueAt.Value < earliest.Value))
                    {
                        earliest = candidate.DueAt;
                        timer = candidate;
                    }
                }

                if (timer == null)
                {
                    _utcNow = target;
                    return;
                }

                _utcNow = timer.DueAt!.Value;
                if (timer.Period.HasValue)
                {
                    timer.DueAt = _utcNow + timer.Period.Value;
                }
                else
                {
                    timer.DueAt = null;
                }
            }

            timer.Invoke();
        }
    }

    private void RemoveTimer(TestTimer timer)
    {
        lock (_sync)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class TestTimer : ITimer
    {
        private readonly TestTimeProvider _owner;
        private readonly TimerCallback _callback;
        private readonly object? _state;

        public TestTimer(TestTimeProvider owner, TimerCallback callback, object? state)
        {
            _owner = owner;
            _callback = callback;
            _state = state;
        }

        public DateTimeOffset? DueAt { get; set; }

        public TimeSpan? Period { get; private set; }

        public bool Disposed { get; private set; }

        public void SetSchedule(TimeSpan dueTime, TimeSpan period, DateTimeOffset now)
        {
            Disposed = false;
            Period = period == Timeout.InfiniteTimeSpan ? (TimeSpan?)null : period;
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                DueAt = null;
            }
            else
            {
                DueAt = now + dueTime;
            }
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (_owner._sync)
            {
                if (Disposed)
                {
                    return false;
                }

                SetSchedule(dueTime, period, _owner._utcNow);
                return true;
            }
        }

        public void Dispose()
        {
            lock (_owner._sync)
            {
                if (Disposed)
                {
                    return;
                }

                Disposed = true;
                DueAt = null;
            }

            _owner.RemoveTimer(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        public void Invoke()
        {
            if (!Disposed)
            {
                _callback(_state);
            }
        }
    }
}
