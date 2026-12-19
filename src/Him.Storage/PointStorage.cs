using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Him.Core.Points;

namespace Him.Storage
{
    public sealed class PointStorage : IAsyncDisposable
    {
        private readonly object _swapLock = new object();
        private readonly Channel<StorageMessage> _inbox;
        private readonly ILogger<PointStorage> _logger;
        private readonly TimeProvider _timeProvider;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly Task _loopTask;
        private Dictionary<PointKey, PointSample> _front = new Dictionary<PointKey, PointSample>();
        private Dictionary<PointKey, PointSample> _back = new Dictionary<PointKey, PointSample>();

        public PointStorage(
            TimeProvider? timeProvider = null,
            ILogger<PointStorage>? logger = null,
            int mailboxCapacity = 1024)
        {
            _timeProvider = timeProvider ?? TimeProvider.System;
            _logger = logger ?? NullLogger<PointStorage>.Instance;
            _inbox = Channel.CreateBounded<StorageMessage>(new BoundedChannelOptions(mailboxCapacity > 0 ? mailboxCapacity : 1024)
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
                FullMode = BoundedChannelFullMode.Wait
            });
            _loopTask = Task.Run(() => RunAsync(_cts.Token));
        }

        public event Action<PointUpdateBatch>? BatchCommitted;

        public IReadOnlyDictionary<PointKey, PointSample> Current
        {
            get
            {
                lock (_swapLock)
                {
                    return new Dictionary<PointKey, PointSample>(_front);
                }
            }
        }

        public PointStorageSnapshot GetSnapshot()
        {
            lock (_swapLock)
            {
                return new PointStorageSnapshot(
                    new Dictionary<PointKey, PointSample>(_front),
                    _timeProvider.GetUtcNow());
            }
        }

        public bool TryGet(PointKey key, out PointSample sample)
        {
            lock (_swapLock)
            {
                return _front.TryGetValue(key, out sample);
            }
        }

        public async ValueTask EnqueueAsync(PointUpdateBatch batch, CancellationToken cancellationToken = default)
        {
            if (batch == null)
            {
                throw new ArgumentNullException(nameof(batch));
            }

            await _inbox.Writer.WriteAsync(new StorageMessage(batch, null), cancellationToken).ConfigureAwait(false);
        }

        public async Task FlushAsync(CancellationToken cancellationToken = default)
        {
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await _inbox.Writer.WriteAsync(new StorageMessage(null, completion), cancellationToken).ConfigureAwait(false);
            await completion.Task.ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            _inbox.Writer.TryComplete();
            try
            {
                await _loopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            _cts.Dispose();
        }

        private async Task RunAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (await _inbox.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    while (_inbox.Reader.TryRead(out var message))
                    {
                        if (message.Batch != null)
                        {
                            ProcessBatch(message.Batch);
                        }

                        if (message.Completion != null)
                        {
                            message.Completion.TrySetResult(true);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "点位存储处理循环异常退出。");
            }
        }

        private void ProcessBatch(PointUpdateBatch batch)
        {
            _back.Clear();
            foreach (var pair in _front)
            {
                _back[pair.Key] = pair.Value;
            }

            List<PointSample>? accepted = null;
            for (var i = 0; i < batch.Samples.Count; i++)
            {
                var sample = batch.Samples[i];
                var key = new PointKey(sample.ConnectionId, sample.DeviceId, sample.PointId);
                if (_back.TryGetValue(key, out var existing) && !IsNewer(sample, existing))
                {
                    continue;
                }

                _back[key] = sample;
                accepted ??= new List<PointSample>();
                accepted.Add(sample);
            }

            lock (_swapLock)
            {
                var swap = _front;
                _front = _back;
                _back = swap;
            }

            if (accepted != null && accepted.Count > 0)
            {
                var committedBatch = new PointUpdateBatch(accepted);
                try
                {
                    BatchCommitted?.Invoke(committedBatch);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "点位存储提交事件处理异常。");
                }
            }
        }

        private static bool IsNewer(PointSample sample, PointSample existing)
        {
            var timestampCompare = sample.TimestampUtc.Ticks.CompareTo(existing.TimestampUtc.Ticks);
            if (timestampCompare != 0)
            {
                return timestampCompare > 0;
            }

            return sample.Sequence > existing.Sequence;
        }

        private readonly struct StorageMessage
        {
            public StorageMessage(PointUpdateBatch? batch, TaskCompletionSource<bool>? completion)
            {
                Batch = batch;
                Completion = completion;
            }

            public PointUpdateBatch? Batch { get; }

            public TaskCompletionSource<bool>? Completion { get; }
        }
    }
}
