using System;
using System.Threading;
using System.Threading.Tasks;
using Him.Persistence.Repositories;
using Him.Persistence.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Him.Application.Auditing
{
    public sealed class PersistenceCleanupService : IAsyncDisposable
    {
        private readonly IAlarmHistoryRepository _alarmHistoryRepository;
        private readonly IOperationLogRepository _operationLogRepository;
        private readonly DatabaseOptions _options;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<PersistenceCleanupService> _logger;
        private readonly object _sync = new object();
        private CancellationTokenSource? _cts;
        private Task? _loopTask;

        public PersistenceCleanupService(
            IAlarmHistoryRepository alarmHistoryRepository,
            IOperationLogRepository operationLogRepository,
            DatabaseOptions options,
            TimeProvider? timeProvider = null,
            ILogger<PersistenceCleanupService>? logger = null)
        {
            _alarmHistoryRepository = alarmHistoryRepository ?? throw new ArgumentNullException(nameof(alarmHistoryRepository));
            _operationLogRepository = operationLogRepository ?? throw new ArgumentNullException(nameof(operationLogRepository));
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _timeProvider = timeProvider ?? TimeProvider.System;
            _logger = logger ?? NullLogger<PersistenceCleanupService>.Instance;
        }

        public void Start()
        {
            lock (_sync)
            {
                if (_loopTask != null)
                {
                    return;
                }

                _cts = new CancellationTokenSource();
                var token = _cts.Token;
                _loopTask = Task.Run(() => LoopAsync(token));
            }
        }

        public async Task<int> RunOnceAsync(CancellationToken cancellationToken = default)
        {
            if (_options.RetentionDays <= 0)
            {
                return 0;
            }

            var cutoff = _timeProvider.GetUtcNow().UtcDateTime.AddDays(-_options.RetentionDays);
            var deletedAlarms = await _alarmHistoryRepository.DeleteClosedBeforeAsync(cutoff, cancellationToken)
                .ConfigureAwait(false);
            var deletedLogs = await _operationLogRepository.DeleteBeforeAsync(cutoff, cancellationToken)
                .ConfigureAwait(false);
            var total = deletedAlarms + deletedLogs;
            if (total > 0)
            {
                _logger.LogInformation(
                    "数据清理完成：删除 {AlarmCount} 条过期报警历史、{LogCount} 条过期操作日志（保留 {RetentionDays} 天）。",
                    deletedAlarms,
                    deletedLogs,
                    _options.RetentionDays);
            }

            return total;
        }

        public async ValueTask DisposeAsync()
        {
            CancellationTokenSource? cts;
            Task? loopTask;
            lock (_sync)
            {
                cts = _cts;
                loopTask = _loopTask;
                _cts = null;
                _loopTask = null;
            }

            if (cts == null)
            {
                return;
            }

            cts.Cancel();
            if (loopTask != null)
            {
                try
                {
                    await loopTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            cts.Dispose();
        }

        private async Task LoopAsync(CancellationToken cancellationToken)
        {
            try
            {
                await RunOnceAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "启动时清理过期数据失败。");
            }

            var interval = TimeSpan.FromHours(Math.Max(1, _options.CleanupIntervalHours));
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
                    await RunOnceAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "定时清理过期数据失败。");
                }
            }
        }
    }
}
