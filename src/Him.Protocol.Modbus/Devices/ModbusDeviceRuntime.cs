using System;
using System.Threading;

namespace Him.Protocol.Modbus
{
    public sealed class ModbusDeviceRuntime
    {
        private readonly object _updateLock = new object();
        private ModbusDeviceSnapshot _snapshot;

        internal ModbusDeviceRuntime(ModbusDeviceConfig config)
        {
            DeviceId = config.DeviceId;
            UnitId = config.UnitId;
            _snapshot = new ModbusDeviceSnapshot(DeviceId, UnitId, ModbusDeviceStatus.Unknown, null, DateTime.UtcNow);
        }

        public string DeviceId { get; }

        public byte UnitId { get; }

        public ModbusDeviceSnapshot Snapshot => Volatile.Read(ref _snapshot);

        internal void ReportSuccess()
        {
            Update(ModbusDeviceStatus.Online, null);
        }

        internal void ReportFailure(ModbusError error)
        {
            var reachable = error.Category == ModbusErrorCategory.Device ||
                            error.Category == ModbusErrorCategory.Verification;
            Update(reachable ? ModbusDeviceStatus.Online : ModbusDeviceStatus.Offline, error);
        }

        internal void MarkOffline(ModbusError error)
        {
            Update(ModbusDeviceStatus.Offline, error);
        }

        private void Update(ModbusDeviceStatus status, ModbusError? error)
        {
            lock (_updateLock)
            {
                _snapshot = new ModbusDeviceSnapshot(DeviceId, UnitId, status, error, DateTime.UtcNow);
            }
        }
    }
}
