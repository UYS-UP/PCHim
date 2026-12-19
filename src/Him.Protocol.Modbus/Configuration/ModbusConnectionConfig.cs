using System;
using System.Collections.Generic;

namespace Him.Protocol.Modbus
{
    public sealed class ModbusConnectionConfig
    {
        public const int DEFAULT_TCP_PORT = 502;
        public const int DEFAULT_CONNECT_TIMEOUT_MILLISECONDS = 5000;
        public const int DEFAULT_REQUEST_TIMEOUT_MILLISECONDS = 3000;
        public const int DEFAULT_HIGH_PRIORITY_QUEUE_CAPACITY = 64;
        public const int DEFAULT_NORMAL_PRIORITY_QUEUE_CAPACITY = 256;
        public const bool DEFAULT_ENABLE_WRITE_READ_BACK = true;
        public const bool DEFAULT_ENABLE_AUTO_RECONNECT = true;
        public const int DEFAULT_AUTO_RECONNECT_INITIAL_DELAY_MILLISECONDS = 1000;
        public const int DEFAULT_AUTO_RECONNECT_MAX_DELAY_MILLISECONDS = 30000;
        public const int DEFAULT_AUTO_RECONNECT_MAX_ATTEMPTS = 10;

        public ModbusConnectionConfig(
            string connectionId,
            string host,
            IReadOnlyList<ModbusDeviceConfig>? devices,
            int port = DEFAULT_TCP_PORT,
            TimeSpan? connectTimeout = null,
            TimeSpan? requestTimeout = null,
            int highPriorityQueueCapacity = DEFAULT_HIGH_PRIORITY_QUEUE_CAPACITY,
            int normalPriorityQueueCapacity = DEFAULT_NORMAL_PRIORITY_QUEUE_CAPACITY,
            bool enableWriteReadBack = DEFAULT_ENABLE_WRITE_READ_BACK,
            bool enableAutoReconnect = DEFAULT_ENABLE_AUTO_RECONNECT,
            TimeSpan? autoReconnectInitialDelay = null,
            TimeSpan? autoReconnectMaxDelay = null,
            int autoReconnectMaxAttempts = DEFAULT_AUTO_RECONNECT_MAX_ATTEMPTS)
            : this(
                connectionId,
                host,
                port,
                null,
                ModbusFrameMode.Tcp,
                devices,
                connectTimeout,
                requestTimeout,
                highPriorityQueueCapacity,
                normalPriorityQueueCapacity,
                enableWriteReadBack,
                enableAutoReconnect,
                autoReconnectInitialDelay,
                autoReconnectMaxDelay,
                autoReconnectMaxAttempts)
        {
        }

        public ModbusConnectionConfig(
            string connectionId,
            SerialPortConfig serialPort,
            ModbusFrameMode frameMode,
            IReadOnlyList<ModbusDeviceConfig>? devices,
            TimeSpan? requestTimeout = null,
            int highPriorityQueueCapacity = DEFAULT_HIGH_PRIORITY_QUEUE_CAPACITY,
            int normalPriorityQueueCapacity = DEFAULT_NORMAL_PRIORITY_QUEUE_CAPACITY,
            bool enableWriteReadBack = DEFAULT_ENABLE_WRITE_READ_BACK,
            bool enableAutoReconnect = DEFAULT_ENABLE_AUTO_RECONNECT,
            TimeSpan? autoReconnectInitialDelay = null,
            TimeSpan? autoReconnectMaxDelay = null,
            int autoReconnectMaxAttempts = DEFAULT_AUTO_RECONNECT_MAX_ATTEMPTS)
            : this(
                connectionId,
                string.Empty,
                0,
                serialPort,
                frameMode,
                devices,
                null,
                requestTimeout,
                highPriorityQueueCapacity,
                normalPriorityQueueCapacity,
                enableWriteReadBack,
                enableAutoReconnect,
                autoReconnectInitialDelay,
                autoReconnectMaxDelay,
                autoReconnectMaxAttempts)
        {
        }

        private ModbusConnectionConfig(
            string connectionId,
            string host,
            int port,
            SerialPortConfig? serialPort,
            ModbusFrameMode frameMode,
            IReadOnlyList<ModbusDeviceConfig>? devices,
            TimeSpan? connectTimeout,
            TimeSpan? requestTimeout,
            int highPriorityQueueCapacity,
            int normalPriorityQueueCapacity,
            bool enableWriteReadBack,
            bool enableAutoReconnect,
            TimeSpan? autoReconnectInitialDelay,
            TimeSpan? autoReconnectMaxDelay,
            int autoReconnectMaxAttempts)
        {
            ConnectionId = connectionId;
            Host = host;
            Port = port;
            SerialPort = serialPort;
            FrameMode = frameMode;
            Devices = devices == null
                ? Array.Empty<ModbusDeviceConfig>()
                : new List<ModbusDeviceConfig>(devices).AsReadOnly();
            ConnectTimeout = connectTimeout ?? TimeSpan.FromMilliseconds(DEFAULT_CONNECT_TIMEOUT_MILLISECONDS);
            RequestTimeout = requestTimeout ?? TimeSpan.FromMilliseconds(DEFAULT_REQUEST_TIMEOUT_MILLISECONDS);
            HighPriorityQueueCapacity = highPriorityQueueCapacity;
            NormalPriorityQueueCapacity = normalPriorityQueueCapacity;
            EnableWriteReadBack = enableWriteReadBack;
            EnableAutoReconnect = enableAutoReconnect;
            AutoReconnectInitialDelay = autoReconnectInitialDelay ?? TimeSpan.FromMilliseconds(DEFAULT_AUTO_RECONNECT_INITIAL_DELAY_MILLISECONDS);
            AutoReconnectMaxDelay = autoReconnectMaxDelay ?? TimeSpan.FromMilliseconds(DEFAULT_AUTO_RECONNECT_MAX_DELAY_MILLISECONDS);
            AutoReconnectMaxAttempts = autoReconnectMaxAttempts;
        }

        public string ConnectionId { get; }

        public string Host { get; }

        public int Port { get; }

        public SerialPortConfig? SerialPort { get; }

        public ModbusFrameMode FrameMode { get; }

        public TimeSpan ConnectTimeout { get; }

        public TimeSpan RequestTimeout { get; }

        public int HighPriorityQueueCapacity { get; }

        public int NormalPriorityQueueCapacity { get; }

        public bool EnableWriteReadBack { get; }

        public bool EnableAutoReconnect { get; }

        public TimeSpan AutoReconnectInitialDelay { get; }

        public TimeSpan AutoReconnectMaxDelay { get; }

        public int AutoReconnectMaxAttempts { get; }

        public IReadOnlyList<ModbusDeviceConfig> Devices { get; }

        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();

            if (string.IsNullOrWhiteSpace(ConnectionId))
            {
                errors.Add("ConnectionId 不能为空。");
            }

            switch (FrameMode)
            {
                case ModbusFrameMode.Tcp:
                    if (string.IsNullOrWhiteSpace(Host))
                    {
                        errors.Add($"ConnectionId={ConnectionId} 的 Host 不能为空。");
                    }

                    if (Port < 1 || Port > 65535)
                    {
                        errors.Add($"ConnectionId={ConnectionId} 的 Port={Port} 超出范围 1-65535。");
                    }

                    break;
                case ModbusFrameMode.Rtu:
                case ModbusFrameMode.Ascii:
                    if (SerialPort == null)
                    {
                        errors.Add($"ConnectionId={ConnectionId} 的串口配置不能为空。");
                    }
                    else
                    {
                        foreach (var error in SerialPort.Validate())
                        {
                            errors.Add($"ConnectionId={ConnectionId} {error}");
                        }
                    }

                    break;
                default:
                    errors.Add($"ConnectionId={ConnectionId} 的 FrameMode={FrameMode} 无效。");
                    break;
            }

            if (ConnectTimeout <= TimeSpan.Zero)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 ConnectTimeout 必须大于 0。");
            }

            if (RequestTimeout <= TimeSpan.Zero)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 RequestTimeout 必须大于 0。");
            }

            if (HighPriorityQueueCapacity <= 0)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 HighPriorityQueueCapacity 必须大于 0。");
            }

            if (NormalPriorityQueueCapacity <= 0)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 NormalPriorityQueueCapacity 必须大于 0。");
            }

            if (AutoReconnectInitialDelay <= TimeSpan.Zero)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 AutoReconnectInitialDelay 必须大于 0。");
            }

            if (AutoReconnectMaxDelay <= TimeSpan.Zero)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 AutoReconnectMaxDelay 必须大于 0。");
            }

            if (AutoReconnectMaxDelay < AutoReconnectInitialDelay)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 AutoReconnectMaxDelay 不能小于 AutoReconnectInitialDelay。");
            }

            if (AutoReconnectMaxAttempts < 1)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 AutoReconnectMaxAttempts 必须大于 0。");
            }

            var deviceIds = new HashSet<string>(StringComparer.Ordinal);
            var unitIds = new HashSet<byte>();

            foreach (var device in Devices)
            {
                if (device == null)
                {
                    errors.Add($"ConnectionId={ConnectionId} 存在空的设备配置。");
                    continue;
                }

                foreach (var error in device.Validate())
                {
                    errors.Add($"ConnectionId={ConnectionId} {error}");
                }

                if (!string.IsNullOrWhiteSpace(device.DeviceId) && !deviceIds.Add(device.DeviceId))
                {
                    errors.Add($"ConnectionId={ConnectionId} 存在重复的 DeviceId={device.DeviceId}。");
                }

                if (device.UnitId >= ModbusDeviceConfig.MIN_UNIT_ID && device.UnitId <= ModbusDeviceConfig.MAX_UNIT_ID &&
                    !unitIds.Add(device.UnitId))
                {
                    errors.Add($"ConnectionId={ConnectionId} 存在重复的 UnitId={device.UnitId}。");
                }
            }

            return errors;
        }
    }
}
