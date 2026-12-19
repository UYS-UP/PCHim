using System;
using Him.Connections.Traffic;
using Him.Core.Buffers;

namespace Him.Modbus.Protocol
{
    internal sealed class ModbusRtuFrameCodec : ModbusSerialFrameCodecBase
    {
        public const int MAX_RTU_FRAME_LENGTH = 256;
        private const int EXCEPTION_FRAME_LENGTH = 5;
        private const int WRITE_RESPONSE_FRAME_LENGTH = 8;
        private const int MAX_READ_BYTE_COUNT = 250;

        public ModbusRtuFrameCodec(
            SerialPortConfig config,
            ITrafficSink? trafficSink = null,
            string? connectionId = null,
            string? protocol = "modbusRtu")
            : base(config, trafficSink, connectionId, protocol ?? "modbusRtu")
        {
        }

        protected override int MaxFrameLength => MAX_RTU_FRAME_LENGTH;

        protected override byte[] BuildRequestAdu(byte unitId, ModbusRequest request)
        {
            var buffer = new ByteBuffer(2 + request.Pdu.Length + 2);
            buffer.WriteByte(unitId);
            buffer.Write(request.Pdu);
            var crc = ModbusSerialChecksum.ComputeCrc16(buffer.AsSpan());
            buffer.WriteByte((byte)(crc & 0xFF));
            buffer.WriteByte((byte)(crc >> 8));
            return buffer.ToArray();
        }

        protected override FrameParseOutcome TryParseBufferedFrame(
            ModbusRequest request,
            byte unitId,
            bool silenceElapsed,
            out FrameExchangeResult? completedResult)
        {
            completedResult = null;
            var span = BufferedSpan;
            if (span.Length < 2)
            {
                return FrameParseOutcome.NeedMoreData;
            }

            var functionCode = span[1];
            int? expectedLength = null;

            if ((functionCode & 0x80) != 0)
            {
                expectedLength = EXCEPTION_FRAME_LENGTH;
            }
            else
            {
                switch (functionCode)
                {
                    case ModbusPduCodec.FUNCTION_READ_COILS:
                    case ModbusPduCodec.FUNCTION_READ_DISCRETE_INPUTS:
                    case ModbusPduCodec.FUNCTION_READ_HOLDING_REGISTERS:
                    case ModbusPduCodec.FUNCTION_READ_INPUT_REGISTERS:
                    {
                        if (span.Length < 3)
                        {
                            return FrameParseOutcome.NeedMoreData;
                        }

                        var byteCount = span[2];
                        if (byteCount > MAX_READ_BYTE_COUNT)
                        {
                            completedResult = FrameExchangeResult.Failure(
                                FrameExchangeStatus.ProtocolViolation,
                                true,
                                $"RTU 响应字节数={byteCount} 超过上限 {MAX_READ_BYTE_COUNT}。");
                            return FrameParseOutcome.FrameCompleted;
                        }

                        expectedLength = 5 + byteCount;
                        break;
                    }
                    case ModbusPduCodec.FUNCTION_WRITE_SINGLE_COIL:
                    case ModbusPduCodec.FUNCTION_WRITE_SINGLE_REGISTER:
                    case ModbusPduCodec.FUNCTION_WRITE_MULTIPLE_COILS:
                    case ModbusPduCodec.FUNCTION_WRITE_MULTIPLE_REGISTERS:
                        expectedLength = WRITE_RESPONSE_FRAME_LENGTH;
                        break;
                }
            }

            if (expectedLength.HasValue)
            {
                if (span.Length < expectedLength.Value)
                {
                    return FrameParseOutcome.NeedMoreData;
                }

                completedResult = ValidateFrame(request, unitId, span.Slice(0, expectedLength.Value));
                return FrameParseOutcome.FrameCompleted;
            }

            if (silenceElapsed && span.Length >= 5)
            {
                completedResult = ValidateFrame(request, unitId, span);
                return FrameParseOutcome.FrameCompleted;
            }

            return FrameParseOutcome.NeedMoreData;
        }

        private FrameExchangeResult ValidateFrame(ModbusRequest request, byte unitId, ReadOnlySpan<byte> frame)
        {
            PublishTraffic(TrafficDirection.Received, frame);
            if (frame.Length < 4)
            {
                return FrameExchangeResult.Failure(FrameExchangeStatus.ProtocolViolation, true, "RTU 帧长度不足。");
            }

            if (!ModbusSerialChecksum.CheckRtuCrc(frame))
            {
                return FrameExchangeResult.Failure(FrameExchangeStatus.ProtocolViolation, true, "RTU CRC 校验失败。");
            }

            if (frame[0] != unitId)
            {
                return FrameExchangeResult.Failure(
                    FrameExchangeStatus.ProtocolViolation,
                    true,
                    $"RTU 响应 UnitId={frame[0]} 与请求 UnitId={unitId} 不一致。");
            }

            var functionCode = frame[1];
            if (functionCode == (byte)(request.FunctionCode | 0x80))
            {
                if (frame.Length != EXCEPTION_FRAME_LENGTH)
                {
                    return FrameExchangeResult.Failure(FrameExchangeStatus.ProtocolViolation, true, "Modbus 异常响应长度无效。");
                }

                var deviceError = ModbusPduCodec.MapDeviceException(frame[2]);
                return FrameExchangeResult.FromDeviceException(
                    deviceError,
                    $"Modbus 异常码=0x{frame[2]:X2} ({deviceError})。");
            }

            if (functionCode != request.FunctionCode)
            {
                return FrameExchangeResult.Failure(FrameExchangeStatus.ProtocolViolation, true, "响应功能码与请求不匹配。");
            }

            var pduLength = frame.Length - 3;
            var pdu = new byte[pduLength];
            frame.Slice(1, pduLength).CopyTo(pdu);
            if (!ModbusPduCodec.ValidateNormalResponse(request.Pdu, pdu))
            {
                return FrameExchangeResult.Failure(FrameExchangeStatus.ProtocolViolation, true, "响应 PDU 校验失败。");
            }

            return FrameExchangeResult.Succeeded(pdu);
        }
    }
}
