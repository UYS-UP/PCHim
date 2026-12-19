using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Him.Core.Points;

namespace Him.Application.Monitoring
{
    public static class PointWriteCodec
    {
        public static bool TryParse(
            MonitoringPointDefinition definition,
            string? text,
            out PointValue value,
            out string error)
        {
            value = PointValue.Empty;
            error = string.Empty;
            var input = text?.Trim() ?? string.Empty;
            if (!definition.CanWrite)
            {
                error = "该点位为只读或不支持写入。";
                return false;
            }

            if (definition.DataType == PointValueKind.Bool)
            {
                if (bool.TryParse(input, out var boolValue))
                {
                    value = PointValue.FromBoolean(boolValue);
                    return true;
                }

                if (input == "1" || string.Equals(input, "on", StringComparison.OrdinalIgnoreCase) ||
                    input == "开")
                {
                    value = PointValue.FromBoolean(true);
                    return true;
                }

                if (input == "0" || string.Equals(input, "off", StringComparison.OrdinalIgnoreCase) ||
                    input == "关")
                {
                    value = PointValue.FromBoolean(false);
                    return true;
                }

                error = "Bool 点位请输入 true/false、1/0、on/off 或开/关。";
                return false;
            }

            if (definition.DataType == PointValueKind.String)
            {
                if (input.Length > definition.Length)
                {
                    error = $"字符串长度 {input.Length} 超过配置长度 {definition.Length}。";
                    return false;
                }

                value = PointValue.FromString(input);
                return true;
            }

            if (definition.DataType == PointValueKind.Bytes)
            {
                var bytes = ParseHexBytes(input, out error);
                if (bytes == null)
                {
                    return false;
                }

                if (bytes.Length > definition.Length)
                {
                    error = $"字节数 {bytes.Length} 超过配置长度 {definition.Length}。";
                    return false;
                }

                value = PointValue.FromBytes(bytes);
                return true;
            }

            switch (definition.DataType)
            {
                case PointValueKind.Int16:
                    if (short.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i16))
                    {
                        value = PointValue.FromInt16(i16);
                        return true;
                    }
                    break;
                case PointValueKind.UInt16:
                    if (ushort.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var u16))
                    {
                        value = PointValue.FromUInt16(u16);
                        return true;
                    }
                    break;
                case PointValueKind.Int32:
                    if (int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i32))
                    {
                        value = PointValue.FromInt32(i32);
                        return true;
                    }
                    break;
                case PointValueKind.UInt32:
                    if (uint.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var u32))
                    {
                        value = PointValue.FromUInt32(u32);
                        return true;
                    }
                    break;
                case PointValueKind.Int64:
                    if (long.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i64))
                    {
                        value = PointValue.FromInt64(i64);
                        return true;
                    }
                    break;
                case PointValueKind.UInt64:
                    if (ulong.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var u64))
                    {
                        value = PointValue.FromUInt64(u64);
                        return true;
                    }
                    break;
                case PointValueKind.Float32:
                    if (float.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out var f32) &&
                        !float.IsNaN(f32) && !float.IsInfinity(f32))
                    {
                        value = PointValue.FromSingle(f32);
                        return true;
                    }
                    break;
                case PointValueKind.Float64:
                    if (double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out var f64) &&
                        !double.IsNaN(f64) && !double.IsInfinity(f64))
                    {
                        value = PointValue.FromDouble(f64);
                        return true;
                    }
                    break;
            }

            error = $"输入值“{input}”不是有效的 {definition.DataTypeText}。";
            return false;
        }

        public static byte[] EncodeCanonical(PointValue value, PointValueKind dataType, int length)
        {
            switch (dataType)
            {
                case PointValueKind.Bool:
                    return new[] { value.GetBoolean() ? (byte)1 : (byte)0 };
                case PointValueKind.Int16:
                {
                    var bytes = new byte[2];
                    WriteUInt16(bytes, 0, unchecked((ushort)value.GetInt16()));
                    return bytes;
                }
                case PointValueKind.UInt16:
                {
                    var bytes = new byte[2];
                    WriteUInt16(bytes, 0, value.GetUInt16());
                    return bytes;
                }
                case PointValueKind.Int32:
                {
                    var bytes = new byte[4];
                    WriteUInt32(bytes, 0, unchecked((uint)value.GetInt32()));
                    return bytes;
                }
                case PointValueKind.UInt32:
                {
                    var bytes = new byte[4];
                    WriteUInt32(bytes, 0, value.GetUInt32());
                    return bytes;
                }
                case PointValueKind.Int64:
                {
                    var bytes = new byte[8];
                    WriteUInt64(bytes, 0, unchecked((ulong)value.GetInt64()));
                    return bytes;
                }
                case PointValueKind.UInt64:
                {
                    var bytes = new byte[8];
                    WriteUInt64(bytes, 0, value.GetUInt64());
                    return bytes;
                }
                case PointValueKind.Float32:
                {
                    var bytes = new byte[4];
                    WriteUInt32(bytes, 0, unchecked((uint)BitConverter.SingleToInt32Bits(value.GetSingle())));
                    return bytes;
                }
                case PointValueKind.Float64:
                {
                    var bytes = new byte[8];
                    WriteUInt64(bytes, 0, unchecked((ulong)BitConverter.DoubleToInt64Bits(value.GetDouble())));
                    return bytes;
                }
                case PointValueKind.String:
                {
                    var targetLength = length > 0 ? length : 1;
                    var bytes = new byte[targetLength];
                    var text = Encoding.ASCII.GetBytes(value.GetString());
                    Array.Copy(text, bytes, Math.Min(text.Length, bytes.Length));
                    return bytes;
                }
                case PointValueKind.Bytes:
                {
                    var targetLength = length > 0 ? length : 1;
                    var bytes = new byte[targetLength];
                    var source = value.GetBytes().ToArray();
                    Array.Copy(source, bytes, Math.Min(source.Length, bytes.Length));
                    return bytes;
                }
                default:
                    throw new InvalidOperationException($"不支持的数据类型 {dataType}。");
            }
        }

        public static byte[] TransformByteOrder(byte[] bytes, PointByteOrder byteOrder)
        {
            var length = bytes.Length;
            var result = new byte[length];
            switch (byteOrder)
            {
                case PointByteOrder.LittleEndian:
                    for (var i = 0; i < length; i++)
                    {
                        result[i] = bytes[length - 1 - i];
                    }

                    break;
                case PointByteOrder.BigEndianWordSwap:
                    for (var word = 0; word < length / 2; word++)
                    {
                        var sourceWord = length / 2 - 1 - word;
                        result[word * 2] = bytes[sourceWord * 2];
                        result[word * 2 + 1] = bytes[sourceWord * 2 + 1];
                    }

                    if ((length & 1) != 0)
                    {
                        result[length - 1] = bytes[length - 1];
                    }

                    break;
                case PointByteOrder.LittleEndianByteSwap:
                    for (var word = 0; word < length / 2; word++)
                    {
                        result[word * 2] = bytes[word * 2 + 1];
                        result[word * 2 + 1] = bytes[word * 2];
                    }

                    if ((length & 1) != 0)
                    {
                        result[length - 1] = bytes[length - 1];
                    }

                    break;
                default:
                    Array.Copy(bytes, result, length);
                    break;
            }

            return result;
        }

        public static ushort[] ToRegisters(byte[] wireBytes)
        {
            if ((wireBytes.Length & 1) != 0)
            {
                throw new ArgumentException("寄存器字节长度必须为偶数。", nameof(wireBytes));
            }

            var registers = new ushort[wireBytes.Length / 2];
            for (var i = 0; i < registers.Length; i++)
            {
                registers[i] = (ushort)((wireBytes[i * 2] << 8) | wireBytes[i * 2 + 1]);
            }

            return registers;
        }

        public static byte[] EncodeS7String(string text, int maxLength)
        {
            var actual = Math.Min(text?.Length ?? 0, maxLength);
            var data = new byte[maxLength + 2];
            data[0] = (byte)maxLength;
            data[1] = (byte)actual;
            if (actual > 0)
            {
                var bytes = Encoding.ASCII.GetBytes(text!.Substring(0, actual));
                Array.Copy(bytes, 0, data, 2, Math.Min(bytes.Length, actual));
            }

            return data;
        }

        private static byte[]? ParseHexBytes(string input, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(input))
            {
                return Array.Empty<byte>();
            }

            var tokens = input.Replace("-", " ").Replace(",", " ").Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var bytes = new List<byte>(tokens.Length);
            foreach (var token in tokens)
            {
                if (!byte.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
                {
                    error = $"字节输入“{token}”不是有效的十六进制数（示例：01 0A FF）。";
                    return null;
                }

                bytes.Add(value);
            }

            return bytes.ToArray();
        }

        private static void WriteUInt16(byte[] buffer, int offset, ushort value)
        {
            buffer[offset] = (byte)(value >> 8);
            buffer[offset + 1] = (byte)value;
        }

        private static void WriteUInt32(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }

        private static void WriteUInt64(byte[] buffer, int offset, ulong value)
        {
            for (var i = 0; i < 8; i++)
            {
                buffer[offset + i] = (byte)(value >> (56 - i * 8));
            }
        }
    }
}
