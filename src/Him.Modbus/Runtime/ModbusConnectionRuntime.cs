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
using Him.Modbus.Protocol;
using Him.Modbus.Runtime;

namespace Him.Modbus
{
    public sealed class ModbusConnectionRuntime : ConnectionRuntimeBase<ModbusTransactionRequest, ModbusResult<byte[]>>
    {
        private const int MAX_READ_BITS_QUANTITY = 2000;
        private const int MAX_READ_REGISTERS_QUANTITY = 125;
        private const int MAX_WRITE_COILS_QUANTITY = 1968;
        private const int MAX_WRITE_REGISTERS_QUANTITY = 123;

        private readonly ModbusConnectionConfig _config;
        private readonly IModbusFrameCodec _frameCodec;

        public ModbusConnectionRuntime(
            ModbusConnectionConfig config,
            ITransport transport,
            ILogger<ModbusConnectionRuntime>? logger = null,
            ITrafficSink? trafficSink = null)
            : base(
                ValidateConfig(config),
                transport,
                logger ?? NullLogger<ModbusConnectionRuntime>.Instance,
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
            DeviceManager = new ModbusDeviceManager(config.Devices);
            _frameCodec = CreateFrameCodec(config, ConnectionId, trafficSink ?? NullTrafficSink.Instance);
        }

        public new ModbusConnectionState State => (ModbusConnectionState)(int)base.State;

        public ModbusDeviceManager DeviceManager { get; }

        public async Task<ModbusResult> ConnectAsync(CancellationToken cancellationToken = default)
        {
            var result = await ConnectCoreAsync(cancellationToken).ConfigureAwait(false);
            return result.IsSuccess ? ModbusResult.Ok() : ModbusResult.Fail(ToModbusError(result));
        }

        public async Task<ModbusResult> DisconnectAsync()
        {
            await DisconnectCoreAsync().ConfigureAwait(false);
            return ModbusResult.Ok();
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
            var raw = await ExecuteRawAsync(device, request, ConnectionMailboxPriority.Normal, cancellationToken)
                .ConfigureAwait(false);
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
            var raw = await ExecuteRawAsync(device, request, ConnectionMailboxPriority.Normal, cancellationToken)
                .ConfigureAwait(false);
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
            var raw = await ExecuteRawAsync(device, request, ConnectionMailboxPriority.Normal, cancellationToken)
                .ConfigureAwait(false);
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
            var raw = await ExecuteRawAsync(device, request, ConnectionMailboxPriority.Normal, cancellationToken)
                .ConfigureAwait(false);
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
            var raw = await ExecuteRawAsync(device, request, ConnectionMailboxPriority.High, cancellationToken)
                .ConfigureAwait(false);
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
            var raw = await ExecuteRawAsync(device, request, ConnectionMailboxPriority.High, cancellationToken)
                .ConfigureAwait(false);
            return raw.IsSuccess ? ModbusResult.Ok() : ModbusResult.Fail(raw.Error);
        }

        public async Task<ModbusResult> WriteMultipleCoilsAsync(
            string deviceId,
            ushort startAddress,
            IReadOnlyList<bool> values,
            CancellationToken cancellationToken = default)
        {
            if (values == null)
            {
                return ModbusResult.Fail(ModbusError.Request(ModbusRequestError.InvalidData, "线圈写入值不能为空。"));
            }

            var error = ValidateWriteValues(startAddress, values.Count, MAX_WRITE_COILS_QUANTITY);
            if (error.HasValue)
            {
                return ModbusResult.Fail(error.Value);
            }

            if (!DeviceManager.TryGet(deviceId, out var device))
            {
                return ModbusResult.Fail(DeviceNotFoundError(deviceId));
            }

            var request = new ModbusRequest(ModbusPduCodec.BuildWriteMultipleCoilsPdu(startAddress, values));
            var raw = await ExecuteRawAsync(device, request, ConnectionMailboxPriority.High, cancellationToken)
                .ConfigureAwait(false);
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
            var raw = await ExecuteRawAsync(device, request, ConnectionMailboxPriority.High, cancellationToken)
                .ConfigureAwait(false);
            return raw.IsSuccess ? ModbusResult.Ok() : ModbusResult.Fail(raw.Error);
        }

        protected override async Task<ConnectionOpenOutcome> OpenSessionAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Transport.OpenAsync(_config.ConnectTimeout, cancellationToken).ConfigureAwait(false);
                return ConnectionOpenOutcome.Ok();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return ConnectionOpenOutcome.Fail(ConnectionFailureKind.Cancelled, "连接已取消。");
            }
            catch (TimeoutException ex)
            {
                Logger.LogWarning("连接 {ConnectionId} 超时: {Message}", _config.ConnectionId, ex.Message);
                return ConnectionOpenOutcome.Fail(
                    ConnectionFailureKind.ConnectFailed,
                    $"连接 {_config.ConnectionId} 超时: {ex.Message}");
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "连接 {ConnectionId} 失败。", _config.ConnectionId);
                return ConnectionOpenOutcome.Fail(
                    ConnectionFailureKind.ConnectFailed,
                    $"连接 {_config.ConnectionId} 失败: {ex.Message}");
            }
        }

        protected override async Task<ExchangeOutcome<ModbusResult<byte[]>>> ExchangeAsync(
            ModbusTransactionRequest transaction,
            CancellationToken loopToken,
            CancellationToken exchangeToken)
        {
            var isWrite = transaction.Request.IsWrite;
            var writeResult = await _frameCodec.ExchangeAsync(
                    Transport,
                    transaction.Device.UnitId,
                    transaction.Request,
                    loopToken,
                    exchangeToken)
                .ConfigureAwait(false);

            if (loopToken.IsCancellationRequested || writeResult.Status == FrameExchangeStatus.LoopCancelled)
            {
                return ExchangeOutcome<ModbusResult<byte[]>>.Completed(
                    ModbusResult<byte[]>.Fail(DisconnectedError()));
            }

            if (writeResult.Status == FrameExchangeStatus.DeviceException)
            {
                var error = ModbusError.Device(
                    writeResult.DeviceError,
                    $"设备={transaction.Device.DeviceId} {writeResult.Message}");
                return ExchangeOutcome<ModbusResult<byte[]>>.Completed(ModbusResult<byte[]>.Fail(error));
            }

            if (writeResult.Status != FrameExchangeStatus.Success)
            {
                var error = ClassifyExchangeFailure(writeResult, isWrite, false, transaction.Device.DeviceId);
                return ExchangeOutcome<ModbusResult<byte[]>>.FatalFailure(
                    ModbusResult<byte[]>.Fail(error),
                    error.ToString());
            }

            if (!isWrite || !_config.EnableWriteReadBack)
            {
                return ExchangeOutcome<ModbusResult<byte[]>>.Completed(
                    ModbusResult<byte[]>.Ok(writeResult.ResponsePdu!));
            }

            var readBackPdu = ModbusPduCodec.BuildReadBackRequestPdu(transaction.Request.Pdu);
            var readBackRequest = new ModbusRequest(readBackPdu);
            var readBackResult = await _frameCodec.ExchangeAsync(
                    Transport,
                    transaction.Device.UnitId,
                    readBackRequest,
                    loopToken,
                    exchangeToken)
                .ConfigureAwait(false);

            if (loopToken.IsCancellationRequested || readBackResult.Status == FrameExchangeStatus.LoopCancelled)
            {
                return ExchangeOutcome<ModbusResult<byte[]>>.Completed(
                    ModbusResult<byte[]>.Fail(DisconnectedError()));
            }

            if (readBackResult.Status == FrameExchangeStatus.DeviceException)
            {
                var error = ModbusError.Device(
                    readBackResult.DeviceError,
                    $"设备={transaction.Device.DeviceId} 写操作已确认，写后回读返回设备异常: {readBackResult.Message}");
                return ExchangeOutcome<ModbusResult<byte[]>>.Completed(ModbusResult<byte[]>.Fail(error));
            }

            if (readBackResult.Status != FrameExchangeStatus.Success)
            {
                var error = ClassifyExchangeFailure(readBackResult, false, true, transaction.Device.DeviceId);
                return ExchangeOutcome<ModbusResult<byte[]>>.FatalFailure(
                    ModbusResult<byte[]>.Fail(error),
                    error.ToString());
            }

            var verify = ModbusPduCodec.VerifyReadBack(
                transaction.Request.Pdu,
                readBackResult.ResponsePdu!,
                out var verifyMessage);
            if (verify == WriteReadBackResult.Matched)
            {
                return ExchangeOutcome<ModbusResult<byte[]>>.Completed(
                    ModbusResult<byte[]>.Ok(writeResult.ResponsePdu!));
            }

            if (verify == WriteReadBackResult.Mismatch)
            {
                var error = ModbusError.Verification(
                    ModbusVerificationError.ValueMismatch,
                    $"设备={transaction.Device.DeviceId} {verifyMessage}");
                return ExchangeOutcome<ModbusResult<byte[]>>.Completed(ModbusResult<byte[]>.Fail(error));
            }

            var invalidError = ModbusError.Connection(
                ModbusConnectionError.WriteConfirmedReadBackFailed,
                $"设备={transaction.Device.DeviceId} 写操作已确认，写后回读响应无法解析: {verifyMessage}");
            return ExchangeOutcome<ModbusResult<byte[]>>.FatalFailure(
                ModbusResult<byte[]>.Fail(invalidError),
                invalidError.ToString());
        }

        protected override ModbusResult<byte[]> CreateRequestFailure(ConnectionFailureKind failureKind, string message)
        {
            switch (failureKind)
            {
                case ConnectionFailureKind.Cancelled:
                    return ModbusResult<byte[]>.Fail(ModbusError.Cancelled(message));
                case ConnectionFailureKind.Busy:
                    return ModbusResult<byte[]>.Fail(ModbusError.Busy(message));
                case ConnectionFailureKind.ExpiredBeforeSend:
                    return ModbusResult<byte[]>.Fail(ModbusError.Request(ModbusRequestError.ExpiredBeforeSend, message));
                case ConnectionFailureKind.NotConnected:
                case ConnectionFailureKind.Reconnecting:
                    return ModbusResult<byte[]>.Fail(ModbusError.Connection(ModbusConnectionError.NotConnected, message));
                case ConnectionFailureKind.Disconnected:
                    return ModbusResult<byte[]>.Fail(ModbusError.Connection(ModbusConnectionError.Disconnected, message));
                default:
                    return ModbusResult<byte[]>.Fail(ModbusError.Connection(ModbusConnectionError.ConnectFailed, message));
            }
        }

        protected override void OnConnectionLost(string message)
        {
            DeviceManager.MarkAllOffline(ModbusError.Connection(ModbusConnectionError.Disconnected, message));
        }

        private async Task<ModbusResult<byte[]>> ExecuteRawAsync(
            ModbusDeviceRuntime device,
            ModbusRequest request,
            ConnectionMailboxPriority priority,
            CancellationToken cancellationToken)
        {
            var result = await SubmitAsync(new ModbusTransactionRequest(device, request), priority, cancellationToken)
                .ConfigureAwait(false);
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

        private static string ValidateConfig(ModbusConnectionConfig config)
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

        private static ModbusError ToModbusError(ConnectionOperationResult result)
        {
            switch (result.FailureKind)
            {
                case ConnectionFailureKind.Cancelled:
                    return ModbusError.Cancelled(result.Message);
                case ConnectionFailureKind.Busy:
                    return ModbusError.Busy(result.Message);
                case ConnectionFailureKind.ExpiredBeforeSend:
                    return ModbusError.Request(ModbusRequestError.ExpiredBeforeSend, result.Message);
                case ConnectionFailureKind.NotConnected:
                case ConnectionFailureKind.Reconnecting:
                    return ModbusError.Connection(ModbusConnectionError.NotConnected, result.Message);
                case ConnectionFailureKind.Disconnected:
                    return ModbusError.Connection(ModbusConnectionError.Disconnected, result.Message);
                default:
                    return ModbusError.Connection(ModbusConnectionError.ConnectFailed, result.Message);
            }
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

        private static IModbusFrameCodec CreateFrameCodec(
            ModbusConnectionConfig config,
            string connectionId,
            ITrafficSink trafficSink)
        {
            switch (config.FrameMode)
            {
                case ModbusFrameMode.Tcp:
                    return new ModbusTcpFrameCodec(trafficSink, connectionId, "modbusTcp");
                case ModbusFrameMode.Rtu:
                    return new ModbusRtuFrameCodec(config.SerialPort!, trafficSink, connectionId, "modbusRtu");
                case ModbusFrameMode.Ascii:
                    return new ModbusAsciiFrameCodec(config.SerialPort!, trafficSink, connectionId, "modbusAscii");
                default:
                    throw new ArgumentOutOfRangeException(nameof(config), "不支持的帧模式。");
            }
        }
    }
}
