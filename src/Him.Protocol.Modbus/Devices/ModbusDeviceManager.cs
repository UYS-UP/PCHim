using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Him.Protocol.Modbus
{
    public sealed class ModbusDeviceManager
    {
        private readonly Dictionary<string, ModbusDeviceRuntime> _byId;
        private readonly ReadOnlyCollection<ModbusDeviceRuntime> _devices;

        internal ModbusDeviceManager(IEnumerable<ModbusDeviceConfig> configs)
        {
            var runtimes = new List<ModbusDeviceRuntime>();
            _byId = new Dictionary<string, ModbusDeviceRuntime>(StringComparer.Ordinal);

            foreach (var config in configs)
            {
                var runtime = new ModbusDeviceRuntime(config);
                if (_byId.ContainsKey(config.DeviceId))
                {
                    throw new ArgumentException($"存在重复的 DeviceId={config.DeviceId}。", nameof(configs));
                }

                _byId.Add(config.DeviceId, runtime);
                runtimes.Add(runtime);
            }

            _devices = runtimes.AsReadOnly();
        }

        public IReadOnlyList<ModbusDeviceRuntime> GetDevices()
        {
            return _devices;
        }

        public bool TryGet(string deviceId, out ModbusDeviceRuntime device)
        {
            if (deviceId != null && _byId.TryGetValue(deviceId, out var runtime))
            {
                device = runtime;
                return true;
            }

            device = null!;
            return false;
        }

        internal void MarkAllOffline(ModbusError error)
        {
            foreach (var device in _devices)
            {
                device.MarkOffline(error);
            }
        }
    }
}
