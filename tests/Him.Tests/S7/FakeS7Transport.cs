using System.IO;
using System.Threading.Channels;
using Him.Connections.Transport;

namespace Him.Tests.S7;

internal sealed class FakeS7Transport : ITransport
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
    private readonly List<byte[]> _requests = new();
    private readonly List<DateTime> _openAttemptTimes = new();
    private OpenState? _state;

    public Func<byte[], CancellationToken, Task<byte[]?>>? Handler { get; set; }

    public Func<byte[], IReadOnlyList<byte[]>>? ChunkSplitter { get; set; }

    public Exception? OpenException { get; set; }

    public int OpenAttempts { get; private set; }

    public int OpenCount { get; private set; }

    public int CloseCount { get; private set; }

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

    public IReadOnlyList<byte[]> Requests
    {
        get
        {
            lock (_sync)
            {
                return _requests.ToArray();
            }
        }
    }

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
        state.Responses.Writer.TryComplete(new IOException("S7 传输已关闭。"));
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
        byte[] request;
        lock (_sync)
        {
            state = _state;
            if (state == null || state.Closed)
            {
                throw new IOException("S7 传输未打开。");
            }

            request = buffer.ToArray();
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
                throw new IOException("S7 传输未打开。");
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
                throw new IOException("S7 传输已关闭。");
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
        byte[] request,
        Func<byte[], CancellationToken, Task<byte[]?>> handler)
    {
        try
        {
            var response = await handler(request, state.ClosedCts.Token).ConfigureAwait(false);
            if (response == null)
            {
                return;
            }

            var splitter = ChunkSplitter;
            var chunks = splitter != null ? splitter(response) : new[] { response };
            foreach (var chunk in chunks)
            {
                if (chunk.Length > 0)
                {
                    state.Responses.Writer.TryWrite(chunk);
                }
            }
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
