using System;

namespace Him.Protocol.Modbus.Protocol
{
    internal static class ModbusSerialChecksum
    {
        public static ushort ComputeCrc16(ReadOnlySpan<byte> data)
        {
            ushort crc = 0xFFFF;
            for (var i = 0; i < data.Length; i++)
            {
                crc ^= data[i];
                for (var bit = 0; bit < 8; bit++)
                {
                    if ((crc & 0x0001) != 0)
                    {
                        crc = (ushort)((crc >> 1) ^ 0xA001);
                    }
                    else
                    {
                        crc >>= 1;
                    }
                }
            }

            return crc;
        }

        public static byte ComputeLrc(ReadOnlySpan<byte> data)
        {
            var sum = 0;
            for (var i = 0; i < data.Length; i++)
            {
                sum += data[i];
            }

            return (byte)((256 - (sum & 0xFF)) & 0xFF);
        }

        public static bool CheckRtuCrc(ReadOnlySpan<byte> frame)
        {
            if (frame.Length < 4)
            {
                return false;
            }

            var crc = ComputeCrc16(frame.Slice(0, frame.Length - 2));
            var expected = (ushort)(frame[frame.Length - 2] | (frame[frame.Length - 1] << 8));
            return crc == expected;
        }

        public static bool CheckAsciiLrc(ReadOnlySpan<byte> bytesIncludingLrc)
        {
            var sum = 0;
            for (var i = 0; i < bytesIncludingLrc.Length; i++)
            {
                sum += bytesIncludingLrc[i];
            }

            return (sum & 0xFF) == 0;
        }
    }
}
