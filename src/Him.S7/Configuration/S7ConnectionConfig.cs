using System;
using System.Collections.Generic;

namespace Him.S7
{
    public enum S7ConnectionType : byte
    {
        Pg = 1,
        Op = 2,
        Basic = 3
    }

    public sealed class S7DeviceConfig
    {
        public S7DeviceConfig(string deviceId)
        {
            DeviceId = deviceId;
        }

        public string DeviceId { get; }

        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(DeviceId))
            {
                errors.Add("DeviceId 不能为空。");
            }

            return errors;
        }
    }

    public sealed class S7ConnectionConfig
    {
        public const int DEFAULT_PORT = 102;
        public const byte DEFAULT_RACK = 0;
        public const byte DEFAULT_SLOT = 1;
        public const int DEFAULT_HANDSHAKE_TIMEOUT_MILLISECONDS = 5000;
        public const int DEFAULT_CONNECT_TIMEOUT_MILLISECONDS = 5000;
        public const int DEFAULT_REQUEST_TIMEOUT_MILLISECONDS = 3000;
        public const int DEFAULT_PDU_SIZE = 960;
        public const int MIN_PDU_SIZE = 240;
        public const int MAX_PDU_SIZE = 960;
        public const ushort DEFAULT_LOCAL_TSAP = 0x0100;
        public const int DEFAULT_HIGH_PRIORITY_QUEUE_CAPACITY = 64;
        public const int DEFAULT_NORMAL_PRIORITY_QUEUE_CAPACITY = 256;
        public const bool DEFAULT_ENABLE_WRITE_READ_BACK = true;
        public const bool DEFAULT_ENABLE_AUTO_RECONNECT = true;
        public const int DEFAULT_AUTO_RECONNECT_INITIAL_DELAY_MILLISECONDS = 1000;
        public const int DEFAULT_AUTO_RECONNECT_MAX_DELAY_MILLISECONDS = 30000;
        public const int DEFAULT_AUTO_RECONNECT_MAX_ATTEMPTS = 10;

        public S7ConnectionConfig(
            string connectionId,
            string host,
            IReadOnlyList<S7DeviceConfig>? devices,
            int port = DEFAULT_PORT,
            byte rack = DEFAULT_RACK,
            byte slot = DEFAULT_SLOT,
            S7ConnectionType connectionType = S7ConnectionType.Pg,
            ushort localTsap = DEFAULT_LOCAL_TSAP,
            TimeSpan? connectTimeout = null,
            TimeSpan? handshakeTimeout = null,
            TimeSpan? requestTimeout = null,
            int requestedPduSize = DEFAULT_PDU_SIZE,
            int highPriorityQueueCapacity = DEFAULT_HIGH_PRIORITY_QUEUE_CAPACITY,
            int normalPriorityQueueCapacity = DEFAULT_NORMAL_PRIORITY_QUEUE_CAPACITY,
            bool enableWriteReadBack = DEFAULT_ENABLE_WRITE_READ_BACK,
            bool enableAutoReconnect = DEFAULT_ENABLE_AUTO_RECONNECT,
            TimeSpan? autoReconnectInitialDelay = null,
            TimeSpan? autoReconnectMaxDelay = null,
            int autoReconnectMaxAttempts = DEFAULT_AUTO_RECONNECT_MAX_ATTEMPTS)
        {
            ConnectionId = connectionId;
            Host = host;
            Devices = devices == null
                ? Array.Empty<S7DeviceConfig>()
                : new List<S7DeviceConfig>(devices).AsReadOnly();
            Port = port;
            Rack = rack;
            Slot = slot;
            ConnectionType = connectionType;
            LocalTsap = localTsap;
            ConnectTimeout = connectTimeout ?? TimeSpan.FromMilliseconds(DEFAULT_CONNECT_TIMEOUT_MILLISECONDS);
            HandshakeTimeout = handshakeTimeout ?? TimeSpan.FromMilliseconds(DEFAULT_HANDSHAKE_TIMEOUT_MILLISECONDS);
            RequestTimeout = requestTimeout ?? TimeSpan.FromMilliseconds(DEFAULT_REQUEST_TIMEOUT_MILLISECONDS);
            RequestedPduSize = requestedPduSize;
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

        public byte Rack { get; }

        public byte Slot { get; }

        public S7ConnectionType ConnectionType { get; }

        public ushort LocalTsap { get; }

        public ushort RemoteTsap => (ushort)(((byte)ConnectionType << 8) | ((Rack & 0x07) << 5) | (Slot & 0x1F));

        public TimeSpan ConnectTimeout { get; }

        public TimeSpan HandshakeTimeout { get; }

        public TimeSpan RequestTimeout { get; }

        public int RequestedPduSize { get; }

        public int HighPriorityQueueCapacity { get; }

        public int NormalPriorityQueueCapacity { get; }

        public bool EnableWriteReadBack { get; }

        public bool EnableAutoReconnect { get; }

        public TimeSpan AutoReconnectInitialDelay { get; }

        public TimeSpan AutoReconnectMaxDelay { get; }

        public int AutoReconnectMaxAttempts { get; }

        public IReadOnlyList<S7DeviceConfig> Devices { get; }

        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();

            if (string.IsNullOrWhiteSpace(ConnectionId))
            {
                errors.Add("ConnectionId 不能为空。");
            }

            if (string.IsNullOrWhiteSpace(Host))
            {
                errors.Add($"ConnectionId={ConnectionId} 的 Host 不能为空。");
            }

            if (Port < 1 || Port > 65535)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 Port={Port} 超出范围 1-65535。");
            }

            if (Rack > 7)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 Rack={Rack} 超出范围 0-7。");
            }

            if (Slot > 31)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 Slot={Slot} 超出范围 0-31。");
            }

            if (!Enum.IsDefined(typeof(S7ConnectionType), ConnectionType))
            {
                errors.Add($"ConnectionId={ConnectionId} 的 ConnectionType={ConnectionType} 无效。");
            }

            if (ConnectTimeout <= TimeSpan.Zero)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 ConnectTimeout 必须大于 0。");
            }

            if (HandshakeTimeout <= TimeSpan.Zero)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 HandshakeTimeout 必须大于 0。");
            }

            if (RequestTimeout <= TimeSpan.Zero)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 RequestTimeout 必须大于 0。");
            }

            if (RequestedPduSize < MIN_PDU_SIZE || RequestedPduSize > MAX_PDU_SIZE)
            {
                errors.Add($"ConnectionId={ConnectionId} 的 RequestedPduSize={RequestedPduSize} 超出范围 {MIN_PDU_SIZE}-{MAX_PDU_SIZE}。");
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

            if (Devices.Count != 1)
            {
                errors.Add($"ConnectionId={ConnectionId} 当前版本必须且只能配置 1 个 S7 设备。");
            }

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
            }

            return errors;
        }
    }
}
