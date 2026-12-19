using System;
using System.Collections.Generic;
using Him.Core.Buffers;

namespace Him.Protocol.Modbus.Protocol
{
    internal enum WriteReadBackResult : byte
    {
        Matched = 0,
        Mismatch = 1,
        InvalidResponse = 2
    }

    internal static class ModbusTcpCodec
    {
        public const byte FUNCTION_READ_COILS = 0x01;
        public const byte FUNCTION_READ_DISCRETE_INPUTS = 0x02;
        public const byte FUNCTION_READ_HOLDING_REGISTERS = 0x03;
        public const byte FUNCTION_READ_INPUT_REGISTERS = 0x04;
        public const byte FUNCTION_WRITE_SINGLE_COIL = 0x05;
        public const byte FUNCTION_WRITE_SINGLE_REGISTER = 0x06;
        public const byte FUNCTION_WRITE_MULTIPLE_COILS = 0x0F;
        public const byte FUNCTION_WRITE_MULTIPLE_REGISTERS = 0x10;

        public const int MBAP_HEADER_LENGTH = 7;
        public const int MIN_MBAP_LENGTH_FIELD = 3;
        public const int MAX_MBAP_LENGTH_FIELD = 254;

        public static bool IsWriteFunction(byte functionCode)
        {
            return functionCode == FUNCTION_WRITE_SINGLE_COIL ||
                   functionCode == FUNCTION_WRITE_SINGLE_REGISTER ||
                   functionCode == FUNCTION_WRITE_MULTIPLE_COILS ||
                   functionCode == FUNCTION_WRITE_MULTIPLE_REGISTERS;
        }

        public static bool IsCoilFunction(byte functionCode)
        {
            return functionCode == FUNCTION_READ_COILS ||
                   functionCode == FUNCTION_READ_DISCRETE_INPUTS ||
                   functionCode == FUNCTION_WRITE_SINGLE_COIL ||
                   functionCode == FUNCTION_WRITE_MULTIPLE_COILS;
        }

        public static byte[] BuildReadRequestPdu(byte functionCode, ushort startAddress, ushort quantity)
        {
            var buffer = new ByteBuffer(5);
            buffer.WriteByte(functionCode);
            buffer.WriteUInt16BigEndian(startAddress);
            buffer.WriteUInt16BigEndian(quantity);
            return buffer.ToArray();
        }

        public static byte[] BuildWriteSingleCoilPdu(ushort address, bool value)
        {
            var buffer = new ByteBuffer(5);
            buffer.WriteByte(FUNCTION_WRITE_SINGLE_COIL);
            buffer.WriteUInt16BigEndian(address);
            buffer.WriteUInt16BigEndian(value ? (ushort)0xFF00 : (ushort)0x0000);
            return buffer.ToArray();
        }

        public static byte[] BuildWriteSingleRegisterPdu(ushort address, ushort value)
        {
            var buffer = new ByteBuffer(5);
            buffer.WriteByte(FUNCTION_WRITE_SINGLE_REGISTER);
            buffer.WriteUInt16BigEndian(address);
            buffer.WriteUInt16BigEndian(value);
            return buffer.ToArray();
        }

        public static byte[] BuildWriteMultipleCoilsPdu(ushort startAddress, IReadOnlyList<bool> values)
        {
            var byteCount = (values.Count + 7) / 8;
            var data = new byte[byteCount];
            for (var i = 0; i < values.Count; i++)
            {
                if (values[i])
                {
                    data[i / 8] |= (byte)(1 << (i % 8));
                }
            }

            var buffer = new ByteBuffer(6 + byteCount);
            buffer.WriteByte(FUNCTION_WRITE_MULTIPLE_COILS);
            buffer.WriteUInt16BigEndian(startAddress);
            buffer.WriteUInt16BigEndian((ushort)values.Count);
            buffer.WriteByte((byte)byteCount);
            buffer.Write(data);
            return buffer.ToArray();
        }

        public static byte[] BuildWriteMultipleRegistersPdu(ushort startAddress, IReadOnlyList<ushort> values)
        {
            var byteCount = values.Count * 2;
            var buffer = new ByteBuffer(6 + byteCount);
            buffer.WriteByte(FUNCTION_WRITE_MULTIPLE_REGISTERS);
            buffer.WriteUInt16BigEndian(startAddress);
            buffer.WriteUInt16BigEndian((ushort)values.Count);
            buffer.WriteByte((byte)byteCount);

            for (var i = 0; i < values.Count; i++)
            {
                buffer.WriteUInt16BigEndian(values[i]);
            }

            return buffer.ToArray();
        }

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

        public static ushort ReadUInt16BigEndian(ReadOnlySpan<byte> buffer, int offset)
        {
            return (ushort)((buffer[offset] << 8) | buffer[offset + 1]);
        }

        public static ModbusDeviceError MapDeviceException(byte exceptionCode)
        {
            switch (exceptionCode)
            {
                case 1:
                    return ModbusDeviceError.IllegalFunction;
                case 2:
                    return ModbusDeviceError.IllegalDataAddress;
                case 3:
                    return ModbusDeviceError.IllegalDataValue;
                case 4:
                    return ModbusDeviceError.ServerDeviceFailure;
                case 5:
                    return ModbusDeviceError.Acknowledge;
                case 6:
                    return ModbusDeviceError.ServerDeviceBusy;
                case 8:
                    return ModbusDeviceError.MemoryParityError;
                case 10:
                    return ModbusDeviceError.GatewayPathUnavailable;
                case 11:
                    return ModbusDeviceError.GatewayTargetDeviceFailedToRespond;
                default:
                    return ModbusDeviceError.Unknown;
            }
        }

        public static bool ValidateNormalResponse(byte[] requestPdu, byte[] responsePdu)
        {
            if (responsePdu.Length < 2 || requestPdu.Length < 5 || responsePdu[0] != requestPdu[0])
            {
                return false;
            }

            switch (requestPdu[0])
            {
                case FUNCTION_READ_COILS:
                case FUNCTION_READ_DISCRETE_INPUTS:
                {
                    var quantity = ReadUInt16BigEndian(requestPdu, 3);
                    var expectedBytes = (quantity + 7) / 8;
                    return responsePdu.Length == 2 + expectedBytes && responsePdu[1] == expectedBytes;
                }
                case FUNCTION_READ_HOLDING_REGISTERS:
                case FUNCTION_READ_INPUT_REGISTERS:
                {
                    var quantity = ReadUInt16BigEndian(requestPdu, 3);
                    var expectedBytes = quantity * 2;
                    return responsePdu.Length == 2 + expectedBytes && responsePdu[1] == expectedBytes;
                }
                case FUNCTION_WRITE_SINGLE_COIL:
                case FUNCTION_WRITE_SINGLE_REGISTER:
                    return responsePdu.Length == requestPdu.Length && BytesEqual(responsePdu, requestPdu);
                case FUNCTION_WRITE_MULTIPLE_COILS:
                case FUNCTION_WRITE_MULTIPLE_REGISTERS:
                    return responsePdu.Length == 5 &&
                           responsePdu[0] == requestPdu[0] &&
                           responsePdu[1] == requestPdu[1] &&
                           responsePdu[2] == requestPdu[2] &&
                           responsePdu[3] == requestPdu[3] &&
                           responsePdu[4] == requestPdu[4];
                default:
                    return false;
            }
        }

        public static byte[] BuildReadBackRequestPdu(byte[] writeRequestPdu)
        {
            var functionCode = writeRequestPdu[0];
            ushort startAddress;
            ushort quantity;

            switch (functionCode)
            {
                case FUNCTION_WRITE_SINGLE_COIL:
                case FUNCTION_WRITE_SINGLE_REGISTER:
                    startAddress = ReadUInt16BigEndian(writeRequestPdu, 1);
                    quantity = 1;
                    break;
                case FUNCTION_WRITE_MULTIPLE_COILS:
                case FUNCTION_WRITE_MULTIPLE_REGISTERS:
                    startAddress = ReadUInt16BigEndian(writeRequestPdu, 1);
                    quantity = ReadUInt16BigEndian(writeRequestPdu, 3);
                    break;
                default:
                    throw new ArgumentException("不是写功能码。", nameof(writeRequestPdu));
            }

            var readFunctionCode = IsCoilFunction(functionCode)
                ? FUNCTION_READ_COILS
                : FUNCTION_READ_HOLDING_REGISTERS;
            return BuildReadRequestPdu(readFunctionCode, startAddress, quantity);
        }

        public static WriteReadBackResult VerifyReadBack(byte[] writeRequestPdu, byte[] readBackResponsePdu, out string message)
        {
            switch (writeRequestPdu[0])
            {
                case FUNCTION_WRITE_SINGLE_COIL:
                {
                    var expected = ReadUInt16BigEndian(writeRequestPdu, 3) == 0xFF00;
                    if (!TryParseBits(readBackResponsePdu, 1, out var bits))
                    {
                        message = "写后回读响应解析失败。";
                        return WriteReadBackResult.InvalidResponse;
                    }

                    if (bits[0] == expected)
                    {
                        message = string.Empty;
                        return WriteReadBackResult.Matched;
                    }

                    message = $"写后回读不一致，地址={ReadUInt16BigEndian(writeRequestPdu, 1)}，期望={expected}，实际={bits[0]}。";
                    return WriteReadBackResult.Mismatch;
                }
                case FUNCTION_WRITE_SINGLE_REGISTER:
                {
                    var address = ReadUInt16BigEndian(writeRequestPdu, 1);
                    var expected = ReadUInt16BigEndian(writeRequestPdu, 3);
                    if (!TryParseRegisters(readBackResponsePdu, 1, out var registers))
                    {
                        message = "写后回读响应解析失败。";
                        return WriteReadBackResult.InvalidResponse;
                    }

                    if (registers[0] == expected)
                    {
                        message = string.Empty;
                        return WriteReadBackResult.Matched;
                    }

                    message = $"写后回读不一致，地址={address}，期望={expected}，实际={registers[0]}。";
                    return WriteReadBackResult.Mismatch;
                }
                case FUNCTION_WRITE_MULTIPLE_COILS:
                {
                    var startAddress = ReadUInt16BigEndian(writeRequestPdu, 1);
                    var quantity = ReadUInt16BigEndian(writeRequestPdu, 3);
                    if (!TryParseBits(readBackResponsePdu, quantity, out var bits))
                    {
                        message = "写后回读响应解析失败。";
                        return WriteReadBackResult.InvalidResponse;
                    }

                    var dataOffset = 6;
                    for (var i = 0; i < quantity; i++)
                    {
                        var expected = (writeRequestPdu[dataOffset + i / 8] & (1 << (i % 8))) != 0;
                        if (bits[i] != expected)
                        {
                            message = $"写后回读不一致，地址={startAddress + i}，期望={expected}，实际={bits[i]}。";
                            return WriteReadBackResult.Mismatch;
                        }
                    }

                    message = string.Empty;
                    return WriteReadBackResult.Matched;
                }
                case FUNCTION_WRITE_MULTIPLE_REGISTERS:
                {
                    var startAddress = ReadUInt16BigEndian(writeRequestPdu, 1);
                    var quantity = ReadUInt16BigEndian(writeRequestPdu, 3);
                    if (!TryParseRegisters(readBackResponsePdu, quantity, out var registers))
                    {
                        message = "写后回读响应解析失败。";
                        return WriteReadBackResult.InvalidResponse;
                    }

                    var dataOffset = 6;
                    for (var i = 0; i < quantity; i++)
                    {
                        var expected = ReadUInt16BigEndian(writeRequestPdu, dataOffset + i * 2);
                        if (registers[i] != expected)
                        {
                            message = $"写后回读不一致，地址={startAddress + i}，期望={expected}，实际={registers[i]}。";
                            return WriteReadBackResult.Mismatch;
                        }
                    }

                    message = string.Empty;
                    return WriteReadBackResult.Matched;
                }
                default:
                    throw new ArgumentException("不是写功能码。", nameof(writeRequestPdu));
            }
        }

        public static bool TryParseBits(byte[] responsePdu, int quantity, out bool[] values)
        {
            values = Array.Empty<bool>();
            if (responsePdu.Length < 2 || quantity < 0)
            {
                return false;
            }

            var byteCount = (quantity + 7) / 8;
            if (byteCount > byte.MaxValue || responsePdu[1] != byteCount || responsePdu.Length != 2 + byteCount)
            {
                return false;
            }

            var result = new bool[quantity];
            for (var i = 0; i < quantity; i++)
            {
                result[i] = (responsePdu[2 + i / 8] & (1 << (i % 8))) != 0;
            }

            values = result;
            return true;
        }

        public static bool TryParseRegisters(byte[] responsePdu, int quantity, out ushort[] values)
        {
            values = Array.Empty<ushort>();
            if (responsePdu.Length < 2 || quantity < 0)
            {
                return false;
            }

            var byteCount = quantity * 2;
            if (byteCount > byte.MaxValue || responsePdu[1] != byteCount || responsePdu.Length != 2 + byteCount)
            {
                return false;
            }

            var result = new ushort[quantity];
            for (var i = 0; i < quantity; i++)
            {
                result[i] = ReadUInt16BigEndian(responsePdu, 2 + i * 2);
            }

            values = result;
            return true;
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (left.Length != right.Length)
            {
                return false;
            }

            for (var i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
