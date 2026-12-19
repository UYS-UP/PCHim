using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Him.Alarms;
using Him.Connections;
using Him.Core.Points;
using Him.Storage;

namespace Him.Application.Monitoring
{
    public sealed partial class ConnectionMonitorTabViewModel : ObservableObject
    {
        public const int MAX_LOG_ENTRIES = 300;

        private readonly MonitoringConnectionDefinition _definition;
        private readonly TimeProvider _timeProvider;
        private readonly SynchronizationContext? _uiContext;
        private readonly Dictionary<PointKey, PointMonitorViewModel> _pointsByKey =
            new Dictionary<PointKey, PointMonitorViewModel>();
        private IReadOnlyDictionary<PointKey, PointAlarmSnapshot>? _lastAlarmSnapshot;
        private MonitoringConnectionSession? _session;

        public ConnectionMonitorTabViewModel(
            MonitoringConnectionDefinition definition,
            TimeProvider? timeProvider = null,
            SynchronizationContext? uiContext = null)
        {
            _definition = definition ?? throw new ArgumentNullException(nameof(definition));
            _timeProvider = timeProvider ?? TimeProvider.System;
            _uiContext = uiContext ?? SynchronizationContext.Current;

            var colorIndex = 0;
            foreach (var deviceDefinition in definition.Devices)
            {
                var device = new DeviceMonitorViewModel(deviceDefinition, this, colorIndex);
                colorIndex += device.Points.Count;
                Devices.Add(device);
                foreach (var point in device.Points)
                {
                    _pointsByKey[point.Key] = point;
                }
            }
        }

        public MonitoringConnectionDefinition Definition => _definition;

        public string ConnectionId => _definition.ConnectionId;

        public string Name => _definition.Name;

        public string ProtocolLabel => _definition.ProtocolLabel;

        public string HeaderText => string.IsNullOrWhiteSpace(Name)
            ? $"{ConnectionId} · {ProtocolLabel}"
            : $"{Name} · {ProtocolLabel}";

        public ObservableCollection<DeviceMonitorViewModel> Devices { get; } = new ObservableCollection<DeviceMonitorViewModel>();

        public ObservableCollection<string> RuntimeLogs { get; } = new ObservableCollection<string>();

        public ObservableCollection<string> HexLogs { get; } = new ObservableCollection<string>();

        [ObservableProperty]
        private string stateText = "未连接";

        [ObservableProperty]
        private bool isConnected;

        [ObservableProperty]
        private bool isBusy;

        [ObservableProperty]
        private string connectButtonText = "连接";

        [ObservableProperty]
        private string errorMessage = string.Empty;

        [ObservableProperty]
        private string statusMessage = string.Empty;

        [ObservableProperty]
        private PointMonitorViewModel? selectedPoint;

        [ObservableProperty]
        private bool hasSelectedPoint;

        [ObservableProperty]
        private bool hasCheckedTrendPoints;

        public void RefreshTrendSelection()
        {
            var any = false;
            foreach (var device in Devices)
            {
                foreach (var point in device.Points)
                {
                    if (point.IsTrendChecked)
                    {
                        any = true;
                        break;
                    }
                }

                if (any)
                {
                    break;
                }
            }

            HasCheckedTrendPoints = any;
        }

        public void SelectPoint(PointMonitorViewModel point)
        {
            if (point == null || ReferenceEquals(SelectedPoint, point))
            {
                return;
            }

            if (SelectedPoint != null)
            {
                SelectedPoint.IsSelected = false;
            }

            point.IsSelected = true;
            SelectedPoint = point;
            HasSelectedPoint = true;
        }

        public async Task ReadPointAsync(PointMonitorViewModel point)
        {
            if (point == null || point.IsReading)
            {
                return;
            }

            SelectPoint(point);
            point.IsReading = true;
            ErrorMessage = string.Empty;
            try
            {
                var session = _session;
                if (session == null || !session.IsConnected)
                {
                    const string message = "请先连接后再单读点位。";
                    ErrorMessage = message;
                    point.ApplyError(message);
                    AddLocalLog("WARN", $"{point.DeviceId}/{point.PointId} 单读失败：{message}");
                    return;
                }

                var sample = await session.ReadSinglePointAsync(point.Definition);
                if (sample.Quality == PointQuality.Good)
                {
                    StatusMessage = $"单读 {point.PointId} 成功。";
                }
                else
                {
                    ErrorMessage = $"单读 {point.PointId} 失败：{sample.ErrorMessage}";
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"单读 {point.PointId} 失败：{ex.Message}";
                point.ApplyError(ex.Message);
                AddLocalLog("ERROR", $"{point.DeviceId}/{point.PointId} 单读异常：{ex.Message}");
            }
            finally
            {
                point.IsReading = false;
            }
        }

        public void Refresh()
        {
            if (!IsBusy)
            {
                var state = _session?.State ?? ConnectionState.Disconnected;
                IsConnected = state == ConnectionState.Connected;
                StateText = FormatState(state);
                ConnectButtonText = _session != null ? "断开" : "连接";
            }

            RefreshAlarms();
        }

        public string GetCurrentTimeText()
        {
            return _timeProvider.GetUtcNow().ToLocalTime().ToString("HH:mm:ss.fff");
        }

        public async Task ShutdownAsync()
        {
            var session = _session;
            _session = null;
            IsBusy = false;
            IsConnected = false;
            StateText = "未连接";
            ConnectButtonText = "连接";
            RefreshAlarms();
            if (session != null)
            {
                try
                {
                    await session.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                }
            }
        }

        [RelayCommand]
        private Task ToggleConnectionAsync()
        {
            return _session != null ? DisconnectAsync() : ConnectAsync();
        }

        private async Task ConnectAsync()
        {
            if (IsBusy || _session != null)
            {
                return;
            }

            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            IsBusy = true;
            IsConnected = false;
            StateText = "连接中...";
            ConnectButtonText = "连接中...";

            var session = new MonitoringConnectionSession(_definition, _timeProvider);
            session.RuntimeLogAdded += OnRuntimeLogAdded;
            session.TrafficFrameAdded += OnTrafficFrameAdded;
            session.SamplesCommitted += OnSamplesCommitted;
            try
            {
                var result = await session.ConnectAsync();
                if (result.IsSuccess)
                {
                    _session = session;
                    StatusMessage = "连接成功，正在采集。";
                }
                else
                {
                    ErrorMessage = result.ErrorMessage;
                    await session.DisposeAsync();
                }
            }
            catch (Exception ex)
            {
                ErrorMessage = $"连接异常：{ex.Message}";
                try
                {
                    await session.DisposeAsync();
                }
                catch
                {
                }
            }
            finally
            {
                IsBusy = false;
                Refresh();
            }
        }

        private async Task DisconnectAsync()
        {
            if (IsBusy)
            {
                return;
            }

            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            IsBusy = true;
            ConnectButtonText = "断开中...";
            var session = _session;
            _session = null;
            try
            {
                if (session != null)
                {
                    await session.DisposeAsync();
                }

                StatusMessage = "已断开连接。";
            }
            catch (Exception ex)
            {
                ErrorMessage = $"断开异常：{ex.Message}";
            }
            finally
            {
                IsBusy = false;
                Refresh();
            }
        }

        private void RefreshAlarms()
        {
            var snapshot = _session?.GetAlarmSnapshot();
            if (ReferenceEquals(snapshot, _lastAlarmSnapshot))
            {
                return;
            }

            _lastAlarmSnapshot = snapshot;
            foreach (var device in Devices)
            {
                var low = 0;
                var medium = 0;
                var high = 0;
                var critical = 0;
                foreach (var point in device.Points)
                {
                    if (snapshot != null && snapshot.TryGetValue(point.Key, out var alarm))
                    {
                        point.SetAlarm(alarm.Level);
                        switch (alarm.Level)
                        {
                            case AlarmLevel.Critical:
                                critical++;
                                break;
                            case AlarmLevel.High:
                                high++;
                                break;
                            case AlarmLevel.Medium:
                                medium++;
                                break;
                            default:
                                low++;
                                break;
                        }
                    }
                    else
                    {
                        point.SetAlarm(null);
                    }
                }

                device.ApplyAlarmCounts(low, medium, high, critical);
            }
        }

        private void OnSamplesCommitted(PointUpdateBatch batch)
        {
            PostToUi(() =>
            {
                foreach (var sample in batch.Samples)
                {
                    var key = new PointKey(sample.ConnectionId, sample.DeviceId, sample.PointId);
                    if (_pointsByKey.TryGetValue(key, out var point))
                    {
                        point.ApplySample(sample);
                    }
                }
            });
        }

        private void OnRuntimeLogAdded(MonitoringLogEntry entry)
        {
            PostToUi(() => AddLog(RuntimeLogs, entry.Format()));
        }

        private void OnTrafficFrameAdded(TrafficLogEntry entry)
        {
            PostToUi(() => AddLog(HexLogs, entry.Format()));
        }

        private void AddLocalLog(string level, string message)
        {
            var entry = new MonitoringLogEntry(_timeProvider.GetUtcNow(), level, "监控", message);
            AddLog(RuntimeLogs, entry.Format());
        }

        internal static void AddLog(ObservableCollection<string> logs, string line)
        {
            logs.Insert(0, line);
            while (logs.Count > MAX_LOG_ENTRIES)
            {
                logs.RemoveAt(logs.Count - 1);
            }
        }

        private void PostToUi(Action action)
        {
            var context = _uiContext;
            if (context == null || ReferenceEquals(SynchronizationContext.Current, context))
            {
                action();
                return;
            }

            context.Post(_ => action(), null);
        }

        private static string FormatState(ConnectionState state)
        {
            switch (state)
            {
                case ConnectionState.Connecting:
                    return "连接中";
                case ConnectionState.Connected:
                    return "已连接";
                case ConnectionState.Disconnecting:
                    return "断开中";
                case ConnectionState.Faulted:
                    return "故障";
                case ConnectionState.Reconnecting:
                    return "自动重连中";
                default:
                    return "未连接";
            }
        }
    }
}
