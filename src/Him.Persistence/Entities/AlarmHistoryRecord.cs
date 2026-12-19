using System;

namespace Him.Persistence.Entities
{
    public sealed class AlarmHistoryRecord
    {
        public string IncidentId { get; set; } = string.Empty;

        public string ConnectionId { get; set; } = string.Empty;

        public string DeviceId { get; set; } = string.Empty;

        public string PointId { get; set; } = string.Empty;

        public string PointName { get; set; } = string.Empty;

        public int Level { get; set; }

        public int ThresholdKind { get; set; }

        public double TriggerValue { get; set; }

        public double ThresholdValue { get; set; }

        public int Status { get; set; }

        public bool LatchUntilAcknowledged { get; set; } = true;

        public bool IsClosed { get; set; }

        public string CloseReason { get; set; } = string.Empty;

        public DateTime StartedAtUtc { get; set; }

        public DateTime LastChangedAtUtc { get; set; }

        public DateTime? AcknowledgedAtUtc { get; set; }

        public DateTime? ReturnedAtUtc { get; set; }

        public DateTime? ClearedAtUtc { get; set; }

        public long? AcknowledgedByUserId { get; set; }

        public string AcknowledgedByUsername { get; set; } = string.Empty;
    }
}
