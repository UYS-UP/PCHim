using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Him.Connections.Traffic;
using Him.Connections.Transport;
using Him.Core.Buffers;

namespace Him.S7.Protocol
{
    internal sealed class S7ProtocolSession
    {
        private readonly S7ConnectionConfig _config;
        private readonly ITransport _transport;
        private readonly ILogger _logger;
        private readonly ITrafficSink _trafficSink;
        private readonly string _connectionId;
        private ushort _pduReference;

        public S7ProtocolSession(
            S7ConnectionConfig config,
            ITransport transport,
            ILogger logger,
            ITrafficSink? trafficSink = null,
            string? connectionId = null)
        {
            _config = config;
            _transport = transport;
            _logger = logger;
            _trafficSink = trafficSink ?? NullTrafficSink.Instance;
            _connectionId = connectionId ?? config.ConnectionId;
        }

        public int NegotiatedPduSize { get; private set; }

        public async Task OpenAsync(TimeSpan handshakeTimeout, CancellationToken cancellationToken)
        {
            using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            handshakeCts.CancelAfter(handshakeTimeout);
            var token = handshakeCts.Token;

            try
            {
                // COTP Connection Request / Confirm
                var crPayload = CotpCodec.BuildConnectionRequest(_config.LocalTsap, _config.RemoteTsap);
                var crFrame = TpktCodec.Build(crPayload);
                try
                {
                    await _transport.WriteAsync(crFrame, token).ConfigureAwait(false);
                    _trafficSink.Publish(_connectionId, "s7", TrafficDirection.Sent, crFrame);
                    var ccPayload = await TpktCodec.ReadAsync(_transport, token).ConfigureAwait(false);
                    _trafficSink.Publish(_connectionId, "s7", TrafficDirection.Received, TpktCodec.Build(ccPayload));
                    CotpCodec.ParseConnectionConfirm(ccPayload);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException) when (handshakeCts.IsCancellationRequested)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.HandshakeTimeout, "S7 握手超时（COTP）。"),
                        true);
                }
                catch (S7ProtocolException ex)
                {
                    if (ex.Error.ConnectionError == S7ConnectionError.HandshakeTimeout)
                    {
                        throw;
                    }

                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.CotpFailed, $"COTP 握手失败: {ex.Message}"),
                        true);
                }
                catch (Exception ex)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.CotpFailed, $"COTP 握手失败: {ex.Message}"),
                        true);
                }

                // S7 Setup Communication
                var pduReference = NextPduReference();
                var parameters = S7CommCodec.BuildSetupCommunicationParameters(
                    1,
                    1,
                    (ushort)_config.RequestedPduSize);
                var job = S7CommCodec.BuildJob(pduReference, parameters, null);
                var frame = TpktCodec.Build(CotpCodec.BuildData(job));

                try
                {
                    await _transport.WriteAsync(frame, token).ConfigureAwait(false);
                    _trafficSink.Publish(_connectionId, "s7", TrafficDirection.Sent, frame);
                    var payload = await TpktCodec.ReadAsync(_transport, token).ConfigureAwait(false);
                    _trafficSink.Publish(_connectionId, "s7", TrafficDirection.Received, TpktCodec.Build(payload));
                    var cotpData = CotpCodec.ParseData(payload);
                    if (!cotpData.EndOfTransmission)
                    {
                        throw new S7ProtocolException(
                            S7Error.Connection(S7ConnectionError.SetupFailed, "Setup Communication 响应未结束。"),
                            true);
                    }

                    var response = S7CommCodec.ParseAckData(cotpData.Data, pduReference);
                    S7CommCodec.ParseSetupCommunicationResponse(
                        response.Parameters,
                        out _,
                        out _,
                        out var negotiatedPduSize);

                    if (negotiatedPduSize < S7ConnectionConfig.MIN_PDU_SIZE)
                    {
                        throw new S7ProtocolException(
                            S7Error.Connection(
                                S7ConnectionError.SetupFailed,
                                $"PLC 协商的 PDU 长度={negotiatedPduSize} 小于最小值 {S7ConnectionConfig.MIN_PDU_SIZE}。"),
                            true);
                    }

                    NegotiatedPduSize = Math.Min(_config.RequestedPduSize, negotiatedPduSize);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException) when (handshakeCts.IsCancellationRequested)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.HandshakeTimeout, "S7 握手超时（Setup Communication）。"),
                        true);
                }
                catch (S7ProtocolException ex)
                {
                    if (ex.Error.ConnectionError == S7ConnectionError.HandshakeTimeout)
                    {
                        throw;
                    }

                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.SetupFailed, $"S7 Setup Communication 失败: {ex.Message}"),
                        true);
                }
                catch (Exception ex)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.SetupFailed, $"S7 Setup Communication 失败: {ex.Message}"),
                        true);
                }

                _logger.LogInformation(
                    "S7 握手完成，PDU 长度={PduLength}。",
                    NegotiatedPduSize);
            }
            catch (S7ProtocolException)
            {
                throw;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (handshakeCts.IsCancellationRequested)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.HandshakeTimeout, "S7 握手超时。"),
                    true);
            }
        }

        public async Task<IReadOnlyList<S7ItemResult>> ReadItemsAsync(
            IReadOnlyList<S7ReadItem> items,
            CancellationToken exchangeToken)
        {
            var results = new List<S7ItemResult>(items.Count);
            var groups = SplitReadGroups(items);

            foreach (var groupIndices in groups)
            {
                var groupItems = new List<S7ReadItem>(groupIndices.Count);
                foreach (var index in groupIndices)
                {
                    groupItems.Add(items[index]);
                }

                var parameters = S7CommCodec.BuildReadVarParameters(groupItems);
                var response = await ExecuteJobAsync(parameters, null, false, exchangeToken).ConfigureAwait(false);
                var groupResults = S7CommCodec.ParseReadVarResponse(response, groupItems);

                for (var i = 0; i < groupResults.Count; i++)
                {
                    var itemResult = groupResults[i];
                    results.Add(new S7ItemResult(
                        groupIndices[i],
                        itemResult.IsSuccess,
                        itemResult.Data,
                        itemResult.Error));
                }
            }

            return results;
        }

        public async Task<IReadOnlyList<S7ItemResult>> WriteItemsAsync(
            IReadOnlyList<S7WriteItem> items,
            CancellationToken exchangeToken)
        {
            var results = new List<S7ItemResult>(items.Count);
            var groups = SplitWriteGroups(items);

            foreach (var groupIndices in groups)
            {
                var groupItems = new List<S7WriteItem>(groupIndices.Count);
                foreach (var index in groupIndices)
                {
                    groupItems.Add(items[index]);
                }

                var parameters = S7CommCodec.BuildWriteVarParameters(groupItems);
                var data = S7CommCodec.BuildWriteVarData(groupItems);
                var response = await ExecuteJobAsync(parameters, data, true, exchangeToken).ConfigureAwait(false);
                var groupResults = S7CommCodec.ParseWriteVarResponse(response, groupItems);

                for (var i = 0; i < groupResults.Count; i++)
                {
                    var itemResult = groupResults[i];
                    results.Add(new S7ItemResult(
                        groupIndices[i],
                        itemResult.IsSuccess,
                        itemResult.Data,
                        itemResult.Error));
                }
            }

            return results;
        }

        private async Task<S7JobResponse> ExecuteJobAsync(
            byte[] parameters,
            byte[]? data,
            bool isWrite,
            CancellationToken exchangeToken)
        {
            var pduReference = NextPduReference();
            var pdu = S7CommCodec.BuildJob(pduReference, parameters, data);
            var frame = TpktCodec.Build(CotpCodec.BuildData(pdu));
            var sent = false;

            try
            {
                await _transport.WriteAsync(frame, exchangeToken).ConfigureAwait(false);
                sent = true;
                _trafficSink.Publish(_connectionId, "s7", TrafficDirection.Sent, frame);
            }
            catch (OperationCanceledException) when (exchangeToken.IsCancellationRequested)
            {
                if (isWrite && sent)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(S7ConnectionError.OutcomeUnknown, "写请求已发送但响应超时，写操作结果未知。"),
                        true);
                }

                throw new S7ProtocolException(
                    S7Error.Connection(
                        sent ? S7ConnectionError.Timeout : S7ConnectionError.SendFailed,
                        "发送 S7 请求超时。"),
                    true);
            }
            catch (Exception ex)
            {
                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.SendFailed, $"发送 S7 请求失败: {ex.Message}"),
                    true);
            }

            try
            {
                var parts = new List<byte[]>();
                while (true)
                {
                    var payload = await TpktCodec.ReadAsync(_transport, exchangeToken).ConfigureAwait(false);
                    _trafficSink.Publish(_connectionId, "s7", TrafficDirection.Received, TpktCodec.Build(payload));
                    var cotpData = CotpCodec.ParseData(payload);
                    parts.Add(cotpData.Data);
                    if (cotpData.EndOfTransmission)
                    {
                        break;
                    }

                    if (parts.Count >= 8)
                    {
                        throw new S7ProtocolException(
                            S7Error.Connection(S7ConnectionError.ProtocolViolation, "COTP 分段数量超限。"),
                            true);
                    }
                }

                byte[] responsePdu;
                if (parts.Count == 1)
                {
                    responsePdu = parts[0];
                }
                else
                {
                    var buffer = new ByteBuffer();
                    foreach (var part in parts)
                    {
                        buffer.Write(part);
                    }

                    responsePdu = buffer.ToArray();
                }

                _logger.LogDebug("S7 响应 PDU: {Hex}", BitConverter.ToString(responsePdu));
                return S7CommCodec.ParseAckData(responsePdu, pduReference);
            }
            catch (OperationCanceledException) when (exchangeToken.IsCancellationRequested)
            {
                if (isWrite)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(
                            S7ConnectionError.OutcomeUnknown,
                            "写请求已发送但等待响应超时，写操作结果未知。"),
                        true);
                }

                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.Timeout, "等待 S7 响应超时。"),
                    true);
            }
            catch (S7ProtocolException ex)
            {
                if (isWrite &&
                    sent &&
                    ex.Error.Category == S7ErrorCategory.Connection &&
                    (ex.Error.ConnectionError == S7ConnectionError.ReceiveFailed ||
                     ex.Error.ConnectionError == S7ConnectionError.ProtocolViolation))
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(
                            S7ConnectionError.OutcomeUnknown,
                            $"写请求已发送但未收到有效响应，写操作结果未知: {ex.Message}"),
                        true);
                }

                throw;
            }
            catch (Exception ex)
            {
                if (isWrite)
                {
                    throw new S7ProtocolException(
                        S7Error.Connection(
                            S7ConnectionError.OutcomeUnknown,
                            $"写请求已发送但未收到有效响应，写操作结果未知: {ex.Message}"),
                        true);
                }

                throw new S7ProtocolException(
                    S7Error.Connection(S7ConnectionError.ReceiveFailed, $"读取 S7 响应失败: {ex.Message}"),
                    true);
            }
        }

        private List<List<int>> SplitReadGroups(IReadOnlyList<S7ReadItem> items)
        {
            var groups = new List<List<int>>();
            var current = new List<int>();
            var responseDataSize = 0;

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var itemDataSize = item.Kind == S7ValueKind.Bit ? 1 : item.Length;
                var itemResponseSize = 4 + itemDataSize + ((itemDataSize & 1) != 0 ? 1 : 0);
                var trialCount = current.Count + 1;
                var trialRequest = 10 + 2 + 12 * trialCount;
                var trialResponse = 12 + 2 + responseDataSize + itemResponseSize;

                if (trialCount > 255 ||
                    trialRequest > NegotiatedPduSize ||
                    trialResponse > NegotiatedPduSize)
                {
                    if (current.Count == 0)
                    {
                        throw new S7ProtocolException(
                            S7Error.Request(
                                S7RequestError.PduSizeExceeded,
                                $"单条读取项长度={itemDataSize} 超出协商 PDU 长度={NegotiatedPduSize}。"),
                            false);
                    }

                    groups.Add(current);
                    current = new List<int>();
                    responseDataSize = 0;
                    trialCount = 1;
                    trialRequest = 10 + 2 + 12;
                    trialResponse = 12 + 2 + itemResponseSize;

                    if (trialRequest > NegotiatedPduSize || trialResponse > NegotiatedPduSize)
                    {
                        throw new S7ProtocolException(
                            S7Error.Request(
                                S7RequestError.PduSizeExceeded,
                                $"单条读取项长度={itemDataSize} 超出协商 PDU 长度={NegotiatedPduSize}。"),
                            false);
                    }
                }

                current.Add(i);
                responseDataSize += itemResponseSize;
            }

            if (current.Count > 0)
            {
                groups.Add(current);
            }

            return groups;
        }

        private List<List<int>> SplitWriteGroups(IReadOnlyList<S7WriteItem> items)
        {
            var groups = new List<List<int>>();
            var current = new List<int>();
            var requestDataSize = 0;

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var itemDataSize = item.Kind == S7ValueKind.Bit ? 1 : item.Data.Length;
                var itemRequestSize = 4 + itemDataSize + ((itemDataSize & 1) != 0 ? 1 : 0);
                var trialCount = current.Count + 1;
                var trialRequest = 10 + 2 + 12 * trialCount + requestDataSize + itemRequestSize;
                var trialResponse = 12 + 2 + ((trialCount + 1) / 2) * 2;

                if (trialCount > 255 ||
                    trialRequest > NegotiatedPduSize ||
                    trialResponse > NegotiatedPduSize)
                {
                    if (current.Count == 0)
                    {
                        throw new S7ProtocolException(
                            S7Error.Request(
                                S7RequestError.PduSizeExceeded,
                                $"单条写入项长度={itemDataSize} 超出协商 PDU 长度={NegotiatedPduSize}。"),
                            false);
                    }

                    groups.Add(current);
                    current = new List<int>();
                    requestDataSize = 0;
                    trialCount = 1;
                    trialRequest = 10 + 2 + 12 + itemRequestSize;
                    trialResponse = 12 + 2 + 2;

                    if (trialRequest > NegotiatedPduSize || trialResponse > NegotiatedPduSize)
                    {
                        throw new S7ProtocolException(
                            S7Error.Request(
                                S7RequestError.PduSizeExceeded,
                                $"单条写入项长度={itemDataSize} 超出协商 PDU 长度={NegotiatedPduSize}。"),
                            false);
                    }
                }

                current.Add(i);
                requestDataSize += itemRequestSize;
            }

            if (current.Count > 0)
            {
                groups.Add(current);
            }

            return groups;
        }

        private ushort NextPduReference()
        {
            _pduReference = unchecked((ushort)(_pduReference + 1));
            if (_pduReference == 0)
            {
                _pduReference = 1;
            }

            return _pduReference;
        }
    }
}
