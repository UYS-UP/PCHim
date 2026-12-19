using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Him.Storage;

namespace Him.Acquisition
{
    public sealed class AcquisitionService : IAsyncDisposable
    {
        private readonly PointStorage _storage;
        private readonly IReadOnlyList<IAcquisitionSource> _sources;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<AcquisitionService> _logger;
        private readonly object _sync = new object();
        private CancellationTokenSource? _cts;
        private Task[]? _workers;

        public AcquisitionService(
            PointStorage storage,
            IEnumerable<IAcquisitionSource> sources,
            TimeProvider? timeProvider = null,
            ILogger<AcquisitionService>? logger = null)
        {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            if (sources == null)
            {
                throw new ArgumentNullException(nameof(sources));
            }

            _sources = new List<IAcquisitionSource>(sources).AsReadOnly();
            _timeProvider = timeProvider ?? TimeProvider.System;
            _logger = logger ?? NullLogger<AcquisitionService>.Instance;
        }

        public void Start()
        {
            lock (_sync)
            {
                if (_cts != null)
                {
                    return;
                }

                _cts = new CancellationTokenSource();
                var token = _cts.Token;
                _workers = new Task[_sources.Count];
                for (var i = 0; i < _sources.Count; i++)
                {
                    var source = _sources[i];
                    _workers[i] = Task.Run(() => RunSourceAsync(source, token));
                }
            }
        }

        public async Task StopAsync()
        {
            Task[]? workers;
            CancellationTokenSource? cts;
            lock (_sync)
            {
                cts = _cts;
                workers = _workers;
                _cts = null;
                _workers = null;
            }

            if (cts == null)
            {
                return;
            }

            cts.Cancel();
            if (workers != null)
            {
                try
                {
                    await Task.WhenAll(workers).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            cts.Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            await StopAsync().ConfigureAwait(false);
        }

        private async Task RunSourceAsync(IAcquisitionSource source, CancellationToken cancellationToken)
        {
            try
            {
                var groups = source.BuildGroups();
                if (groups.Count == 0)
                {
                    return;
                }

                var states = new List<GroupState>(groups.Count);
                var startTime = _timeProvider.GetUtcNow();
                for (var i = 0; i < groups.Count; i++)
                {
                    states.Add(new GroupState(groups[i], startTime));
                }

                while (!cancellationToken.IsCancellationRequested)
                {
                    var now = _timeProvider.GetUtcNow();
                    GroupState? due = null;
                    DateTimeOffset earliest = default;
                    var hasEarliest = false;

                    foreach (var state in states)
                    {
                        if (state.NextDue <= now)
                        {
                            if (due == null || state.NextDue < due.NextDue)
                            {
                                due = state;
                            }
                        }
                        else if (!hasEarliest || state.NextDue < earliest)
                        {
                            earliest = state.NextDue;
                            hasEarliest = true;
                        }
                    }

                    if (due == null)
                    {
                        if (!hasEarliest)
                        {
                            return;
                        }

                        var delay = earliest - now;
                        try
                        {
                            await TimeProviderDelay.DelayAsync(_timeProvider, delay, cancellationToken)
                                .ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            return;
                        }

                        continue;
                    }

                    AcquisitionGroupResult? result = null;
                    try
                    {
                        result = await source.ExecuteAsync(due.Group, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "连接 {ConnectionId} 采集分组 {GroupKey} 执行异常。", source.ConnectionId, due.Group.Key);
                    }

                    if (result != null && result.Samples.Count > 0)
                    {
                        try
                        {
                            await _storage.EnqueueAsync(new PointUpdateBatch(result.Samples), cancellationToken)
                                .ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            return;
                        }
                    }

                    var after = _timeProvider.GetUtcNow();
                    var interval = TimeSpan.FromMilliseconds(due.Group.IntervalMs);
                    due.NextDue += interval;
                    while (due.NextDue <= after)
                    {
                        due.NextDue += interval;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "连接 {ConnectionId} 的采集调度循环异常退出。", source.ConnectionId);
            }
        }

        private sealed class GroupState
        {
            public GroupState(AcquisitionPlanGroup group, DateTimeOffset nextDue)
            {
                Group = group;
                NextDue = nextDue;
            }

            public AcquisitionPlanGroup Group { get; }

            public DateTimeOffset NextDue { get; set; }
        }
    }

    internal static class TimeProviderDelay
    {
        public static async Task DelayAsync(
            TimeProvider timeProvider,
            TimeSpan delay,
            CancellationToken cancellationToken)
        {
            if (delay <= TimeSpan.Zero)
            {
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var timer = timeProvider.CreateTimer(
                _ => completion.TrySetResult(true),
                null,
                delay,
                Timeout.InfiniteTimeSpan);
            using (cancellationToken.Register(() =>
                   {
                       timer.Dispose();
                       completion.TrySetCanceled(cancellationToken);
                   }))
            {
                try
                {
                    await completion.Task.ConfigureAwait(false);
                }
                finally
                {
                    timer.Dispose();
                }
            }
        }
    }
}
