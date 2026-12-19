using System;
using Him.Connections.Traffic;

namespace Him.Modbus.Protocol
{
    internal sealed class ModbusAsciiFrameCodec : ModbusSerialFrameCodecBase
    {
        public const int MAX_ASCII_FRAME_LENGTH = 513;
        private const byte COLON = 0x3A;
        private const byte CR = 0x0D;
        private const byte LF = 0x0A;
        private const int MIN_PAYLOAD_BYTES = 3;
        private const int MAX_PAYLOAD_BYTES = 255;
        private const string HEX_DIGITS = "0123456789ABCDEF";

        public ModbusAsciiFrameCodec(
            SerialPortConfig config,
            ITrafficSink? trafficSink = null,
            string? connectionId = null,
            string? protocol = "modbusAscii")
            : base(config, trafficSink, connectionId, protocol ?? "modbusAscii")
        {
        }

        protected override int MaxFrameLength => MAX_ASCII_FRAME_LENGTH;

        protected override byte[] BuildRequestAdu(byte unitId, ModbusRequest request)
        {
            var payload = new byte[1 + request.Pdu.Length + 1];
            payload[0] = unitId;
            Array.Copy(request.Pdu, 0, payload, 1, request.Pdu.Length);
            payload[payload.Length - 1] = ModbusSerialChecksum.ComputeLrc(payload.AsSpan(0, payload.Length - 1));

            var frame = new byte[1 + payload.Length * 2 + 2];
            frame[0] = COLON;
            for (var i = 0; i < payload.Length; i++)
            {
                frame[1 + i * 2] = (byte)HEX_DIGITS[payload[i] >> 4];
                frame[2 + i * 2] = (byte)HEX_DIGITS[payload[i] & 0x0F];
            }

            frame[frame.Length - 2] = CR;
            frame[frame.Length - 1] = LF;
            return frame;
        }

        protected override FrameParseOutcome TryParseBufferedFrame(
            ModbusRequest request,
            byte unitId,
            bool silenceElapsed,
            out FrameExchangeResult? completedResult)
        {
            completedResult = null;
            var span = BufferedSpan;

            var startIndex = 0;
            while (startIndex < span.Length && span[startIndex] != COLON)
            {
                startIndex++;
            }

            if (startIndex > 0)
            {
                DiscardBufferedPrefix(startIndex);
                if (startIndex >= span.Length)
                {
                    return FrameParseOutcome.NeedMoreData;
                }

                span = BufferedSpan;
            }

            if (span.Length <= 1)
            {
                return FrameParseOutcome.NeedMoreData;
            }

            var crlfIndex = -1;
            for (var i = 1; i + 1 < span.Length; i++)
            {
                if (span[i] == CR && span[i + 1] == LF)
                {
                    crlfIndex = i;
                    break;
                }
            }

            if (crlfIndex < 0)
            {
                return FrameParseOutcome.NeedMoreData;
            }

            PublishTraffic(TrafficDirection.Received, span.Slice(0, crlfIndex + 2));
            var hexLength = crlfIndex - 1;
            if (hexLength < MIN_PAYLOAD_BYTES * 2 ||
                hexLength > MAX_PAYLOAD_BYTES * 2 ||
                (hexLength & 1) != 0)
            {
                completedResult = FrameExchangeResult.Failure(
                    FrameExchangeStatus.ProtocolViolation,
                    true,
                    "ASCII 帧长度无效。");
                return FrameParseOutcome.FrameCompleted;
            }

            var byteCount = hexLength / 2;
            var decoded = new byte[byteCount];
            for (var i = 0; i < byteCount; i++)
            {
                if (!TryHexValue(span[1 + i * 2], out var high) ||
                    !TryHexValue(span[2 + i * 2], out var low))
                {
                    completedResult = FrameExchangeResult.Failure(
                        FrameExchangeStatus.ProtocolViolation,
                        true,
                        "ASCII 帧包含非法十六进制字符。");
                    return FrameParseOutcome.FrameCompleted;
                }

                decoded[i] = (byte)((high << 4) | low);
            }

            if (!ModbusSerialChecksum.CheckAsciiLrc(decoded))
            {
                completedResult = FrameExchangeResult.Failure(
                    FrameExchangeStatus.ProtocolViolation,
                    true,
                    "ASCII LRC 校验失败。");
                return FrameParseOutcome.FrameCompleted;
            }

            if (decoded[0] != unitId)
            {
                completedResult = FrameExchangeResult.Failure(
                    FrameExchangeStatus.ProtocolViolation,
                    true,
                    $"ASCII 响应 UnitId={decoded[0]} 与请求 UnitId={unitId} 不一致。");
                return FrameParseOutcome.FrameCompleted;
            }

            var functionCode = decoded[1];
            if (functionCode == (byte)(request.FunctionCode | 0x80))
            {
                if (decoded.Length != 4)
                {
                    completedResult = FrameExchangeResult.Failure(
                        FrameExchangeStatus.ProtocolViolation,
                        true,
                        "Modbus 异常响应长度无效。");
                    return FrameParseOutcome.FrameCompleted;
                }

                var deviceError = ModbusPduCodec.MapDeviceException(decoded[2]);
                completedResult = FrameExchangeResult.FromDeviceException(
                    deviceError,
                    $"Modbus 异常码=0x{decoded[2]:X2} ({deviceError})。");
                return FrameParseOutcome.FrameCompleted;
            }

            if (functionCode != request.FunctionCode)
            {
                completedResult = FrameExchangeResult.Failure(
                    FrameExchangeStatus.ProtocolViolation,
                    true,
                    "响应功能码与请求不匹配。");
                return FrameParseOutcome.FrameCompleted;
            }

            var pduLength = decoded.Length - 2;
            var pdu = new byte[pduLength];
            Array.Copy(decoded, 1, pdu, 0, pduLength);
            if (!ModbusPduCodec.ValidateNormalResponse(request.Pdu, pdu))
            {
                completedResult = FrameExchangeResult.Failure(
                    FrameExchangeStatus.ProtocolViolation,
                    true,
                    "响应 PDU 校验失败。");
                return FrameParseOutcome.FrameCompleted;
            }

            completedResult = FrameExchangeResult.Succeeded(pdu);
            return FrameParseOutcome.FrameCompleted;
        }

        private static bool TryHexValue(byte value, out int result)
        {
            if (value >= (byte)'0' && value <= (byte)'9')
            {
                result = value - (byte)'0';
                return true;
            }

            if (value >= (byte)'A' && value <= (byte)'F')
            {
                result = value - (byte)'A' + 10;
                return true;
            }

            if (value >= (byte)'a' && value <= (byte)'f')
            {
                result = value - (byte)'a' + 10;
                return true;
            }

            result = 0;
            return false;
        }
    }
}
