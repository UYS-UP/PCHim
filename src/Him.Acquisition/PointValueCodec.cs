using System;
using System.Text;
using Him.Core.Points;

namespace Him.Acquisition
{
    internal static class PointValueCodec
    {
        public static PointValue DecodeModbusBits(ModbusAcquisitionPoint point, bool[] bits, int groupStartAddress)
        {
            var index = point.Address - groupStartAddress;
            if (index < 0 || index >= bits.Length)
            {
                throw new InvalidOperationException("Modbus 位点位超出采集范围。");
            }

            return PointValue.FromBoolean(bits[index]);
        }

        public static PointValue DecodeModbusRegisters(
            ModbusAcquisitionPoint point,
            ushort[] registers,
            int groupStartAddress)
        {
            var registerCount = point.Quantity;
            var registerOffset = point.Address - groupStartAddress;
            if (registerOffset < 0 || registerOffset + registerCount > registers.Length)
            {
                throw new InvalidOperationException("Modbus 寄存器点位超出采集范围。");
            }

            var wire = new byte[registerCount * 2];
            for (var i = 0; i < registerCount; i++)
            {
                var value = registers[registerOffset + i];
                wire[i * 2] = (byte)(value >> 8);
                wire[i * 2 + 1] = (byte)value;
            }

            return Decode(point.DataType, wire, point.ByteOrder, point.Length);
        }

        public static PointValue DecodeS7(S7AcquisitionPoint point, byte[] raw)
        {
            if (raw == null || raw.Length == 0)
            {
                throw new InvalidOperationException("S7 采样原始数据为空。");
            }

            if (point.DataType == PointValueKind.Bool)
            {
                if (point.BitOffset < 0 || point.BitOffset > 7)
                {
                    throw new InvalidOperationException("S7 位偏移无效。");
                }

                return PointValue.FromBoolean(((raw[0] >> point.BitOffset) & 0x01) != 0);
            }

            if (point.DataType == PointValueKind.String)
            {
                if (raw.Length < 2)
                {
                    throw new InvalidOperationException("S7 String 数据长度不足。");
                }

                var actualLength = Math.Min((int)raw[1], point.Length);
                if (2 + actualLength > raw.Length)
                {
                    throw new InvalidOperationException("S7 String 实际长度超出数据范围。");
                }

                return PointValue.FromString(Encoding.ASCII.GetString(raw, 2, actualLength));
            }

            if (raw.Length < point.ByteLength)
            {
                throw new InvalidOperationException("S7 数据长度不足。");
            }

            if (point.DataType == PointValueKind.Bytes)
            {
                var bytes = new byte[point.Length];
                Array.Copy(raw, bytes, point.Length);
                return PointValue.FromBytes(bytes);
            }

            var wire = new byte[point.ByteLength];
            Array.Copy(raw, wire, wire.Length);
            return Decode(point.DataType, wire, point.ByteOrder, point.Length);
        }

        public static PointValue Decode(PointValueKind dataType, byte[] wireBytes, PointByteOrder byteOrder, int configuredLength)
        {
            if (dataType == PointValueKind.Bytes)
            {
                var bytes = new byte[configuredLength];
                Array.Copy(wireBytes, bytes, Math.Min(configuredLength, wireBytes.Length));
                return PointValue.FromBytes(bytes);
            }

            if (dataType == PointValueKind.String)
            {
                var length = Math.Min(configuredLength, wireBytes.Length);
                return PointValue.FromString(Encoding.ASCII.GetString(wireBytes, 0, length));
            }

            if (dataType == PointValueKind.Bool)
            {
                return PointValue.FromBoolean(wireBytes.Length > 0 && wireBytes[0] != 0);
            }

            var canonical = TransformByteOrder(wireBytes, byteOrder);
            switch (dataType)
            {
                case PointValueKind.Int16:
                    EnsureLength(canonical, 2);
                    return PointValue.FromInt16(unchecked((short)ReadUInt16BigEndian(canonical, 0)));
                case PointValueKind.UInt16:
                    EnsureLength(canonical, 2);
                    return PointValue.FromUInt16(ReadUInt16BigEndian(canonical, 0));
                case PointValueKind.Int32:
                    EnsureLength(canonical, 4);
                    return PointValue.FromInt32(unchecked((int)ReadUInt32BigEndian(canonical, 0)));
                case PointValueKind.UInt32:
                    EnsureLength(canonical, 4);
                    return PointValue.FromUInt32(ReadUInt32BigEndian(canonical, 0));
                case PointValueKind.Int64:
                    EnsureLength(canonical, 8);
                    return PointValue.FromInt64(unchecked((long)ReadUInt64BigEndian(canonical, 0)));
                case PointValueKind.UInt64:
                    EnsureLength(canonical, 8);
                    return PointValue.FromUInt64(ReadUInt64BigEndian(canonical, 0));
                case PointValueKind.Float32:
                    EnsureLength(canonical, 4);
                    return PointValue.FromSingle(BitConverter.Int32BitsToSingle(unchecked((int)ReadUInt32BigEndian(canonical, 0))));
                case PointValueKind.Float64:
                    EnsureLength(canonical, 8);
                    return PointValue.FromDouble(BitConverter.Int64BitsToDouble(unchecked((long)ReadUInt64BigEndian(canonical, 0))));
                default:
                    throw new InvalidOperationException($"不支持的数据类型 {dataType}。");
            }
        }

        public static byte[] TransformByteOrder(byte[] wireBytes, PointByteOrder byteOrder)
        {
            var length = wireBytes.Length;
            var result = new byte[length];
            switch (byteOrder)
            {
                case PointByteOrder.BigEndian:
                    Array.Copy(wireBytes, result, length);
                    break;
                case PointByteOrder.LittleEndian:
                    for (var i = 0; i < length; i++)
                    {
                        result[i] = wireBytes[length - 1 - i];
                    }

                    break;
                case PointByteOrder.BigEndianWordSwap:
                    for (var word = 0; word < length / 2; word++)
                    {
                        var sourceWord = length / 2 - 1 - word;
                        result[word * 2] = wireBytes[sourceWord * 2];
                        result[word * 2 + 1] = wireBytes[sourceWord * 2 + 1];
                    }

                    if ((length & 1) != 0)
                    {
                        result[length - 1] = wireBytes[length - 1];
                    }

                    break;
                case PointByteOrder.LittleEndianByteSwap:
                    for (var word = 0; word < length / 2; word++)
                    {
                        result[word * 2] = wireBytes[word * 2 + 1];
                        result[word * 2 + 1] = wireBytes[word * 2];
                    }

                    if ((length & 1) != 0)
                    {
                        result[length - 1] = wireBytes[length - 1];
                    }

                    break;
                default:
                    Array.Copy(wireBytes, result, length);
                    break;
            }

            return result;
        }

        private static ushort ReadUInt16BigEndian(byte[] data, int offset)
        {
            return (ushort)((data[offset] << 8) | data[offset + 1]);
        }

        private static uint ReadUInt32BigEndian(byte[] data, int offset)
        {
            return ((uint)data[offset] << 24) |
                   ((uint)data[offset + 1] << 16) |
                   ((uint)data[offset + 2] << 8) |
                   data[offset + 3];
        }

        private static ulong ReadUInt64BigEndian(byte[] data, int offset)
        {
            ulong value = 0;
            for (var i = 0; i < 8; i++)
            {
                value = (value << 8) | data[offset + i];
            }

            return value;
        }

        private static void EnsureLength(byte[] data, int expected)
        {
            if (data.Length < expected)
            {
                throw new InvalidOperationException($"字节长度={data.Length} 小于所需长度={expected}。");
            }
        }
    }
}
