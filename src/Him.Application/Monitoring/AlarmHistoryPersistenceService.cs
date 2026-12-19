using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Him.Application.Monitoring
{
    public sealed class AlarmHistoryPersistenceService : IAlarmHistoryPersistenceService, IAsyncDisposable
    {
        private readonly IAlarmHistoryRepository _repository;
        private readonly ILogger<AlarmHistoryPersistenceService> _logger;
        private readonly Channel<AlarmHistoryMessage> _inbox;
        private readonly Task _loopTask;

        public AlarmHistoryPersistenceService(
            IAlarmHistoryRepository repository,
            ILogger<AlarmHistoryPersistenceService>? logger = null)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _logger = logger ?? NullLogger<AlarmHistoryPersistenceService>.Instance;
            _inbox = Channel.CreateUnbounded<AlarmHistoryMessage>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            });
            _loopTask = Task.Run(RunAsync);
        }

        public void Enqueue(AlarmHistoryRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            _inbox.Writer.TryWrite(new AlarmHistoryMessage(record, null));
        }

        public async Task FlushAsync(CancellationToken cancellationToken = default)
        {
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await _inbox.Writer.WriteAsync(new AlarmHistoryMessage(null, completion), cancellationToken)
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
                            try
                            {
                                await _repository.UpsertAsync(message.Record).ConfigureAwait(false);
                            }
                            catch (Exception ex)
                            {
                                _logger.LogError(
                                    ex,
                                    "报警历史持久化失败：{IncidentId} {PointKey}",
                                    message.Record.IncidentId,
                                    $"{message.Record.DeviceId}/{message.Record.PointId}");
                            }
                        }

                        message.Completion?.TrySetResult(true);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "报警历史写入循环异常退出。");
            }
        }

        private readonly struct AlarmHistoryMessage
        {
            public AlarmHistoryMessage(AlarmHistoryRecord? record, TaskCompletionSource<bool>? completion)
            {
                Record = record;
                Completion = completion;
            }

            public AlarmHistoryRecord? Record { get; }

            public TaskCompletionSource<bool>? Completion { get; }
        }
    }
}
