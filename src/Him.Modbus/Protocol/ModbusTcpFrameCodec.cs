using System;
using System.Threading;
using System.Threading.Tasks;
using Him.Connections.Traffic;
using Him.Connections.Transport;

namespace Him.Modbus.Protocol
{
    internal sealed class ModbusTcpFrameCodec : IModbusFrameCodec
    {
        private readonly ITrafficSink _trafficSink;
        private readonly string _connectionId;
        private readonly string _protocol;
        private ushort _transactionId;

        public ModbusTcpFrameCodec(
            ITrafficSink? trafficSink = null,
            string? connectionId = null,
            string? protocol = "modbusTcp")
        {
            _trafficSink = trafficSink ?? NullTrafficSink.Instance;
            _connectionId = connectionId ?? string.Empty;
            _protocol = protocol ?? "modbusTcp";
        }

        public async Task<FrameExchangeResult> ExchangeAsync(
            ITransport transport,
            byte unitId,
            ModbusRequest request,
            CancellationToken loopToken,
            CancellationToken exchangeToken)
        {
            _transactionId = unchecked((ushort)(_transactionId + 1));
            var transactionId = _transactionId;
            var adu = ModbusTcpCodec.BuildRequestAdu(transactionId, unitId, request.Pdu);

            try
            {
                await transport.WriteAsync(adu, exchangeToken).ConfigureAwait(false);
                _trafficSink.Publish(_connectionId, _protocol, TrafficDirection.Sent, adu);
            }
            catch (OperationCanceledException) when (loopToken.IsCancellationRequested)
            {
                return FrameExchangeResult.LoopCancelled();
            }
            catch (OperationCanceledException) when (exchangeToken.IsCancellationRequested)
            {
                return FrameExchangeResult.Failure(FrameExchangeStatus.Timeout, false, "发送请求超时。");
            }
            catch (Exception ex)
            {
                if (loopToken.IsCancellationRequested)
                {
                    return FrameExchangeResult.LoopCancelled();
                }

                return FrameExchangeResult.Failure(FrameExchangeStatus.SendFailed, false, $"发送请求失败: {ex.Message}");
            }

            var header = new byte[ModbusTcpCodec.MBAP_HEADER_LENGTH];
            var headerRead = await ReadExactAsync(transport, header, loopToken, exchangeToken).ConfigureAwait(false);
            if (headerRead.Status != FrameExchangeStatus.Success)
            {
                return FrameExchangeResult.Failure(headerRead.Status, true, headerRead.Message);
            }

            var responseTransactionId = ModbusPduCodec.ReadUInt16BigEndian(header, 0);
            var protocolId = ModbusPduCodec.ReadUInt16BigEndian(header, 2);
            var length = ModbusPduCodec.ReadUInt16BigEndian(header, 4);
            var responseUnitId = header[6];

            if (protocolId != 0 ||
                responseTransactionId != transactionId ||
                responseUnitId != unitId ||
                length < ModbusTcpCodec.MIN_MBAP_LENGTH_FIELD ||
                length > ModbusTcpCodec.MAX_MBAP_LENGTH_FIELD)
            {
                return FrameExchangeResult.Failure(FrameExchangeStatus.ProtocolViolation, true, "响应 MBAP 头无效。");
            }

            var pdu = new byte[length - 1];
            var pduRead = await ReadExactAsync(transport, pdu, loopToken, exchangeToken).ConfigureAwait(false);
            if (pduRead.Status != FrameExchangeStatus.Success)
            {
                return FrameExchangeResult.Failure(pduRead.Status, true, pduRead.Message);
            }

            var responseAdu = new byte[header.Length + pdu.Length];
            Array.Copy(header, 0, responseAdu, 0, header.Length);
            Array.Copy(pdu, 0, responseAdu, header.Length, pdu.Length);
            _trafficSink.Publish(_connectionId, _protocol, TrafficDirection.Received, responseAdu);

            if (pdu[0] == (byte)(request.FunctionCode | 0x80))
            {
                if (pdu.Length != 2)
                {
                    return FrameExchangeResult.Failure(FrameExchangeStatus.ProtocolViolation, true, "Modbus 异常响应长度无效。");
                }

                var deviceError = ModbusPduCodec.MapDeviceException(pdu[1]);
                return FrameExchangeResult.FromDeviceException(
                    deviceError,
                    $"Modbus 异常码=0x{pdu[1]:X2} ({deviceError})。");
            }

            if (pdu[0] != request.FunctionCode)
            {
                return FrameExchangeResult.Failure(FrameExchangeStatus.ProtocolViolation, true, "响应功能码与请求不匹配。");
            }

            if (!ModbusPduCodec.ValidateNormalResponse(request.Pdu, pdu))
            {
                return FrameExchangeResult.Failure(FrameExchangeStatus.ProtocolViolation, true, "响应 PDU 校验失败。");
            }

            return FrameExchangeResult.Succeeded(pdu);
        }

        private static async Task<ReadExactResult> ReadExactAsync(
            ITransport transport,
            byte[] buffer,
            CancellationToken loopToken,
            CancellationToken exchangeToken)
        {
            var offset = 0;
            while (offset < buffer.Length)
            {
                int read;
                try
                {
                    read = await transport.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), exchangeToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (loopToken.IsCancellationRequested)
                {
                    return ReadExactResult.Cancelled();
                }
                catch (OperationCanceledException) when (exchangeToken.IsCancellationRequested)
                {
                    return ReadExactResult.Timeout();
                }
                catch (Exception ex)
                {
                    if (loopToken.IsCancellationRequested)
                    {
                        return ReadExactResult.Cancelled();
                    }

                    return ReadExactResult.ReceiveFailed($"读取响应失败: {ex.Message}");
                }

                if (read <= 0)
                {
                    return ReadExactResult.ReceiveFailed("连接被对端关闭。");
                }

                offset += read;
            }

            return ReadExactResult.Success();
        }

        private readonly struct ReadExactResult
        {
            private ReadExactResult(FrameExchangeStatus status, string message)
            {
                Status = status;
                Message = message;
            }

            public FrameExchangeStatus Status { get; }

            public string Message { get; }

            public static ReadExactResult Success()
            {
                return new ReadExactResult(FrameExchangeStatus.Success, string.Empty);
            }

            public static ReadExactResult Timeout()
            {
                return new ReadExactResult(FrameExchangeStatus.Timeout, "等待响应超时。");
            }

            public static ReadExactResult Cancelled()
            {
                return new ReadExactResult(FrameExchangeStatus.LoopCancelled, "连接已取消。");
            }

            public static ReadExactResult ReceiveFailed(string message)
            {
                return new ReadExactResult(FrameExchangeStatus.ReceiveFailed, message);
            }
        }
    }
}
