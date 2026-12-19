using System;
using Him.Connections.Traffic;

namespace Him.Application.Monitoring
{
    public sealed class TrafficLogEntry
    {
        public TrafficLogEntry(TrafficFrame frame)
        {
            if (frame == null)
            {
                throw new ArgumentNullException(nameof(frame));
            }

            TimestampUtc = frame.TimestampUtc;
            Direction = frame.Direction;
            Protocol = frame.Protocol;
            Hex = frame.Hex;
            Length = frame.Data.Length;
        }

        public DateTimeOffset TimestampUtc { get; }

        public TrafficDirection Direction { get; }

        public string Protocol { get; }

        public string Hex { get; }

        public int Length { get; }

        public string Format()
        {
            var time = TimestampUtc.ToLocalTime().ToString("HH:mm:ss.fff");
            var direction = Direction == TrafficDirection.Sent ? "TX" : "RX";
            var protocol = string.IsNullOrEmpty(Protocol) ? string.Empty : $" [{Protocol}]";
            return $"{time} [{direction}]{protocol} {Length} bytes  {Hex}";
        }
    }
}
