using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Him.Application.Auditing;
using Him.Application.Configuration;
using Him.Application.Identity;
using Him.Application.Permissions;
using Him.Configuration;
using Him.Configuration.Validation;
using Him.Persistence.Repositories;

namespace Him.Application.Monitoring
{
    public sealed partial class MonitoringViewModel : ObservableObject
    {
        private readonly IPermissionService _permissionService;
        private readonly IConfigFileService _fileService;
        private readonly IConfigPromptService _promptService;
        private readonly ConfigurationWorkspace _workspace;
        private readonly TimeProvider _timeProvider;
        private readonly IAlarmHistoryDialogService _alarmHistoryDialogService;
        private readonly IAlarmHistoryRepository _alarmHistoryRepository;
        private readonly IAlarmHistoryPersistenceService _alarmHistoryPersistenceService;
        private readonly IOperationLogService _operationLogService;
        private readonly IPointHistoryRepository _pointHistoryRepository;
        private readonly IPointHistoryPersistenceService _pointHistoryPersistenceService;
        private readonly IPointHistoryDialogService _pointHistoryDialogService;
        private SynchronizationContext? _uiContext;
        private long _appliedWorkspaceVersion = -1;
        private ProjectJsonConfig? _appliedConfig;

        public MonitoringViewModel(
            IPermissionService permissionService,
            IConfigFileService fileService,
            IConfigPromptService promptService,
            ConfigurationWorkspace workspace,
            IAlarmHistoryDialogService alarmHistoryDialogService,
            IAlarmHistoryRepository alarmHistoryRepository,
            IAlarmHistoryPersistenceService alarmHistoryPersistenceService,
            IOperationLogService operationLogService,
            IPointHistoryRepository pointHistoryRepository,
            IPointHistoryPersistenceService pointHistoryPersistenceService,
            IPointHistoryDialogService pointHistoryDialogService,
            TimeProvider? timeProvider = null)
        {
            _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
            _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
            _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
            _alarmHistoryDialogService = alarmHistoryDialogService ?? throw new ArgumentNullException(nameof(alarmHistoryDialogService));
            _alarmHistoryRepository = alarmHistoryRepository ?? throw new ArgumentNullException(nameof(alarmHistoryRepository));
            _alarmHistoryPersistenceService = alarmHistoryPersistenceService ?? throw new ArgumentNullException(nameof(alarmHistoryPersistenceService));
            _operationLogService = operationLogService ?? throw new ArgumentNullException(nameof(operationLogService));
            _pointHistoryRepository = pointHistoryRepository ?? throw new ArgumentNullException(nameof(pointHistoryRepository));
            _pointHistoryPersistenceService = pointHistoryPersistenceService ?? throw new ArgumentNullException(nameof(pointHistoryPersistenceService));
            _pointHistoryDialogService = pointHistoryDialogService ?? throw new ArgumentNullException(nameof(pointHistoryDialogService));
            _timeProvider = timeProvider ?? TimeProvider.System;
            _uiContext = SynchronizationContext.Current;
        }

        public ObservableCollection<ConnectionMonitorTabViewModel> Connections { get; } =
            new ObservableCollection<ConnectionMonitorTabViewModel>();

        [ObservableProperty]
        private bool hasPermission;

        [ObservableProperty]
        private bool showTabs;

        [ObservableProperty]
        private bool showEmptyState;

        [ObservableProperty]
        private string emptyMessage = "尚未导入配置。";

        [ObservableProperty]
        private string errorMessage = string.Empty;

        [ObservableProperty]
        private string statusMessage = string.Empty;

        [ObservableProperty]
        private string configSourceText = "未加载配置文件";

        [ObservableProperty]
        private ConnectionMonitorTabViewModel? selectedConnection;

        public void Initialize()
        {
            EnsureUiContext();
            HasPermission = _permissionService.HasPermission(PermissionCodes.DevicesView);
            if (!HasPermission)
            {
                ClearTabs();
                ErrorMessage = string.Empty;
                StatusMessage = "当前账号没有设备监控权限，请联系管理员。";
                UpdateVisibility();
                return;
            }

            StatusMessage = string.Empty;
            if (_workspace.Version != _appliedWorkspaceVersion ||
                !ReferenceEquals(_workspace.CurrentConfig, _appliedConfig))
            {
                ApplyConfiguration(_workspace.CurrentConfig, _workspace.SourcePath);
            }
            else
            {
                UpdateVisibility();
            }
        }

        public void Refresh()
        {
            foreach (var connection in Connections)
            {
                connection.Refresh();
            }
        }

        public async Task ShutdownAsync()
        {
            var tabs = Connections.ToList();
            Connections.Clear();
            SelectedConnection = null;
            _appliedConfig = null;
            _appliedWorkspaceVersion = -1;
            UpdateVisibility();
            foreach (var tab in tabs)
            {
                try
                {
                    await tab.ShutdownAsync().ConfigureAwait(false);
                }
                catch
                {
                }
            }
        }

        [RelayCommand]
        private void ImportJson()
        {
            if (!HasPermission)
            {
                return;
            }

            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            string? path;
            try
            {
                path = _fileService.OpenJsonFile();
            }
            catch (Exception ex) when (IsFileFailure(ex))
            {
                ShowFileError("导入配置", $"打开文件选择窗口失败：{ex.Message}");
                return;
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            string json;
            try
            {
                json = _fileService.ReadAllText(path);
            }
            catch (Exception ex) when (IsFileFailure(ex))
            {
                ShowFileError("导入配置", $"读取配置文件失败：{ex.Message}");
                return;
            }

            var result = JsonConfigLoader.Load(json);
            if (!result.IsSuccess || result.Config == null)
            {
                ErrorMessage = "配置文件解析或校验失败：" + Environment.NewLine + FormatErrors(result.Errors);
                return;
            }

            _workspace.SetConfig(result.Config, path);
            ApplyConfiguration(result.Config, path);
            StatusMessage = $"已导入配置：{path}";
        }

        private void ApplyConfiguration(ProjectJsonConfig? config, string? sourcePath)
        {
            EnsureUiContext();
            var oldTabs = Connections.ToList();
            Connections.Clear();
            SelectedConnection = null;
            foreach (var tab in oldTabs)
            {
                _ = SafeShutdownAsync(tab);
            }

            _appliedConfig = config;
            _appliedWorkspaceVersion = _workspace.Version;
            ConfigSourceText = string.IsNullOrWhiteSpace(sourcePath) ? "未加载配置文件" : sourcePath;
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;

            if (config != null)
            {
                IReadOnlyList<MonitoringConnectionDefinition> definitions;
                try
                {
                    definitions = MonitoringConfigProjector.Project(config);
                }
                catch (Exception ex)
                {
                    ErrorMessage = $"配置投影失败：{ex.Message}";
                    UpdateVisibility();
                    return;
                }

                foreach (var definition in definitions)
                {
                    var tab = new ConnectionMonitorTabViewModel(
                        definition,
                        _timeProvider,
                        _uiContext,
                        _alarmHistoryDialogService,
                        _permissionService,
                        _alarmHistoryRepository,
                        _alarmHistoryPersistenceService,
                        _operationLogService,
                        _pointHistoryRepository,
                        _pointHistoryPersistenceService,
                        _pointHistoryDialogService);
                    Connections.Add(tab);
                    _ = tab.LoadPersistedAlarmsAsync();
                }

                SelectedConnection = Connections.FirstOrDefault();
                if (Connections.Count > 0)
                {
                    StatusMessage = $"已加载 {Connections.Count} 个连接配置。";
                }
            }

            UpdateVisibility();
        }

        private void EnsureUiContext()
        {
            if (_uiContext == null && SynchronizationContext.Current != null)
            {
                _uiContext = SynchronizationContext.Current;
            }
        }

        private void ClearTabs()
        {
            var oldTabs = Connections.ToList();
            Connections.Clear();
            SelectedConnection = null;
            foreach (var tab in oldTabs)
            {
                _ = SafeShutdownAsync(tab);
            }

            _appliedConfig = null;
            _appliedWorkspaceVersion = -1;
        }

        private void UpdateVisibility()
        {
            ShowTabs = HasPermission && Connections.Count > 0;
            ShowEmptyState = HasPermission && !ShowTabs;
            if (!ShowEmptyState)
            {
                return;
            }

            EmptyMessage = _appliedConfig == null
                ? "尚未导入 JSON 配置。请先在“系统配置”中加载或保存配置，或点击下方按钮导入 JSON 配置文件。"
                : "当前配置中没有任何连接。请在“系统配置”中添加连接后保存，或导入其他 JSON 配置文件。";
        }

        private void ShowFileError(string title, string message)
        {
            ErrorMessage = message;
            _promptService.ShowError(title, message);
        }

        private static async Task SafeShutdownAsync(ConnectionMonitorTabViewModel tab)
        {
            try
            {
                await tab.ShutdownAsync().ConfigureAwait(false);
            }
            catch
            {
            }
        }

        private static string FormatErrors(IReadOnlyList<ConfigValidationError> errors)
        {
            if (errors == null || errors.Count == 0)
            {
                return "配置无效。";
            }

            return string.Join(Environment.NewLine, errors.Select(error => error.ToString()));
        }

        private static bool IsFileFailure(Exception ex)
        {
            return ex is IOException ||
                   ex is UnauthorizedAccessException ||
                   ex is NotSupportedException ||
                   ex is ArgumentException ||
                   ex is SecurityException ||
                   ex is InvalidOperationException;
        }
    }
}
