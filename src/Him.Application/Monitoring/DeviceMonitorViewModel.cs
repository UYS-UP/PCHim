using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Him.Application.Monitoring
{
    public sealed partial class DeviceMonitorViewModel : ObservableObject
    {
        public DeviceMonitorViewModel(
            MonitoringDeviceDefinition definition,
            ConnectionMonitorTabViewModel owner,
            int startColorIndex)
        {
            DeviceId = definition.DeviceId;
            Name = definition.Name;
            TypeLabel = definition.TypeLabel;
            var colorIndex = startColorIndex;
            foreach (var point in definition.Points)
            {
                Points.Add(new PointMonitorViewModel(point, owner, colorIndex));
                colorIndex++;
            }
        }

        public string DeviceId { get; }

        public string Name { get; }

        public string TypeLabel { get; }

        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? DeviceId : Name;

        public ObservableCollection<PointMonitorViewModel> Points { get; } = new ObservableCollection<PointMonitorViewModel>();

        [ObservableProperty]
        private int criticalCount;

        [ObservableProperty]
        private int highCount;

        [ObservableProperty]
        private int mediumCount;

        [ObservableProperty]
        private int lowCount;

        public bool HasCriticalAlarm => CriticalCount > 0;

        public bool HasHighAlarm => HighCount > 0;

        public bool HasMediumAlarm => MediumCount > 0;

        public bool HasLowAlarm => LowCount > 0;

        public bool HasAnyAlarm => CriticalCount > 0 || HighCount > 0 || MediumCount > 0 || LowCount > 0;

        public string CriticalText => $"严重 {CriticalCount}";

        public string HighText => $"高 {HighCount}";

        public string MediumText => $"中 {MediumCount}";

        public string LowText => $"低 {LowCount}";

        partial void OnCriticalCountChanged(int value)
        {
            OnPropertyChanged(nameof(HasCriticalAlarm));
            OnPropertyChanged(nameof(HasAnyAlarm));
            OnPropertyChanged(nameof(CriticalText));
        }

        partial void OnHighCountChanged(int value)
        {
            OnPropertyChanged(nameof(HasHighAlarm));
            OnPropertyChanged(nameof(HasAnyAlarm));
            OnPropertyChanged(nameof(HighText));
        }

        partial void OnMediumCountChanged(int value)
        {
            OnPropertyChanged(nameof(HasMediumAlarm));
            OnPropertyChanged(nameof(HasAnyAlarm));
            OnPropertyChanged(nameof(MediumText));
        }

        partial void OnLowCountChanged(int value)
        {
            OnPropertyChanged(nameof(HasLowAlarm));
            OnPropertyChanged(nameof(HasAnyAlarm));
            OnPropertyChanged(nameof(LowText));
        }

        public void ApplyAlarmCounts(int low, int medium, int high, int critical)
        {
            LowCount = low;
            MediumCount = medium;
            HighCount = high;
            CriticalCount = critical;
        }
    }
}
