using Him.Application.Configuration;
using Him.Application.Permissions;
using Him.Configuration;
using Him.Persistence.Entities;
using NUnit.Framework;

namespace Him.Tests.Configuration;

[TestFixture]
public class ConfigEditorTests
{
    private const string VALID_PROJECT_JSON = """
    {
      "schemaVersion": 1,
      "connections": [
        {
          "type": "modbusTcp",
          "connectionId": "tcp-1",
          "name": "TCP",
          "host": "127.0.0.1",
          "port": 8686,
          "devices": [
            {
              "deviceId": "dev-tcp",
              "name": "TCP设备",
              "unitId": 1,
              "points": [
                {
                  "type": "modbus",
                  "pointId": "pt-temp",
                  "name": "温度",
                  "dataType": "Float32",
                  "registerType": "HoldingRegister",
                  "address": 10
                }
              ]
            }
          ]
        },
        {
          "type": "modbusRtu",
          "connectionId": "rtu-1",
          "name": "RTU",
          "portName": "COM10",
          "devices": [
            {
              "deviceId": "dev-rtu",
              "name": "RTU设备",
              "unitId": 2,
              "points": [
                {
                  "type": "modbus",
                  "pointId": "pt-count",
                  "name": "计数",
                  "dataType": "UInt16",
                  "registerType": "HoldingRegister",
                  "address": 0
                }
              ]
            }
          ]
        },
        {
          "type": "modbusAscii",
          "connectionId": "ascii-1",
          "name": "ASCII",
          "portName": "COM10",
          "devices": [
            {
              "deviceId": "dev-ascii",
              "name": "ASCII设备",
              "unitId": 3,
              "points": []
            }
          ]
        },
        {
          "type": "s7",
          "connectionId": "s7-1",
          "name": "S7",
          "host": "192.168.0.1",
          "port": 102,
          "rack": 0,
          "slot": 1,
          "devices": [
            {
              "deviceId": "dev-s7",
              "name": "S7设备",
              "points": [
                {
                  "type": "s7",
                  "pointId": "pt-speed",
                  "name": "转速",
                  "dataType": "UInt16",
                  "area": "DataBlock",
                  "dbNumber": 1,
                  "byteOffset": 0
                }
              ]
            }
          ]
        }
      ]
    }
    """;

    [Test]
    public void Load_Valid_Project_Builds_Hierarchy_And_RoundTrips_All_Types()
    {
        var env = CreateEnvironment();
        env.Files.OpenPath = @"C:\config\project.json";
        env.Files.Content[env.Files.OpenPath] = VALID_PROJECT_JSON;
        env.Files.SavePath = @"C:\config\saved.json";

        env.ViewModel.LoadCommand.Execute(null);

        Assert.That(env.ViewModel.HasPermission, Is.True);
        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(4));
        Assert.That(env.ViewModel.Connections[0], Is.InstanceOf<ModbusTcpConnectionNodeViewModel>());
        Assert.That(env.ViewModel.Connections[1], Is.InstanceOf<ModbusSerialConnectionNodeViewModel>());
        Assert.That(env.ViewModel.Connections[1].TypeLabel, Is.EqualTo("Modbus RTU"));
        Assert.That(env.ViewModel.Connections[2], Is.InstanceOf<ModbusSerialConnectionNodeViewModel>());
        Assert.That(env.ViewModel.Connections[2].TypeLabel, Is.EqualTo("Modbus ASCII"));
        Assert.That(env.ViewModel.Connections[3], Is.InstanceOf<S7ConnectionNodeViewModel>());
        Assert.That(env.ViewModel.Connections[0].Devices.Count, Is.EqualTo(1));
        Assert.That(env.ViewModel.Connections[0].Devices[0], Is.InstanceOf<ModbusDeviceNodeViewModel>());
        Assert.That(env.ViewModel.Connections[0].Devices[0].Points.Count, Is.EqualTo(1));
        Assert.That(env.ViewModel.Connections[0].Devices[0].Points[0], Is.InstanceOf<ModbusPointNodeViewModel>());
        Assert.That(env.ViewModel.Connections[3].Devices[0].Points[0], Is.InstanceOf<S7PointNodeViewModel>());
        Assert.That(env.ViewModel.SelectedNode, Is.SameAs(env.ViewModel.Connections[0]));
        Assert.That(env.ViewModel.HasSelectedNode, Is.True);
        Assert.That(env.ViewModel.IsDirty, Is.False);
        Assert.That(env.ViewModel.CurrentFileText, Is.EqualTo(env.Files.OpenPath));
        Assert.That(env.ViewModel.ErrorMessage, Is.Empty);
        Assert.That(env.Prompts.ConfirmCalls, Is.Zero);

        env.ViewModel.SaveCommand.Execute(null);

        Assert.That(env.Files.SaveDialogCalls, Is.EqualTo(1));
        Assert.That(env.Files.WriteCount, Is.EqualTo(1));
        Assert.That(env.ViewModel.IsDirty, Is.False);
        var savedJson = env.Files.Content[env.Files.SavePath];
        var loadResult = JsonConfigLoader.Load(savedJson);
        Assert.That(loadResult.IsSuccess, Is.True, string.Join("; ", loadResult.Errors));
        Assert.That(loadResult.Config!.Connections[0], Is.InstanceOf<ModbusTcpConnectionJsonConfig>());
        Assert.That(loadResult.Config.Connections[1], Is.InstanceOf<ModbusRtuConnectionJsonConfig>());
        Assert.That(loadResult.Config.Connections[2], Is.InstanceOf<ModbusAsciiConnectionJsonConfig>());
        Assert.That(loadResult.Config.Connections[3], Is.InstanceOf<S7ConnectionJsonConfig>());
        Assert.That(loadResult.Config.Connections[0].GetDevices()[0].Points[0].PointId, Is.EqualTo("pt-temp"));
        Assert.That(loadResult.Config.Connections[3].GetDevices()[0].Points[0], Is.InstanceOf<S7PointJsonConfig>());
    }

    [Test]
    public void Load_Invalid_Json_Reports_Errors_And_Does_Not_Replace_Tree()
    {
        var env = CreateEnvironment();
        env.ViewModel.AddConnectionCommand.Execute(null);
        var existingConnection = env.ViewModel.Connections[0];
        env.ViewModel.IsDirty = false;
        env.Files.OpenPath = @"C:\config\broken.json";
        env.Files.Content[env.Files.OpenPath] = "{ not valid json";

        env.ViewModel.LoadCommand.Execute(null);

        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(1));
        Assert.That(env.ViewModel.Connections[0], Is.SameAs(existingConnection));
        Assert.That(env.ViewModel.ErrorMessage, Does.Contain("解析或校验失败"));
        Assert.That(env.ViewModel.IsDirty, Is.False);
        Assert.That(env.Prompts.Errors, Is.Empty);
    }

    [Test]
    public void Load_Validation_Error_Shows_Paths_And_Preserves_Current_Tree()
    {
        var env = CreateEnvironment();
        env.ViewModel.AddConnectionCommand.Execute(null);
        env.Files.OpenPath = @"C:\config\invalid.json";
        env.Files.Content[env.Files.OpenPath] = """
        {
          "schemaVersion": 1,
          "connections": [
            {
              "type": "modbusTcp",
              "connectionId": "tcp-1",
              "host": "",
              "port": 502,
              "devices": []
            }
          ]
        }
        """;

        env.ViewModel.LoadCommand.Execute(null);

        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(1));
        Assert.That(env.ViewModel.ErrorMessage, Does.Contain("$.connections[0].host"));
        Assert.That(env.ViewModel.ErrorMessage, Does.Contain("Host 不能为空"));
    }

    [Test]
    public void Load_When_Dirty_Requires_Confirmation_And_Cancel_Keeps_Current_Tree()
    {
        var env = CreateEnvironment();
        env.ViewModel.AddConnectionCommand.Execute(null);
        var existing = env.ViewModel.Connections[0];
        env.ViewModel.IsDirty = true;
        env.Files.OpenPath = @"C:\config\project.json";
        env.Files.Content[env.Files.OpenPath] = VALID_PROJECT_JSON;
        env.Prompts.ConfirmResult = false;

        env.ViewModel.LoadCommand.Execute(null);

        Assert.That(env.Prompts.ConfirmCalls, Is.EqualTo(1));
        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(1));
        Assert.That(env.ViewModel.Connections[0], Is.SameAs(existing));
        Assert.That(env.ViewModel.CurrentFileText, Is.EqualTo("未加载配置文件"));

        env.Prompts.ConfirmResult = true;
        env.ViewModel.LoadCommand.Execute(null);

        Assert.That(env.Prompts.ConfirmCalls, Is.EqualTo(2));
        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(4));
        Assert.That(env.ViewModel.IsDirty, Is.False);
    }

    [Test]
    public void Load_File_IO_Error_Shows_Error_Prompt()
    {
        var env = CreateEnvironment();
        env.Files.OpenException = new IOException("磁盘不可用");

        env.ViewModel.LoadCommand.Execute(null);

        Assert.That(env.ViewModel.ErrorMessage, Does.Contain("磁盘不可用"));
        Assert.That(env.Prompts.Errors.Count, Is.EqualTo(1));
        Assert.That(env.Prompts.Errors[0].Title, Is.EqualTo("加载配置"));
    }

    [Test]
    public void Save_Validation_Error_Blocks_File_Dialog_And_Allows_Retry()
    {
        var env = CreateEnvironment();
        env.ViewModel.AddConnectionCommand.Execute(null);
        var connection = (ModbusTcpConnectionNodeViewModel)env.ViewModel.Connections[0];
        connection.Host = string.Empty;
        env.Files.SavePath = @"C:\config\saved.json";

        env.ViewModel.SaveCommand.Execute(null);

        Assert.That(env.ViewModel.ErrorMessage, Does.Contain("Host 不能为空"));
        Assert.That(env.Files.SaveDialogCalls, Is.Zero);
        Assert.That(env.Files.WriteCount, Is.Zero);
        Assert.That(env.ViewModel.IsDirty, Is.True);

        connection.Host = "127.0.0.1";
        env.ViewModel.SaveCommand.Execute(null);

        Assert.That(env.Files.SaveDialogCalls, Is.EqualTo(1));
        Assert.That(env.Files.WriteCount, Is.EqualTo(1));
        Assert.That(env.ViewModel.IsDirty, Is.False);
        Assert.That(env.ViewModel.StatusMessage, Does.Contain("配置已保存"));
        Assert.That(JsonConfigLoader.Load(env.Files.Content[env.Files.SavePath]).IsSuccess, Is.True);
    }

    [Test]
    public void Add_Connection_Creates_Default_Device_And_Enforces_Protocol_Rules()
    {
        var env = CreateEnvironment();
        env.ViewModel.NewConnectionType = ConnectionTemplateKind.S7;

        env.ViewModel.AddConnectionCommand.Execute(null);

        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(1));
        var s7 = env.ViewModel.Connections[0];
        Assert.That(s7, Is.InstanceOf<S7ConnectionNodeViewModel>());
        Assert.That(s7.Devices.Count, Is.EqualTo(1));
        Assert.That(s7.Devices[0], Is.InstanceOf<S7DeviceNodeViewModel>());
        Assert.That(s7.Devices[0].DeviceId, Is.EqualTo("dev-1"));
        Assert.That(env.ViewModel.CanAddDevice, Is.False);
        Assert.That(env.ViewModel.CanAddPoint, Is.False);

        env.ViewModel.AddDeviceCommand.Execute(null);
        Assert.That(s7.Devices.Count, Is.EqualTo(1));
        Assert.That(env.ViewModel.ErrorMessage, Does.Contain("S7"));

        env.ViewModel.AddPointCommand.Execute(null);
        Assert.That(s7.Devices[0].Points, Is.Empty);
        Assert.That(env.ViewModel.ErrorMessage, Does.Contain("设备"));

        env.ViewModel.SelectNode(s7.Devices[0]);
        Assert.That(env.ViewModel.CanAddPoint, Is.True);
        env.ViewModel.AddPointCommand.Execute(null);

        Assert.That(s7.Devices[0].Points.Count, Is.EqualTo(1));
        Assert.That(s7.Devices[0].Points[0], Is.InstanceOf<S7PointNodeViewModel>());
        Assert.That(s7.Devices[0].Points[0].PointId, Is.EqualTo("pt-1"));
        Assert.That(env.ViewModel.SelectedNode, Is.SameAs(s7.Devices[0].Points[0]));
        Assert.That(env.ViewModel.IsDirty, Is.True);

        env.ViewModel.NewConnectionType = ConnectionTemplateKind.ModbusRtu;
        env.ViewModel.AddConnectionCommand.Execute(null);

        var second = env.ViewModel.Connections[1];
        Assert.That(second, Is.InstanceOf<ModbusSerialConnectionNodeViewModel>());
        Assert.That(second.TypeLabel, Is.EqualTo("Modbus RTU"));
        Assert.That(second.Devices[0], Is.InstanceOf<ModbusDeviceNodeViewModel>());
        Assert.That(second.Devices[0].DeviceId, Is.EqualTo("dev-1"));
        Assert.That(((ModbusDeviceNodeViewModel)second.Devices[0]).UnitId, Is.EqualTo(1));
        Assert.That(env.ViewModel.CanAddDevice, Is.True);

        env.ViewModel.AddDeviceCommand.Execute(null);
        Assert.That(second.Devices.Count, Is.EqualTo(2));
        Assert.That(second.Devices[1].DeviceId, Is.EqualTo("dev-2"));
        Assert.That(((ModbusDeviceNodeViewModel)second.Devices[1]).UnitId, Is.EqualTo(2));
        Assert.That(env.ViewModel.SelectedNode, Is.SameAs(second.Devices[1]));

        env.ViewModel.AddPointCommand.Execute(null);
        Assert.That(second.Devices[1].Points[0], Is.InstanceOf<ModbusPointNodeViewModel>());
        Assert.That(second.Devices[1].Points[0].PointId, Is.EqualTo("pt-1"));
    }

    [Test]
    public void Alarm_Thresholds_Save_And_Invalid_Number_Blocks_Save()
    {
        var env = CreateEnvironment();
        env.ViewModel.NewConnectionType = ConnectionTemplateKind.ModbusTcp;
        env.ViewModel.AddConnectionCommand.Execute(null);
        var connection = env.ViewModel.Connections[0];
        env.ViewModel.SelectNode(connection.Devices[0]);
        env.ViewModel.AddPointCommand.Execute(null);
        var point = connection.Devices[0].Points[0];
        point.AlarmEnabled = true;
        point.LatchUntilAcknowledged = false;
        point.Deadband = 0.5;
        point.DelayMs = 1000;
        point.LowLow.ValueText = "0";
        point.LowLow.Level = AlarmLevelJsonConfig.Critical;
        point.HighHigh.ValueText = "100.5";
        point.HighHigh.Level = AlarmLevelJsonConfig.High;
        env.Files.SavePath = @"C:\config\alarm.json";

        env.ViewModel.SaveCommand.Execute(null);

        Assert.That(env.ViewModel.ErrorMessage, Is.Empty);
        var saved = JsonConfigLoader.Load(env.Files.Content[env.Files.SavePath]);
        Assert.That(saved.IsSuccess, Is.True, string.Join("; ", saved.Errors));
        var alarm = saved.Config!.Connections[0].GetDevices()[0].Points[0].Alarm!;
        Assert.That(alarm.Enabled, Is.True);
        Assert.That(alarm.LatchUntilAcknowledged, Is.False);
        Assert.That(alarm.Deadband, Is.EqualTo(0.5));
        Assert.That(alarm.DelayMs, Is.EqualTo(1000));
        Assert.That(alarm.Thresholds.LowLow!.Value, Is.EqualTo(0d));
        Assert.That(alarm.Thresholds.LowLow.Level, Is.EqualTo(AlarmLevelJsonConfig.Critical));
        Assert.That(alarm.Thresholds.HighHigh!.Value, Is.EqualTo(100.5));
        Assert.That(alarm.Thresholds.HighHigh.Level, Is.EqualTo(AlarmLevelJsonConfig.High));
        Assert.That(alarm.Thresholds.Low, Is.Null);
        Assert.That(alarm.Thresholds.High, Is.Null);

        var saveDialogCalls = env.Files.SaveDialogCalls;
        var writeCount = env.Files.WriteCount;
        point.HighHigh.ValueText = "bad-number";

        env.ViewModel.SaveCommand.Execute(null);

        Assert.That(env.ViewModel.ErrorMessage, Does.Contain("阈值"));
        Assert.That(env.Files.SaveDialogCalls, Is.EqualTo(saveDialogCalls));
        Assert.That(env.Files.WriteCount, Is.EqualTo(writeCount));
    }

    [Test]
    public void Search_Filter_Keeps_Matching_Ancestors_And_Clearing_Restores_Tree()
    {
        var env = CreateEnvironment();
        env.Files.OpenPath = @"C:\config\project.json";
        env.Files.Content[env.Files.OpenPath] = VALID_PROJECT_JSON;
        env.ViewModel.LoadCommand.Execute(null);

        env.ViewModel.SearchText = "pt-count";

        Assert.That(env.ViewModel.Connections[0].IsVisible, Is.False);
        Assert.That(env.ViewModel.Connections[1].IsVisible, Is.True);
        Assert.That(env.ViewModel.Connections[1].Devices[0].IsVisible, Is.True);
        Assert.That(env.ViewModel.Connections[1].Devices[0].Points[0].IsVisible, Is.True);
        Assert.That(env.ViewModel.Connections[2].IsVisible, Is.False);
        Assert.That(env.ViewModel.Connections[3].IsVisible, Is.False);

        env.ViewModel.SearchText = "S7";

        Assert.That(env.ViewModel.Connections[3].IsVisible, Is.True);
        Assert.That(env.ViewModel.Connections[3].Devices[0].IsVisible, Is.True);
        Assert.That(env.ViewModel.Connections[3].Devices[0].Points[0].IsVisible, Is.True);
        Assert.That(env.ViewModel.Connections[0].IsVisible, Is.False);

        env.ViewModel.SearchText = string.Empty;

        foreach (var connection in env.ViewModel.Connections)
        {
            Assert.That(connection.IsVisible, Is.True);
            Assert.That(connection.Devices[0].IsVisible, Is.True);
        }
    }

    [Test]
    public void Delete_Node_Confirms_Cascades_And_Selects_Neighbor()
    {
        var env = CreateEnvironment();
        env.ViewModel.AddConnectionCommand.Execute(null);
        env.ViewModel.AddConnectionCommand.Execute(null);
        var first = env.ViewModel.Connections[0];
        var second = env.ViewModel.Connections[1];
        env.ViewModel.SelectNode(second);
        env.ViewModel.SelectNode(second.Devices[0]);
        env.ViewModel.AddPointCommand.Execute(null);
        var point = second.Devices[0].Points[0];
        env.ViewModel.SelectNode(second.Devices[0]);

        env.Prompts.ConfirmResult = false;
        env.ViewModel.DeleteNodeCommand.Execute(null);
        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(2));
        Assert.That(second.Devices[0].Points.Count, Is.EqualTo(1));

        env.Prompts.ConfirmResult = true;
        env.ViewModel.DeleteNodeCommand.Execute(null);

        Assert.That(env.Prompts.ConfirmCalls, Is.EqualTo(2));
        Assert.That(second.Devices, Is.Empty);
        Assert.That(env.ViewModel.SelectedNode, Is.SameAs(second));
        Assert.That(point.Parent, Is.Null);
        Assert.That(env.ViewModel.IsDirty, Is.True);

        env.ViewModel.SelectNode(first);
        env.ViewModel.DeleteNodeCommand.Execute(null);

        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(1));
        Assert.That(env.ViewModel.Connections[0], Is.SameAs(second));
        Assert.That(env.ViewModel.SelectedNode, Is.SameAs(second));
    }

    [Test]
    public void Permission_Denied_Clears_Config_And_Blocks_Commands()
    {
        var env = CreateEnvironment();
        env.ViewModel.AddConnectionCommand.Execute(null);
        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(1));
        env.Permission.Allowed = false;

        env.ViewModel.Initialize();

        Assert.That(env.ViewModel.HasPermission, Is.False);
        Assert.That(env.ViewModel.Connections, Is.Empty);
        Assert.That(env.ViewModel.SelectedNode, Is.Null);
        Assert.That(env.ViewModel.IsDirty, Is.False);
        Assert.That(env.ViewModel.StatusMessage, Does.Contain("没有系统配置权限"));

        env.ViewModel.AddConnectionCommand.Execute(null);
        env.ViewModel.LoadCommand.Execute(null);
        env.ViewModel.SaveCommand.Execute(null);

        Assert.That(env.ViewModel.Connections, Is.Empty);
        Assert.That(env.Files.OpenCalls, Is.Zero);
        Assert.That(env.Files.SaveDialogCalls, Is.Zero);
    }

    private static TestEnvironment CreateEnvironment()
    {
        var permission = new FakePermissionService();
        var files = new FakeFileService();
        var prompts = new FakePromptService();
        var viewModel = new ConfigurationViewModel(permission, files, prompts);
        viewModel.Initialize();
        return new TestEnvironment(permission, files, prompts, viewModel);
    }

    private sealed class TestEnvironment
    {
        public TestEnvironment(
            FakePermissionService permission,
            FakeFileService files,
            FakePromptService prompts,
            ConfigurationViewModel viewModel)
        {
            Permission = permission;
            Files = files;
            Prompts = prompts;
            ViewModel = viewModel;
        }

        public FakePermissionService Permission { get; }

        public FakeFileService Files { get; }

        public FakePromptService Prompts { get; }

        public ConfigurationViewModel ViewModel { get; }
    }

    private sealed class FakePermissionService : IPermissionService
    {
        public bool Allowed { get; set; } = true;

        public bool HasPermission(string permissionCode)
        {
            return Allowed;
        }

        public bool IsAuthenticated => true;

        public UserEntity? CurrentUser => null;
    }

    private sealed class FakeFileService : IConfigFileService
    {
        public Dictionary<string, string> Content { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string? OpenPath { get; set; }

        public string? SavePath { get; set; }

        public Exception? OpenException { get; set; }

        public int OpenCalls { get; private set; }

        public int SaveDialogCalls { get; private set; }

        public int WriteCount { get; private set; }

        public string? LastSuggestedFileName { get; private set; }

        public string? OpenJsonFile()
        {
            OpenCalls++;
            if (OpenException != null)
            {
                throw OpenException;
            }

            return OpenPath;
        }

        public string? SaveJsonFile(string suggestedFileName)
        {
            SaveDialogCalls++;
            LastSuggestedFileName = suggestedFileName;
            return SavePath;
        }

        public string ReadAllText(string path)
        {
            if (Content.TryGetValue(path, out var text))
            {
                return text;
            }

            throw new FileNotFoundException("找不到模拟配置文件。", path);
        }

        public void WriteAllText(string path, string content)
        {
            WriteCount++;
            Content[path] = content;
        }
    }

    private sealed class FakePromptService : IConfigPromptService
    {
        public bool ConfirmResult { get; set; } = true;

        public int ConfirmCalls { get; private set; }

        public List<(string Title, string Message)> Errors { get; } = new List<(string Title, string Message)>();

        public bool Confirm(string title, string message)
        {
            ConfirmCalls++;
            return ConfirmResult;
        }

        public void ShowError(string title, string message)
        {
            Errors.Add((title, message));
        }
    }
}
