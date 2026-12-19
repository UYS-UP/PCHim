using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Him.Application.Auditing
{
    public sealed class OperationLogService : IOperationLogService, IAsyncDisposable
    {
        private readonly IOperationLogRepository _repository;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<OperationLogService> _logger;
        private readonly Channel<OperationLogMessage> _inbox;
        private readonly Task _loopTask;

        public OperationLogService(
            IOperationLogRepository repository,
            TimeProvider? timeProvider = null,
            ILogger<OperationLogService>? logger = null)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _timeProvider = timeProvider ?? TimeProvider.System;
            _logger = logger ?? NullLogger<OperationLogService>.Instance;
            _inbox = Channel.CreateUnbounded<OperationLogMessage>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            });
            _loopTask = Task.Run(RunAsync);
        }

        public void Log(
            long? userId,
            string username,
            string category,
            string action,
            string target,
            bool success,
            string? detail = null)
        {
            var record = new OperationLogRecord
            {
                TimestampUtc = _timeProvider.GetUtcNow().UtcDateTime,
                UserId = userId,
                Username = username ?? string.Empty,
                Category = category ?? string.Empty,
                Action = action ?? string.Empty,
                Target = target ?? string.Empty,
                IsSuccess = success,
                Detail = detail ?? string.Empty
            };
            _inbox.Writer.TryWrite(new OperationLogMessage(record, null));
        }

        public async Task FlushAsync(CancellationToken cancellationToken = default)
        {
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await _inbox.Writer.WriteAsync(new OperationLogMessage(null, completion), cancellationToken)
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
                                await _repository.AddAsync(message.Record).ConfigureAwait(false);
                            }
                            catch (Exception ex)
                            {
                                _logger.LogError(ex, "写入操作日志失败：{Category}/{Action} {Target}", message.Record.Category, message.Record.Action, message.Record.Target);
                            }
                        }

                        message.Completion?.TrySetResult(true);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "操作日志写入循环异常退出。");
            }
        }

        private readonly struct OperationLogMessage
        {
            public OperationLogMessage(OperationLogRecord? record, TaskCompletionSource<bool>? completion)
            {
                Record = record;
                Completion = completion;
            }

            public OperationLogRecord? Record { get; }

            public TaskCompletionSource<bool>? Completion { get; }
        }
    }
}
