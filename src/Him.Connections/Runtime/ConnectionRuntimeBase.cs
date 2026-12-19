using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Him.Connections.Transport;

namespace Him.Connections.Runtime
{
    public abstract class ConnectionRuntimeBase<TRequest, TResponse> : IAsyncDisposable
    {
        private const int MAX_CONSECUTIVE_HIGH_PRIORITY = 8;
        private const double AUTO_RECONNECT_BACKOFF_FACTOR = 2.0;

        private readonly string _connectionId;
        private readonly ITransport _transport;
        private readonly ILogger _logger;
        private readonly PriorityMailbox<PendingMessage> _mailbox;
        private readonly ConcurrentDictionary<long, PendingMessage> _pending =
            new ConcurrentDictionary<long, PendingMessage>();
        private readonly SemaphoreSlim _lifecycleLock = new SemaphoreSlim(1, 1);
        private readonly object _sync = new object();
        private readonly TimeSpan _connectTimeout;
        private readonly TimeSpan _requestTimeout;
        private readonly bool _enableAutoReconnect;
        private readonly TimeSpan _autoReconnectInitialDelay;
        private readonly TimeSpan _autoReconnectMaxDelay;
        private readonly int _autoReconnectMaxAttempts;

        private int _state = (int)ConnectionState.Disconnected;
        private long _epoch;
        private long _requestSequence;
        private int _highPriorityStreak;
        private CancellationTokenSource? _loopCts;
        private Task? _loopTask;
        private bool _disposed;

        protected ConnectionRuntimeBase(
            string connectionId,
            ITransport transport,
            ILogger logger,
            int highPriorityQueueCapacity,
            int normalPriorityQueueCapacity,
            TimeSpan connectTimeout,
            TimeSpan requestTimeout,
            bool enableAutoReconnect,
            TimeSpan autoReconnectInitialDelay,
            TimeSpan autoReconnectMaxDelay,
            int autoReconnectMaxAttempts)
        {
            if (string.IsNullOrWhiteSpace(connectionId))
            {
                throw new ArgumentException("ConnectionId 不能为空。", nameof(connectionId));
            }

            _connectionId = connectionId;
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _connectTimeout = connectTimeout;
            _requestTimeout = requestTimeout;
            _enableAutoReconnect = enableAutoReconnect;
            _autoReconnectInitialDelay = autoReconnectInitialDelay;
            _autoReconnectMaxDelay = autoReconnectMaxDelay;
            _autoReconnectMaxAttempts = autoReconnectMaxAttempts;
            _mailbox = new PriorityMailbox<PendingMessage>(highPriorityQueueCapacity, normalPriorityQueueCapacity);
        }

        public string ConnectionId => _connectionId;

        public ConnectionState State => (ConnectionState)Volatile.Read(ref _state);

        protected ITransport Transport => _transport;

        protected ILogger Logger => _logger;

        protected TimeSpan ConnectTimeout => _connectTimeout;

        protected abstract Task<ConnectionOpenOutcome> OpenSessionAsync(CancellationToken cancellationToken);

        protected abstract Task<ExchangeOutcome<TResponse>> ExchangeAsync(
            TRequest request,
            CancellationToken loopToken,
            CancellationToken exchangeToken);

        protected abstract TResponse CreateRequestFailure(ConnectionFailureKind failureKind, string message);

        protected abstract void OnConnectionLost(string message);

        public ValueTask DisposeAsync()
        {
            return DisposeCoreAsync();
        }

        protected virtual Task CloseSessionAsync()
        {
            return _transport.CloseAsync();
        }

        protected async Task<ConnectionOperationResult> ConnectCoreAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ConnectionOperationResult.Fail(ConnectionFailureKind.Cancelled, "连接已取消。");
            }

            try
            {
                await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return ConnectionOperationResult.Fail(ConnectionFailureKind.Cancelled, "连接已取消。");
            }

            try
            {
                lock (_sync)
                {
                    if (_disposed)
                    {
                        throw new ObjectDisposedException(GetType().Name);
                    }
                }

                var state = State;
                if (state == ConnectionState.Connected)
                {
                    return ConnectionOperationResult.Ok();
                }

                if (state == ConnectionState.Connecting || state == ConnectionState.Disconnecting)
                {
                    return ConnectionOperationResult.Fail(
                        ConnectionFailureKind.ConnectFailed,
                        $"连接 {_connectionId} 当前状态 {state} 不允许连接。");
                }

                if (state == ConnectionState.Faulted || state == ConnectionState.Reconnecting)
                {
                    await CleanupSessionAsync().ConfigureAwait(false);
                }

                lock (_sync)
                {
                    _state = (int)ConnectionState.Connecting;
                }

                ConnectionOpenOutcome openOutcome;
                try
                {
                    openOutcome = await OpenSessionAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    openOutcome = ConnectionOpenOutcome.Fail(ConnectionFailureKind.Cancelled, "连接已取消。");
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "连接 {ConnectionId} 失败。", _connectionId);
                    openOutcome = ConnectionOpenOutcome.Fail(
                        ConnectionFailureKind.ConnectFailed,
                        $"连接 {_connectionId} 失败: {ex.Message}");
                }

                if (!openOutcome.IsSuccess)
                {
                    await CloseTransportQuietlyAsync().ConfigureAwait(false);
                    SetDisconnected();
                    return ConnectionOperationResult.Fail(
                        openOutcome.FailureKind,
                        openOutcome.Message,
                        openOutcome.DetailCode);
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    await CloseTransportQuietlyAsync().ConfigureAwait(false);
                    SetDisconnected();
                    return ConnectionOperationResult.Fail(ConnectionFailureKind.Cancelled, "连接已取消。");
                }

                lock (_sync)
                {
                    var epoch = ++_epoch;
                    var loopCts = new CancellationTokenSource();
                    _loopCts = loopCts;
                    _highPriorityStreak = 0;
                    _state = (int)ConnectionState.Connected;
                    _loopTask = Task.Run(() => SuperviseAsync(epoch, loopCts.Token));
                }

                _logger.LogInformation("连接 {ConnectionId} 已建立，epoch={Epoch}。", _connectionId, _epoch);
                return ConnectionOperationResult.Ok();
            }
            finally
            {
                _lifecycleLock.Release();
            }
        }

        protected async Task<ConnectionOperationResult> DisconnectCoreAsync()
        {
            await _lifecycleLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (State == ConnectionState.Disconnected)
                {
                    return ConnectionOperationResult.Ok();
                }

                CancellationTokenSource? loopCts;
                Task? loopTask;
                lock (_sync)
                {
                    _state = (int)ConnectionState.Disconnecting;
                    loopCts = _loopCts;
                    loopTask = _loopTask;
                }

                var message = $"连接 {_connectionId} 已断开。";

                try
                {
                    loopCts?.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                await CloseTransportQuietlyAsync().ConfigureAwait(false);
                FailAllPending(CreateRequestFailure(ConnectionFailureKind.Disconnected, message));
                OnConnectionLost(message);

                if (loopTask != null)
                {
                    try
                    {
                        await loopTask.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "连接 {ConnectionId} 的循环退出时出现异常。", _connectionId);
                    }
                }

                loopCts?.Dispose();

                lock (_sync)
                {
                    _loopCts = null;
                    _loopTask = null;
                    _state = (int)ConnectionState.Disconnected;
                }

                _logger.LogInformation("连接 {ConnectionId} 已断开。", _connectionId);
                return ConnectionOperationResult.Ok();
            }
            finally
            {
                _lifecycleLock.Release();
            }
        }

        protected async Task<TResponse> SubmitAsync(
            TRequest request,
            ConnectionMailboxPriority priority,
            CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return CreateRequestFailure(ConnectionFailureKind.Cancelled, "请求已取消。");
            }

            var completion = new TaskCompletionSource<TResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            long requestId;

            lock (_sync)
            {
                if (_state != (int)ConnectionState.Connected)
                {
                    if (_state == (int)ConnectionState.Reconnecting)
                    {
                        return CreateRequestFailure(
                            ConnectionFailureKind.Reconnecting,
                            $"连接 {_connectionId} 正在重连。");
                    }

                    return CreateRequestFailure(
                        ConnectionFailureKind.NotConnected,
                        $"连接 {_connectionId} 未连接。");
                }

                requestId = ++_requestSequence;
                var message = new PendingMessage(
                    requestId,
                    _epoch,
                    request,
                    GetDeadlineTimestamp(_requestTimeout),
                    completion);

                _pending.TryAdd(requestId, message);
                if (!_mailbox.TryPost(message, priority))
                {
                    _pending.TryRemove(requestId, out _);
                    return CreateRequestFailure(ConnectionFailureKind.Busy, "请求队列已满。");
                }
            }

            CancellationTokenRegistration registration = default;
            if (cancellationToken.CanBeCanceled)
            {
                registration = cancellationToken.Register(() =>
                {
                    if (_pending.TryRemove(requestId, out var pending))
                    {
                        pending.Completion.TrySetResult(
                            CreateRequestFailure(ConnectionFailureKind.Cancelled, "请求已取消。"));
                    }
                });
            }

            try
            {
                return await completion.Task.ConfigureAwait(false);
            }
            finally
            {
                registration.Dispose();
            }
        }

        protected async ValueTask DisposeCoreAsync()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
            }

            await DisconnectCoreAsync().ConfigureAwait(false);
            await _transport.DisposeAsync().ConfigureAwait(false);
        }

        private async Task SuperviseAsync(long epoch, CancellationToken loopToken)
        {
            while (!loopToken.IsCancellationRequested)
            {
                var faultMessage = await RunMailboxLoopAsync(epoch, loopToken).ConfigureAwait(false);
                if (faultMessage == null || loopToken.IsCancellationRequested)
                {
                    break;
                }

                var willReconnect = _enableAutoReconnect;
                await FaultConnectionAsync(faultMessage, willReconnect).ConfigureAwait(false);
                if (!willReconnect || loopToken.IsCancellationRequested)
                {
                    break;
                }

                var nextEpoch = await ReconnectLoopAsync(loopToken).ConfigureAwait(false);
                if (!nextEpoch.HasValue)
                {
                    break;
                }

                epoch = nextEpoch.Value;
            }
        }

        private async Task<string?> RunMailboxLoopAsync(long epoch, CancellationToken loopToken)
        {
            try
            {
                while (!loopToken.IsCancellationRequested)
                {
                    await _mailbox.WaitForSignalAsync(loopToken).ConfigureAwait(false);

                    while (!loopToken.IsCancellationRequested)
                    {
                        if (!TryDequeueMessage(out var message) || message == null)
                        {
                            break;
                        }

                        var fatalMessage = await ProcessMessageAsync(message, epoch, loopToken).ConfigureAwait(false);
                        if (fatalMessage != null)
                        {
                            return fatalMessage;
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (loopToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "连接 {ConnectionId} 的处理循环出现未处理异常。", _connectionId);
                return $"连接处理循环异常: {ex.Message}";
            }

            return null;
        }

        private bool TryDequeueMessage(out PendingMessage? message)
        {
            if (_highPriorityStreak < MAX_CONSECUTIVE_HIGH_PRIORITY && _mailbox.TryReadHigh(out message))
            {
                _highPriorityStreak++;
                return true;
            }

            if (_mailbox.TryReadNormal(out message))
            {
                _highPriorityStreak = 0;
                return true;
            }

            if (_mailbox.TryReadHigh(out message))
            {
                _highPriorityStreak = 0;
                return true;
            }

            return false;
        }

        private async Task<string?> ProcessMessageAsync(
            PendingMessage message,
            long epoch,
            CancellationToken loopToken)
        {
            if (message.Epoch != epoch)
            {
                TryComplete(message.RequestId, CreateRequestFailure(ConnectionFailureKind.Disconnected, "连接已断开。"));
                return null;
            }

            if (!_pending.ContainsKey(message.RequestId))
            {
                return null;
            }

            var remaining = GetRemaining(message.DeadlineTimestamp);
            if (remaining <= TimeSpan.Zero)
            {
                TryComplete(
                    message.RequestId,
                    CreateRequestFailure(ConnectionFailureKind.ExpiredBeforeSend, "请求在发送前已超时。"));
                return null;
            }

            using var exchangeCts = CancellationTokenSource.CreateLinkedTokenSource(loopToken);
            exchangeCts.CancelAfter(remaining);

            ExchangeOutcome<TResponse> outcome;
            try
            {
                outcome = await ExchangeAsync(message.Request, loopToken, exchangeCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (loopToken.IsCancellationRequested)
            {
                TryComplete(message.RequestId, CreateRequestFailure(ConnectionFailureKind.Disconnected, "连接已断开。"));
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "连接 {ConnectionId} 执行请求时出现未处理异常。", _connectionId);
                var messageText = $"连接处理异常: {ex.Message}";
                TryComplete(message.RequestId, CreateRequestFailure(ConnectionFailureKind.Disconnected, messageText));
                return messageText;
            }

            if (loopToken.IsCancellationRequested)
            {
                TryComplete(message.RequestId, CreateRequestFailure(ConnectionFailureKind.Disconnected, "连接已断开。"));
                return null;
            }

            TryComplete(message.RequestId, outcome.Response);
            return outcome.Fatal ? outcome.FaultMessage ?? "连接级错误。" : null;
        }

        private async Task<long?> ReconnectLoopAsync(CancellationToken loopToken)
        {
            for (var attempt = 1; attempt <= _autoReconnectMaxAttempts; attempt++)
            {
                if (loopToken.IsCancellationRequested)
                {
                    return null;
                }

                var delay = GetReconnectDelay(attempt - 1);
                _logger.LogInformation(
                    "连接 {ConnectionId} 将在 {DelayMs:0}ms 后进行第 {Attempt}/{MaxAttempts} 次自动重连。",
                    _connectionId,
                    delay.TotalMilliseconds,
                    attempt,
                    _autoReconnectMaxAttempts);

                try
                {
                    await Task.Delay(delay, loopToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (loopToken.IsCancellationRequested)
                {
                    return null;
                }

                if (loopToken.IsCancellationRequested)
                {
                    return null;
                }

                ConnectionOpenOutcome openOutcome;
                try
                {
                    openOutcome = await OpenSessionAsync(loopToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (loopToken.IsCancellationRequested)
                {
                    await CloseTransportQuietlyAsync().ConfigureAwait(false);
                    return null;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "连接 {ConnectionId} 第 {Attempt}/{MaxAttempts} 次自动重连失败。",
                        _connectionId,
                        attempt,
                        _autoReconnectMaxAttempts);
                    continue;
                }

                if (!openOutcome.IsSuccess)
                {
                    await CloseTransportQuietlyAsync().ConfigureAwait(false);
                    _logger.LogWarning(
                        "连接 {ConnectionId} 第 {Attempt}/{MaxAttempts} 次自动重连失败: {Message}",
                        _connectionId,
                        attempt,
                        _autoReconnectMaxAttempts,
                        openOutcome.Message);
                    continue;
                }

                var reconnected = false;
                long newEpoch = 0;
                lock (_sync)
                {
                    if (!loopToken.IsCancellationRequested && _state == (int)ConnectionState.Reconnecting)
                    {
                        newEpoch = ++_epoch;
                        _highPriorityStreak = 0;
                        _state = (int)ConnectionState.Connected;
                        reconnected = true;
                    }
                }

                if (!reconnected)
                {
                    await CloseTransportQuietlyAsync().ConfigureAwait(false);
                    return null;
                }

                _logger.LogInformation("连接 {ConnectionId} 自动重连成功，epoch={Epoch}。", _connectionId, newEpoch);
                return newEpoch;
            }

            if (!loopToken.IsCancellationRequested)
            {
                _logger.LogError(
                    "连接 {ConnectionId} 达到最大自动重连次数 {MaxAttempts}，进入 Faulted。",
                    _connectionId,
                    _autoReconnectMaxAttempts);
                lock (_sync)
                {
                    if (_state == (int)ConnectionState.Reconnecting)
                    {
                        _state = (int)ConnectionState.Faulted;
                    }
                }
            }

            return null;
        }

        private TimeSpan GetReconnectDelay(int attemptIndex)
        {
            var initialMs = _autoReconnectInitialDelay.TotalMilliseconds;
            var maxMs = _autoReconnectMaxDelay.TotalMilliseconds;
            var delayMs = initialMs * Math.Pow(AUTO_RECONNECT_BACKOFF_FACTOR, attemptIndex);
            if (double.IsInfinity(delayMs) || delayMs > maxMs)
            {
                delayMs = maxMs;
            }

            if (delayMs < initialMs)
            {
                delayMs = initialMs;
            }

            return TimeSpan.FromMilliseconds(delayMs);
        }

        private async Task FaultConnectionAsync(string faultMessage, bool willReconnect)
        {
            if (willReconnect)
            {
                _logger.LogWarning(
                    "连接 {ConnectionId} 发生连接级错误，准备自动重连: {Error}",
                    _connectionId,
                    faultMessage);
            }
            else
            {
                _logger.LogWarning(
                    "连接 {ConnectionId} 发生连接级错误，进入 Faulted: {Error}",
                    _connectionId,
                    faultMessage);
            }

            await CloseTransportQuietlyAsync().ConfigureAwait(false);

            lock (_sync)
            {
                if (_state == (int)ConnectionState.Connected)
                {
                    _state = (int)(willReconnect ? ConnectionState.Reconnecting : ConnectionState.Faulted);
                }
            }

            var errorMessage = $"连接 {_connectionId} 已断开: {faultMessage}";
            FailAllPending(CreateRequestFailure(ConnectionFailureKind.Disconnected, errorMessage));
            OnConnectionLost(errorMessage);
        }

        private async Task CleanupSessionAsync()
        {
            CancellationTokenSource? loopCts;
            Task? loopTask;
            lock (_sync)
            {
                loopCts = _loopCts;
                loopTask = _loopTask;
                _loopCts = null;
                _loopTask = null;
                _state = (int)ConnectionState.Disconnected;
            }

            try
            {
                loopCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            await CloseTransportQuietlyAsync().ConfigureAwait(false);

            if (loopTask != null)
            {
                try
                {
                    await loopTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "连接 {ConnectionId} 清理旧循环时出现异常。", _connectionId);
                }
            }

            loopCts?.Dispose();
        }

        private async Task CloseTransportQuietlyAsync()
        {
            try
            {
                await CloseSessionAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "关闭连接 {ConnectionId} 的传输层时出现异常。", _connectionId);
            }
        }

        private void SetDisconnected()
        {
            lock (_sync)
            {
                _state = (int)ConnectionState.Disconnected;
            }
        }

        private bool TryComplete(long requestId, TResponse response)
        {
            if (_pending.TryRemove(requestId, out var pending))
            {
                return pending.Completion.TrySetResult(response);
            }

            return false;
        }

        private void FailAllPending(TResponse failure)
        {
            foreach (var requestId in _pending.Keys)
            {
                if (_pending.TryRemove(requestId, out var pending))
                {
                    pending.Completion.TrySetResult(failure);
                }
            }
        }

        private static long GetDeadlineTimestamp(TimeSpan timeout)
        {
            var ticks = (long)(timeout.TotalSeconds * Stopwatch.Frequency);
            if (ticks < 1)
            {
                ticks = 1;
            }

            return Stopwatch.GetTimestamp() + ticks;
        }

        private static TimeSpan GetRemaining(long deadlineTimestamp)
        {
            var remainingTicks = deadlineTimestamp - Stopwatch.GetTimestamp();
            if (remainingTicks <= 0)
            {
                return TimeSpan.Zero;
            }

            return TimeSpan.FromSeconds((double)remainingTicks / Stopwatch.Frequency);
        }

        private sealed class PendingMessage
        {
            public PendingMessage(
                long requestId,
                long epoch,
                TRequest request,
                long deadlineTimestamp,
                TaskCompletionSource<TResponse> completion)
            {
                RequestId = requestId;
                Epoch = epoch;
                Request = request;
                DeadlineTimestamp = deadlineTimestamp;
                Completion = completion;
            }

            public long RequestId { get; }

            public long Epoch { get; }

            public TRequest Request { get; }

            public long DeadlineTimestamp { get; }

            public TaskCompletionSource<TResponse> Completion { get; }
        }
    }
}
