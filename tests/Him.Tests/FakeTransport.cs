using System.IO;
using System.Threading.Channels;
using Him.Protocol.Modbus.Transport;

namespace Him.Tests;

internal sealed class FakeModbusRequest
{
    private FakeModbusRequest(ushort transactionId, byte unitId, byte[] pdu)
    {
        TransactionId = transactionId;
        UnitId = unitId;
        Pdu = pdu;
    }

    public FakeModbusRequest(byte unitId, byte[] pdu)
        : this(0, unitId, pdu)
    {
    }

    public ushort TransactionId { get; }

    public byte UnitId { get; }

    public byte[] Pdu { get; }

    public byte FunctionCode => Pdu[0];

    public static FakeModbusRequest Parse(byte[] adu)
    {
        if (adu.Length < 8)
        {
            throw new InvalidDataException("请求帧长度不足。");
        }

        var transactionId = (ushort)((adu[0] << 8) | adu[1]);
        var length = (adu[4] << 8) | adu[5];
        var unitId = adu[6];
        var pduLength = length - 1;
        var pdu = new byte[pduLength];
        Array.Copy(adu, 7, pdu, 0, pduLength);
        return new FakeModbusRequest(transactionId, unitId, pdu);
    }

    public static byte[] BuildResponseAdu(FakeModbusRequest request, byte[] pdu)
    {
        var adu = new byte[7 + pdu.Length];
        adu[0] = (byte)(request.TransactionId >> 8);
        adu[1] = (byte)request.TransactionId;
        adu[2] = 0;
        adu[3] = 0;
        var length = pdu.Length + 1;
        adu[4] = (byte)(length >> 8);
        adu[5] = (byte)length;
        adu[6] = request.UnitId;
        Array.Copy(pdu, 0, adu, 7, pdu.Length);
        return adu;
    }
}

internal sealed class FakeTransport : ITransport
{
    private sealed class OpenState
    {
        public readonly Channel<byte[]> Responses = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });

        public readonly CancellationTokenSource ClosedCts = new();
        public byte[]? CurrentChunk;
        public int Offset;
        public bool Closed;
    }

    private readonly object _sync = new();
    private readonly List<FakeModbusRequest> _requests = new();
    private readonly List<DateTime> _openAttemptTimes = new();
    private OpenState? _state;

    public Func<FakeModbusRequest, CancellationToken, Task<byte[]?>>? Handler { get; set; }

    public Exception? OpenException { get; set; }

    public int OpenAttempts { get; private set; }

    public IReadOnlyList<DateTime> OpenAttemptTimes
    {
        get
        {
            lock (_sync)
            {
                return _openAttemptTimes.ToArray();
            }
        }
    }

    public int OpenCount { get; private set; }

    public int CloseCount { get; private set; }

    public bool IsOpen
    {
        get
        {
            lock (_sync)
            {
                return _state != null && !_state.Closed;
            }
        }
    }

    public IReadOnlyList<FakeModbusRequest> Requests
    {
        get
        {
            lock (_sync)
            {
                return _requests.ToArray();
            }
        }
    }

    public Task OpenAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var openException = OpenException;
        lock (_sync)
        {
            OpenAttempts++;
            _openAttemptTimes.Add(DateTime.UtcNow);
        }

        if (openException != null)
        {
            return Task.FromException(openException);
        }

        lock (_sync)
        {
            if (_state != null && !_state.Closed)
            {
                return Task.CompletedTask;
            }

            _state = new OpenState();
            OpenCount++;
        }

        return Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        OpenState? state;
        lock (_sync)
        {
            state = _state;
            if (state == null || state.Closed)
            {
                return Task.CompletedTask;
            }

            state.Closed = true;
            _state = null;
            CloseCount++;
        }

        state.ClosedCts.Cancel();
        state.Responses.Writer.TryComplete(new IOException("传输已关闭。"));
        return Task.CompletedTask;
    }

    public Task DiscardInputAsync()
    {
        return Task.CompletedTask;
    }

    public Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OpenState? state;
        lock (_sync)
        {
            state = _state;
            if (state == null || state.Closed)
            {
                throw new IOException("传输未打开。");
            }
        }

        var request = FakeModbusRequest.Parse(buffer.ToArray());
        lock (_sync)
        {
            _requests.Add(request);
        }

        var handler = Handler;
        if (handler != null)
        {
            _ = DispatchAsync(state, request, handler);
        }

        return Task.CompletedTask;
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        OpenState? state;
        lock (_sync)
        {
            state = _state;
            if (state == null || state.Closed)
            {
                throw new IOException("传输未打开。");
            }
        }

        while (true)
        {
            lock (_sync)
            {
                if (state.CurrentChunk != null)
                {
                    var remaining = state.CurrentChunk.Length - state.Offset;
                    var count = Math.Min(remaining, buffer.Length);
                    state.CurrentChunk.AsSpan(state.Offset, count).CopyTo(buffer.Span);
                    state.Offset += count;
                    if (state.Offset >= state.CurrentChunk.Length)
                    {
                        state.CurrentChunk = null;
                        state.Offset = 0;
                    }

                    return count;
                }
            }

            if (!await state.Responses.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new IOException("传输已关闭。");
            }

            if (state.Responses.Reader.TryRead(out var chunk))
            {
                lock (_sync)
                {
                    state.CurrentChunk = chunk;
                    state.Offset = 0;
                }
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        return new ValueTask(CloseAsync());
    }

    private async Task DispatchAsync(
        OpenState state,
        FakeModbusRequest request,
        Func<FakeModbusRequest, CancellationToken, Task<byte[]?>> handler)
    {
        try
        {
            var pdu = await handler(request, state.ClosedCts.Token).ConfigureAwait(false);
            if (pdu == null)
            {
                return;
            }

            state.Responses.Writer.TryWrite(FakeModbusRequest.BuildResponseAdu(request, pdu));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            state.Responses.Writer.TryComplete(ex);
        }
    }
}
