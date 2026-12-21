using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Him.Core.Points;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Him.Application.Monitoring
{
    public sealed class PointHistoryPersistenceService : IPointHistoryPersistenceService, IAsyncDisposable
    {
        private const int BATCH_SIZE = 200;

        private readonly object _sync = new object();
        private readonly IPointHistoryRepository _repository;
        private readonly ILogger<PointHistoryPersistenceService> _logger;
        private readonly Channel<PointHistoryMessage> _inbox;
        private readonly Dictionary<PointKey, PointHistoryState> _states = new Dictionary<PointKey, PointHistoryState>();
        private readonly List<PointHistoryRecord> _batch = new List<PointHistoryRecord>(BATCH_SIZE);
        private readonly Task _loopTask;

        public PointHistoryPersistenceService(
            IPointHistoryRepository repository,
            ILogger<PointHistoryPersistenceService>? logger = null)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _logger = logger ?? NullLogger<PointHistoryPersistenceService>.Instance;
            _inbox = Channel.CreateUnbounded<PointHistoryMessage>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            });
            _loopTask = Task.Run(RunAsync);
        }

        public void Enqueue(PointSample sample, MonitoringPointDefinition definition)
        {
            if (definition == null || !definition.HistoryEnabled)
            {
                return;
            }

            var timestampUtc = SqliteCompatibleUtc(sample.TimestampUtc);
            var timestampMs = new DateTimeOffset(timestampUtc).ToUnixTimeMilliseconds();
            var shouldWrite = false;
            lock (_sync)
            {
                if (!_states.TryGetValue(definition.Key, out var state))
                {
                    shouldWrite = true;
                    state = new PointHistoryState();
                    _states[definition.Key] = state;
                }
                else if (sample.Quality != state.LastQuality)
                {
                    shouldWrite = true;
                }
                else if (sample.Quality == PointQuality.Good &&
                         timestampMs - state.LastWrittenMs >= definition.HistoryIntervalMs)
                {
                    shouldWrite = true;
                }

                if (!shouldWrite)
                {
                    return;
                }

                state.LastQuality = sample.Quality;
                if (sample.Quality == PointQuality.Good || state.LastWrittenMs == 0)
                {
                    state.LastWrittenMs = timestampMs;
                }
                else if (timestampMs - state.LastWrittenMs >= definition.HistoryIntervalMs)
                {
                    state.LastWrittenMs = timestampMs;
                }

                double? valueNumber = null;
                if (sample.Value.TryGetDouble(out var numeric))
                {
                    valueNumber = numeric;
                }

                var record = new PointHistoryRecord
                {
                    ConnectionId = definition.Key.ConnectionId,
                    DeviceId = definition.Key.DeviceId,
                    PointId = definition.Key.PointId,
                    PointName = string.IsNullOrEmpty(sample.Name) ? definition.Name : sample.Name,
                    Unit = sample.Unit ?? definition.Unit ?? string.Empty,
                    DataType = (int)sample.DataType,
                    ValueKind = (int)sample.Value.Kind,
                    ValueNumber = valueNumber,
                    ValueText = sample.Value.IsEmpty ? "--" : PointValueFormatter.FormatValue(sample.Value),
                    Quality = (int)sample.Quality,
                    TimestampUtc = timestampUtc,
                    TimestampMs = timestampMs,
                    Sequence = sample.Sequence,
                    ErrorMessage = sample.ErrorMessage ?? string.Empty
                };
                _inbox.Writer.TryWrite(new PointHistoryMessage(record, null));
            }
        }

        public async Task FlushAsync(CancellationToken cancellationToken = default)
        {
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await _inbox.Writer.WriteAsync(new PointHistoryMessage(null, completion), cancellationToken)
                .ConfigureAwait(false);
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
        }

        private async Task RunAsync()
        {
            try
            {
                while (await _inbox.Reader.WaitToReadAsync().ConfigureAwait(false))
                {
                    while (_inbox.Reader.TryRead(out var message))
                    {
                        if (message.Record != null)
                        {
                            _batch.Add(message.Record);
                            if (_batch.Count >= BATCH_SIZE)
                            {
                                await FlushBatchAsync().ConfigureAwait(false);
                            }
                        }

                        if (message.Completion != null)
                        {
                            await FlushBatchAsync().ConfigureAwait(false);
                            message.Completion.TrySetResult(true);
                        }
                    }

                    await FlushBatchAsync().ConfigureAwait(false);
                }

                await FlushBatchAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "点位历史写入循环异常退出。");
            }
        }

        private async Task FlushBatchAsync()
        {
            if (_batch.Count == 0)
            {
                return;
            }

            var records = _batch.ToArray();
            _batch.Clear();
            try
            {
                await _repository.InsertBatchAsync(records).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "批量写入点位历史失败，本次丢弃 {Count} 条记录。", records.Length);
            }
        }

        private static DateTime SqliteCompatibleUtc(DateTime value)
        {
            if (value.Kind == DateTimeKind.Utc)
            {
                return value;
            }

            if (value.Kind == DateTimeKind.Local)
            {
                return value.ToUniversalTime();
            }

            return DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }

        private sealed class PointHistoryState
        {
            public PointQuality LastQuality { get; set; } = PointQuality.Unknown;

            public long LastWrittenMs { get; set; }
        }

        private readonly struct PointHistoryMessage
        {
            public PointHistoryMessage(PointHistoryRecord? record, TaskCompletionSource<bool>? completion)
            {
                Record = record;
                Completion = completion;
            }

            public PointHistoryRecord? Record { get; }

            public TaskCompletionSource<bool>? Completion { get; }
        }
    }
}
