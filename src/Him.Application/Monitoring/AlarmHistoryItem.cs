using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Him.Alarms;
using Him.Core.Points;
using Him.Persistence.Entities;

namespace Him.Application.Monitoring
{
    public sealed class AlarmHistoryItem : ObservableObject
    {
        private AlarmLevel _level;
        private AlarmThresholdKind _thresholdKind;
        private double _value;
        private double _threshold;
        private PointAlarmStatus _status;
        private DateTimeOffset _activatedAtUtc;
        private DateTimeOffset? _acknowledgedAtUtc;
        private DateTimeOffset? _returnedAtUtc;
        private DateTimeOffset? _clearedAtUtc;
        private DateTimeOffset _lastChangedAtUtc;
        private AlarmEventType _lastEventType;
        private bool _isClosed;
        private string _closeReason = string.Empty;
        private long? _acknowledgedByUserId;
        private string _acknowledgedByUsername = string.Empty;

        public AlarmHistoryItem(
            PointAlarmSnapshot snapshot,
            DateTimeOffset timestampUtc,
            AlarmEventType eventType,
            string pointName)
        {
            IncidentId = Guid.NewGuid().ToString("N");
            IsLive = true;
            PointKey = snapshot.PointKey;
            PointName = pointName ?? string.Empty;
            _lastChangedAtUtc = timestampUtc;
            _lastEventType = eventType;
            ApplySnapshot(snapshot, timestampUtc, eventType);
        }

        public AlarmHistoryItem(AlarmHistoryRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            IncidentId = record.IncidentId;
            IsLive = false;
            PointKey = new PointKey(record.ConnectionId, record.DeviceId, record.PointId);
            PointName = record.PointName ?? string.Empty;
            _level = (AlarmLevel)record.Level;
            _thresholdKind = (AlarmThresholdKind)record.ThresholdKind;
            _value = record.TriggerValue;
            _threshold = record.ThresholdValue;
            _status = (PointAlarmStatus)record.Status;
            _activatedAtUtc = FromUtc(record.StartedAtUtc);
            _lastChangedAtUtc = FromUtc(record.LastChangedAtUtc);
            _acknowledgedAtUtc = record.AcknowledgedAtUtc.HasValue ? FromUtc(record.AcknowledgedAtUtc.Value) : (DateTimeOffset?)null;
            _returnedAtUtc = record.ReturnedAtUtc.HasValue ? FromUtc(record.ReturnedAtUtc.Value) : (DateTimeOffset?)null;
            _clearedAtUtc = record.ClearedAtUtc.HasValue ? FromUtc(record.ClearedAtUtc.Value) : (DateTimeOffset?)null;
            _isClosed = record.IsClosed;
            _closeReason = record.CloseReason ?? string.Empty;
            _acknowledgedByUserId = record.AcknowledgedByUserId;
            _acknowledgedByUsername = record.AcknowledgedByUsername ?? string.Empty;
            _lastEventType = record.IsClosed ? AlarmEventType.Cleared : AlarmEventType.Raised;
            NotifyComputed();
        }

        public string IncidentId { get; }

        public bool IsLive { get; }

        public PointKey PointKey { get; }

        public string DeviceId => PointKey.DeviceId;

        public string PointId => PointKey.PointId;

        public string PointName { get; }

        public AlarmLevel Level => _level;

        public AlarmThresholdKind ThresholdKind => _thresholdKind;

        public double Value => _value;

        public double Threshold => _threshold;

        public PointAlarmStatus Status => _status;

        public DateTimeOffset ActivatedAtUtc => _activatedAtUtc;

        public DateTimeOffset? AcknowledgedAtUtc => _acknowledgedAtUtc;

        public DateTimeOffset? ReturnedAtUtc => _returnedAtUtc;

        public DateTimeOffset? ClearedAtUtc => _clearedAtUtc;

        public DateTimeOffset LastChangedAtUtc => _lastChangedAtUtc;

        public AlarmEventType LastEventType => _lastEventType;

        public bool IsClosed => _isClosed;

        public string CloseReason => _closeReason;

        public long? AcknowledgedByUserId => _acknowledgedByUserId;

        public string AcknowledgedByUsername => _acknowledgedByUsername;

        public bool RequiresAcknowledgment =>
            !IsClosed && (Status == PointAlarmStatus.ActiveUnacknowledged || Status == PointAlarmStatus.ReturnedUnacknowledged);

        public bool CanAcknowledge => RequiresAcknowledgment;

        public string LevelText => PointValueFormatter.FormatAlarmLevel(Level);

        public string ThresholdKindText
        {
            get
            {
                switch (ThresholdKind)
                {
                    case AlarmThresholdKind.LowLow:
                        return "低低限";
                    case AlarmThresholdKind.Low:
                        return "低限";
                    case AlarmThresholdKind.High:
                        return "高限";
                    case AlarmThresholdKind.HighHigh:
                        return "高高限";
                    default:
                        return ThresholdKind.ToString();
                }
            }
        }

        public string ValueText => Value.ToString("G", CultureInfo.InvariantCulture);

        public string ThresholdText => Threshold.ToString("G", CultureInfo.InvariantCulture);

        public string TriggerTimeText =>
            (ActivatedAtUtc != default ? ActivatedAtUtc : LastChangedAtUtc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

        public string LastChangedTimeText => LastChangedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

        public string AcknowledgeTimeText =>
            AcknowledgedAtUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "--";

        public string StatusText
        {
            get
            {
                if (IsClosed)
                {
                    return string.IsNullOrEmpty(CloseReason) ? "已清除" : CloseReason;
                }

                switch (Status)
                {
                    case PointAlarmStatus.ActiveUnacknowledged:
                        return "活动·待确认";
                    case PointAlarmStatus.ActiveAcknowledged:
                        return "活动·已确认";
                    case PointAlarmStatus.ReturnedUnacknowledged:
                        return "已恢复·待确认";
                    default:
                        return "已清除";
                }
            }
        }

        public string Summary
        {
            get
            {
                var time = (ActivatedAtUtc != default ? ActivatedAtUtc : LastChangedAtUtc).ToLocalTime().ToString("HH:mm:ss");
                return $"{LevelText} · {ThresholdKindText} {ThresholdText}（当前 {ValueText}） · {StatusText} · {time}";
            }
        }

        public void SetAcknowledgedBy(long? userId, string? username)
        {
            _acknowledgedByUserId = userId;
            _acknowledgedByUsername = username ?? string.Empty;
            NotifyComputed();
        }

        public void Apply(PointAlarmSnapshot snapshot, DateTimeOffset timestampUtc, AlarmEventType eventType)
        {
            ApplySnapshot(snapshot, timestampUtc, eventType);
        }

        public void MarkClosed(string reason)
        {
            if (_isClosed && string.Equals(_closeReason, reason, StringComparison.Ordinal))
            {
                return;
            }

            _isClosed = true;
            _closeReason = reason ?? string.Empty;
            NotifyComputed();
        }

        public void MarkAcknowledgedFromHistory(
            DateTimeOffset timestampUtc,
            string reason,
            long? userId,
            string? username)
        {
            _status = PointAlarmStatus.Normal;
            _isClosed = true;
            _closeReason = reason ?? string.Empty;
            _acknowledgedAtUtc = timestampUtc;
            _clearedAtUtc = timestampUtc;
            _lastChangedAtUtc = timestampUtc;
            _lastEventType = AlarmEventType.Acknowledged;
            _acknowledgedByUserId = userId;
            _acknowledgedByUsername = username ?? string.Empty;
            NotifyComputed();
        }

        public AlarmHistoryRecord ToRecord()
        {
            return new AlarmHistoryRecord
            {
                IncidentId = IncidentId,
                ConnectionId = PointKey.ConnectionId,
                DeviceId = PointKey.DeviceId,
                PointId = PointKey.PointId,
                PointName = PointName,
                Level = (int)Level,
                ThresholdKind = (int)ThresholdKind,
                TriggerValue = Value,
                ThresholdValue = Threshold,
                Status = (int)Status,
                LatchUntilAcknowledged = true,
                IsClosed = IsClosed,
                CloseReason = CloseReason ?? string.Empty,
                StartedAtUtc = ToUtc(ActivatedAtUtc != default ? ActivatedAtUtc : LastChangedAtUtc),
                LastChangedAtUtc = ToUtc(LastChangedAtUtc),
                AcknowledgedAtUtc = AcknowledgedAtUtc.HasValue ? ToUtc(AcknowledgedAtUtc.Value) : (DateTime?)null,
                ReturnedAtUtc = ReturnedAtUtc.HasValue ? ToUtc(ReturnedAtUtc.Value) : (DateTime?)null,
                ClearedAtUtc = ClearedAtUtc.HasValue ? ToUtc(ClearedAtUtc.Value) : (DateTime?)null,
                AcknowledgedByUserId = AcknowledgedByUserId,
                AcknowledgedByUsername = AcknowledgedByUsername ?? string.Empty
            };
        }

        private void ApplySnapshot(PointAlarmSnapshot snapshot, DateTimeOffset timestampUtc, AlarmEventType eventType)
        {
            _level = snapshot.Level;
            _thresholdKind = snapshot.ThresholdKind;
            _value = snapshot.Value;
            _threshold = snapshot.Threshold;
            _status = snapshot.Status;
            if (snapshot.ActivatedAtUtc != default)
            {
                _activatedAtUtc = snapshot.ActivatedAtUtc;
            }
            else if (_activatedAtUtc == default)
            {
                _activatedAtUtc = timestampUtc;
            }

            _acknowledgedAtUtc = snapshot.AcknowledgedAtUtc;
            _returnedAtUtc = snapshot.ReturnedAtUtc;
            _lastChangedAtUtc = timestampUtc;
            _lastEventType = eventType;
            if (eventType == AlarmEventType.Cleared)
            {
                _clearedAtUtc = timestampUtc;
            }

            NotifyComputed();
        }

        private static DateTime ToUtc(DateTimeOffset value)
        {
            return value.UtcDateTime;
        }

        private static DateTimeOffset FromUtc(DateTime value)
        {
            var utc = value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
            return new DateTimeOffset(utc);
        }

        private void NotifyComputed()
        {
            OnPropertyChanged(nameof(Level));
            OnPropertyChanged(nameof(ThresholdKind));
            OnPropertyChanged(nameof(Value));
            OnPropertyChanged(nameof(Threshold));
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(ActivatedAtUtc));
            OnPropertyChanged(nameof(AcknowledgedAtUtc));
            OnPropertyChanged(nameof(ReturnedAtUtc));
            OnPropertyChanged(nameof(ClearedAtUtc));
            OnPropertyChanged(nameof(LastChangedAtUtc));
            OnPropertyChanged(nameof(LastEventType));
            OnPropertyChanged(nameof(IsClosed));
            OnPropertyChanged(nameof(CloseReason));
            OnPropertyChanged(nameof(AcknowledgedByUserId));
            OnPropertyChanged(nameof(AcknowledgedByUsername));
            OnPropertyChanged(nameof(RequiresAcknowledgment));
            OnPropertyChanged(nameof(CanAcknowledge));
            OnPropertyChanged(nameof(LevelText));
            OnPropertyChanged(nameof(ThresholdKindText));
            OnPropertyChanged(nameof(ValueText));
            OnPropertyChanged(nameof(ThresholdText));
            OnPropertyChanged(nameof(TriggerTimeText));
            OnPropertyChanged(nameof(LastChangedTimeText));
            OnPropertyChanged(nameof(AcknowledgeTimeText));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(Summary));
        }
    }
}
