using System;

namespace Him.Protocol.Modbus
{
    public readonly struct ModbusResult
    {
        private ModbusResult(bool isSuccess, ModbusError error)
        {
            IsSuccess = isSuccess;
            Error = error;
        }

        public bool IsSuccess { get; }

        public ModbusError Error { get; }

        public static ModbusResult Ok()
        {
            return new ModbusResult(true, default);
        }

        public static ModbusResult Fail(ModbusError error)
        {
            return new ModbusResult(false, error);
        }
    }

    public readonly struct ModbusResult<T>
    {
        private readonly T _value;

        private ModbusResult(bool isSuccess, T value, ModbusError error)
        {
            IsSuccess = isSuccess;
            _value = value;
            Error = error;
        }

        public bool IsSuccess { get; }

        public ModbusError Error { get; }

        public T Value => IsSuccess ? _value : throw new InvalidOperationException("请求失败时不能读取 Value。");

        public static ModbusResult<T> Ok(T value)
        {
            return new ModbusResult<T>(true, value, default);
        }

        public static ModbusResult<T> Fail(ModbusError error)
        {
            return new ModbusResult<T>(false, default!, error);
        }
    }
}
