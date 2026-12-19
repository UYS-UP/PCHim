using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Him.Application.Auditing;
using Him.Application.Identity;
using Him.Application.Permissions;
using Him.Configuration;
using Him.Configuration.Validation;

namespace Him.Application.Configuration
{
    public sealed partial class ConfigurationViewModel : ObservableObject
    {
        private readonly IPermissionService _permissionService;
        private readonly IConfigFileService _fileService;
        private readonly IConfigPromptService _promptService;
        private readonly ConfigurationWorkspace? _workspace;
        private readonly IOperationLogService? _operationLog;
        private bool _syncingSelection;
        private long _workspaceVersion = -1;

        public ConfigurationViewModel(
            IPermissionService permissionService,
            IConfigFileService fileService,
            IConfigPromptService promptService,
            ConfigurationWorkspace? workspace = null,
            IOperationLogService? operationLog = null)
        {
            _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
            _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
            _workspace = workspace;
            _operationLog = operationLog;
        }

        public ObservableCollection<ConnectionNodeViewModel> Connections { get; } = new ObservableCollection<ConnectionNodeViewModel>();

        [ObservableProperty]
        private bool hasPermission;

        [ObservableProperty]
        private ConfigNodeViewModel? selectedNode;

        [ObservableProperty]
        private string searchText = string.Empty;

        [ObservableProperty]
        private string errorMessage = string.Empty;

        [ObservableProperty]
        private string statusMessage = string.Empty;

        [ObservableProperty]
        private string currentFileText = "未加载配置文件";

        [ObservableProperty]
        private bool isDirty;

        [ObservableProperty]
        private bool hasSelectedNode;

        [ObservableProperty]
        private bool canAddDevice;

        [ObservableProperty]
        private bool canAddPoint;

        [ObservableProperty]
        private bool canDeleteNode;

        [ObservableProperty]
        private ConnectionTemplateKind newConnectionType = ConnectionTemplateKind.ModbusTcp;

        public void Initialize()
        {
            HasPermission = _permissionService.HasPermission(PermissionCodes.ConfigManage);
            if (HasPermission)
            {
                if (_workspace != null)
                {
                    var version = _workspace.Version;
                    var config = _workspace.CurrentConfig;
                    var shouldLoad = config != null &&
                                     (Connections.Count == 0 || (!IsDirty && version != _workspaceVersion));
                    if (shouldLoad)
                    {
                        try
                        {
                            ApplyProject(config!);
                            CurrentFileText = _workspace.SourcePath ?? "未加载配置文件";
                            IsDirty = false;
                            StatusMessage = "已从工作区载入配置。";
                        }
                        catch (InvalidOperationException ex)
                        {
                            ErrorMessage = $"应用配置失败：{ex.Message}";
                        }
                    }

                    _workspaceVersion = version;
                }

                return;
            }

            if (SelectedNode != null)
            {
                SelectNode(null);
            }

            foreach (var connection in Connections)
            {
                DetachNode(connection);
            }

            Connections.Clear();
            IsDirty = false;
            CurrentFileText = "未加载配置文件";
            ErrorMessage = string.Empty;
            StatusMessage = "当前账号没有系统配置权限，请联系管理员。";
            UpdateCommandStates();
        }

        partial void OnSearchTextChanged(string value)
        {
            ApplyFilter();
        }

        public void SelectNode(ConfigNodeViewModel? node)
        {
            if (ReferenceEquals(SelectedNode, node))
            {
                if (node != null && !node.IsSelected)
                {
                    _syncingSelection = true;
                    try
                    {
                        node.IsSelected = true;
                    }
                    finally
                    {
                        _syncingSelection = false;
                    }
                }

                UpdateCommandStates();
                return;
            }

            _syncingSelection = true;
            try
            {
                if (SelectedNode != null)
                {
                    SelectedNode.IsSelected = false;
                }

                SelectedNode = node;
                if (node != null)
                {
                    node.IsSelected = true;
                }
            }
            finally
            {
                _syncingSelection = false;
            }

            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            HasSelectedNode = node != null;
            UpdateCommandStates();
        }

        [RelayCommand]
        private void Load()
        {
            if (!HasPermission)
            {
                return;
            }

            ClearMessages();
            string? path;
            try
            {
                path = _fileService.OpenJsonFile();
            }
            catch (Exception ex) when (IsFileFailure(ex))
            {
                ShowFileError("加载配置", $"打开文件选择窗口失败：{ex.Message}");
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
                ShowFileError("加载配置", $"读取配置文件失败：{ex.Message}");
                return;
            }

            var result = JsonConfigLoader.Load(json);
            if (!result.IsSuccess || result.Config == null)
            {
                ErrorMessage = "配置文件解析或校验失败：" + Environment.NewLine + FormatErrors(result.Errors);
                return;
            }

            if (IsDirty && !_promptService.Confirm("加载配置", "当前配置有未保存的修改，确定加载并覆盖吗？"))
            {
                return;
            }

            try
            {
                ApplyProject(result.Config);
            }
            catch (InvalidOperationException ex)
            {
                ErrorMessage = $"应用配置失败：{ex.Message}";
                return;
            }

            CurrentFileText = path;
            IsDirty = false;
            StatusMessage = $"已加载配置：{path}";
            _workspace?.SetConfig(result.Config, path);
            if (_workspace != null)
            {
                _workspaceVersion = _workspace.Version;
            }

            LogAudit("LoadConfig", path, true);
        }

        [RelayCommand]
        private void Save()
        {
            if (!HasPermission)
            {
                return;
            }

            ClearMessages();
            ProjectJsonConfig project;
            try
            {
                project = ConfigNodeFactory.ToProject(Connections);
            }
            catch (Exception ex) when (ex is FormatException || ex is InvalidOperationException)
            {
                ErrorMessage = $"保存失败：{ex.Message}";
                return;
            }

            var errors = ProjectJsonConfigValidator.Validate(project);
            if (errors.Count > 0)
            {
                ErrorMessage = "配置校验未通过，请修正后再保存：" + Environment.NewLine + FormatErrors(errors);
                LogAudit("SaveConfig", string.Empty, false, "配置校验未通过。");
                return;
            }

            string json;
            try
            {
                json = JsonConfigSerializer.Serialize(project);
            }
            catch (Exception ex) when (ex is JsonException || ex is NotSupportedException || ex is InvalidOperationException)
            {
                ErrorMessage = $"序列化配置失败：{ex.Message}";
                return;
            }

            string? path;
            try
            {
                path = _fileService.SaveJsonFile("him-config.json");
            }
            catch (Exception ex) when (IsFileFailure(ex))
            {
                ShowFileError("保存配置", $"打开文件选择窗口失败：{ex.Message}");
                return;
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            try
            {
                _fileService.WriteAllText(path, json);
            }
            catch (Exception ex) when (IsFileFailure(ex))
            {
                ShowFileError("保存配置", $"写入配置文件失败：{ex.Message}");
                return;
            }

            CurrentFileText = path;
            IsDirty = false;
            StatusMessage = $"配置已保存：{path}";
            _workspace?.SetConfig(project, path);
            if (_workspace != null)
            {
                _workspaceVersion = _workspace.Version;
            }

            LogAudit("SaveConfig", path, true);
        }

        [RelayCommand]
        private void AddConnection()
        {
            if (!HasPermission)
            {
                return;
            }

            ClearMessages();
            ConnectionNodeViewModel connection;
            try
            {
                var connectionId = NextId("conn-", Connections.Select(c => c.ConnectionId));
                connection = ConfigNodeFactory.CreateDefaultConnection(NewConnectionType, connectionId);
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException || ex is InvalidOperationException)
            {
                ErrorMessage = $"添加连接失败：{ex.Message}";
                return;
            }

            Connections.Add(connection);
            AttachNode(connection);
            ClearFilterForEdit();
            SelectNode(connection);
            IsDirty = true;
            StatusMessage = $"已添加 {connection.TypeLabel} 连接 {connection.ConnectionId} 及默认设备。";
        }

        [RelayCommand]
        private void AddDevice()
        {
            if (!HasPermission)
            {
                return;
            }

            ClearMessages();
            var connection = FindOwningConnection(SelectedNode);
            if (connection == null)
            {
                ErrorMessage = "请先选择要添加设备的连接。";
                return;
            }

            if (!connection.CanAddDevice)
            {
                ErrorMessage = "当前连接不能再添加设备：S7 连接必须且只能配置 1 个设备。";
                return;
            }

            DeviceNodeViewModel device;
            try
            {
                var deviceId = NextId("dev-", connection.Devices.Select(d => d.DeviceId));
                device = ConfigNodeFactory.CreateDefaultDevice(connection, deviceId);
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException || ex is InvalidOperationException)
            {
                ErrorMessage = $"添加设备失败：{ex.Message}";
                return;
            }

            connection.AttachDevice(device);
            AttachNode(device);
            ClearFilterForEdit();
            SelectNode(device);
            IsDirty = true;
            StatusMessage = $"已添加设备 {device.DeviceId}。";
        }

        [RelayCommand]
        private void AddPoint()
        {
            if (!HasPermission)
            {
                return;
            }

            ClearMessages();
            var device = FindOwningDevice(SelectedNode);
            if (device == null)
            {
                ErrorMessage = "请先选择要添加点位的设备。";
                return;
            }

            PointNodeViewModel point;
            try
            {
                var pointId = NextId("pt-", device.Points.Select(p => p.PointId));
                point = ConfigNodeFactory.CreateDefaultPoint(device, pointId);
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException || ex is InvalidOperationException)
            {
                ErrorMessage = $"添加点位失败：{ex.Message}";
                return;
            }

            device.AttachPoint(point);
            AttachNode(point);
            ClearFilterForEdit();
            SelectNode(point);
            IsDirty = true;
            StatusMessage = $"已添加点位 {point.PointId}。";
        }

        [RelayCommand]
        private void DeleteNode()
        {
            if (!HasPermission || SelectedNode == null)
            {
                return;
            }

            var node = SelectedNode;
            var childWarning = node switch
            {
                ConnectionNodeViewModel => "将同时删除其下所有设备和点位。",
                DeviceNodeViewModel => "将同时删除其下所有点位。",
                _ => string.Empty
            };
            if (!_promptService.Confirm("删除节点", $"确定删除 {node.TypeLabel} “{node.NodeId}” 吗？{childWarning}"))
            {
                return;
            }

            ClearMessages();
            ConfigNodeViewModel? nextSelection = null;
            if (node is ConnectionNodeViewModel connection)
            {
                var index = Connections.IndexOf(connection);
                if (Connections.Count > 1)
                {
                    nextSelection = Connections[index == Connections.Count - 1 ? index - 1 : index + 1];
                }

                DetachNode(connection);
                Connections.Remove(connection);
            }
            else if (node is DeviceNodeViewModel device && device.Parent is ConnectionNodeViewModel ownerConnection)
            {
                var index = ownerConnection.Devices.IndexOf(device);
                nextSelection = ownerConnection.Devices.Count > 1
                    ? ownerConnection.Devices[index == ownerConnection.Devices.Count - 1 ? index - 1 : index + 1]
                    : ownerConnection;
                DetachNode(device);
                ownerConnection.DetachDevice(device);
            }
            else if (node is PointNodeViewModel point && point.Parent is DeviceNodeViewModel ownerDevice)
            {
                var index = ownerDevice.Points.IndexOf(point);
                nextSelection = ownerDevice.Points.Count > 1
                    ? ownerDevice.Points[index == ownerDevice.Points.Count - 1 ? index - 1 : index + 1]
                    : ownerDevice;
                DetachNode(point);
                ownerDevice.DetachPoint(point);
            }

            SelectNode(nextSelection);
            IsDirty = true;
            StatusMessage = $"已删除 {node.TypeLabel} “{node.NodeId}”。";
        }

        private void ApplyProject(ProjectJsonConfig config)
        {
            if (SelectedNode != null)
            {
                SelectNode(null);
            }

            foreach (var connection in Connections)
            {
                DetachNode(connection);
            }

            Connections.Clear();
            var nodes = ConfigNodeFactory.FromProject(config);
            foreach (var connection in nodes)
            {
                Connections.Add(connection);
                AttachNode(connection);
            }

            if (SearchText.Length > 0)
            {
                SearchText = string.Empty;
            }
            else
            {
                ApplyFilter();
            }

            SelectNode(Connections.FirstOrDefault());
        }

        private void AttachNode(ConfigNodeViewModel node)
        {
            node.PropertyChanged += OnNodePropertyChanged;
            node.SelectionRequested += OnNodeSelectionRequested;
            if (node is ConnectionNodeViewModel connection)
            {
                foreach (var device in connection.Devices)
                {
                    AttachNode(device);
                }
            }
            else if (node is DeviceNodeViewModel device)
            {
                foreach (var point in device.Points)
                {
                    AttachNode(point);
                }
            }
            else if (node is PointNodeViewModel point)
            {
                point.LowLow.PropertyChanged += OnNodePropertyChanged;
                point.Low.PropertyChanged += OnNodePropertyChanged;
                point.High.PropertyChanged += OnNodePropertyChanged;
                point.HighHigh.PropertyChanged += OnNodePropertyChanged;
            }
        }

        private void DetachNode(ConfigNodeViewModel node)
        {
            node.PropertyChanged -= OnNodePropertyChanged;
            node.SelectionRequested -= OnNodeSelectionRequested;
            if (node is ConnectionNodeViewModel connection)
            {
                foreach (var device in connection.Devices)
                {
                    DetachNode(device);
                }
            }
            else if (node is DeviceNodeViewModel device)
            {
                foreach (var point in device.Points)
                {
                    DetachNode(point);
                }
            }
            else if (node is PointNodeViewModel point)
            {
                point.LowLow.PropertyChanged -= OnNodePropertyChanged;
                point.Low.PropertyChanged -= OnNodePropertyChanged;
                point.High.PropertyChanged -= OnNodePropertyChanged;
                point.HighHigh.PropertyChanged -= OnNodePropertyChanged;
            }

            node.Parent = null;
        }

        private void OnNodePropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ConfigNodeViewModel.IsSelected) ||
                e.PropertyName == nameof(ConfigNodeViewModel.IsVisible) ||
                e.PropertyName == nameof(ConfigNodeViewModel.IsExpanded))
            {
                return;
            }

            IsDirty = true;
        }

        private void OnNodeSelectionRequested(ConfigNodeViewModel node)
        {
            if (_syncingSelection)
            {
                return;
            }

            SelectNode(node);
        }

        private void ClearFilterForEdit()
        {
            if (SearchText.Length == 0)
            {
                ApplyFilter();
            }
            else
            {
                SearchText = string.Empty;
            }
        }

        private void ApplyFilter()
        {
            foreach (var connection in Connections)
            {
                connection.ApplyFilter(SearchText);
            }
        }

        private void UpdateCommandStates()
        {
            HasSelectedNode = SelectedNode != null;
            var connection = FindOwningConnection(SelectedNode);
            CanAddDevice = connection != null && connection.CanAddDevice;
            CanAddPoint = FindOwningDevice(SelectedNode) != null;
            CanDeleteNode = SelectedNode != null;
        }

        private static ConnectionNodeViewModel? FindOwningConnection(ConfigNodeViewModel? node)
        {
            var current = node;
            while (current != null)
            {
                if (current is ConnectionNodeViewModel connection)
                {
                    return connection;
                }

                current = current.Parent;
            }

            return null;
        }

        private static DeviceNodeViewModel? FindOwningDevice(ConfigNodeViewModel? node)
        {
            if (node is DeviceNodeViewModel device)
            {
                return device;
            }

            if (node is PointNodeViewModel point)
            {
                return point.Parent as DeviceNodeViewModel;
            }

            return null;
        }

        private static string NextId(string prefix, IEnumerable<string> existingIds)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var max = 0;
            foreach (var id in existingIds)
            {
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                used.Add(id);
                if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(id.Substring(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) &&
                    number > max)
                {
                    max = number;
                }
            }

            var suffix = max + 1;
            var candidate = prefix + suffix.ToString(CultureInfo.InvariantCulture);
            while (used.Contains(candidate))
            {
                suffix++;
                candidate = prefix + suffix.ToString(CultureInfo.InvariantCulture);
            }

            return candidate;
        }

        private void LogAudit(string action, string target, bool success, string? detail = null)
        {
            if (_operationLog == null)
            {
                return;
            }

            var actor = _permissionService.CurrentUser;
            _operationLog.Log(actor?.Id, actor?.Username ?? string.Empty, "Config", action, target, success, detail);
        }

        private void ClearMessages()
        {
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
        }

        private void ShowFileError(string title, string message)
        {
            ErrorMessage = message;
            _promptService.ShowError(title, message);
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
