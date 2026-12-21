using System.Collections.Generic;

namespace Him.Configuration
{
    public sealed class ProjectJsonConfig
    {
        public int SchemaVersion { get; set; } = 1;

        public List<ConnectionJsonConfig> Connections { get; set; } = new List<ConnectionJsonConfig>();
    }

    public sealed class AutoReconnectJsonConfig
    {
        public bool Enabled { get; set; } = true;

        public int InitialDelayMs { get; set; } = 1000;

        public int MaxDelayMs { get; set; } = 30000;

        public int MaxAttempts { get; set; } = 10;
    }

    public abstract class ConnectionJsonConfig
    {
        public string ConnectionId { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public int ConnectTimeoutMs { get; set; } = 5000;

        public int RequestTimeoutMs { get; set; } = 3000;

        public int HighPriorityQueueCapacity { get; set; } = 64;

        public int NormalPriorityQueueCapacity { get; set; } = 256;

        public bool EnableWriteReadBack { get; set; } = true;

        public AutoReconnectJsonConfig? AutoReconnect { get; set; } = new AutoReconnectJsonConfig();

        public abstract IReadOnlyList<DeviceJsonConfig> GetDevices();
    }

    public sealed class ModbusTcpConnectionJsonConfig : ConnectionJsonConfig
    {
        public string Host { get; set; } = string.Empty;

        public int Port { get; set; } = 502;

        public List<ModbusDeviceJsonConfig> Devices { get; set; } = new List<ModbusDeviceJsonConfig>();

        public override IReadOnlyList<DeviceJsonConfig> GetDevices()
        {
            return Devices;
        }
    }

    public abstract class ModbusSerialConnectionJsonConfig : ConnectionJsonConfig
    {
        public string PortName { get; set; } = string.Empty;

        public int BaudRate { get; set; } = 9600;

        public SerialParityJsonConfig Parity { get; set; } = SerialParityJsonConfig.None;

        public int DataBits { get; set; } = 8;

        public SerialStopBitsJsonConfig StopBits { get; set; } = SerialStopBitsJsonConfig.One;

        public SerialHandshakeJsonConfig Handshake { get; set; } = SerialHandshakeJsonConfig.None;

        public bool RtsEnable { get; set; }

        public int ReadSliceTimeoutMs { get; set; } = 20;

        public int InterFrameSilenceTimeoutMs { get; set; } = 20;

        public int ResidualFrameTimeoutMs { get; set; } = 200;

        public List<ModbusDeviceJsonConfig> Devices { get; set; } = new List<ModbusDeviceJsonConfig>();

        public override IReadOnlyList<DeviceJsonConfig> GetDevices()
        {
            return Devices;
        }
    }

    public sealed class ModbusRtuConnectionJsonConfig : ModbusSerialConnectionJsonConfig
    {
    }

    public sealed class ModbusAsciiConnectionJsonConfig : ModbusSerialConnectionJsonConfig
    {
    }

    public sealed class S7ConnectionJsonConfig : ConnectionJsonConfig
    {
        public string Host { get; set; } = string.Empty;

        public int Port { get; set; } = 102;

        public int Rack { get; set; }

        public int Slot { get; set; } = 1;

        public S7ConnectionTypeJsonConfig ConnectionType { get; set; } = S7ConnectionTypeJsonConfig.Pg;

        public int LocalTsap { get; set; } = 0x0100;

        public int HandshakeTimeoutMs { get; set; } = 5000;

        public int RequestedPduSize { get; set; } = 960;

        public List<S7DeviceJsonConfig> Devices { get; set; } = new List<S7DeviceJsonConfig>();

        public override IReadOnlyList<DeviceJsonConfig> GetDevices()
        {
            return Devices;
        }
    }

    public abstract class DeviceJsonConfig
    {
        public string DeviceId { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public DeviceHealthJsonConfig Health { get; set; } = new DeviceHealthJsonConfig();

        public List<PointJsonConfig> Points { get; set; } = new List<PointJsonConfig>();
    }

    public sealed class DeviceHealthJsonConfig
    {
        public int RetryCount { get; set; } = 1;

        public int OfflineThreshold { get; set; } = 3;

        public int OfflineProbeIntervalMs { get; set; } = 10000;
    }

    public sealed class ModbusDeviceJsonConfig : DeviceJsonConfig
    {
        public int UnitId { get; set; } = 1;
    }

    public sealed class S7DeviceJsonConfig : DeviceJsonConfig
    {
    }

    public sealed class AcquisitionJsonConfig
    {
        public int IntervalMs { get; set; } = 1000;
    }

    public sealed class AlarmJsonConfig
    {
        public bool Enabled { get; set; }

        public bool LatchUntilAcknowledged { get; set; } = true;

        public double Deadband { get; set; }

        public int DelayMs { get; set; }

        public AlarmThresholdsJsonConfig Thresholds { get; set; } = new AlarmThresholdsJsonConfig();
    }

    public sealed class AlarmThresholdsJsonConfig
    {
        public AlarmThresholdJsonConfig? LowLow { get; set; }

        public AlarmThresholdJsonConfig? Low { get; set; }

        public AlarmThresholdJsonConfig? High { get; set; }

        public AlarmThresholdJsonConfig? HighHigh { get; set; }
    }

    public sealed class AlarmThresholdJsonConfig
    {
        public double? Value { get; set; }

        public AlarmLevelJsonConfig Level { get; set; } = AlarmLevelJsonConfig.Medium;
    }

    public abstract class PointJsonConfig
    {
        public string PointId { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public string Unit { get; set; } = string.Empty;

        public PointAccessJsonConfig Access { get; set; } = PointAccessJsonConfig.ReadOnly;

        public PointDataTypeJsonConfig DataType { get; set; } = PointDataTypeJsonConfig.UInt16;

        public int Length { get; set; }

        public PointByteOrderJsonConfig ByteOrder { get; set; } = PointByteOrderJsonConfig.BigEndian;

        public AcquisitionJsonConfig? Acquisition { get; set; } = new AcquisitionJsonConfig();

        public PointHistoryJsonConfig? History { get; set; } = new PointHistoryJsonConfig();

        public AlarmJsonConfig? Alarm { get; set; } = new AlarmJsonConfig();
    }

    public sealed class ModbusPointJsonConfig : PointJsonConfig
    {
        public ModbusRegisterTypeJsonConfig RegisterType { get; set; } = ModbusRegisterTypeJsonConfig.HoldingRegister;

        public int Address { get; set; }
    }

    public sealed class S7PointJsonConfig : PointJsonConfig
    {
        public S7AreaJsonConfig Area { get; set; } = S7AreaJsonConfig.DataBlock;

        public int DbNumber { get; set; } = 1;

        public int ByteOffset { get; set; }

        public int BitOffset { get; set; }
    }
}
