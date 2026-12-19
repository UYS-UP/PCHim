using Him.Core.Buffers;

namespace Him.Protocol.Modbus.Protocol
{
    internal static class ModbusTcpCodec
    {
        public const int MBAP_HEADER_LENGTH = 7;
        public const int MIN_MBAP_LENGTH_FIELD = 3;
        public const int MAX_MBAP_LENGTH_FIELD = 254;

        public static byte[] BuildRequestAdu(ushort transactionId, byte unitId, byte[] pdu)
        {
            var buffer = new ByteBuffer(MBAP_HEADER_LENGTH + pdu.Length);
            buffer.WriteUInt16BigEndian(transactionId);
            buffer.WriteUInt16BigEndian(0);
            buffer.WriteUInt16BigEndian((ushort)(pdu.Length + 1));
            buffer.WriteByte(unitId);
            buffer.Write(pdu);
            return buffer.ToArray();
        }
    }
}
