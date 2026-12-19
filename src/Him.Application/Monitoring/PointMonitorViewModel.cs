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
        private bool isTrendChecked;

        [ObservableProperty]
        private bool isSelected;

        [ObservableProperty]
        private string alarmText = string.Empty;

        [ObservableProperty]
        private bool hasAlarm;

        [ObservableProperty]
        private bool hasTrendData;

        partial void OnIsTrendCheckedChanged(bool value)
        {
            _owner.RefreshTrendSelection();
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

        public void SetAlarm(AlarmLevel? level)
        {
            if (level.HasValue)
            {
                HasAlarm = true;
                AlarmText = PointValueFormatter.FormatAlarmLevel(level.Value);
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
    }
}
