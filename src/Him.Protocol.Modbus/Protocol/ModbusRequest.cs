using System;

namespace Him.Protocol.Modbus.Protocol
{
    internal sealed class ModbusRequest
    {
        public ModbusRequest(byte[] pdu)
        {
            if (pdu == null || pdu.Length == 0)
            {
                throw new ArgumentException("Modbus PDU 不能为空。", nameof(pdu));
            }

            Pdu = pdu;
            FunctionCode = pdu[0];
            IsWrite = ModbusPduCodec.IsWriteFunction(FunctionCode);
        }

        public byte FunctionCode { get; }

        public byte[] Pdu { get; }

        public bool IsWrite { get; }
    }
}
