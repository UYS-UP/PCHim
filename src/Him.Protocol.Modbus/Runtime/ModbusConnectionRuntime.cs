using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Him.Protocol.Modbus.Protocol;
using Him.Protocol.Modbus.Runtime;
using Him.Protocol.Modbus.Transport;

namespace Him.Protocol.Modbus
{
    public sealed class ModbusConnectionRuntime : IAsyncDisposable
    {
        private const int MAX_CONSECUTIVE_HIGH_PRIORITY = 8;
        private const double AUTO_RECONNECT_BACKOFF_FACTOR = 2.0;
        private const int MAX_READ_BITS_QUANTITY = 2000;
        private const int MAX_READ_REGISTERS_QUANTITY = 125;
        private const int MAX_WRITE_COILS_QUANTITY = 1968;
        private const int MAX_WRITE_REGISTERS_QUANTITY = 123;

        private readonly ModbusConnectionConfig _config;
        private readonly ITransport _transport;
        private readonly ILogger<ModbusConnectionRuntime> _logger;
        private readonly PriorityMailbox _mailbox;
        private readonly IModbusFrameCodec _frameCodec;
        private readonly ConcurrentDictionary<long, MailboxMessage> _pending = new ConcurrentDictionary<long, MailboxMessage>();
        private readonly SemaphoreSlim _lifecycleLock = new SemaphoreSlim(1, 1);
        private readonly object _sync = new object();

        private int _state = (int)ModbusConnectionState.Disconnected;
        private long _epoch;
        private long _requestSequence;
        private int _highPriorityStreak;
        private CancellationTokenSource? _loopCts;
        private Task? _loopTask;
        private bool _disposed;

        public ModbusConnectionRuntime(
            ModbusConnectionConfig config,
            ITransport transport,
            ILogger<ModbusConnectionRuntime>? logger = null)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            if (transport == null)
            {
                throw new ArgumentNullException(nameof(transport));
            }

            var errors = config.Validate();
            if (errors.Count > 0)
            {
                throw new ArgumentException(string.Join(" ", errors), nameof(config));
            }

            _config = config;
            _transport = transport;
            _logger = logger ?? NullLogger<ModbusConnectionRuntime>.Instance;
            DeviceManager = new ModbusDeviceManager(config.Devices);
            _mailbox = new PriorityMailbox(config.HighPriorityQueueCapacity, config.NormalPriorityQueueCapacity);
            _frameCodec = CreateFrameCodec(config);
        }

        public string ConnectionId => _config.ConnectionId;

        public ModbusConnectionState State => (ModbusConnectionState)Volatile.Read(ref _state);

        public ModbusDeviceManager DeviceManager { get; }

        public async Task<ModbusResult> ConnectAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ModbusResult.Fail(ModbusError.Cancelled("连接已取消。"));
            }

            try
            {
                await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return ModbusResult.Fail(ModbusError.Cancelled("连接已取消。"));
            }

            try
            {
                lock (_sync)
                {
                    if (_disposed)
                    {
                        throw new ObjectDisposedException(nameof(ModbusConnectionRuntime));
                    }
                }

                var state = State;
                if (state == ModbusConnectionState.Connected)
                {
                    return ModbusResult.Ok();
                }

                if (state == ModbusConnectionState.Connecting || state == ModbusConnectionState.Disconnecting)
                {
                    return ModbusResult.Fail(ModbusError.Connection(
                        ModbusConnectionError.ConnectFailed,
                        $"连接 {_config.ConnectionId} 当前状态 {state} 不允许连接。"));
                }

                if (state == ModbusConnectionState.Faulted || state == ModbusConnectionState.Reconnecting)
                {
                    await CleanupSessionAsync().ConfigureAwait(false);
                }

                lock (_sync)
                {
                    _state = (int)ModbusConnectionState.Connecting;
                }

                try
                {
                    await _transport.OpenAsync(_config.ConnectTimeout, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    SetDisconnected();
                    return ModbusResult.Fail(ModbusError.Cancelled("连接已取消。"));
                }
                catch (TimeoutException ex)
                {
                    SetDisconnected();
                    _logger.LogWarning("连接 {ConnectionId} 超时: {Message}", _config.ConnectionId, ex.Message);
                    return ModbusResult.Fail(ModbusError.Connection(
                        ModbusConnectionError.ConnectFailed,
                        $"连接 {_config.ConnectionId} 超时: {ex.Message}"));
                }
                catch (Exception ex)
                {
                    SetDisconnected();
                    _logger.LogWarning(ex, "连接 {ConnectionId} 失败。", _config.ConnectionId);
                    return ModbusResult.Fail(ModbusError.Connection(
                        ModbusConnectionError.ConnectFailed,
                        $"连接 {_config.ConnectionId} 失败: {ex.Message}"));
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    await CloseTransportQuietlyAsync().ConfigureAwait(false);
                    SetDisconnected();
                    return ModbusResult.Fail(ModbusError.Cancelled("连接已取消。"));
                }

                lock (_sync)
                {
                    var epoch = ++_epoch;
                    var loopCts = new CancellationTokenSource();
                    _loopCts = loopCts;
                    _highPriorityStreak = 0;
                    _state = (int)ModbusConnectionState.Connected;
                    _loopTask = Task.Run(() => SuperviseAsync(epoch, loopCts.Token));
                }

                _logger.LogInformation("连接 {ConnectionId} 已建立，epoch={Epoch}。", _config.ConnectionId, _epoch);
                return ModbusResult.Ok();
            }
            finally
            {
                _lifecycleLock.Release();
            }
        }

        public async Task<ModbusResult> DisconnectAsync()
        {
            await _lifecycleLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (State == ModbusConnectionState.Disconnected)
                {
                    return ModbusResult.Ok();
                }

                CancellationTokenSource? loopCts;
                Task? loopTask;
                lock (_sync)
                {
                    _state = (int)ModbusConnectionState.Disconnecting;
                    loopCts = _loopCts;
                    loopTask = _loopTask;
                }

                var error = ModbusError.Connection(ModbusConnectionError.Disconnected, $"连接 {_config.ConnectionId} 已断开。");

                try
                {
                    loopCts?.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                await CloseTransportQuietlyAsync().ConfigureAwait(false);
                FailAllPending(error);
                DeviceManager.MarkAllOffline(error);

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
                        _logger.LogDebug(ex, "连接 {ConnectionId} 的循环退出时出现异常。", _config.ConnectionId);
                    }
                }

                loopCts?.Dispose();

                lock (_sync)
                {
                    _loopCts = null;
                    _loopTask = null;
                    _state = (int)ModbusConnectionState.Disconnected;
                }

                _logger.LogInformation("连接 {ConnectionId} 已断开。", _config.ConnectionId);
                return ModbusResult.Ok();
            }
            finally
            {
                _lifecycleLock.Release();
            }
        }

        public async Task<ModbusResult<bool[]>> ReadCoilsAsync(
            string deviceId,
            ushort startAddress,
            ushort quantity,
            CancellationToken cancellationToken = default)
        {
            var error = ValidateReadRange(startAddress, quantity, MAX_READ_BITS_QUANTITY);
            if (error.HasValue)
            {
                return ModbusResult<bool[]>.Fail(error.Value);
            }

            if (!DeviceManager.TryGet(deviceId, out var device))
            {
                return ModbusResult<bool[]>.Fail(DeviceNotFoundError(deviceId));
            }

            var request = new ModbusRequest(
                ModbusPduCodec.BuildReadRequestPdu(ModbusPduCodec.FUNCTION_READ_COILS, startAddress, quantity));
            var raw = await ExecuteRawAsync(device, request, MailboxPriority.Normal, cancellationToken).ConfigureAwait(false);
            return ParseBitsResult(device, raw, quantity, "读取线圈响应解析失败。");
        }

        public async Task<ModbusResult<bool[]>> ReadDiscreteInputsAsync(
            string deviceId,
            ushort startAddress,
            ushort quantity,
            CancellationToken cancellationToken = default)
        {
            var error = ValidateReadRange(startAddress, quantity, MAX_READ_BITS_QUANTITY);
            if (error.HasValue)
            {
                return ModbusResult<bool[]>.Fail(error.Value);
            }

            if (!DeviceManager.TryGet(deviceId, out var device))
            {
                return ModbusResult<bool[]>.Fail(DeviceNotFoundError(deviceId));
            }

            var request = new ModbusRequest(
                ModbusPduCodec.BuildReadRequestPdu(ModbusPduCodec.FUNCTION_READ_DISCRETE_INPUTS, startAddress, quantity));
            var raw = await ExecuteRawAsync(device, request, MailboxPriority.Normal, cancellationToken).ConfigureAwait(false);
            return ParseBitsResult(device, raw, quantity, "读取离散输入响应解析失败。");
        }

        public async Task<ModbusResult<ushort[]>> ReadHoldingRegistersAsync(
            string deviceId,
            ushort startAddress,
            ushort quantity,
            CancellationToken cancellationToken = default)
        {
            var error = ValidateReadRange(startAddress, quantity, MAX_READ_REGISTERS_QUANTITY);
            if (error.HasValue)
            {
                return ModbusResult<ushort[]>.Fail(error.Value);
            }

            if (!DeviceManager.TryGet(deviceId, out var device))
            {
                return ModbusResult<ushort[]>.Fail(DeviceNotFoundError(deviceId));
            }

            var request = new ModbusRequest(
                ModbusPduCodec.BuildReadRequestPdu(ModbusPduCodec.FUNCTION_READ_HOLDING_REGISTERS, startAddress, quantity));
            var raw = await ExecuteRawAsync(device, request, MailboxPriority.Normal, cancellationToken).ConfigureAwait(false);
            return ParseRegistersResult(device, raw, quantity, "读取保持寄存器响应解析失败。");
        }

        public async Task<ModbusResult<ushort[]>> ReadInputRegistersAsync(
            string deviceId,
            ushort startAddress,
            ushort quantity,
            CancellationToken cancellationToken = default)
        {
            var error = ValidateReadRange(startAddress, quantity, MAX_READ_REGISTERS_QUANTITY);
            if (error.HasValue)
            {
                return ModbusResult<ushort[]>.Fail(error.Value);
            }

            if (!DeviceManager.TryGet(deviceId, out var device))
            {
                return ModbusResult<ushort[]>.Fail(DeviceNotFoundError(deviceId));
            }

            var request = new ModbusRequest(
                ModbusPduCodec.BuildReadRequestPdu(ModbusPduCodec.FUNCTION_READ_INPUT_REGISTERS, startAddress, quantity));
            var raw = await ExecuteRawAsync(device, request, MailboxPriority.Normal, cancellationToken).ConfigureAwait(false);
            return ParseRegistersResult(device, raw, quantity, "读取输入寄存器响应解析失败。");
        }

        public async Task<ModbusResult> WriteSingleCoilAsync(
            string deviceId,
            ushort address,
            bool value,
            CancellationToken cancellationToken = default)
        {
            if (!DeviceManager.TryGet(deviceId, out var device))
            {
                return ModbusResult.Fail(DeviceNotFoundError(deviceId));
            }

            var request = new ModbusRequest(ModbusPduCodec.BuildWriteSingleCoilPdu(address, value));
            var raw = await ExecuteRawAsync(device, request, MailboxPriority.High, cancellationToken).ConfigureAwait(false);
            return raw.IsSuccess ? ModbusResult.Ok() : ModbusResult.Fail(raw.Error);
        }

        public async Task<ModbusResult> WriteSingleRegisterAsync(
            string deviceId,
            ushort address,
            ushort value,
            CancellationToken cancellationToken = default)
        {
            if (!DeviceManager.TryGet(deviceId, out var device))
            {
                return ModbusResult.Fail(DeviceNotFoundError(deviceId));
            }

            var request = new ModbusRequest(ModbusPduCodec.BuildWriteSingleRegisterPdu(address, value));
            var raw = await ExecuteRawAsync(device, request, MailboxPriority.High, cancellationToken).ConfigureAwait(false);
            return raw.IsSuccess ? ModbusResult.Ok() : ModbusResult.Fail(raw.Error);
        }

        public async Task<ModbusResult> WriteMultipleCoilsAsync(
            string deviceId,
            ushort startAddress,
            IReadOnlyList<bool> values,
            CancellationToken cancellationToken = default)
        {
            var error = ValidateWriteValues(startAddress, values?.Count ?? 0, MAX_WRITE_COILS_QUANTITY);
            if (values == null)
            {
                return ModbusResult.Fail(ModbusError.Request(ModbusRequestError.InvalidData, "线圈写入值不能为空。"));
            }

            if (error.HasValue)
            {
                return ModbusResult.Fail(error.Value);
            }

            if (!DeviceManager.TryGet(deviceId, out var device))
            {
                return ModbusResult.Fail(DeviceNotFoundError(deviceId));
            }

            var request = new ModbusRequest(ModbusPduCodec.BuildWriteMultipleCoilsPdu(startAddress, values));
            var raw = await ExecuteRawAsync(device, request, MailboxPriority.High, cancellationToken).ConfigureAwait(false);
            return raw.IsSuccess ? ModbusResult.Ok() : ModbusResult.Fail(raw.Error);
        }

        public async Task<ModbusResult> WriteMultipleRegistersAsync(
            string deviceId,
            ushort startAddress,
            IReadOnlyList<ushort> values,
            CancellationToken cancellationToken = default)
        {
            if (values == null)
            {
                return ModbusResult.Fail(ModbusError.Request(ModbusRequestError.InvalidData, "寄存器写入值不能为空。"));
            }

            var error = ValidateWriteValues(startAddress, values.Count, MAX_WRITE_REGISTERS_QUANTITY);
            if (error.HasValue)
            {
                return ModbusResult.Fail(error.Value);
            }

            if (!DeviceManager.TryGet(deviceId, out var device))
            {
                return ModbusResult.Fail(DeviceNotFoundError(deviceId));
            }

            var request = new ModbusRequest(ModbusPduCodec.BuildWriteMultipleRegistersPdu(startAddress, values));
            var raw = await ExecuteRawAsync(device, request, MailboxPriority.High, cancellationToken).ConfigureAwait(false);
            return raw.IsSuccess ? ModbusResult.Ok() : ModbusResult.Fail(raw.Error);
        }

        public async ValueTask DisposeAsync()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
            }

            await DisconnectAsync().ConfigureAwait(false);
            await _transport.DisposeAsync().ConfigureAwait(false);
        }

        private async Task<ModbusResult<byte[]>> SubmitAsync(
            ModbusDeviceRuntime device,
            ModbusRequest request,
            MailboxPriority priority,
            CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ModbusResult<byte[]>.Fail(ModbusError.Cancelled("请求已取消。"));
            }

            var completion = new TaskCompletionSource<ModbusResult<byte[]>>(TaskCreationOptions.RunContinuationsAsynchronously);
            long requestId;

            lock (_sync)
            {
                if (_state != (int)ModbusConnectionState.Connected)
                {
                    var stateMessage = _state == (int)ModbusConnectionState.Reconnecting
                        ? $"连接 {_config.ConnectionId} 正在重连。"
                        : $"连接 {_config.ConnectionId} 未连接。";
                    return ModbusResult<byte[]>.Fail(ModbusError.Connection(
                        ModbusConnectionError.NotConnected,
                        stateMessage));
                }

                requestId = ++_requestSequence;
                var message = new MailboxMessage(
                    requestId,
                    _epoch,
                    device,
                    request,
                    GetDeadlineTimestamp(_config.RequestTimeout),
                    completion);

                _pending.TryAdd(requestId, message);
                if (!_mailbox.TryPost(message, priority))
                {
                    _pending.TryRemove(requestId, out _);
                    return ModbusResult<byte[]>.Fail(ModbusError.Busy("请求队列已满。"));
                }
            }

            CancellationTokenRegistration registration = default;
            if (cancellationToken.CanBeCanceled)
            {
                registration = cancellationToken.Register(() =>
                {
                    if (_pending.TryRemove(requestId, out var pending))
                    {
                        pending.Completion.TrySetResult(ModbusResult<byte[]>.Fail(ModbusError.Cancelled("请求已取消。")));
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

        private async Task<ModbusResult<byte[]>> ExecuteRawAsync(
            ModbusDeviceRuntime device,
            ModbusRequest request,
            MailboxPriority priority,
            CancellationToken cancellationToken)
        {
            var result = await SubmitAsync(device, request, priority, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                device.ReportSuccess();
                return result;
            }

            var error = result.Error;
            if (error.Category == ModbusErrorCategory.Device || error.Category == ModbusErrorCategory.Verification)
            {
                device.ReportFailure(error);
            }
            else if (error.Category == ModbusErrorCategory.Connection &&
                     error.ConnectionError != ModbusConnectionError.NotConnected)
            {
                device.ReportFailure(error);
            }

            return result;
        }

        private async Task SuperviseAsync(long epoch, CancellationToken loopToken)
        {
            while (!loopToken.IsCancellationRequested)
            {
                var faultError = await RunMailboxLoopAsync(epoch, loopToken).ConfigureAwait(false);
                if (!faultError.HasValue || loopToken.IsCancellationRequested)
                {
                    break;
                }

                var willReconnect = _config.EnableAutoReconnect;
                await FaultConnectionAsync(faultError.Value, willReconnect).ConfigureAwait(false);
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

        private async Task<ModbusError?> RunMailboxLoopAsync(long epoch, CancellationToken loopToken)
        {
            ModbusError? faultError = null;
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

                        var fatal = await ProcessMessageAsync(message, epoch, loopToken).ConfigureAwait(false);
                        if (fatal.HasValue)
                        {
                            faultError = fatal.Value;
                            break;
                        }
                    }

                    if (faultError.HasValue)
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (loopToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "连接 {ConnectionId} 的处理循环出现未处理异常。", _config.ConnectionId);
                faultError = ModbusError.Connection(
                    ModbusConnectionError.Disconnected,
                    $"连接处理循环异常: {ex.Message}");
            }

            return faultError;
        }

        private async Task<long?> ReconnectLoopAsync(CancellationToken loopToken)
        {
            var maxAttempts = _config.AutoReconnectMaxAttempts;
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                if (loopToken.IsCancellationRequested)
                {
                    return null;
                }

                var delay = GetReconnectDelay(attempt - 1);
                _logger.LogInformation(
                    "连接 {ConnectionId} 将在 {DelayMs:0}ms 后进行第 {Attempt}/{MaxAttempts} 次自动重连。",
                    _config.ConnectionId,
                    delay.TotalMilliseconds,
                    attempt,
                    maxAttempts);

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

                try
                {
                    await _transport.OpenAsync(_config.ConnectTimeout, loopToken).ConfigureAwait(false);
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
                        _config.ConnectionId,
                        attempt,
                        maxAttempts);
                    continue;
                }

                var reconnected = false;
                long newEpoch = 0;
                lock (_sync)
                {
                    if (!loopToken.IsCancellationRequested && _state == (int)ModbusConnectionState.Reconnecting)
                    {
                        newEpoch = ++_epoch;
                        _highPriorityStreak = 0;
                        _state = (int)ModbusConnectionState.Connected;
                        reconnected = true;
                    }
                }

                if (!reconnected)
                {
                    await CloseTransportQuietlyAsync().ConfigureAwait(false);
                    return null;
                }

                _logger.LogInformation("连接 {ConnectionId} 自动重连成功，epoch={Epoch}。", _config.ConnectionId, newEpoch);
                return newEpoch;
            }

            if (!loopToken.IsCancellationRequested)
            {
                _logger.LogError(
                    "连接 {ConnectionId} 达到最大自动重连次数 {MaxAttempts}，进入 Faulted。",
                    _config.ConnectionId,
                    maxAttempts);
                lock (_sync)
                {
                    if (_state == (int)ModbusConnectionState.Reconnecting)
                    {
                        _state = (int)ModbusConnectionState.Faulted;
                    }
                }
            }

            return null;
        }

        private TimeSpan GetReconnectDelay(int attemptIndex)
        {
            var initialMs = _config.AutoReconnectInitialDelay.TotalMilliseconds;
            var maxMs = _config.AutoReconnectMaxDelay.TotalMilliseconds;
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

        private bool TryDequeueMessage(out MailboxMessage? message)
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

        private async Task<ModbusError?> ProcessMessageAsync(MailboxMessage message, long epoch, CancellationToken loopToken)
        {
            if (message.Epoch != epoch)
            {
                TryComplete(message.RequestId, ModbusResult<byte[]>.Fail(DisconnectedError()));
                return null;
            }

            if (!_pending.ContainsKey(message.RequestId))
            {
                return null;
            }

            var remaining = GetRemaining(message.DeadlineTimestamp);
            if (remaining <= TimeSpan.Zero)
            {
                TryComplete(message.RequestId, ModbusResult<byte[]>.Fail(
                    ModbusError.Request(ModbusRequestError.ExpiredBeforeSend, "请求在发送前已超时。")));
                return null;
            }

            using var exchangeCts = CancellationTokenSource.CreateLinkedTokenSource(loopToken);
            exchangeCts.CancelAfter(remaining);
            var exchangeToken = exchangeCts.Token;
            var isWrite = message.Request.IsWrite;

            var writeResult = await _frameCodec.ExchangeAsync(
                    _transport,
                    message.Device.UnitId,
                    message.Request,
                    loopToken,
                    exchangeToken)
                .ConfigureAwait(false);

            if (loopToken.IsCancellationRequested || writeResult.Status == FrameExchangeStatus.LoopCancelled)
            {
                TryComplete(message.RequestId, ModbusResult<byte[]>.Fail(DisconnectedError()));
                return null;
            }

            if (writeResult.Status == FrameExchangeStatus.DeviceException)
            {
                TryComplete(message.RequestId, ModbusResult<byte[]>.Fail(ModbusError.Device(
                    writeResult.DeviceError,
                    $"设备={message.Device.DeviceId} {writeResult.Message}")));
                return null;
            }

            if (writeResult.Status != FrameExchangeStatus.Success)
            {
                var error = ClassifyExchangeFailure(writeResult, isWrite, false, message.Device.DeviceId);
                TryComplete(message.RequestId, ModbusResult<byte[]>.Fail(error));
                return error;
            }

            if (!isWrite)
            {
                TryComplete(message.RequestId, ModbusResult<byte[]>.Ok(writeResult.ResponsePdu!));
                return null;
            }

            if (!_config.EnableWriteReadBack)
            {
                TryComplete(message.RequestId, ModbusResult<byte[]>.Ok(writeResult.ResponsePdu!));
                return null;
            }

            var readBackPdu = ModbusPduCodec.BuildReadBackRequestPdu(message.Request.Pdu);
            var readBackRequest = new ModbusRequest(readBackPdu);
            var readBackResult = await _frameCodec.ExchangeAsync(
                    _transport,
                    message.Device.UnitId,
                    readBackRequest,
                    loopToken,
                    exchangeToken)
                .ConfigureAwait(false);

            if (loopToken.IsCancellationRequested || readBackResult.Status == FrameExchangeStatus.LoopCancelled)
            {
                TryComplete(message.RequestId, ModbusResult<byte[]>.Fail(DisconnectedError()));
                return null;
            }

            if (readBackResult.Status == FrameExchangeStatus.DeviceException)
            {
                TryComplete(message.RequestId, ModbusResult<byte[]>.Fail(ModbusError.Device(
                    readBackResult.DeviceError,
                    $"设备={message.Device.DeviceId} 写操作已确认，写后回读返回设备异常: {readBackResult.Message}")));
                return null;
            }

            if (readBackResult.Status != FrameExchangeStatus.Success)
            {
                var error = ClassifyExchangeFailure(readBackResult, false, true, message.Device.DeviceId);
                TryComplete(message.RequestId, ModbusResult<byte[]>.Fail(error));
                return error;
            }

            var verify = ModbusPduCodec.VerifyReadBack(message.Request.Pdu, readBackResult.ResponsePdu!, out var verifyMessage);
            if (verify == WriteReadBackResult.Matched)
            {
                TryComplete(message.RequestId, ModbusResult<byte[]>.Ok(writeResult.ResponsePdu!));
                return null;
            }

            if (verify == WriteReadBackResult.Mismatch)
            {
                var error = ModbusError.Verification(
                    ModbusVerificationError.ValueMismatch,
                    $"设备={message.Device.DeviceId} {verifyMessage}");
                TryComplete(message.RequestId, ModbusResult<byte[]>.Fail(error));
                return null;
            }

            var invalidError = ModbusError.Connection(
                ModbusConnectionError.WriteConfirmedReadBackFailed,
                $"设备={message.Device.DeviceId} 写操作已确认，写后回读响应无法解析: {verifyMessage}");
            TryComplete(message.RequestId, ModbusResult<byte[]>.Fail(invalidError));
            return invalidError;
        }

        private async Task FaultConnectionAsync(ModbusError faultError, bool willReconnect)
        {
            if (willReconnect)
            {
                _logger.LogWarning(
                    "连接 {ConnectionId} 发生连接级错误，准备自动重连: {Error}",
                    _config.ConnectionId,
                    faultError.ToString());
            }
            else
            {
                _logger.LogWarning(
                    "连接 {ConnectionId} 发生连接级错误，进入 Faulted: {Error}",
                    _config.ConnectionId,
                    faultError.ToString());
            }

            await CloseTransportQuietlyAsync().ConfigureAwait(false);

            lock (_sync)
            {
                if (_state == (int)ModbusConnectionState.Connected)
                {
                    _state = (int)(willReconnect ? ModbusConnectionState.Reconnecting : ModbusConnectionState.Faulted);
                }
            }

            var error = ModbusError.Connection(
                ModbusConnectionError.Disconnected,
                $"连接 {_config.ConnectionId} 已断开: {faultError.Message}");
            FailAllPending(error);
            DeviceManager.MarkAllOffline(error);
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
                _state = (int)ModbusConnectionState.Disconnected;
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
                    _logger.LogDebug(ex, "连接 {ConnectionId} 清理旧循环时出现异常。", _config.ConnectionId);
                }
            }

            loopCts?.Dispose();
        }

        private async Task CloseTransportQuietlyAsync()
        {
            try
            {
                await _transport.CloseAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "关闭连接 {ConnectionId} 的传输层时出现异常。", _config.ConnectionId);
            }
        }

        private void SetDisconnected()
        {
            lock (_sync)
            {
                _state = (int)ModbusConnectionState.Disconnected;
            }
        }

        private bool TryComplete(long requestId, ModbusResult<byte[]> result)
        {
            if (_pending.TryRemove(requestId, out var pending))
            {
                return pending.Completion.TrySetResult(result);
            }

            return false;
        }

        private void FailAllPending(ModbusError error)
        {
            foreach (var requestId in _pending.Keys)
            {
                if (_pending.TryRemove(requestId, out var pending))
                {
                    pending.Completion.TrySetResult(ModbusResult<byte[]>.Fail(error));
                }
            }
        }

        private ModbusResult<bool[]> ParseBitsResult(
            ModbusDeviceRuntime device,
            ModbusResult<byte[]> raw,
            ushort quantity,
            string errorMessage)
        {
            if (!raw.IsSuccess)
            {
                return ModbusResult<bool[]>.Fail(raw.Error);
            }

            if (!ModbusPduCodec.TryParseBits(raw.Value, quantity, out var values))
            {
                var error = ModbusError.Connection(ModbusConnectionError.ProtocolViolation, errorMessage);
                device.ReportFailure(error);
                return ModbusResult<bool[]>.Fail(error);
            }

            return ModbusResult<bool[]>.Ok(values);
        }

        private ModbusResult<ushort[]> ParseRegistersResult(
            ModbusDeviceRuntime device,
            ModbusResult<byte[]> raw,
            ushort quantity,
            string errorMessage)
        {
            if (!raw.IsSuccess)
            {
                return ModbusResult<ushort[]>.Fail(raw.Error);
            }

            if (!ModbusPduCodec.TryParseRegisters(raw.Value, quantity, out var values))
            {
                var error = ModbusError.Connection(ModbusConnectionError.ProtocolViolation, errorMessage);
                device.ReportFailure(error);
                return ModbusResult<ushort[]>.Fail(error);
            }

            return ModbusResult<ushort[]>.Ok(values);
        }

        private static ModbusError? ValidateReadRange(ushort startAddress, ushort quantity, int maxQuantity)
        {
            if (quantity < 1 || quantity > maxQuantity)
            {
                return ModbusError.Request(
                    ModbusRequestError.InvalidQuantity,
                    $"读取数量={quantity} 超出范围 1-{maxQuantity}。");
            }

            if (startAddress + quantity > 65536)
            {
                return ModbusError.Request(
                    ModbusRequestError.InvalidAddress,
                    $"起始地址={startAddress} 与数量={quantity} 超出寄存器地址范围。");
            }

            return null;
        }

        private static ModbusError? ValidateWriteValues(ushort startAddress, int count, int maxCount)
        {
            if (count < 1 || count > maxCount)
            {
                return ModbusError.Request(
                    ModbusRequestError.InvalidQuantity,
                    $"写入数量={count} 超出范围 1-{maxCount}。");
            }

            if (startAddress + count > 65536)
            {
                return ModbusError.Request(
                    ModbusRequestError.InvalidAddress,
                    $"起始地址={startAddress} 与数量={count} 超出寄存器地址范围。");
            }

            return null;
        }

        private static ModbusError DeviceNotFoundError(string deviceId)
        {
            return ModbusError.Request(
                ModbusRequestError.DeviceNotFound,
                $"未找到设备 DeviceId={deviceId}。");
        }

        private static ModbusError DisconnectedError()
        {
            return ModbusError.Connection(ModbusConnectionError.Disconnected, "连接已断开。");
        }

        private static ModbusError ClassifyExchangeFailure(
            FrameExchangeResult result,
            bool isWrite,
            bool readBack,
            string deviceId)
        {
            if (readBack)
            {
                if (result.Status == FrameExchangeStatus.Timeout)
                {
                    return ModbusError.Connection(
                        ModbusConnectionError.WriteConfirmedReadBackTimeout,
                        $"设备={deviceId} 写操作已确认，写后回读超时。");
                }

                return ModbusError.Connection(
                    ModbusConnectionError.WriteConfirmedReadBackFailed,
                    $"设备={deviceId} 写操作已确认，写后回读失败: {result.Message}");
            }

            if (isWrite)
            {
                if (!result.Sent || result.Status == FrameExchangeStatus.SendFailed)
                {
                    return ModbusError.Connection(
                        ModbusConnectionError.SendFailed,
                        $"设备={deviceId} 写请求发送失败: {result.Message}");
                }

                if (result.Status == FrameExchangeStatus.Timeout)
                {
                    return ModbusError.Connection(
                        ModbusConnectionError.OutcomeUnknown,
                        $"设备={deviceId} 写请求已发送但响应超时，写操作结果未知。");
                }

                return ModbusError.Connection(
                    ModbusConnectionError.OutcomeUnknown,
                    $"设备={deviceId} 写请求已发送但未收到有效响应，写操作结果未知: {result.Message}");
            }

            switch (result.Status)
            {
                case FrameExchangeStatus.Timeout:
                    return ModbusError.Connection(ModbusConnectionError.Timeout, $"设备={deviceId} 读请求超时: {result.Message}");
                case FrameExchangeStatus.SendFailed:
                    return ModbusError.Connection(ModbusConnectionError.SendFailed, $"设备={deviceId} 读请求发送失败: {result.Message}");
                case FrameExchangeStatus.ProtocolViolation:
                    return ModbusError.Connection(ModbusConnectionError.ProtocolViolation, $"设备={deviceId} 响应协议错误: {result.Message}");
                default:
                    return ModbusError.Connection(ModbusConnectionError.ReceiveFailed, $"设备={deviceId} 读取响应失败: {result.Message}");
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

        private static IModbusFrameCodec CreateFrameCodec(ModbusConnectionConfig config)
        {
            switch (config.FrameMode)
            {
                case ModbusFrameMode.Tcp:
                    return new ModbusTcpFrameCodec();
                case ModbusFrameMode.Rtu:
                    return new ModbusRtuFrameCodec(config.SerialPort!);
                case ModbusFrameMode.Ascii:
                    return new ModbusAsciiFrameCodec(config.SerialPort!);
                default:
                    throw new ArgumentOutOfRangeException(nameof(config), "不支持的帧模式。");
            }
        }
    }
}
