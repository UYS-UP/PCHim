using Him.Modbus.Protocol;

namespace Him.Modbus.Runtime
{
    public sealed class ModbusTransactionRequest
    {
        internal ModbusTransactionRequest(ModbusDeviceRuntime device, ModbusRequest request)
        {
            Device = device;
            Request = request;
        }

        internal ModbusDeviceRuntime Device { get; }

        internal ModbusRequest Request { get; }
    }
}
