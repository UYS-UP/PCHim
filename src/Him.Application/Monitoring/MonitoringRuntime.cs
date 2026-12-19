using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Threading;
using System.Threading.Tasks;
using Him.Connections;
using Him.Connections.Traffic;
using Him.Connections.Transport;
using Him.Configuration;
using Him.Modbus;
using Him.Modbus.Transport;
using Him.S7;

namespace Him.Application.Monitoring
{
    public sealed class MonitoringRuntime : IAsyncDisposable
    {
        private readonly ModbusConnectionRuntime? _modbus;
        private readonly S7ConnectionRuntime? _s7;
        private bool _disposed;

        private MonitoringRuntime(ModbusConnectionRuntime modbus)
        {
            _modbus = modbus;
        }

        private MonitoringRuntime(S7ConnectionRuntime s7)
        {
            _s7 = s7;
        }

        public bool IsModbus => _modbus != null;

        public ModbusConnectionRuntime? ModbusRuntime => _modbus;

        public S7ConnectionRuntime? S7Runtime => _s7;

        public ConnectionState State
        {
            get
            {
                if (_modbus != null)
                {
                    return (ConnectionState)(int)_modbus.State;
                }

                return _s7?.State ?? ConnectionState.Disconnected;
            }
        }

        public static MonitoringRuntime Create(
            ConnectionJsonConfig config,
            MonitoringLogSink logSink,
            ITrafficSink trafficSink)
        {
            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            if (logSink == null)
            {
                throw new ArgumentNullException(nameof(logSink));
            }

            if (trafficSink == null)
            {
                throw new ArgumentNullException(nameof(trafficSink));
            }

            switch (config)
            {
                case ModbusTcpConnectionJsonConfig tcp:
                {
                    var runtimeConfig = new ModbusConnectionConfig(
                        tcp.ConnectionId,
                        tcp.Host,
                        CreateModbusDevices(tcp.Devices),
                        tcp.Port,
                        TimeSpan.FromMilliseconds(tcp.ConnectTimeoutMs),
                        TimeSpan.FromMilliseconds(tcp.RequestTimeoutMs),
                        tcp.HighPriorityQueueCapacity,
                        tcp.NormalPriorityQueueCapacity,
                        tcp.EnableWriteReadBack,
                        tcp.AutoReconnect?.Enabled ?? true,
                        TimeSpan.FromMilliseconds(tcp.AutoReconnect?.InitialDelayMs ?? 1000),
                        TimeSpan.FromMilliseconds(tcp.AutoReconnect?.MaxDelayMs ?? 30000),
                        tcp.AutoReconnect?.MaxAttempts ?? 10);
                    var transport = new TcpTransport(tcp.Host, tcp.Port, logSink.For<TcpTransport>());
                    return new MonitoringRuntime(new ModbusConnectionRuntime(
                        runtimeConfig,
                        transport,
                        logSink.For<ModbusConnectionRuntime>(),
                        trafficSink));
                }
                case ModbusSerialConnectionJsonConfig serial:
                {
                    var serialConfig = new SerialPortConfig(
                        serial.PortName,
                        serial.BaudRate,
                        MapParity(serial.Parity),
                        serial.DataBits,
                        MapStopBits(serial.StopBits),
                        MapHandshake(serial.Handshake),
                        serial.RtsEnable,
                        TimeSpan.FromMilliseconds(serial.ReadSliceTimeoutMs),
                        TimeSpan.FromMilliseconds(serial.InterFrameSilenceTimeoutMs),
                        TimeSpan.FromMilliseconds(serial.ResidualFrameTimeoutMs));
                    var frameMode = serial is ModbusAsciiConnectionJsonConfig ? ModbusFrameMode.Ascii : ModbusFrameMode.Rtu;
                    var runtimeConfig = new ModbusConnectionConfig(
                        serial.ConnectionId,
                        serialConfig,
                        frameMode,
                        CreateModbusDevices(serial.Devices),
                        TimeSpan.FromMilliseconds(serial.RequestTimeoutMs),
                        serial.HighPriorityQueueCapacity,
                        serial.NormalPriorityQueueCapacity,
                        serial.EnableWriteReadBack,
                        serial.AutoReconnect?.Enabled ?? true,
                        TimeSpan.FromMilliseconds(serial.AutoReconnect?.InitialDelayMs ?? 1000),
                        TimeSpan.FromMilliseconds(serial.AutoReconnect?.MaxDelayMs ?? 30000),
                        serial.AutoReconnect?.MaxAttempts ?? 10);
                    var transport = new SerialTransport(serialConfig, logSink.For<SerialTransport>());
                    return new MonitoringRuntime(new ModbusConnectionRuntime(
                        runtimeConfig,
                        transport,
                        logSink.For<ModbusConnectionRuntime>(),
                        trafficSink));
                }
                case S7ConnectionJsonConfig s7:
                {
                    var devices = new List<S7DeviceConfig>(s7.Devices.Count);
                    foreach (var device in s7.Devices)
                    {
                        devices.Add(new S7DeviceConfig(device.DeviceId));
                    }

                    var runtimeConfig = new S7ConnectionConfig(
                        s7.ConnectionId,
                        s7.Host,
                        devices,
                        s7.Port,
                        (byte)s7.Rack,
                        (byte)s7.Slot,
                        MapS7ConnectionType(s7.ConnectionType),
                        (ushort)s7.LocalTsap,
                        TimeSpan.FromMilliseconds(s7.ConnectTimeoutMs),
                        TimeSpan.FromMilliseconds(s7.HandshakeTimeoutMs),
                        TimeSpan.FromMilliseconds(s7.RequestTimeoutMs),
                        s7.RequestedPduSize,
                        s7.HighPriorityQueueCapacity,
                        s7.NormalPriorityQueueCapacity,
                        s7.EnableWriteReadBack,
                        s7.AutoReconnect?.Enabled ?? true,
                        TimeSpan.FromMilliseconds(s7.AutoReconnect?.InitialDelayMs ?? 1000),
                        TimeSpan.FromMilliseconds(s7.AutoReconnect?.MaxDelayMs ?? 30000),
                        s7.AutoReconnect?.MaxAttempts ?? 10);
                    var transport = new TcpTransport(s7.Host, s7.Port, logSink.For<TcpTransport>());
                    return new MonitoringRuntime(new S7ConnectionRuntime(
                        runtimeConfig,
                        transport,
                        logSink.For<S7ConnectionRuntime>(),
                        trafficSink));
                }
                default:
                    throw new InvalidOperationException($"不支持的连接配置类型 {config.GetType().Name}。");
            }
        }

        public async Task<MonitoringOperationResult> ConnectAsync(CancellationToken cancellationToken = default)
        {
            if (_modbus != null)
            {
                var result = await _modbus.ConnectAsync(cancellationToken).ConfigureAwait(false);
                if (result.IsSuccess)
                {
                    return MonitoringOperationResult.Ok();
                }

                return MonitoringOperationResult.Fail(FormatError(result.Error.Message, result.Error.ToString()));
            }

            if (_s7 != null)
            {
                var result = await _s7.ConnectAsync(cancellationToken).ConfigureAwait(false);
                if (result.IsSuccess)
                {
                    return MonitoringOperationResult.Ok();
                }

                return MonitoringOperationResult.Fail(FormatError(result.Error.Message, result.Error.ToString()));
            }

            return MonitoringOperationResult.Fail("连接运行时尚未创建。");
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_modbus != null)
            {
                await _modbus.DisposeAsync().ConfigureAwait(false);
            }
            else if (_s7 != null)
            {
                await _s7.DisposeAsync().ConfigureAwait(false);
            }
        }

        private static List<ModbusDeviceConfig> CreateModbusDevices(List<ModbusDeviceJsonConfig> devices)
        {
            var result = new List<ModbusDeviceConfig>(devices.Count);
            foreach (var device in devices)
            {
                result.Add(new ModbusDeviceConfig(device.DeviceId, (byte)device.UnitId));
            }

            return result;
        }

        private static string FormatError(string message, string fallback)
        {
            return string.IsNullOrWhiteSpace(message) ? fallback : message;
        }

        private static Parity MapParity(SerialParityJsonConfig parity)
        {
            switch (parity)
            {
                case SerialParityJsonConfig.Odd:
                    return Parity.Odd;
                case SerialParityJsonConfig.Even:
                    return Parity.Even;
                case SerialParityJsonConfig.Mark:
                    return Parity.Mark;
                case SerialParityJsonConfig.Space:
                    return Parity.Space;
                default:
                    return Parity.None;
            }
        }

        private static StopBits MapStopBits(SerialStopBitsJsonConfig stopBits)
        {
            switch (stopBits)
            {
                case SerialStopBitsJsonConfig.OnePointFive:
                    return StopBits.OnePointFive;
                case SerialStopBitsJsonConfig.Two:
                    return StopBits.Two;
                default:
                    return StopBits.One;
            }
        }

        private static Handshake MapHandshake(SerialHandshakeJsonConfig handshake)
        {
            switch (handshake)
            {
                case SerialHandshakeJsonConfig.XOnXOff:
                    return Handshake.XOnXOff;
                case SerialHandshakeJsonConfig.RequestToSend:
                    return Handshake.RequestToSend;
                case SerialHandshakeJsonConfig.RequestToSendXOnXOff:
                    return Handshake.RequestToSendXOnXOff;
                default:
                    return Handshake.None;
            }
        }

        private static S7ConnectionType MapS7ConnectionType(S7ConnectionTypeJsonConfig connectionType)
        {
            switch (connectionType)
            {
                case S7ConnectionTypeJsonConfig.Op:
                    return S7ConnectionType.Op;
                case S7ConnectionTypeJsonConfig.Basic:
                    return S7ConnectionType.Basic;
                default:
                    return S7ConnectionType.Pg;
            }
        }
    }
}
