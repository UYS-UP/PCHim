using System;

namespace Him.Persistence.Entities
{
    public sealed class PointHistoryRecord
    {
        public long Id { get; set; }

        public string ConnectionId { get; set; } = string.Empty;

        public string DeviceId { get; set; } = string.Empty;

        public string PointId { get; set; } = string.Empty;

        public string PointName { get; set; } = string.Empty;

        public string Unit { get; set; } = string.Empty;

        public int DataType { get; set; }

        public int ValueKind { get; set; }

        public double? ValueNumber { get; set; }

        public string ValueText { get; set; } = string.Empty;

        public int Quality { get; set; }

        public DateTime TimestampUtc { get; set; }

        public long TimestampMs { get; set; }

        public long Sequence { get; set; }

        public string ErrorMessage { get; set; } = string.Empty;
    }
}
