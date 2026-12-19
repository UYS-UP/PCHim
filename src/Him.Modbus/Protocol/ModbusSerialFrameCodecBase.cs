using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Him.Connections.Traffic;
using Him.Connections.Transport;

namespace Him.Modbus.Protocol
{
    internal abstract class ModbusSerialFrameCodecBase : IModbusFrameCodec
    {
        private const int READ_CHUNK_SIZE = 512;

        private readonly SerialFrameBuffer _frameBuffer = new SerialFrameBuffer();
        private readonly byte[] _readChunk = new byte[READ_CHUNK_SIZE];
        private readonly long _residualFrameTimeoutTicks;
        private readonly long _interFrameSilenceTimeoutTicks;
        private readonly ITrafficSink _trafficSink;
        private readonly string _connectionId;
        private readonly string _protocol;
        private long _firstByteTimestamp;
        private long _lastByteTimestamp;

        protected ModbusSerialFrameCodecBase(
            SerialPortConfig config,
            ITrafficSink? trafficSink = null,
            string? connectionId = null,
            string? protocol = null)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            _residualFrameTimeoutTicks = TimeSpanToTimestampTicks(config.ResidualFrameTimeout);
            _interFrameSilenceTimeoutTicks = TimeSpanToTimestampTicks(config.InterFrameSilenceTimeout);
            _trafficSink = trafficSink ?? NullTrafficSink.Instance;
            _connectionId = connectionId ?? string.Empty;
            _protocol = protocol ?? string.Empty;
        }

        protected SerialPortConfig Config { get; }

        protected void PublishTraffic(TrafficDirection direction, ReadOnlySpan<byte> frame)
        {
            _trafficSink.Publish(_connectionId, _protocol, direction, frame);
        }

        protected ReadOnlySpan<byte> BufferedSpan => _frameBuffer.AsSpan();

        protected int BufferedLength => _frameBuffer.Length;

        protected abstract int MaxFrameLength { get; }

        public async Task<FrameExchangeResult> ExchangeAsync(
            ITransport transport,
            byte unitId,
            ModbusRequest request,
            CancellationToken loopToken,
            CancellationToken exchangeToken)
        {
            try
            {
                await transport.DiscardInputAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                if (loopToken.IsCancellationRequested)
                {
                    return FrameExchangeResult.LoopCancelled();
                }
            }

            ResetBuffer();
            var adu = BuildRequestAdu(unitId, request);

            try
            {
                await transport.WriteAsync(adu, exchangeToken).ConfigureAwait(false);
                PublishTraffic(TrafficDirection.Sent, adu);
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

            return await ReadResponseAsync(transport, unitId, request, loopToken, exchangeToken).ConfigureAwait(false);
        }

        protected abstract byte[] BuildRequestAdu(byte unitId, ModbusRequest request);

        protected abstract FrameParseOutcome TryParseBufferedFrame(
            ModbusRequest request,
            byte unitId,
            bool silenceElapsed,
            out FrameExchangeResult? completedResult);

        protected void DiscardBufferedPrefix(int count)
        {
            _frameBuffer.Consume(count);
            if (_frameBuffer.Length == 0)
            {
                _firstByteTimestamp = 0;
                _lastByteTimestamp = 0;
                return;
            }

            var now = Stopwatch.GetTimestamp();
            _firstByteTimestamp = now;
            _lastByteTimestamp = now;
        }

        private async Task<FrameExchangeResult> ReadResponseAsync(
            ITransport transport,
            byte unitId,
            ModbusRequest request,
            CancellationToken loopToken,
            CancellationToken exchangeToken)
        {
            try
            {
                while (true)
                {
                    if (loopToken.IsCancellationRequested)
                    {
                        return FrameExchangeResult.LoopCancelled();
                    }

                    if (exchangeToken.IsCancellationRequested)
                    {
                        return FrameExchangeResult.Failure(FrameExchangeStatus.Timeout, true, "等待响应超时。");
                    }

                    var outcome = TryParseBufferedFrame(request, unitId, IsSilenceElapsed(), out var completedResult);
                    if (outcome == FrameParseOutcome.FrameCompleted)
                    {
                        ResetBuffer();
                        if (completedResult.HasValue)
                        {
                            return completedResult.Value;
                        }

                        return FrameExchangeResult.Failure(FrameExchangeStatus.ProtocolViolation, true, "响应帧解析失败。");
                    }

                    if (_frameBuffer.Length > MaxFrameLength)
                    {
                        ResetBuffer();
                        return FrameExchangeResult.Failure(
                            FrameExchangeStatus.ProtocolViolation,
                            true,
                            $"响应帧长度超过上限 {MaxFrameLength} 字节。");
                    }

                    if (TryGetResidualTimeoutFailure(out var residualFailure))
                    {
                        ResetBuffer();
                        return residualFailure;
                    }

                    int read;
                    try
                    {
                        read = await transport.ReadAsync(_readChunk.AsMemory(), exchangeToken).ConfigureAwait(false);
                    }
                    catch (TimeoutException)
                    {
                        continue;
                    }
                    catch (OperationCanceledException) when (loopToken.IsCancellationRequested)
                    {
                        ResetBuffer();
                        return FrameExchangeResult.LoopCancelled();
                    }
                    catch (OperationCanceledException) when (exchangeToken.IsCancellationRequested)
                    {
                        ResetBuffer();
                        return FrameExchangeResult.Failure(FrameExchangeStatus.Timeout, true, "等待响应超时。");
                    }
                    catch (Exception ex)
                    {
                        ResetBuffer();
                        if (loopToken.IsCancellationRequested)
                        {
                            return FrameExchangeResult.LoopCancelled();
                        }

                        return FrameExchangeResult.Failure(FrameExchangeStatus.ReceiveFailed, true, $"读取响应失败: {ex.Message}");
                    }

                    if (read <= 0)
                    {
                        ResetBuffer();
                        return FrameExchangeResult.Failure(FrameExchangeStatus.ReceiveFailed, true, "串口读取返回 0，串口可能已关闭。");
                    }

                    Append(read);
                }
            }
            catch (Exception ex)
            {
                ResetBuffer();
                if (loopToken.IsCancellationRequested)
                {
                    return FrameExchangeResult.LoopCancelled();
                }

                return FrameExchangeResult.Failure(FrameExchangeStatus.ReceiveFailed, true, $"处理响应失败: {ex.Message}");
            }
        }

        private void Append(int count)
        {
            var now = Stopwatch.GetTimestamp();
            if (_frameBuffer.Length == 0)
            {
                _firstByteTimestamp = now;
            }

            _frameBuffer.Append(new ReadOnlySpan<byte>(_readChunk, 0, count));
            _lastByteTimestamp = now;
        }

        private void ResetBuffer()
        {
            _frameBuffer.Clear();
            _firstByteTimestamp = 0;
            _lastByteTimestamp = 0;
        }

        private bool IsSilenceElapsed()
        {
            if (_frameBuffer.Length == 0)
            {
                return false;
            }

            return Stopwatch.GetTimestamp() - _lastByteTimestamp >= _interFrameSilenceTimeoutTicks;
        }

        private bool TryGetResidualTimeoutFailure(out FrameExchangeResult result)
        {
            result = default;
            if (_frameBuffer.Length == 0)
            {
                return false;
            }

            var now = Stopwatch.GetTimestamp();
            if (now - _firstByteTimestamp >= _residualFrameTimeoutTicks ||
                now - _lastByteTimestamp >= _residualFrameTimeoutTicks)
            {
                result = FrameExchangeResult.Failure(
                    FrameExchangeStatus.Timeout,
                    true,
                    $"残帧在缓冲区超时({Config.ResidualFrameTimeout.TotalMilliseconds:0}ms)已丢弃。");
                return true;
            }

            return false;
        }

        private static long TimeSpanToTimestampTicks(TimeSpan timeout)
        {
            var ticks = (long)(timeout.TotalSeconds * Stopwatch.Frequency);
            return ticks < 1 ? 1 : ticks;
        }

        protected enum FrameParseOutcome : byte
        {
            NeedMoreData = 0,
            FrameCompleted = 1
        }
    }
}
