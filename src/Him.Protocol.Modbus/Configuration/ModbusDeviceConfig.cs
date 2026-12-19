using System.Collections.Generic;

namespace Him.Protocol.Modbus
{
    public sealed class ModbusDeviceConfig
    {
        public const byte MIN_UNIT_ID = 1;
        public const byte MAX_UNIT_ID = 247;

        public ModbusDeviceConfig(string deviceId, byte unitId)
        {
            DeviceId = deviceId;
            UnitId = unitId;
        }

        public string DeviceId { get; }

        public byte UnitId { get; }

        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(DeviceId))
            {
                errors.Add("DeviceId 不能为空。");
            }

            if (UnitId < MIN_UNIT_ID || UnitId > MAX_UNIT_ID)
            {
                errors.Add($"DeviceId={DeviceId} 的 UnitId={UnitId} 超出范围 {MIN_UNIT_ID}-{MAX_UNIT_ID}。");
            }

            return errors;
        }
    }
}
