using System;
using System.Threading;

namespace Him.Modbus
{
    public sealed class ModbusDeviceRuntime
    {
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
            var snapshot = new ModbusDeviceSnapshot(DeviceId, UnitId, status, error, DateTime.UtcNow);
            Interlocked.Exchange(ref _snapshot, snapshot);
        }
    }
}
