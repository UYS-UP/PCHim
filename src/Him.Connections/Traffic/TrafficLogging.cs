using System;
using System.Threading;
using System.Threading.Channels;

namespace Him.Connections.Traffic
{
    public enum TrafficDirection : byte
    {
        Sent = 0,
        Received = 1
    }

    public sealed class TrafficFrame
    {
        public TrafficFrame(
            string connectionId,
            string protocol,
            TrafficDirection direction,
            DateTimeOffset timestampUtc,
            byte[] data)
        {
            ConnectionId = connectionId ?? string.Empty;
            Protocol = protocol ?? string.Empty;
            Direction = direction;
            TimestampUtc = timestampUtc;
            Data = data ?? Array.Empty<byte>();
            Hex = FormatHex(Data);
        }

        public string ConnectionId { get; }

        public string Protocol { get; }

        public TrafficDirection Direction { get; }

        public DateTimeOffset TimestampUtc { get; }

        public byte[] Data { get; }

        public string Hex { get; }

        private static string FormatHex(byte[] data)
        {
            if (data.Length == 0)
            {
                return string.Empty;
            }

            const string HEX_DIGITS = "0123456789ABCDEF";
            var chars = new char[data.Length * 2];
            for (var i = 0; i < data.Length; i++)
            {
                chars[i * 2] = HEX_DIGITS[data[i] >> 4];
                chars[i * 2 + 1] = HEX_DIGITS[data[i] & 0x0F];
            }

            return new string(chars);
        }
    }

    public interface ITrafficSink
    {
        void Publish(string connectionId, string protocol, TrafficDirection direction, ReadOnlySpan<byte> frame);
    }

    public sealed class NullTrafficSink : ITrafficSink
    {
        public static NullTrafficSink Instance { get; } = new NullTrafficSink();

        private NullTrafficSink()
        {
        }

        public void Publish(string connectionId, string protocol, TrafficDirection direction, ReadOnlySpan<byte> frame)
        {
        }
    }

    public sealed class TrafficLogHub : ITrafficSink
    {
        public const int DEFAULT_CAPACITY = 1024;

        private readonly Channel<TrafficFrame> _channel;
        private readonly TimeProvider _timeProvider;

        public TrafficLogHub(TimeProvider? timeProvider = null, int capacity = DEFAULT_CAPACITY)
        {
            _timeProvider = timeProvider ?? TimeProvider.System;
            _channel = Channel.CreateBounded<TrafficFrame>(new BoundedChannelOptions(capacity > 0 ? capacity : DEFAULT_CAPACITY)
            {
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false,
                FullMode = BoundedChannelFullMode.DropOldest
            });
        }

        public ChannelReader<TrafficFrame> Reader => _channel.Reader;

        public void Publish(string connectionId, string protocol, TrafficDirection direction, ReadOnlySpan<byte> frame)
        {
            var data = frame.ToArray();
            var item = new TrafficFrame(connectionId, protocol, direction, _timeProvider.GetUtcNow(), data);
            _channel.Writer.TryWrite(item);
        }

        public bool TryRead(out TrafficFrame? frame)
        {
            return _channel.Reader.TryRead(out frame);
        }
    }
}
