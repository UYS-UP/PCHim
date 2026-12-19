using System;

namespace Him.Protocol.Modbus
{
    public enum ModbusDeviceStatus : byte
    {
        Unknown = 0,
        Online = 1,
        Offline = 2
    }

    public sealed class ModbusDeviceSnapshot
    {
        public ModbusDeviceSnapshot(
            string deviceId,
            byte unitId,
            ModbusDeviceStatus status,
            ModbusError? lastError,
            DateTime lastUpdatedUtc)
        {
            DeviceId = deviceId;
            UnitId = unitId;
            Status = status;
            LastError = lastError;
            LastUpdatedUtc = lastUpdatedUtc;
        }

        public string DeviceId { get; }

        public byte UnitId { get; }

        public ModbusDeviceStatus Status { get; }

        public ModbusError? LastError { get; }

        public DateTime LastUpdatedUtc { get; }
    }
}
