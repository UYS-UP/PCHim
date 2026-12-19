using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Him.Connections;
using Him.Connections.Runtime;
using Him.Connections.Traffic;
using Him.Connections.Transport;
using Him.S7.Protocol;
using Him.S7.Runtime;

namespace Him.S7
{
    public sealed class S7ConnectionRuntime : ConnectionRuntimeBase<S7TransactionRequest, S7ExchangeResult>
    {
        private readonly S7ConnectionConfig _config;
        private readonly ITrafficSink _trafficSink;
        private S7ProtocolSession? _session;

        public S7ConnectionRuntime(
            S7ConnectionConfig config,
            ITransport transport,
            ILogger<S7ConnectionRuntime>? logger = null,
            ITrafficSink? trafficSink = null)
            : base(
                ValidateConfig(config),
                transport,
                logger ?? NullLogger<S7ConnectionRuntime>.Instance,
                config.HighPriorityQueueCapacity,
                config.NormalPriorityQueueCapacity,
                config.ConnectTimeout,
                config.RequestTimeout,
                config.EnableAutoReconnect,
                config.AutoReconnectInitialDelay,
                config.AutoReconnectMaxDelay,
                config.AutoReconnectMaxAttempts)
        {
            _config = config;
            _trafficSink = trafficSink ?? NullTrafficSink.Instance;
            DeviceManager = new S7DeviceManager(config.Devices);
        }

        public S7DeviceManager DeviceManager { get; }

        public async Task<S7Result> ConnectAsync(CancellationToken cancellationToken = default)
        {
            var result = await ConnectCoreAsync(cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                return S7Result.Ok();
            }

            return S7Result.Fail(ToOperationError(result));
        }

        public async Task<S7Result> DisconnectAsync()
        {
            await DisconnectCoreAsync().ConfigureAwait(false);
            return S7Result.Ok();
        }

        public async Task<S7Result<IReadOnlyList<S7ItemResult>>> ReadAsync(
            string deviceId,
            IReadOnlyList<S7ReadItem> items,
            CancellationToken cancellationToken = default)
        {
            var error = ValidateReadItems(items);
            if (error.HasValue)
            {
                return S7Result<IReadOnlyList<S7ItemResult>>.Fail(error.Value);
            }

            if (!DeviceManager.TryGet(deviceId, out var device))
            {
                return S7Result<IReadOnlyList<S7ItemResult>>.Fail(DeviceNotFoundError(deviceId));
            }

            var result = await ExecuteTransactionAsync(
                    device,
                    new S7TransactionRequest(device, items, null),
                    ConnectionMailboxPriority.Normal,
                    cancellationToken)
                .ConfigureAwait(false);
            return result.IsSuccess
                ? S7Result<IReadOnlyList<S7ItemResult>>.Ok(result.Items)
                : S7Result<IReadOnlyList<S7ItemResult>>.Fail(result.Error);
        }

        public async Task<S7Result<byte[]>> ReadAsync(
            string deviceId,
            S7ReadItem item,
            CancellationToken cancellationToken = default)
        {
            if (item == null)
            {
                return S7Result<byte[]>.Fail(S7Error.Request(S7RequestError.InvalidData, "读取项不能为空。"));
            }

            var batch = await ReadAsync(deviceId, new[] { item }, cancellationToken).ConfigureAwait(false);
            if (!batch.IsSuccess)
            {
                return S7Result<byte[]>.Fail(batch.Error);
            }

            var single = batch.Value[0];
            return single.IsSuccess
                ? S7Result<byte[]>.Ok(single.Data)
                : S7Result<byte[]>.Fail(single.Error);
        }

        public Task<S7Result<byte[]>> ReadBytesAsync(
            string deviceId,
            S7Address address,
            int length,
            CancellationToken cancellationToken = default)
        {
            return ReadAsync(deviceId, new S7ReadItem(address, length), cancellationToken);
        }

        public async Task<S7Result<IReadOnlyList<S7ItemResult>>> WriteAsync(
            string deviceId,
            IReadOnlyList<S7WriteItem> items,
            CancellationToken cancellationToken = default)
        {
            var error = ValidateWriteItems(items);
            if (error.HasValue)
            {
                return S7Result<IReadOnlyList<S7ItemResult>>.Fail(error.Value);
            }

            if (!DeviceManager.TryGet(deviceId, out var device))
            {
                return S7Result<IReadOnlyList<S7ItemResult>>.Fail(DeviceNotFoundError(deviceId));
            }

            var result = await ExecuteTransactionAsync(
                    device,
                    new S7TransactionRequest(device, null, items),
                    ConnectionMailboxPriority.High,
                    cancellationToken)
                .ConfigureAwait(false);
            return result.IsSuccess
                ? S7Result<IReadOnlyList<S7ItemResult>>.Ok(result.Items)
                : S7Result<IReadOnlyList<S7ItemResult>>.Fail(result.Error);
        }

        public async Task<S7Result> WriteAsync(
            string deviceId,
            S7WriteItem item,
            CancellationToken cancellationToken = default)
        {
            if (item == null)
            {
                return S7Result.Fail(S7Error.Request(S7RequestError.InvalidData, "写入项不能为空。"));
            }

            var batch = await WriteAsync(deviceId, new[] { item }, cancellationToken).ConfigureAwait(false);
            if (!batch.IsSuccess)
            {
                return S7Result.Fail(batch.Error);
            }

            var single = batch.Value[0];
            return single.IsSuccess ? S7Result.Ok() : S7Result.Fail(single.Error);
        }

        public Task<S7Result> WriteBytesAsync(
            string deviceId,
            S7Address address,
            byte[] data,
            CancellationToken cancellationToken = default)
        {
            return WriteAsync(deviceId, new S7WriteItem(address, data), cancellationToken);
        }

        protected override async Task<ConnectionOpenOutcome> OpenSessionAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Transport.OpenAsync(_config.ConnectTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return ConnectionOpenOutcome.Fail(ConnectionFailureKind.Cancelled, "连接已取消。");
            }
            catch (TimeoutException ex)
            {
                Logger.LogWarning("S7 连接 {ConnectionId} TCP 超时: {Message}", _config.ConnectionId, ex.Message);
                return ConnectionOpenOutcome.Fail(
                    ConnectionFailureKind.ConnectFailed,
                    $"连接 {_config.ConnectionId} 超时: {ex.Message}",
                    (int)S7ConnectionError.ConnectFailed);
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "S7 连接 {ConnectionId} TCP 失败。", _config.ConnectionId);
                return ConnectionOpenOutcome.Fail(
                    ConnectionFailureKind.ConnectFailed,
                    $"连接 {_config.ConnectionId} 失败: {ex.Message}",
                    (int)S7ConnectionError.ConnectFailed);
            }

            var session = new S7ProtocolSession(_config, Transport, Logger, _trafficSink, _config.ConnectionId);
            try
            {
                await session.OpenAsync(_config.HandshakeTimeout, cancellationToken).ConfigureAwait(false);
                Volatile.Write(ref _session, session);
                return ConnectionOpenOutcome.Ok();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await CloseSessionQuietlyAsync().ConfigureAwait(false);
                return ConnectionOpenOutcome.Fail(ConnectionFailureKind.Cancelled, "连接已取消。");
            }
            catch (S7ProtocolException ex)
            {
                await CloseSessionQuietlyAsync().ConfigureAwait(false);
                var failureKind = ex.Error.ConnectionError == S7ConnectionError.HandshakeTimeout
                    ? ConnectionFailureKind.HandshakeTimeout
                    : ConnectionFailureKind.HandshakeFailed;
                Logger.LogWarning("S7 连接 {ConnectionId} 握手失败: {Error}", _config.ConnectionId, ex.Error.ToString());
                return ConnectionOpenOutcome.Fail(
                    failureKind,
                    ex.Error.Message,
                    (int)ex.Error.ConnectionError);
            }
            catch (Exception ex)
            {
                await CloseSessionQuietlyAsync().ConfigureAwait(false);
                Logger.LogWarning(ex, "S7 连接 {ConnectionId} 握手失败。", _config.ConnectionId);
                return ConnectionOpenOutcome.Fail(
                    ConnectionFailureKind.HandshakeFailed,
                    $"S7 握手失败: {ex.Message}",
                    (int)S7ConnectionError.HandshakeFailed);
            }
        }

        protected override async Task<ExchangeOutcome<S7ExchangeResult>> ExchangeAsync(
            S7TransactionRequest transaction,
            CancellationToken loopToken,
            CancellationToken exchangeToken)
        {
            var session = Volatile.Read(ref _session);
            if (session == null)
            {
                var error = S7Error.Connection(S7ConnectionError.Disconnected, "S7 会话不存在。");
                return ExchangeOutcome<S7ExchangeResult>.FatalFailure(
                    S7ExchangeResult.Fail(error),
                    error.ToString());
            }

            try
            {
                if (!transaction.IsWrite)
                {
                    var readItems = transaction.ReadItems!;
                    var results = await session.ReadItemsAsync(readItems, exchangeToken).ConfigureAwait(false);
                    return ExchangeOutcome<S7ExchangeResult>.Completed(S7ExchangeResult.Ok(results));
                }

                var writeItems = transaction.WriteItems!;
                var writeResults = await session.WriteItemsAsync(writeItems, exchangeToken).ConfigureAwait(false);
                if (!_config.EnableWriteReadBack)
                {
                    return ExchangeOutcome<S7ExchangeResult>.Completed(S7ExchangeResult.Ok(writeResults));
                }

                return await VerifyWriteBackAsync(
                        session,
                        transaction.Device,
                        writeItems,
                        writeResults,
                        exchangeToken)
                    .ConfigureAwait(false);
            }
            catch (S7ProtocolException ex)
            {
                var failure = S7ExchangeResult.Fail(ex.Error);
                return ex.Fatal
                    ? ExchangeOutcome<S7ExchangeResult>.FatalFailure(failure, ex.Error.ToString())
                    : ExchangeOutcome<S7ExchangeResult>.Completed(failure);
            }
        }

        protected override S7ExchangeResult CreateRequestFailure(ConnectionFailureKind failureKind, string message)
        {
            return S7ExchangeResult.Fail(MapRequestFailure(failureKind, message));
        }

        protected override void OnConnectionLost(string message)
        {
            DeviceManager.MarkAllOffline(S7Error.Connection(S7ConnectionError.Disconnected, message));
        }

        protected override Task CloseSessionAsync()
        {
            Volatile.Write(ref _session, null);
            return Transport.CloseAsync();
        }

        private async Task<ExchangeOutcome<S7ExchangeResult>> VerifyWriteBackAsync(
            S7ProtocolSession session,
            S7DeviceRuntime device,
            IReadOnlyList<S7WriteItem> writeItems,
            IReadOnlyList<S7ItemResult> writeResults,
            CancellationToken exchangeToken)
        {
            var successfulIndices = new List<int>();
            var readItems = new List<S7ReadItem>();
            for (var i = 0; i < writeResults.Count; i++)
            {
                if (!writeResults[i].IsSuccess)
                {
                    continue;
                }

                successfulIndices.Add(i);
                var writeItem = writeItems[i];
                if (writeItem.Kind == S7ValueKind.Bit)
                {
                    readItems.Add(S7ReadItem.ReadBit(writeItem.Address));
                }
                else
                {
                    readItems.Add(new S7ReadItem(writeItem.Address, writeItem.Data.Length));
                }
            }

            if (readItems.Count == 0)
            {
                return ExchangeOutcome<S7ExchangeResult>.Completed(S7ExchangeResult.Ok(writeResults));
            }

            IReadOnlyList<S7ItemResult> readResults;
            try
            {
                readResults = await session.ReadItemsAsync(readItems, exchangeToken).ConfigureAwait(false);
            }
            catch (S7ProtocolException ex)
            {
                if (ex.Error.Category == S7ErrorCategory.Device && !ex.Fatal)
                {
                    var readBackError = S7Error.DeviceHeader(
                        ex.Error.HeaderErrorClass,
                        ex.Error.HeaderErrorCode,
                        $"设备={device.DeviceId} 写操作已确认，写后回读失败: {ex.Error.Message}");
                    return ExchangeOutcome<S7ExchangeResult>.Completed(S7ExchangeResult.Fail(readBackError));
                }

                var isTimeout = ex.Error.ConnectionError == S7ConnectionError.Timeout;
                var errorCode = isTimeout
                    ? S7ConnectionError.WriteConfirmedReadBackTimeout
                    : S7ConnectionError.WriteConfirmedReadBackFailed;
                var error = S7Error.Connection(
                    errorCode,
                    isTimeout
                        ? $"设备={device.DeviceId} 写操作已确认，写后回读超时: {ex.Error.Message}"
                        : $"设备={device.DeviceId} 写操作已确认，写后回读失败: {ex.Error.Message}");
                return ExchangeOutcome<S7ExchangeResult>.FatalFailure(
                    S7ExchangeResult.Fail(error),
                    error.ToString());
            }

            var updated = new List<S7ItemResult>(writeResults);
            for (var i = 0; i < readResults.Count; i++)
            {
                var originalIndex = successfulIndices[i];
                var writeItem = writeItems[originalIndex];
                var readResult = readResults[i];

                if (!readResult.IsSuccess)
                {
                    var error = S7Error.DeviceItem(
                        readResult.Error.ItemReturnCode,
                        $"设备={device.DeviceId} 写操作已确认，写后回读失败: {readResult.Error.Message}");
                    updated[originalIndex] = S7ItemResult.Fail(originalIndex, error);
                    continue;
                }

                if (!WriteReadBackMatches(writeItem, readResult.Data))
                {
                    var error = S7Error.Verification(
                        S7VerificationError.ValueMismatch,
                        $"设备={device.DeviceId} 写后回读不一致，Item={originalIndex}，期望={FormatData(writeItem.Data)}，实际={FormatData(readResult.Data)}。");
                    updated[originalIndex] = S7ItemResult.Fail(originalIndex, error);
                }
            }

            return ExchangeOutcome<S7ExchangeResult>.Completed(S7ExchangeResult.Ok(updated));
        }

        private async Task<S7ExchangeResult> ExecuteTransactionAsync(
            S7DeviceRuntime device,
            S7TransactionRequest request,
            ConnectionMailboxPriority priority,
            CancellationToken cancellationToken)
        {
            var result = await SubmitAsync(request, priority, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                device.ReportSuccess();
                return result;
            }

            var error = result.Error;
            if (error.Category == S7ErrorCategory.Device || error.Category == S7ErrorCategory.Verification)
            {
                device.ReportFailure(error);
            }
            else if (error.Category == S7ErrorCategory.Connection &&
                     error.ConnectionError != S7ConnectionError.NotConnected)
            {
                device.ReportFailure(error);
            }

            return result;
        }

        private async Task CloseSessionQuietlyAsync()
        {
            try
            {
                await CloseSessionAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.LogDebug(ex, "S7 连接 {ConnectionId} 关闭传输层失败。", _config.ConnectionId);
            }
        }

        private static bool WriteReadBackMatches(S7WriteItem writeItem, byte[] readData)
        {
            if (writeItem.Kind == S7ValueKind.Bit)
            {
                var expected = writeItem.Data.Length > 0 && writeItem.Data[0] != 0;
                var actual = readData.Length > 0 && readData[0] != 0;
                return expected == actual;
            }

            if (writeItem.Data.Length != readData.Length)
            {
                return false;
            }

            for (var i = 0; i < writeItem.Data.Length; i++)
            {
                if (writeItem.Data[i] != readData[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static string FormatData(byte[] data)
        {
            if (data.Length == 0)
            {
                return "[]";
            }

            var count = Math.Min(data.Length, 8);
            var values = new string[count];
            for (var i = 0; i < count; i++)
            {
                values[i] = data[i].ToString("X2");
            }

            return "[" + string.Join(" ", values) + (data.Length > count ? " ..." : string.Empty) + "]";
        }

        private static S7Error? ValidateReadItems(IReadOnlyList<S7ReadItem>? items)
        {
            if (items == null || items.Count == 0)
            {
                return S7Error.Request(S7RequestError.InvalidData, "读取项不能为空。");
            }

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null)
                {
                    return S7Error.Request(S7RequestError.InvalidData, $"Item[{i}] 不能为空。");
                }

                var error = ValidateAddress(item.Address, item.Kind, i);
                if (error.HasValue)
                {
                    return error.Value;
                }

                if (item.Kind == S7ValueKind.Bit)
                {
                    if (item.Length != 1)
                    {
                        return S7Error.Request(S7RequestError.InvalidQuantity, $"Item[{i}] Bit 读取长度必须为 1。");
                    }
                }
                else if (item.Length < 1 || item.Length > ushort.MaxValue)
                {
                    return S7Error.Request(
                        S7RequestError.InvalidQuantity,
                        $"Item[{i}] 读取长度={item.Length} 超出范围 1-{ushort.MaxValue}。");
                }
            }

            return null;
        }

        private static S7Error? ValidateWriteItems(IReadOnlyList<S7WriteItem>? items)
        {
            if (items == null || items.Count == 0)
            {
                return S7Error.Request(S7RequestError.InvalidData, "写入项不能为空。");
            }

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null)
                {
                    return S7Error.Request(S7RequestError.InvalidData, $"Item[{i}] 不能为空。");
                }

                var error = ValidateAddress(item.Address, item.Kind, i);
                if (error.HasValue)
                {
                    return error.Value;
                }

                if (item.Data == null || item.Data.Length == 0)
                {
                    return S7Error.Request(S7RequestError.InvalidData, $"Item[{i}] 写入数据不能为空。");
                }

                if (item.Kind == S7ValueKind.Bit)
                {
                    if (item.Data.Length != 1)
                    {
                        return S7Error.Request(S7RequestError.InvalidData, $"Item[{i}] Bit 写入数据长度必须为 1。");
                    }
                }
                else if (item.Data.Length > ushort.MaxValue)
                {
                    return S7Error.Request(
                        S7RequestError.InvalidQuantity,
                        $"Item[{i}] 写入长度={item.Data.Length} 超出范围 1-{ushort.MaxValue}。");
                }
            }

            return null;
        }

        private static S7Error? ValidateAddress(S7Address? address, S7ValueKind kind, int index)
        {
            if (address == null)
            {
                return S7Error.Request(S7RequestError.InvalidAddress, $"Item[{index}] 地址不能为空。");
            }

            if (address.Area != S7Area.Inputs &&
                address.Area != S7Area.Outputs &&
                address.Area != S7Area.Merkers &&
                address.Area != S7Area.DataBlock)
            {
                return S7Error.Request(S7RequestError.InvalidAddress, $"Item[{index}] Area={address.Area} 无效。");
            }

            if (address.Area == S7Area.DataBlock)
            {
                if (address.DbNumber == 0)
                {
                    return S7Error.Request(S7RequestError.InvalidAddress, $"Item[{index}] DB 区域 DbNumber 不能为 0。");
                }
            }
            else if (address.DbNumber != 0)
            {
                return S7Error.Request(S7RequestError.InvalidAddress, $"Item[{index}] 非 DB 区域 DbNumber 必须为 0。");
            }

            if (address.BitOffset > 7)
            {
                return S7Error.Request(S7RequestError.InvalidAddress, $"Item[{index}] BitOffset={address.BitOffset} 超出范围 0-7。");
            }

            if (kind != S7ValueKind.Bit && address.BitOffset != 0)
            {
                return S7Error.Request(S7RequestError.InvalidAddress, $"Item[{index}] 字节操作 BitOffset 必须为 0。");
            }

            if (address.ByteOffset < 0)
            {
                return S7Error.Request(S7RequestError.InvalidAddress, $"Item[{index}] ByteOffset 不能小于 0。");
            }

            var addressBits = ((long)address.ByteOffset << 3) + address.BitOffset;
            if (addressBits > 0xFFFFFF)
            {
                return S7Error.Request(S7RequestError.InvalidAddress, $"Item[{index}] 地址超出 S7 24 位地址范围。");
            }

            return null;
        }

        private static S7Error DeviceNotFoundError(string deviceId)
        {
            return S7Error.Request(S7RequestError.DeviceNotFound, $"未找到设备 DeviceId={deviceId}。");
        }

        private static string ValidateConfig(S7ConnectionConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            var errors = config.Validate();
            if (errors.Count > 0)
            {
                throw new ArgumentException(string.Join(" ", errors), nameof(config));
            }

            return config.ConnectionId;
        }

        private static S7Error ToOperationError(ConnectionOperationResult result)
        {
            switch (result.FailureKind)
            {
                case ConnectionFailureKind.Cancelled:
                    return S7Error.Cancelled(result.Message);
                case ConnectionFailureKind.Busy:
                    return S7Error.Busy(result.Message);
                case ConnectionFailureKind.ExpiredBeforeSend:
                    return S7Error.Request(S7RequestError.ExpiredBeforeSend, result.Message);
                case ConnectionFailureKind.NotConnected:
                case ConnectionFailureKind.Reconnecting:
                    return S7Error.Connection(S7ConnectionError.NotConnected, result.Message);
                case ConnectionFailureKind.Disconnected:
                    return S7Error.Connection(S7ConnectionError.Disconnected, result.Message);
                default:
                    var code = result.DetailCode > 0
                        ? (S7ConnectionError)result.DetailCode
                        : S7ConnectionError.ConnectFailed;
                    if (code == S7ConnectionError.None)
                    {
                        code = S7ConnectionError.ConnectFailed;
                    }

                    return S7Error.Connection(code, result.Message);
            }
        }

        private static S7Error MapRequestFailure(ConnectionFailureKind failureKind, string message)
        {
            switch (failureKind)
            {
                case ConnectionFailureKind.Cancelled:
                    return S7Error.Cancelled(message);
                case ConnectionFailureKind.Busy:
                    return S7Error.Busy(message);
                case ConnectionFailureKind.ExpiredBeforeSend:
                    return S7Error.Request(S7RequestError.ExpiredBeforeSend, message);
                case ConnectionFailureKind.NotConnected:
                case ConnectionFailureKind.Reconnecting:
                    return S7Error.Connection(S7ConnectionError.NotConnected, message);
                default:
                    return S7Error.Connection(S7ConnectionError.Disconnected, message);
            }
        }
    }
}
