using System;

namespace Him.Protocol.Modbus
{
    public readonly struct ModbusError
    {
        private readonly string? _message;

        private ModbusError(ModbusErrorCategory category, byte detailCode, string message)
        {
            Category = category;
            DetailCode = detailCode;
            _message = message;
        }

        public ModbusErrorCategory Category { get; }

        public byte DetailCode { get; }

        public string Message => _message ?? string.Empty;

        public bool HasError => Category != ModbusErrorCategory.None;

        // 二级错误码只在对应 Category 下读取。
        public ModbusConnectionError ConnectionError => (ModbusConnectionError)DetailCode;

        public ModbusDeviceError DeviceError => (ModbusDeviceError)DetailCode;

        public ModbusRequestError RequestError => (ModbusRequestError)DetailCode;

        public ModbusVerificationError VerificationError => (ModbusVerificationError)DetailCode;

        public static ModbusError Connection(ModbusConnectionError code, string message)
        {
            return new ModbusError(ModbusErrorCategory.Connection, (byte)code, message);
        }

        public static ModbusError Device(ModbusDeviceError code, string message)
        {
            return new ModbusError(ModbusErrorCategory.Device, (byte)code, message);
        }

        public static ModbusError Request(ModbusRequestError code, string message)
        {
            return new ModbusError(ModbusErrorCategory.Request, (byte)code, message);
        }

        public static ModbusError Cancelled(string message)
        {
            return new ModbusError(ModbusErrorCategory.Cancelled, 0, message);
        }

        public static ModbusError Busy(string message)
        {
            return new ModbusError(ModbusErrorCategory.Busy, 0, message);
        }

        public static ModbusError Verification(ModbusVerificationError code, string message)
        {
            return new ModbusError(ModbusErrorCategory.Verification, (byte)code, message);
        }

        public override string ToString()
        {
            return $"{Category}({DetailCode}): {Message}";
        }
    }
}
