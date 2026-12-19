using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Him.Alarms;
using Him.Core.Points;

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
        private DateTimeOffset _lastChangedAtUtc;
        private AlarmEventType _lastEventType;
        private bool _isClosed;
        private string _closeReason = string.Empty;

        public AlarmHistoryItem(
            PointAlarmSnapshot snapshot,
            DateTimeOffset timestampUtc,
            AlarmEventType eventType,
            string pointName)
        {
            PointKey = snapshot.PointKey;
            PointName = pointName ?? string.Empty;
            _lastChangedAtUtc = timestampUtc;
            _lastEventType = eventType;
            ApplySnapshot(snapshot, timestampUtc, eventType);
        }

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

        public DateTimeOffset LastChangedAtUtc => _lastChangedAtUtc;

        public AlarmEventType LastEventType => _lastEventType;

        public bool IsClosed => _isClosed;

        public string CloseReason => _closeReason;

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

            _acknowledgedAtUtc = snapshot.AcknowledgedAtUtc;
            _returnedAtUtc = snapshot.ReturnedAtUtc;
            _lastChangedAtUtc = timestampUtc;
            _lastEventType = eventType;
            NotifyComputed();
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
            OnPropertyChanged(nameof(LastChangedAtUtc));
            OnPropertyChanged(nameof(LastEventType));
            OnPropertyChanged(nameof(IsClosed));
            OnPropertyChanged(nameof(CloseReason));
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
