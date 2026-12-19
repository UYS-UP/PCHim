using System;
using System.Threading;
using System.Threading.Tasks;

namespace Him.Protocol.Modbus.Transport
{
    public interface ITransport : IAsyncDisposable
    {
        bool IsOpen { get; }

        Task OpenAsync(TimeSpan timeout, CancellationToken cancellationToken);

        Task CloseAsync();

        Task DiscardInputAsync();

        Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken);

        Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);
    }
}
