using System.Threading;
using System.Threading.Tasks;
using System.Threading.Channels;

namespace Him.Connections.Runtime
{
    public enum ConnectionMailboxPriority : byte
    {
        Normal = 0,
        High = 1
    }

    public sealed class PriorityMailbox<TMessage>
    {
        private readonly Channel<TMessage> _highPriorityMessages;
        private readonly Channel<TMessage> _normalPriorityMessages;
        private readonly Channel<byte> _wakeup;

        public PriorityMailbox(int highPriorityCapacity, int normalPriorityCapacity)
        {
            _highPriorityMessages = Channel.CreateBounded<TMessage>(new BoundedChannelOptions(highPriorityCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
                FullMode = BoundedChannelFullMode.Wait
            });
            _normalPriorityMessages = Channel.CreateBounded<TMessage>(new BoundedChannelOptions(normalPriorityCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
                FullMode = BoundedChannelFullMode.Wait
            });
            _wakeup = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
                FullMode = BoundedChannelFullMode.DropWrite
            });
        }

        public bool TryPost(TMessage message, ConnectionMailboxPriority priority)
        {
            var channel = priority == ConnectionMailboxPriority.High ? _highPriorityMessages : _normalPriorityMessages;
            if (!channel.Writer.TryWrite(message))
            {
                return false;
            }

            _wakeup.Writer.TryWrite(0);
            return true;
        }

        public async Task WaitForSignalAsync(CancellationToken cancellationToken)
        {
            await _wakeup.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        public bool TryReadHigh(out TMessage? message)
        {
            return _highPriorityMessages.Reader.TryRead(out message);
        }

        public bool TryReadNormal(out TMessage? message)
        {
            return _normalPriorityMessages.Reader.TryRead(out message);
        }
    }
}
