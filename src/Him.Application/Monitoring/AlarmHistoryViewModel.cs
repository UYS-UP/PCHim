using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Him.Application.Monitoring
{
    public sealed partial class AlarmHistoryViewModel : ObservableObject, IDisposable
    {
        private readonly ConnectionMonitorTabViewModel _owner;

        public AlarmHistoryViewModel(ConnectionMonitorTabViewModel owner, PointMonitorViewModel point)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            Point = point ?? throw new ArgumentNullException(nameof(point));
            point.AlarmHistory.CollectionChanged += OnHistoryChanged;
            point.PendingAlarmHistory.CollectionChanged += OnPendingChanged;
            SelectedItem = point.PendingAlarmHistory.FirstOrDefault() ?? point.AlarmHistory.FirstOrDefault();
        }

        public PointMonitorViewModel Point { get; }

        public ObservableCollection<AlarmHistoryItem> Items => Point.AlarmHistory;

        public ObservableCollection<AlarmHistoryItem> PendingItems => Point.PendingAlarmHistory;

        public string PointTitle => string.IsNullOrWhiteSpace(Point.Name)
            ? $"{Point.DeviceId}/{Point.PointId}"
            : $"{Point.DeviceId}/{Point.PointId} · {Point.Name}";

        public string PendingCountText => $"待确认 {Point.PendingAlarmHistory.Count} 条";

        public bool HasHistory => Point.AlarmHistory.Count > 0;

        public bool CanAcknowledge => _owner.CanAcknowledgeAlarms;

        public bool CanAcknowledgeSelected => CanAcknowledge && SelectedItem != null && SelectedItem.CanAcknowledge;

        public bool CanAcknowledgeAll => CanAcknowledge && Point.PendingAlarmHistory.Count > 0;

        public string PermissionHint => CanAcknowledge ? string.Empty : "当前账号没有报警确认权限（alarms.ack），仅可查看报警历史。";

        public bool ShowPermissionHint => !CanAcknowledge;

        [ObservableProperty]
        private AlarmHistoryItem? selectedItem;

        [ObservableProperty]
        private string errorMessage = string.Empty;

        [ObservableProperty]
        private string statusMessage = string.Empty;

        partial void OnSelectedItemChanged(AlarmHistoryItem? value)
        {
            OnPropertyChanged(nameof(CanAcknowledgeSelected));
        }

        [RelayCommand]
        private async Task AcknowledgeSelectedAsync()
        {
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            if (!CanAcknowledge)
            {
                ErrorMessage = "权限不足：没有报警确认权限（alarms.ack）。";
                return;
            }

            var item = SelectedItem;
            if (item == null)
            {
                ErrorMessage = "请先选择一条报警记录。";
                return;
            }

            if (!item.RequiresAcknowledgment)
            {
                ErrorMessage = "当前选中的报警不需要确认。";
                return;
            }

            var summary = item.Summary;
            var success = await _owner.AcknowledgeAlarmAsync(item);
            if (success)
            {
                StatusMessage = $"已确认报警：{summary}";
            }
            else
            {
                ErrorMessage = string.IsNullOrEmpty(_owner.ErrorMessage) ? "确认报警失败。" : _owner.ErrorMessage;
            }

            NotifyCounters();
        }

        [RelayCommand]
        private async Task AcknowledgeAllAsync()
        {
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            if (!CanAcknowledge)
            {
                ErrorMessage = "权限不足：没有报警确认权限（alarms.ack）。";
                return;
            }

            var pending = Point.PendingAlarmHistory.ToList();
            if (pending.Count == 0)
            {
                StatusMessage = "当前没有待确认的报警。";
                return;
            }

            var successCount = 0;
            var lastError = string.Empty;
            foreach (var item in pending)
            {
                if (await _owner.AcknowledgeAlarmAsync(item))
                {
                    successCount++;
                }
                else
                {
                    lastError = _owner.ErrorMessage;
                }
            }

            if (successCount > 0)
            {
                StatusMessage = $"已确认 {successCount} 条报警。";
            }

            if (successCount < pending.Count)
            {
                ErrorMessage = string.IsNullOrEmpty(lastError) ? "部分报警确认失败。" : lastError;
            }

            NotifyCounters();
        }

        [RelayCommand]
        private void Refresh()
        {
            _owner.Refresh();
            NotifyCounters();
        }

        public void Dispose()
        {
            Point.AlarmHistory.CollectionChanged -= OnHistoryChanged;
            Point.PendingAlarmHistory.CollectionChanged -= OnPendingChanged;
        }

        private void OnHistoryChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged(nameof(HasHistory));
            NotifyCounters();
        }

        private void OnPendingChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            NotifyCounters();
        }

        private void NotifyCounters()
        {
            OnPropertyChanged(nameof(PendingCountText));
            OnPropertyChanged(nameof(HasHistory));
            OnPropertyChanged(nameof(CanAcknowledge));
            OnPropertyChanged(nameof(CanAcknowledgeSelected));
            OnPropertyChanged(nameof(CanAcknowledgeAll));
            OnPropertyChanged(nameof(PermissionHint));
            OnPropertyChanged(nameof(ShowPermissionHint));
        }
    }
}
