using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Him.Alarms;
using Him.Application.Auditing;
using Him.Application.Identity;
using Him.Application.Permissions;
using Him.Connections;
using Him.Core.Points;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;
using Him.Storage;

namespace Him.Application.Monitoring
{
    public sealed partial class ConnectionMonitorTabViewModel : ObservableObject
    {
        public const int MAX_LOG_ENTRIES = 300;

        private readonly MonitoringConnectionDefinition _definition;
        private readonly TimeProvider _timeProvider;
        private readonly SynchronizationContext? _uiContext;
        private readonly IAlarmHistoryDialogService? _alarmHistoryDialogService;
        private readonly IPermissionService? _permissionService;
        private readonly Dictionary<PointKey, PointMonitorViewModel> _pointsByKey =
            new Dictionary<PointKey, PointMonitorViewModel>();
        private readonly IAlarmHistoryRepository? _alarmHistoryRepository;
        private readonly IAlarmHistoryPersistenceService? _alarmHistoryPersistence;
        private readonly IOperationLogService? _operationLogService;
        private readonly IPointHistoryRepository? _pointHistoryRepository;
        private readonly IPointHistoryPersistenceService? _pointHistoryPersistence;
        private readonly IPointHistoryDialogService? _pointHistoryDialogService;
        private MonitoringConnectionSession? _session;

        public ConnectionMonitorTabViewModel(
            MonitoringConnectionDefinition definition,
            TimeProvider? timeProvider = null,
            SynchronizationContext? uiContext = null,
            IAlarmHistoryDialogService? alarmHistoryDialogService = null,
            IPermissionService? permissionService = null,
            IAlarmHistoryRepository? alarmHistoryRepository = null,
            IAlarmHistoryPersistenceService? alarmHistoryPersistence = null,
            IOperationLogService? operationLogService = null,
            IPointHistoryRepository? pointHistoryRepository = null,
            IPointHistoryPersistenceService? pointHistoryPersistence = null,
            IPointHistoryDialogService? pointHistoryDialogService = null)
        {
            _definition = definition ?? throw new ArgumentNullException(nameof(definition));
            _timeProvider = timeProvider ?? TimeProvider.System;
            _uiContext = uiContext ?? SynchronizationContext.Current;
            _alarmHistoryDialogService = alarmHistoryDialogService;
            _permissionService = permissionService;
            _alarmHistoryRepository = alarmHistoryRepository;
            _alarmHistoryPersistence = alarmHistoryPersistence;
            _operationLogService = operationLogService;
            _pointHistoryRepository = pointHistoryRepository;
            _pointHistoryPersistence = pointHistoryPersistence;
            _pointHistoryDialogService = pointHistoryDialogService;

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

        public bool CanWritePoints =>
            _permissionService == null || _permissionService.HasPermission(PermissionCodes.DevicesWrite);

        public bool CanAcknowledgeAlarms =>
            _permissionService == null || _permissionService.HasPermission(PermissionCodes.AlarmsAck);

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

        public async Task WritePointAsync(PointMonitorViewModel point)
        {
            if (point == null || point.IsWriting)
            {
                return;
            }

            SelectPoint(point);
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            if (!CanWritePoints)
            {
                const string permissionMessage = "权限不足：没有设备写入权限（devices.write）。";
                ErrorMessage = permissionMessage;
                AddLocalLog("WARN", $"{point.DeviceId}/{point.PointId} 写入被拒绝：缺少 devices.write 权限。");
                LogAudit("Device", "WritePoint", PointTarget(point), false, "缺少 devices.write 权限。");
                return;
            }

            if (!point.CanWrite)
            {
                ErrorMessage = "该点位为只读或不支持写入。";
                LogAudit("Device", "WritePoint", PointTarget(point), false, "点位为只读或不支持写入。");
                return;
            }

            point.IsWriting = true;
            try
            {
                var session = _session;
                if (session == null || !session.IsConnected)
                {
                    const string message = "请先连接后再写入点位。";
                    ErrorMessage = message;
                    AddLocalLog("WARN", $"{point.DeviceId}/{point.PointId} 写入失败：{message}");
                    LogAudit("Device", "WritePoint", PointTarget(point), false, message);
                    return;
                }

                var result = await session.WritePointAsync(point.Definition, point.WriteValueText);
                if (!result.IsSuccess)
                {
                    ErrorMessage = $"写入 {point.PointId} 失败：{result.ErrorMessage}";
                    LogAudit("Device", "WritePoint", PointTarget(point), false, result.ErrorMessage);
                    return;
                }

                StatusMessage = $"写入 {point.PointId} 成功，正在回读...";
                var sample = await session.ReadSinglePointAsync(point.Definition);
                StatusMessage = sample.Quality == PointQuality.Good
                    ? $"写入 {point.PointId} 成功，回读值：{PointValueFormatter.FormatValue(sample.Value)}"
                    : $"写入 {point.PointId} 成功，但回读失败：{sample.ErrorMessage}";
                LogAudit(
                    "Device",
                    "WritePoint",
                    PointTarget(point),
                    true,
                    $"写入值={point.WriteValueText}，回读质量={PointValueFormatter.FormatQuality(sample.Quality)}");
                point.WriteValueText = string.Empty;
            }
            catch (Exception ex)
            {
                ErrorMessage = $"写入 {point.PointId} 失败：{ex.Message}";
                AddLocalLog("ERROR", $"{point.DeviceId}/{point.PointId} 写入异常：{ex.Message}");
                LogAudit("Device", "WritePoint", PointTarget(point), false, ex.Message);
            }
            finally
            {
                point.IsWriting = false;
            }
        }

        public async Task<bool> AcknowledgeAlarmAsync(AlarmHistoryItem item)
        {
            if (item == null)
            {
                return false;
            }

            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            if (!CanAcknowledgeAlarms)
            {
                ErrorMessage = "权限不足：没有报警确认权限（alarms.ack）。";
                AddLocalLog("WARN", $"确认报警 {item.DeviceId}/{item.PointId} 被拒绝：缺少 alarms.ack 权限。");
                LogAudit("Alarm", "AcknowledgeAlarm", AlarmTarget(item), false, "缺少 alarms.ack 权限。");
                return false;
            }

            if (!item.RequiresAcknowledgment)
            {
                ErrorMessage = "当前报警无需确认。";
                return false;
            }

            var operatorUser = _permissionService?.CurrentUser;
            var session = _session;
            if (item.IsLive && session != null && session.IsConnected)
            {
                try
                {
                    item.SetAcknowledgedBy(operatorUser?.Id, operatorUser?.Username);
                    var success = await session.AcknowledgeAlarmAsync(item.PointKey);
                    if (!success)
                    {
                        item.SetAcknowledgedBy(null, null);
                        ErrorMessage = $"确认报警 {item.DeviceId}/{item.PointId} 失败。";
                        LogAudit("Alarm", "AcknowledgeAlarm", AlarmTarget(item), false, "实时报警确认失败。");
                        return false;
                    }

                    StatusMessage = $"已确认报警：{item.DeviceId}/{item.PointId}";
                    RefreshAlarms();
                    EnqueueHistoryItem(item);
                    LogAudit("Alarm", "AcknowledgeAlarm", AlarmTarget(item), true, item.Summary);
                    return true;
                }
                catch (Exception ex)
                {
                    item.SetAcknowledgedBy(null, null);
                    ErrorMessage = $"确认报警 {item.DeviceId}/{item.PointId} 异常：{ex.Message}";
                    AddLocalLog("ERROR", $"确认报警异常：{ex.Message}");
                    LogAudit("Alarm", "AcknowledgeAlarm", AlarmTarget(item), false, ex.Message);
                    return false;
                }
            }

            if (_alarmHistoryRepository == null)
            {
                ErrorMessage = "报警历史存储不可用，无法确认历史报警。";
                AddLocalLog("ERROR", "确认历史报警失败：未配置报警历史仓储。");
                LogAudit("Alarm", "AcknowledgeAlarm", AlarmTarget(item), false, "报警历史仓储不可用。");
                return false;
            }

            try
            {
                var now = _timeProvider.GetUtcNow();
                var record = item.ToRecord();
                record.Status = (int)PointAlarmStatus.Normal;
                record.IsClosed = true;
                record.CloseReason = "历史记录已确认";
                record.AcknowledgedAtUtc = now.UtcDateTime;
                record.ClearedAtUtc = now.UtcDateTime;
                record.LastChangedAtUtc = now.UtcDateTime;
                record.AcknowledgedByUserId = operatorUser?.Id;
                record.AcknowledgedByUsername = operatorUser?.Username ?? string.Empty;
                await _alarmHistoryRepository.UpsertAsync(record);
                item.MarkAcknowledgedFromHistory(now, "历史记录已确认", operatorUser?.Id, operatorUser?.Username);
                if (_pointsByKey.TryGetValue(item.PointKey, out var point))
                {
                    point.SyncPendingAlarm(item);
                }

                RefreshAlarms();
                StatusMessage = $"已确认历史报警：{item.DeviceId}/{item.PointId}";
                LogAudit("Alarm", "AcknowledgeAlarm", AlarmTarget(item), true, $"{item.Summary}（历史记录）");
                return true;
            }
            catch (Exception ex)
            {
                ErrorMessage = $"确认报警 {item.DeviceId}/{item.PointId} 失败：{ex.Message}";
                AddLocalLog("ERROR", $"确认历史报警异常：{ex.Message}");
                LogAudit("Alarm", "AcknowledgeAlarm", AlarmTarget(item), false, ex.Message);
                return false;
            }
        }

        public void OpenPointHistory(PointMonitorViewModel point)
        {
            if (point == null)
            {
                return;
            }

            SelectPoint(point);
            if (_pointHistoryDialogService == null || _pointHistoryRepository == null)
            {
                ErrorMessage = "点位历史查询服务不可用。";
                return;
            }

            _pointHistoryDialogService.Show(new PointHistoryViewModel(
                _definition.ConnectionId,
                point.Definition,
                _pointHistoryRepository,
                _timeProvider));
        }

        public async Task OpenAlarmHistoryAsync(PointMonitorViewModel point)
        {
            if (point == null)
            {
                return;
            }

            SelectPoint(point);
            if (_alarmHistoryDialogService == null)
            {
                ErrorMessage = "报警历史窗口服务不可用。";
                return;
            }

            await LoadPointHistoryAsync(point);
            _alarmHistoryDialogService.Show(new AlarmHistoryViewModel(this, point));
        }

        public async Task LoadPersistedAlarmsAsync()
        {
            if (_alarmHistoryRepository == null)
            {
                return;
            }

            try
            {
                var records = await _alarmHistoryRepository.GetPendingByConnectionAsync(ConnectionId);
                foreach (var record in records)
                {
                    var key = new PointKey(record.ConnectionId, record.DeviceId, record.PointId);
                    if (_pointsByKey.TryGetValue(key, out var point))
                    {
                        point.MergePersistedHistory(new[] { new AlarmHistoryItem(record) });
                    }
                }

                RefreshAlarms();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"加载历史待确认报警失败：{ex.Message}";
                AddLocalLog("ERROR", $"加载历史待确认报警失败：{ex.Message}");
            }
        }

        public async Task LoadPointHistoryAsync(PointMonitorViewModel point)
        {
            if (_alarmHistoryRepository == null || point == null)
            {
                return;
            }

            try
            {
                var records = await _alarmHistoryRepository.GetByPointAsync(
                    ConnectionId,
                    point.DeviceId,
                    point.PointId,
                    200);
                var items = new List<AlarmHistoryItem>(records.Count);
                foreach (var record in records)
                {
                    items.Add(new AlarmHistoryItem(record));
                }

                point.MergePersistedHistory(items);
                RefreshAlarms();
            }
            catch (Exception ex)
            {
                ErrorMessage = $"加载报警历史失败：{ex.Message}";
                AddLocalLog("ERROR", $"加载报警历史失败：{ex.Message}");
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

            var session = new MonitoringConnectionSession(_definition, _timeProvider, _pointHistoryPersistence);
            session.RuntimeLogAdded += OnRuntimeLogAdded;
            session.TrafficFrameAdded += OnTrafficFrameAdded;
            session.SamplesCommitted += OnSamplesCommitted;
            session.AlarmChanged += OnAlarmChanged;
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
            foreach (var device in Devices)
            {
                var low = 0;
                var medium = 0;
                var high = 0;
                var critical = 0;
                foreach (var point in device.Points)
                {
                    AlarmLevel? level = null;
                    PointAlarmStatus? status = null;
                    if (snapshot != null && snapshot.TryGetValue(point.Key, out var alarm))
                    {
                        level = alarm.Level;
                        status = alarm.Status;
                    }
                    else if (point.PendingAlarmHistory.Count > 0)
                    {
                        var pending = point.PendingAlarmHistory[0];
                        level = pending.Level;
                        status = pending.Status;
                    }

                    point.SetAlarm(level, status);
                    if (!level.HasValue)
                    {
                        continue;
                    }

                    switch (level.Value)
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

        private void OnAlarmChanged(AlarmEvent alarmEvent)
        {
            PostToUi(() => HandleAlarmEvent(alarmEvent));
        }

        private void HandleAlarmEvent(AlarmEvent alarmEvent)
        {
            if (!_pointsByKey.TryGetValue(alarmEvent.Snapshot.PointKey, out var point))
            {
                return;
            }

            switch (alarmEvent.EventType)
            {
                case AlarmEventType.Raised:
                case AlarmEventType.Escalated:
                {
                    var closed = point.CloseOpenAlarms("已被新报警替代");
                    foreach (var oldItem in closed)
                    {
                        EnqueueHistoryItem(oldItem);
                    }

                    var newItem = new AlarmHistoryItem(
                        alarmEvent.Snapshot,
                        alarmEvent.TimestampUtc,
                        alarmEvent.EventType,
                        point.Name);
                    point.AddAlarmHistory(newItem);
                    EnqueueHistoryItem(newItem);
                    break;
                }
                case AlarmEventType.Acknowledged:
                case AlarmEventType.Returned:
                case AlarmEventType.Cleared:
                {
                    var item = point.FindLatestOpenAlarm();
                    if (item != null)
                    {
                        point.ApplyAlarmEvent(item, alarmEvent.Snapshot, alarmEvent.TimestampUtc, alarmEvent.EventType);
                        EnqueueHistoryItem(item);
                        if (alarmEvent.EventType == AlarmEventType.Cleared)
                        {
                            LogAudit("Alarm", "AlarmCleared", AlarmTarget(item), true, item.Summary);
                        }
                    }

                    break;
                }
            }

            RefreshAlarms();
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

        private void EnqueueHistoryItem(AlarmHistoryItem item)
        {
            _alarmHistoryPersistence?.Enqueue(item.ToRecord());
        }

        private string PointTarget(PointMonitorViewModel point)
        {
            return $"{ConnectionId}/{point.DeviceId}/{point.PointId}";
        }

        private static string AlarmTarget(AlarmHistoryItem item)
        {
            return $"{item.DeviceId}/{item.PointId}";
        }

        private void LogAudit(string category, string action, string target, bool success, string? detail = null)
        {
            if (_operationLogService == null)
            {
                return;
            }

            var actor = _permissionService?.CurrentUser;
            _operationLogService.Log(actor?.Id, actor?.Username ?? string.Empty, category, action, target, success, detail);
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
