using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Him.Alarms;
using Him.Core.Points;

namespace Him.Application.Monitoring
{
    public sealed partial class PointMonitorViewModel : ObservableObject
    {
        private readonly MonitoringPointDefinition _definition;
        private readonly ConnectionMonitorTabViewModel _owner;
        private readonly PointTrendBuffer _trend = new PointTrendBuffer();

        public PointMonitorViewModel(
            MonitoringPointDefinition definition,
            ConnectionMonitorTabViewModel owner,
            int trendColorIndex)
        {
            _definition = definition;
            _owner = owner;
            TrendColorIndex = trendColorIndex;
        }

        public MonitoringPointDefinition Definition => _definition;

        public PointKey Key => _definition.Key;

        public string DeviceId => _definition.DeviceId;

        public string PointId => _definition.PointId;

        public string Name => _definition.Name;

        public string Unit => _definition.Unit;

        public string Description => _definition.Description;

        public string DataTypeText => _definition.DataTypeText;

        public int IntervalMs => _definition.IntervalMs;

        public int TrendColorIndex { get; }

        public bool CanWrite => _definition.CanWrite && _owner.CanWritePoints;

        public bool CanWriteNow => CanWrite && !IsWriting;

        public string WriteHint
        {
            get
            {
                if (!_definition.CanWrite)
                {
                    return "只读点位不可写入";
                }

                if (!_owner.CanWritePoints)
                {
                    return "无设备写入权限（devices.write）";
                }

                return string.IsNullOrEmpty(Unit)
                    ? $"输入 {DataTypeText} 值："
                    : $"输入 {DataTypeText} 值（{Unit}）：";
            }
        }

        public ObservableCollection<AlarmHistoryItem> AlarmHistory { get; } = new ObservableCollection<AlarmHistoryItem>();

        public ObservableCollection<AlarmHistoryItem> PendingAlarmHistory { get; } = new ObservableCollection<AlarmHistoryItem>();

        public string AlarmHistoryButtonText =>
            HasPendingAlarmHistory ? $"报警历史（待确认 {PendingAlarmHistory.Count}）" : "报警历史";

        [ObservableProperty]
        private string valueText = "--";

        [ObservableProperty]
        private string qualityText = "未采集";

        [ObservableProperty]
        private string timestampText = "--";

        [ObservableProperty]
        private string errorMessage = string.Empty;

        [ObservableProperty]
        private bool isGood;

        [ObservableProperty]
        private bool isReading;

        [ObservableProperty]
        private bool isWriting;

        [ObservableProperty]
        private bool isTrendChecked;

        [ObservableProperty]
        private bool isSelected;

        [ObservableProperty]
        private string alarmText = string.Empty;

        [ObservableProperty]
        private bool hasAlarm;

        [ObservableProperty]
        private bool hasTrendData;

        [ObservableProperty]
        private string writeValueText = string.Empty;

        [ObservableProperty]
        private AlarmHistoryItem? selectedPendingAlarm;

        [ObservableProperty]
        private bool hasPendingAlarmHistory;

        partial void OnIsTrendCheckedChanged(bool value)
        {
            _owner.RefreshTrendSelection();
        }

        partial void OnIsWritingChanged(bool value)
        {
            OnPropertyChanged(nameof(CanWriteNow));
        }

        partial void OnHasPendingAlarmHistoryChanged(bool value)
        {
            OnPropertyChanged(nameof(AlarmHistoryButtonText));
        }

        public void ApplySample(PointSample sample)
        {
            QualityText = PointValueFormatter.FormatQuality(sample.Quality);
            TimestampText = sample.TimestampUtc.ToLocalTime().ToString("HH:mm:ss.fff");
            ErrorMessage = sample.ErrorMessage ?? string.Empty;
            IsGood = sample.Quality == PointQuality.Good;
            if (!IsGood)
            {
                ValueText = "--";
                return;
            }

            ValueText = sample.Value.IsEmpty ? "--" : PointValueFormatter.FormatValue(sample.Value);
            if (sample.Value.TryGetDouble(out var numeric))
            {
                var version = _trend.Version;
                _trend.Append(sample.TimestampUtc, numeric);
                if (_trend.Version != version)
                {
                    HasTrendData = true;
                }
            }
        }

        public void ApplyError(string message)
        {
            ValueText = "--";
            IsGood = false;
            QualityText = "异常";
            TimestampText = _owner.GetCurrentTimeText();
            ErrorMessage = message ?? string.Empty;
        }

        public void SetAlarm(AlarmLevel? level, PointAlarmStatus? status = null)
        {
            if (level.HasValue)
            {
                var suffix = status == PointAlarmStatus.ActiveAcknowledged
                    ? "·已确认"
                    : status == PointAlarmStatus.ActiveUnacknowledged || status == PointAlarmStatus.ReturnedUnacknowledged
                        ? "·待确认"
                        : string.Empty;
                HasAlarm = true;
                AlarmText = PointValueFormatter.FormatAlarmLevel(level.Value) + suffix;
            }
            else
            {
                HasAlarm = false;
                AlarmText = string.Empty;
            }
        }

        public TrendSnapshot GetTrendSnapshot()
        {
            return _trend.GetSnapshot();
        }

        internal void AddAlarmHistory(AlarmHistoryItem item)
        {
            AlarmHistory.Insert(0, item);
            SyncPendingAlarm(item);
        }

        internal AlarmHistoryItem? FindLatestOpenAlarm()
        {
            foreach (var item in AlarmHistory)
            {
                if (!item.IsClosed)
                {
                    return item;
                }
            }

            return null;
        }

        internal void ApplyAlarmEvent(
            AlarmHistoryItem item,
            PointAlarmSnapshot snapshot,
            DateTimeOffset timestampUtc,
            AlarmEventType eventType)
        {
            item.Apply(snapshot, timestampUtc, eventType);
            if (eventType == AlarmEventType.Cleared)
            {
                item.MarkClosed("已清除");
            }

            SyncPendingAlarm(item);
        }

        internal System.Collections.Generic.IReadOnlyList<AlarmHistoryItem> CloseOpenAlarms(string reason)
        {
            var closed = new System.Collections.Generic.List<AlarmHistoryItem>();
            foreach (var item in AlarmHistory)
            {
                if (!item.IsClosed)
                {
                    item.MarkClosed(reason);
                    closed.Add(item);
                }
            }

            PendingAlarmHistory.Clear();
            NotifyPendingAlarmState();
            return closed;
        }

        internal void MergePersistedHistory(IEnumerable<AlarmHistoryItem> items)
        {
            var changed = false;
            foreach (var item in items)
            {
                var exists = false;
                foreach (var existing in AlarmHistory)
                {
                    if (string.Equals(existing.IncidentId, item.IncidentId, StringComparison.Ordinal))
                    {
                        exists = true;
                        break;
                    }
                }

                if (exists)
                {
                    continue;
                }

                AlarmHistory.Add(item);
                changed = true;
            }

            if (!changed)
            {
                return;
            }

            var sorted = AlarmHistory
                .OrderByDescending(item => item.ActivatedAtUtc != default ? item.ActivatedAtUtc : item.LastChangedAtUtc)
                .ThenByDescending(item => item.LastChangedAtUtc)
                .ToList();
            AlarmHistory.Clear();
            foreach (var item in sorted)
            {
                AlarmHistory.Add(item);
                if (item.RequiresAcknowledgment && !PendingAlarmHistory.Contains(item))
                {
                    PendingAlarmHistory.Add(item);
                }
            }

            var pendingSorted = PendingAlarmHistory
                .OrderByDescending(item => item.ActivatedAtUtc != default ? item.ActivatedAtUtc : item.LastChangedAtUtc)
                .ThenByDescending(item => item.LastChangedAtUtc)
                .ToList();
            PendingAlarmHistory.Clear();
            foreach (var item in pendingSorted)
            {
                PendingAlarmHistory.Add(item);
            }

            NotifyPendingAlarmState();
        }

        internal void SyncPendingAlarm(AlarmHistoryItem item)
        {
            var contains = PendingAlarmHistory.Contains(item);
            if (item.RequiresAcknowledgment)
            {
                if (!contains)
                {
                    PendingAlarmHistory.Insert(0, item);
                }
            }
            else if (contains)
            {
                PendingAlarmHistory.Remove(item);
            }

            NotifyPendingAlarmState();
        }

        [RelayCommand]
        private void Select()
        {
            _owner.SelectPoint(this);
        }

        [RelayCommand]
        private Task SingleReadAsync()
        {
            return _owner.ReadPointAsync(this);
        }

        [RelayCommand]
        private Task WriteAsync()
        {
            return _owner.WritePointAsync(this);
        }

        [RelayCommand]
        private Task OpenAlarmHistoryAsync()
        {
            return _owner.OpenAlarmHistoryAsync(this);
        }

        [RelayCommand]
        private void OpenHistoryQuery()
        {
            _owner.OpenPointHistory(this);
        }

        private void NotifyPendingAlarmState()
        {
            HasPendingAlarmHistory = PendingAlarmHistory.Count > 0;
            if (SelectedPendingAlarm != null && !PendingAlarmHistory.Contains(SelectedPendingAlarm))
            {
                SelectedPendingAlarm = PendingAlarmHistory.FirstOrDefault();
            }

            if (SelectedPendingAlarm == null && PendingAlarmHistory.Count > 0)
            {
                SelectedPendingAlarm = PendingAlarmHistory[0];
            }

            OnPropertyChanged(nameof(AlarmHistoryButtonText));
        }
    }
}
