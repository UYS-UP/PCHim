using System;

namespace Him.S7.Protocol
{
    internal readonly struct CotpDataResult
    {
        public CotpDataResult(byte[] data, bool endOfTransmission)
        {
            Data = data;
            EndOfTransmission = endOfTransmission;
        }

        public byte[] Data { get; }

        public bool EndOfTransmission { get; }
    }

    internal static class CotpCodec
    {
        private const byte PDU_TYPE_CR = 0xE0;
        private const byte PDU_TYPE_CC = 0xD0;
        private const byte PDU_TYPE_DT = 0xF0;
        private const byte PARAM_TPDU_SIZE = 0xC0;
        private const byte PARAM_SRC_TSAP = 0xC1;
        private const byte PARAM_DST_TSAP = 0xC2;
        private const byte DEFAULT_TPDU_SIZE_CODE = 0x0A;

        public static byte[] BuildConnectionRequest(ushort localTsap, ushort remoteTsap)
        {
            return new byte[]
            {
                0x11,
                PDU_TYPE_CR,
                0x00, 0x00,
                0x00, 0x01,
                0x00,
                PARAM_SRC_TSAP, 0x02, (byte)(localTsap >> 8), (byte)localTsap,
                PARAM_DST_TSAP, 0x02, (byte)(remoteTsap >> 8), (byte)remoteTsap,
                PARAM_TPDU_SIZE, 0x01, DEFAULT_TPDU_SIZE_CODE
            };
        }

        public static void ParseConnectionConfirm(byte[] payload)
        {
            if (payload.Length < 7)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.CotpFailed, "COTP Connection Confirm 长度不足。"),
                    true);
            }

            var lengthIndicator = payload[0];
            var totalLength = 1 + lengthIndicator;
            if (lengthIndicator < 6 || totalLength > payload.Length)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.CotpFailed, "COTP Connection Confirm 长度指示无效。"),
                    true);
            }

            if (payload[1] != PDU_TYPE_CC)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.CotpFailed, $"COTP 响应类型=0x{payload[1]:X2}，不是 Connection Confirm。"),
                    true);
            }

            // 解析可选参数，至少校验参数结构完整。
            var offset = 7;
            while (offset < totalLength)
            {
                if (offset + 2 > totalLength)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.CotpFailed, "COTP CC 参数头不完整。"),
                        true);
                }

                var code = payload[offset++];
                var length = payload[offset++];
                if (offset + length > totalLength)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.CotpFailed, $"COTP CC 参数 0x{code:X2} 长度无效。"),
                        true);
                }

                offset += length;
            }
        }

        public static byte[] BuildData(byte[] s7Pdu)
        {
            var frame = new byte[3 + s7Pdu.Length];
            frame[0] = 0x02;
            frame[1] = PDU_TYPE_DT;
            frame[2] = 0x80;
            Array.Copy(s7Pdu, 0, frame, 3, s7Pdu.Length);
            return frame;
        }

        public static CotpDataResult ParseData(byte[] payload)
        {
            if (payload.Length < 3)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ProtocolViolation, "COTP DT 长度不足。"),
                    true);
            }

            var lengthIndicator = payload[0];
            if (lengthIndicator < 2 || 1 + lengthIndicator > payload.Length)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ProtocolViolation, "COTP DT 长度指示无效。"),
                    true);
            }

            if (payload[1] != PDU_TYPE_DT)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ProtocolViolation, $"COTP 数据类型=0x{payload[1]:X2} 无效。"),
                    true);
            }

            var headerLength = 1 + lengthIndicator;
            var dataLength = payload.Length - headerLength;
            var data = new byte[dataLength];
            Array.Copy(payload, headerLength, data, 0, dataLength);
            var eot = (payload[2] & 0x80) != 0;
            return new CotpDataResult(data, eot);
        }
    }
}
