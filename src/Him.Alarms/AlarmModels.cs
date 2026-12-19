using System;
using System.Collections.Generic;
using Him.Core.Points;

namespace Him.Alarms
{
    public enum AlarmLevel : byte
    {
        Low = 0,
        Medium = 1,
        High = 2,
        Critical = 3
    }

    public enum AlarmThresholdKind : byte
    {
        LowLow = 0,
        Low = 1,
        High = 2,
        HighHigh = 3
    }

    public enum PointAlarmStatus : byte
    {
        ActiveUnacknowledged = 0,
        ActiveAcknowledged = 1,
        ReturnedUnacknowledged = 2,
        Normal = 3
    }

    public enum AlarmEventType : byte
    {
        Raised = 0,
        Escalated = 1,
        Acknowledged = 2,
        Returned = 3,
        Cleared = 4
    }

    public sealed class AlarmThresholdRule
    {
        public AlarmThresholdRule(AlarmThresholdKind kind, double value, AlarmLevel level)
        {
            Kind = kind;
            Value = value;
            Level = level;
        }

        public AlarmThresholdKind Kind { get; }

        public double Value { get; }

        public AlarmLevel Level { get; }
    }

    public sealed class PointAlarmRule
    {
        public PointAlarmRule(
            PointKey pointKey,
            IReadOnlyList<AlarmThresholdRule> thresholds,
            double deadband,
            int delayMs,
            bool latchUntilAcknowledged)
        {
            if (thresholds == null)
            {
                throw new ArgumentNullException(nameof(thresholds));
            }

            PointKey = pointKey;
            var copy = new List<AlarmThresholdRule>(thresholds);
            Thresholds = copy.AsReadOnly();
            Deadband = deadband;
            DelayMs = delayMs;
            LatchUntilAcknowledged = latchUntilAcknowledged;
        }

        public PointKey PointKey { get; }

        public IReadOnlyList<AlarmThresholdRule> Thresholds { get; }

        public double Deadband { get; }

        public int DelayMs { get; }

        public bool LatchUntilAcknowledged { get; }
    }

    public sealed class PointAlarmSnapshot
    {
        public PointAlarmSnapshot(
            PointKey pointKey,
            PointAlarmStatus status,
            AlarmLevel level,
            AlarmThresholdKind thresholdKind,
            double value,
            double threshold,
            DateTimeOffset activatedAtUtc,
            DateTimeOffset? acknowledgedAtUtc,
            DateTimeOffset? returnedAtUtc,
            bool latchUntilAcknowledged)
        {
            PointKey = pointKey;
            Status = status;
            Level = level;
            ThresholdKind = thresholdKind;
            Value = value;
            Threshold = threshold;
            ActivatedAtUtc = activatedAtUtc;
            AcknowledgedAtUtc = acknowledgedAtUtc;
            ReturnedAtUtc = returnedAtUtc;
            LatchUntilAcknowledged = latchUntilAcknowledged;
        }

        public PointKey PointKey { get; }

        public PointAlarmStatus Status { get; }

        public AlarmLevel Level { get; }

        public AlarmThresholdKind ThresholdKind { get; }

        public double Value { get; }

        public double Threshold { get; }

        public DateTimeOffset ActivatedAtUtc { get; }

        public DateTimeOffset? AcknowledgedAtUtc { get; }

        public DateTimeOffset? ReturnedAtUtc { get; }

        public bool LatchUntilAcknowledged { get; }
    }

    public sealed class AlarmEvent
    {
        public AlarmEvent(
            AlarmEventType eventType,
            PointAlarmSnapshot snapshot,
            DateTimeOffset timestampUtc)
        {
            EventType = eventType;
            Snapshot = snapshot;
            TimestampUtc = timestampUtc;
        }

        public AlarmEventType EventType { get; }

        public PointAlarmSnapshot Snapshot { get; }

        public DateTimeOffset TimestampUtc { get; }
    }
}
