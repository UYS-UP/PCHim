using System;

namespace Him.Core.Points
{
    public enum PointQuality : byte
    {
        Unknown = 0,
        Good = 1,
        Bad = 2,
        Stale = 3
    }

    public readonly struct PointSample
    {
        public PointSample(
            string connectionId,
            string deviceId,
            string pointId,
            string name,
            string? unit,
            PointValueKind dataType,
            PointValue value,
            PointQuality quality,
            DateTime timestampUtc,
            long sequence,
            TimeSpan sampleDuration,
            string? errorMessage = null)
        {
            ConnectionId = connectionId;
            DeviceId = deviceId;
            PointId = pointId;
            Name = name;
            Unit = unit;
            DataType = dataType;
            Value = value;
            Quality = quality;
            TimestampUtc = timestampUtc;
            Sequence = sequence;
            SampleDuration = sampleDuration;
            ErrorMessage = errorMessage;
        }

        public string ConnectionId { get; }

        public string DeviceId { get; }

        public string PointId { get; }

        public string Name { get; }

        public string? Unit { get; }

        public PointValueKind DataType { get; }

        public PointValue Value { get; }

        public PointQuality Quality { get; }

        public DateTime TimestampUtc { get; }

        public long Sequence { get; }

        public TimeSpan SampleDuration { get; }

        public string? ErrorMessage { get; }
    }
}
