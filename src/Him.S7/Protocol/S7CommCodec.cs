using System;
using System.Collections.Generic;
using Him.Core.Buffers;

namespace Him.S7.Protocol
{
    internal readonly struct S7JobResponse
    {
        public S7JobResponse(byte[] parameters, byte[] data)
        {
            Parameters = parameters;
            Data = data;
        }

        public byte[] Parameters { get; }

        public byte[] Data { get; }
    }

    internal static class S7CommCodec
    {
        public const byte PROTOCOL_ID = 0x32;
        public const byte MESSAGE_TYPE_JOB = 0x01;
        public const byte MESSAGE_TYPE_ACK_DATA = 0x03;
        public const byte FUNCTION_SETUP_COMMUNICATION = 0xF0;
        public const byte FUNCTION_READ_VAR = 0x04;
        public const byte FUNCTION_WRITE_VAR = 0x05;

        private const byte VAR_SPEC_TYPE = 0x12;
        private const byte VAR_SPEC_LENGTH = 0x0A;
        private const byte SYNTAX_ID_S7ANY = 0x10;
        private const byte S7WL_BIT = 0x01;
        private const byte S7WL_BYTE = 0x02;
        private const byte S7TD_BIT = 0x03;
        private const byte S7TD_BYTE = 0x04;
        private const byte ITEM_SUCCESS = 0xFF;
        private const int JOB_HEADER_LENGTH = 10;
        private const int ACK_DATA_HEADER_LENGTH = 12;

        public static byte[] BuildSetupCommunicationParameters(ushort maxAmqCalling, ushort maxAmqCalled, ushort pduLength)
        {
            var buffer = new ByteBuffer(8);
            buffer.WriteByte(FUNCTION_SETUP_COMMUNICATION);
            buffer.WriteByte(0x00);
            buffer.WriteUInt16BigEndian(maxAmqCalling);
            buffer.WriteUInt16BigEndian(maxAmqCalled);
            buffer.WriteUInt16BigEndian(pduLength);
            return buffer.ToArray();
        }

        public static byte[] BuildJob(ushort pduReference, byte[] parameters, byte[]? data)
        {
            var dataLength = data?.Length ?? 0;
            var buffer = new ByteBuffer(JOB_HEADER_LENGTH + parameters.Length + dataLength);
            buffer.WriteByte(PROTOCOL_ID);
            buffer.WriteByte(MESSAGE_TYPE_JOB);
            buffer.WriteUInt16BigEndian(0);
            buffer.WriteUInt16BigEndian(pduReference);
            buffer.WriteUInt16BigEndian((ushort)parameters.Length);
            buffer.WriteUInt16BigEndian((ushort)dataLength);
            buffer.Write(parameters);
            if (data != null && data.Length > 0)
            {
                buffer.Write(data);
            }

            return buffer.ToArray();
        }

        public static S7JobResponse ParseAckData(byte[] pdu, ushort expectedPduReference)
        {
            if (pdu.Length < ACK_DATA_HEADER_LENGTH)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ProtocolViolation, "S7 Ack-Data 长度不足。"),
                    true);
            }

            if (pdu[0] != PROTOCOL_ID || pdu[1] != MESSAGE_TYPE_ACK_DATA)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ProtocolViolation, $"S7 响应头无效，协议=0x{pdu[0]:X2}，类型=0x{pdu[1]:X2}。"),
                    true);
            }

            var pduReference = ReadUInt16BigEndian(pdu, 4);
            if (pduReference != expectedPduReference)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ProtocolViolation, $"S7 PDU 引用={pduReference} 与请求={expectedPduReference} 不一致。"),
                    true);
            }

            var parameterLength = ReadUInt16BigEndian(pdu, 6);
            var dataLength = ReadUInt16BigEndian(pdu, 8);
            var errorClass = pdu[10];
            var errorCode = pdu[11];

            if (errorClass != 0 || errorCode != 0)
            {
                if (errorClass == (byte)S7HeaderErrorClass.ApplicationRelationship)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(
                            S7ConnectionError.ProtocolViolation,
                            $"S7 会话错误 ErrorClass=0x{errorClass:X2} ErrorCode=0x{errorCode:X2}。"),
                        true);
                }

                throw new S7ProtocolException(
                    S7Error.DeviceHeader(
                        (S7HeaderErrorClass)errorClass,
                        errorCode,
                        $"S7 头错误 ErrorClass=0x{errorClass:X2} ErrorCode=0x{errorCode:X2}。"),
                    false);
            }

            var totalLength = ACK_DATA_HEADER_LENGTH + parameterLength + dataLength;
            if (totalLength > pdu.Length)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ProtocolViolation, "S7 Ack-Data 参数或数据长度超出 PDU。"),
                    true);
            }

            var parameters = new byte[parameterLength];
            Array.Copy(pdu, ACK_DATA_HEADER_LENGTH, parameters, 0, parameterLength);
            var data = new byte[dataLength];
            Array.Copy(pdu, ACK_DATA_HEADER_LENGTH + parameterLength, data, 0, dataLength);
            return new S7JobResponse(parameters, data);
        }

        public static void ParseSetupCommunicationResponse(
            byte[] parameters,
            out ushort negotiatedCalling,
            out ushort negotiatedCalled,
            out ushort negotiatedPduSize)
        {
            if (parameters.Length < 8 || parameters[0] != FUNCTION_SETUP_COMMUNICATION)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.SetupFailed, "Setup Communication 响应参数无效。"),
                    true);
            }

            negotiatedCalling = ReadUInt16BigEndian(parameters, 2);
            negotiatedCalled = ReadUInt16BigEndian(parameters, 4);
            negotiatedPduSize = ReadUInt16BigEndian(parameters, 6);
        }

        public static byte[] BuildReadVarParameters(IReadOnlyList<S7ReadItem> items)
        {
            var buffer = new ByteBuffer(2 + 12 * items.Count);
            buffer.WriteByte(FUNCTION_READ_VAR);
            buffer.WriteByte((byte)items.Count);
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                WriteAddressSpecification(buffer, item.Address, item.Kind, (ushort)item.Length);
            }

            return buffer.ToArray();
        }

        public static byte[] BuildWriteVarParameters(IReadOnlyList<S7WriteItem> items)
        {
            var buffer = new ByteBuffer(2 + 12 * items.Count);
            buffer.WriteByte(FUNCTION_WRITE_VAR);
            buffer.WriteByte((byte)items.Count);
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                WriteAddressSpecification(buffer, item.Address, item.Kind, (ushort)item.Data.Length);
            }

            return buffer.ToArray();
        }

        public static byte[] BuildWriteVarData(IReadOnlyList<S7WriteItem> items)
        {
            var buffer = new ByteBuffer(items.Count * 8);
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                buffer.WriteByte(0x00);
                buffer.WriteByte(item.Kind == S7ValueKind.Bit ? S7TD_BIT : S7TD_BYTE);
                buffer.WriteUInt16BigEndian(item.Kind == S7ValueKind.Bit ? (ushort)1 : (ushort)(item.Data.Length * 8));
                if (item.Kind == S7ValueKind.Bit)
                {
                    buffer.WriteByte(item.Data[0] != 0 ? (byte)1 : (byte)0);
                }
                else
                {
                    buffer.Write(item.Data);
                }

                var dataBytes = item.Kind == S7ValueKind.Bit ? 1 : item.Data.Length;
                if (i < items.Count - 1 && (dataBytes & 1) != 0)
                {
                    buffer.WriteByte(0x00);
                }
            }

            return buffer.ToArray();
        }

        public static List<S7ItemResult> ParseReadVarResponse(
            S7JobResponse response,
            IReadOnlyList<S7ReadItem> items)
        {
            var parameters = response.Parameters;
            if (parameters.Length < 2 || parameters[0] != FUNCTION_READ_VAR || parameters[1] != items.Count)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ProtocolViolation, "Read Var 响应参数无效。"),
                    true);
            }

            var data = response.Data;
            var offset = 0;
            var results = new List<S7ItemResult>(items.Count);

            for (var i = 0; i < items.Count; i++)
            {
                if (offset >= data.Length)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.ProtocolViolation, "Read Var 响应数据不完整。"),
                        true);
                }

                if (offset + 4 > data.Length)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.ProtocolViolation, "Read Var 响应项头不完整。"),
                        true);
                }

                var returnCode = data[offset];
                var transportSize = data[offset + 1];
                var lengthBits = ReadUInt16BigEndian(data, offset + 2);
                offset += 4;

                if (returnCode != ITEM_SUCCESS)
                {
                    var code = (S7ItemReturnCode)returnCode;
                    var itemError = S7Error.DeviceItem(
                        code,
                        $"Item[{i}] 读取失败，返回码=0x{returnCode:X2} ({code})。");
                    results.Add(S7ItemResult.Fail(i, itemError));
                    continue;
                }

                int expectedBytes;
                if (transportSize == S7TD_BIT)
                {
                    expectedBytes = (lengthBits + 7) / 8;
                }
                else if (transportSize == S7TD_BYTE)
                {
                    if ((lengthBits & 0x07) != 0)
                    {
                        throw new S7ProtocolException(
                            S7Error.Connection(S7ConnectionError.ProtocolViolation, $"Read Var BYTE 长度位={lengthBits} 不是 8 的倍数。"),
                            true);
                    }

                    expectedBytes = lengthBits / 8;
                }
                else
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.ProtocolViolation, $"Read Var 响应传输类型=0x{transportSize:X2} 不支持。"),
                        true);
                }

                var expectedLength = items[i].Kind == S7ValueKind.Bit ? 1 : items[i].Length;
                if (expectedBytes != expectedLength)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.ProtocolViolation, $"Read Var 响应 Item[{i}] 长度={expectedBytes} 与请求长度={expectedLength} 不一致。"),
                        true);
                }

                if (offset + expectedBytes > data.Length)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.ProtocolViolation, "Read Var 响应数据不足。"),
                        true);
                }

                var bytes = new byte[expectedBytes];
                Array.Copy(data, offset, bytes, 0, expectedBytes);
                offset += expectedBytes;
                if ((expectedBytes & 1) != 0 && offset < data.Length)
                {
                    // S7 数据项按偶数字节对齐，长度为奇数时存在 1 字节填充。
                    offset++;
                }

                results.Add(S7ItemResult.Success(i, bytes));
            }

            if (offset < data.Length)
            {
                // S7 数据区可能存在偶数字节填充。
                for (var i = offset; i < data.Length; i++)
                {
                    if (data[i] != 0)
                    {
                        throw new S7ProtocolException(
                            S7Error.Connection(S7ConnectionError.ProtocolViolation, "Read Var 响应存在多余数据。"),
                            true);
                    }
                }
            }

            return results;
        }

        public static List<S7ItemResult> ParseWriteVarResponse(
            S7JobResponse response,
            IReadOnlyList<S7WriteItem> items)
        {
            var parameters = response.Parameters;
            if (parameters.Length < 2 || parameters[0] != FUNCTION_WRITE_VAR || parameters[1] != items.Count)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ProtocolViolation, "Write Var 响应参数无效。"),
                    true);
            }

            var data = response.Data;
            if (data.Length < items.Count)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ProtocolViolation, "Write Var 响应数据不完整。"),
                    true);
            }

            var results = new List<S7ItemResult>(items.Count);
            for (var i = 0; i < items.Count; i++)
            {
                var returnCode = data[i];
                if (returnCode == ITEM_SUCCESS)
                {
                    results.Add(S7ItemResult.Success(i, Array.Empty<byte>()));
                }
                else
                {
                    var code = (S7ItemReturnCode)returnCode;
                    results.Add(S7ItemResult.Fail(
                        i,
                        S7Error.DeviceItem(code, $"Item[{i}] 写入失败，返回码=0x{returnCode:X2} ({code})。")));
                }
            }

            return results;
        }

        private static void WriteAddressSpecification(
            ByteBuffer buffer,
            S7Address address,
            S7ValueKind kind,
            ushort length)
        {
            buffer.WriteByte(VAR_SPEC_TYPE);
            buffer.WriteByte(VAR_SPEC_LENGTH);
            buffer.WriteByte(SYNTAX_ID_S7ANY);
            buffer.WriteByte(kind == S7ValueKind.Bit ? S7WL_BIT : S7WL_BYTE);
            buffer.WriteUInt16BigEndian(kind == S7ValueKind.Bit ? (ushort)1 : length);
            buffer.WriteUInt16BigEndian(address.Area == S7Area.DataBlock ? address.DbNumber : (ushort)0);
            buffer.WriteByte((byte)address.Area);
            var addressBits = ((uint)address.ByteOffset << 3) | address.BitOffset;
            buffer.WriteByte((byte)(addressBits >> 16));
            buffer.WriteByte((byte)(addressBits >> 8));
            buffer.WriteByte((byte)addressBits);
        }

        private static ushort ReadUInt16BigEndian(byte[] buffer, int offset)
        {
            return (ushort)((buffer[offset] << 8) | buffer[offset + 1]);
        }
    }
}
