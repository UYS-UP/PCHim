using System.Threading;
using System.Threading.Tasks;
using System.Threading.Channels;

namespace Him.Protocol.Modbus.Runtime
{
    internal enum MailboxPriority : byte
    {
        Normal = 0,
        High = 1
    }

    internal sealed class PriorityMailbox
    {
        private readonly Channel<MailboxMessage> _highPriorityMessages;
        private readonly Channel<MailboxMessage> _normalPriorityMessages;
        private readonly Channel<byte> _wakeup;

        public PriorityMailbox(int highPriorityCapacity, int normalPriorityCapacity)
        {
            _highPriorityMessages = Channel.CreateBounded<MailboxMessage>(new BoundedChannelOptions(highPriorityCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
                FullMode = BoundedChannelFullMode.Wait
            });
            _normalPriorityMessages = Channel.CreateBounded<MailboxMessage>(new BoundedChannelOptions(normalPriorityCapacity)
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

        public bool TryPost(MailboxMessage message, MailboxPriority priority)
        {
            var channel = priority == MailboxPriority.High ? _highPriorityMessages : _normalPriorityMessages;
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

        public bool TryReadHigh(out MailboxMessage? message)
        {
            return _highPriorityMessages.Reader.TryRead(out message);
        }

        public bool TryReadNormal(out MailboxMessage? message)
        {
            return _normalPriorityMessages.Reader.TryRead(out message);
        }
    }
}
