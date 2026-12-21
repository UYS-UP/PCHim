using System.Collections.ObjectModel;
using Him.Acquisition;
using Him.Alarms;
using Him.Application.Auditing;
using Him.Application.Configuration;
using Him.Application.Identity;
using Him.Application.Monitoring;
using Him.Application.Permissions;
using Him.Configuration;
using Him.Core.Points;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;
using NUnit.Framework;

namespace Him.Tests.Configuration;

[TestFixture]
public class MonitoringTests
{
    private const string MONITOR_JSON = """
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
                  "unit": "℃",
                  "description": "炉温",
                  "access": "ReadWrite",
                  "dataType": "Float32",
                  "byteOrder": "BigEndianWordSwap",
                  "registerType": "HoldingRegister",
                  "address": 10,
                  "acquisition": { "intervalMs": 500 },
                  "alarm": {
                    "enabled": true,
                    "deadband": 0.5,
                    "delayMs": 1000,
                    "thresholds": {
                      "lowLow": { "value": 0, "level": "Critical" },
                      "high": { "value": 80, "level": "High" }
                    }
                  }
                },
                {
                  "type": "modbus",
                  "pointId": "pt-run",
                  "name": "运行",
                  "dataType": "Bool",
                  "registerType": "Coil",
                  "address": 3
                }
              ]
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
                  "unit": "rpm",
                  "dataType": "UInt16",
                  "area": "DataBlock",
                  "dbNumber": 1,
                  "byteOffset": 2
                }
              ]
            }
          ]
        }
      ]
    }
    """;

    [Test]
    public void Projector_Maps_Protocols_Points_And_Alarm_Rules()
    {
        var result = JsonConfigLoader.Load(MONITOR_JSON);
        Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.Errors));

        var definitions = MonitoringConfigProjector.Project(result.Config!);

        Assert.That(definitions.Count, Is.EqualTo(2));
        Assert.That(definitions[0].ProtocolLabel, Is.EqualTo("Modbus TCP"));
        Assert.That(definitions[0].Devices.Count, Is.EqualTo(1));
        Assert.That(definitions[0].Points.Count, Is.EqualTo(2));
        var modbusPoint = definitions[0].Points[0];
        Assert.That(modbusPoint.Key, Is.EqualTo(new PointKey("tcp-1", "dev-tcp", "pt-temp")));
        Assert.That(modbusPoint.Name, Is.EqualTo("温度"));
        Assert.That(modbusPoint.Unit, Is.EqualTo("℃"));
        Assert.That(modbusPoint.DataType, Is.EqualTo(PointValueKind.Float32));
        Assert.That(modbusPoint.IntervalMs, Is.EqualTo(500));
        Assert.That(modbusPoint.ModbusPoint, Is.Not.Null);
        Assert.That(modbusPoint.ModbusPoint!.UnitId, Is.EqualTo((byte)1));
        Assert.That(modbusPoint.ModbusPoint.Address, Is.EqualTo(10));
        Assert.That(modbusPoint.ModbusPoint.Quantity, Is.EqualTo(2));
        Assert.That(modbusPoint.ModbusPoint.RegisterType, Is.EqualTo(ModbusAcquisitionRegisterType.HoldingRegister));
        Assert.That(modbusPoint.ModbusPoint.ByteOrder, Is.EqualTo(PointByteOrder.BigEndianWordSwap));
        Assert.That(modbusPoint.AlarmRule, Is.Not.Null);
        Assert.That(modbusPoint.AlarmRule!.Thresholds.Count, Is.EqualTo(2));
        Assert.That(modbusPoint.AlarmRule.Thresholds[0].Kind, Is.EqualTo(AlarmThresholdKind.LowLow));
        Assert.That(modbusPoint.AlarmRule.Thresholds[0].Value, Is.EqualTo(0d));
        Assert.That(modbusPoint.AlarmRule.Thresholds[0].Level, Is.EqualTo(AlarmLevel.Critical));
        Assert.That(modbusPoint.AlarmRule.Thresholds[1].Kind, Is.EqualTo(AlarmThresholdKind.High));
        Assert.That(modbusPoint.AlarmRule.Thresholds[1].Value, Is.EqualTo(80d));
        Assert.That(modbusPoint.AlarmRule.Thresholds[1].Level, Is.EqualTo(AlarmLevel.High));
        Assert.That(modbusPoint.AlarmRule.Deadband, Is.EqualTo(0.5));
        Assert.That(modbusPoint.AlarmRule.DelayMs, Is.EqualTo(1000));
        Assert.That(modbusPoint.AlarmRule.LatchUntilAcknowledged, Is.True);

        var boolPoint = definitions[0].Points[1];
        Assert.That(boolPoint.DataType, Is.EqualTo(PointValueKind.Bool));
        Assert.That(boolPoint.ModbusPoint!.RegisterType, Is.EqualTo(ModbusAcquisitionRegisterType.Coil));
        Assert.That(boolPoint.AlarmRule, Is.Null);

        Assert.That(definitions[1].ProtocolLabel, Is.EqualTo("S7-1500"));
        var s7Point = definitions[1].Points[0];
        Assert.That(s7Point.DataType, Is.EqualTo(PointValueKind.UInt16));
        Assert.That(s7Point.S7Point, Is.Not.Null);
        Assert.That(s7Point.S7Point!.Area, Is.EqualTo(S7AcquisitionArea.DataBlock));
        Assert.That(s7Point.S7Point.DbNumber, Is.EqualTo(1));
        Assert.That(s7Point.S7Point.ByteOffset, Is.EqualTo(2));
        Assert.That(s7Point.S7Point.ByteLength, Is.EqualTo(2));
    }

    [Test]
    public void Projector_Maps_Serial_Protocol_Labels()
    {
        var config = new ProjectJsonConfig
        {
            Connections =
            {
                new ModbusRtuConnectionJsonConfig
                {
                    ConnectionId = "rtu",
                    PortName = "COM10",
                    Devices = { new ModbusDeviceJsonConfig { DeviceId = "d", UnitId = 2 } }
                },
                new ModbusAsciiConnectionJsonConfig
                {
                    ConnectionId = "ascii",
                    PortName = "COM10",
                    Devices = { new ModbusDeviceJsonConfig { DeviceId = "d", UnitId = 3 } }
                }
            }
        };

        var definitions = MonitoringConfigProjector.Project(config);

        Assert.That(definitions[0].ProtocolLabel, Is.EqualTo("Modbus RTU"));
        Assert.That(definitions[1].ProtocolLabel, Is.EqualTo("Modbus ASCII"));
    }

    [Test]
    public void TrendBuffer_Appends_And_Drops_Oldest_When_Full()
    {
        var buffer = new PointTrendBuffer(3);
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        buffer.Append(start, 1);
        buffer.Append(start.AddSeconds(1), 2);
        buffer.Append(start.AddSeconds(2), double.NaN);
        buffer.Append(start.AddSeconds(3), 3);
        buffer.Append(start.AddSeconds(4), 4);

        var snapshot = buffer.GetSnapshot();

        Assert.That(snapshot.Timestamps.Length, Is.EqualTo(3));
        Assert.That(snapshot.Timestamps, Is.EqualTo(new[]
        {
            start.AddSeconds(1),
            start.AddSeconds(3),
            start.AddSeconds(4)
        }));
        Assert.That(snapshot.Values, Is.EqualTo(new[] { 2d, 3d, 4d }));
        Assert.That(snapshot.Version, Is.EqualTo(4));
    }

    [Test]
    public void PointValueFormatter_Formats_All_Common_Types()
    {
        Assert.That(PointValueFormatter.FormatValue(PointValue.FromBoolean(true)), Is.EqualTo("True"));
        Assert.That(PointValueFormatter.FormatValue(PointValue.FromUInt16(123)), Is.EqualTo("123"));
        Assert.That(PointValueFormatter.FormatValue(PointValue.FromSingle(12.5f)), Is.EqualTo("12.5"));
        Assert.That(PointValueFormatter.FormatValue(PointValue.FromDouble(1.25)), Is.EqualTo("1.25"));
        Assert.That(PointValueFormatter.FormatValue(PointValue.FromString("RUN")), Is.EqualTo("RUN"));
        Assert.That(PointValueFormatter.FormatValue(PointValue.FromBytes(new byte[] { 0x0A, 0xFF })), Is.EqualTo("0A-FF"));
        Assert.That(PointValueFormatter.FormatValue(PointValue.Empty), Is.EqualTo("--"));
        Assert.That(PointValueFormatter.FormatQuality(PointQuality.Good), Is.EqualTo("良好"));
        Assert.That(PointValueFormatter.FormatQuality(PointQuality.Bad), Is.EqualTo("异常"));
        Assert.That(PointValueFormatter.FormatAlarmLevel(AlarmLevel.Critical), Is.EqualTo("严重"));
        Assert.That(PointValueFormatter.FormatAlarmLevel(AlarmLevel.High), Is.EqualTo("高"));
        Assert.That(PointValueFormatter.FormatAlarmLevel(AlarmLevel.Medium), Is.EqualTo("中"));
        Assert.That(PointValueFormatter.FormatAlarmLevel(AlarmLevel.Low), Is.EqualTo("低"));
    }

    [Test]
    public void PointViewModel_Applies_Good_And_Bad_Samples_And_Trend()
    {
        var definition = new MonitoringPointDefinition(
            new PointKey("c", "d", "p"),
            "温度",
            "℃",
            "desc",
            PointValueKind.Float32,
            PointAccess.ReadWrite,
            PointByteOrder.BigEndian,
            0,
            500,
            null,
            null,
            null);
        var tab = new ConnectionMonitorTabViewModel(new MonitoringConnectionDefinition(
            new ModbusTcpConnectionJsonConfig { ConnectionId = "c" },
            "Modbus TCP",
            new[] { new MonitoringDeviceDefinition("d", "设备", "Modbus 设备", new[] { definition }) }));
        var point = tab.Devices[0].Points[0];
        var timestamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        point.ApplySample(new PointSample(
            "c", "d", "p", "温度", "℃", PointValueKind.Float32,
            PointValue.FromSingle(36.5f), PointQuality.Good, timestamp, 1,
            TimeSpan.FromMilliseconds(1)));
        point.ApplySample(new PointSample(
            "c", "d", "p", "温度", "℃", PointValueKind.Float32,
            PointValue.Empty, PointQuality.Bad, timestamp.AddSeconds(1), 2,
            TimeSpan.FromMilliseconds(1), "读取失败"));

        Assert.That(point.ValueText, Is.EqualTo("--"));
        Assert.That(point.QualityText, Is.EqualTo("异常"));
        Assert.That(point.IsGood, Is.False);
        Assert.That(point.ErrorMessage, Is.EqualTo("读取失败"));
        Assert.That(point.HasTrendData, Is.True);
        var trend = point.GetTrendSnapshot();
        Assert.That(trend.Values, Is.EqualTo(new[] { 36.5 }));
        Assert.That(point.TimestampText, Is.Not.EqualTo("--"));
    }

    [Test]
    public void Device_AlarmCounts_Populate_Distinct_Levels()
    {
        var tab = new ConnectionMonitorTabViewModel(new MonitoringConnectionDefinition(
            new ModbusTcpConnectionJsonConfig { ConnectionId = "c" },
            "Modbus TCP",
            new[] { new MonitoringDeviceDefinition("d", "设备", "Modbus 设备", Array.Empty<MonitoringPointDefinition>()) }));
        var device = tab.Devices[0];

        device.ApplyAlarmCounts(1, 2, 3, 4);

        Assert.That(device.LowCount, Is.EqualTo(1));
        Assert.That(device.MediumCount, Is.EqualTo(2));
        Assert.That(device.HighCount, Is.EqualTo(3));
        Assert.That(device.CriticalCount, Is.EqualTo(4));
        Assert.That(device.HasLowAlarm, Is.True);
        Assert.That(device.HasCriticalAlarm, Is.True);
        Assert.That(device.CriticalText, Is.EqualTo("严重 4"));
        Assert.That(device.HighText, Is.EqualTo("高 3"));
        Assert.That(device.MediumText, Is.EqualTo("中 2"));
        Assert.That(device.LowText, Is.EqualTo("低 1"));

        device.ApplyAlarmCounts(0, 0, 0, 0);
        Assert.That(device.HasAnyAlarm, Is.False);
        Assert.That(device.CriticalText, Is.EqualTo("严重 0"));
    }

    [Test]
    public void Log_Buffer_Keeps_Newest_First_And_Trims_Oldest()
    {
        var logs = new ObservableCollection<string>();
        for (var i = 0; i < 305; i++)
        {
            ConnectionMonitorTabViewModel.AddLog(logs, $"line-{i}");
        }

        Assert.That(logs.Count, Is.EqualTo(ConnectionMonitorTabViewModel.MAX_LOG_ENTRIES));
        Assert.That(logs[0], Is.EqualTo("line-304"));
        Assert.That(logs[logs.Count - 1], Is.EqualTo("line-5"));
    }

    [Test]
    public void MonitoringViewModel_Shows_EmptyState_When_No_Config()
    {
        var env = CreateEnvironment();

        env.ViewModel.Initialize();

        Assert.That(env.ViewModel.HasPermission, Is.True);
        Assert.That(env.ViewModel.ShowEmptyState, Is.True);
        Assert.That(env.ViewModel.ShowTabs, Is.False);
        Assert.That(env.ViewModel.Connections, Is.Empty);
        Assert.That(env.ViewModel.EmptyMessage, Does.Contain("尚未导入"));
    }

    [Test]
    public void MonitoringViewModel_Builds_Tabs_From_Workspace_And_Reloads_On_Change()
    {
        var env = CreateEnvironment();
        var config = JsonConfigLoader.Load(MONITOR_JSON).Config!;
        env.Workspace.SetConfig(config, @"C:\config\monitor.json");

        env.ViewModel.Initialize();

        Assert.That(env.ViewModel.HasPermission, Is.True);
        Assert.That(env.ViewModel.ShowEmptyState, Is.False);
        Assert.That(env.ViewModel.ShowTabs, Is.True);
        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(2));
        Assert.That(env.ViewModel.Connections[0].ProtocolLabel, Is.EqualTo("Modbus TCP"));
        Assert.That(env.ViewModel.Connections[0].Devices.Count, Is.EqualTo(1));
        Assert.That(env.ViewModel.Connections[0].Devices[0].Points.Count, Is.EqualTo(2));
        Assert.That(env.ViewModel.Connections[0].Devices[0].Points[0].TrendColorIndex, Is.Zero);
        Assert.That(env.ViewModel.Connections[0].Devices[0].Points[1].TrendColorIndex, Is.EqualTo(1));
        Assert.That(env.ViewModel.Connections[1].Devices[0].Points[0].TrendColorIndex, Is.Zero);
        Assert.That(env.ViewModel.SelectedConnection, Is.SameAs(env.ViewModel.Connections[0]));
        Assert.That(env.ViewModel.ConfigSourceText, Is.EqualTo(@"C:\config\monitor.json"));

        env.Workspace.SetConfig(new ProjectJsonConfig(), null);
        env.ViewModel.Initialize();

        Assert.That(env.ViewModel.ShowEmptyState, Is.True);
        Assert.That(env.ViewModel.Connections, Is.Empty);
        Assert.That(env.ViewModel.EmptyMessage, Does.Contain("没有任何连接"));
    }

    [Test]
    public void MonitoringViewModel_ImportJson_Loads_Valid_And_Reports_Invalid_Config()
    {
        var env = CreateEnvironment();
        env.ViewModel.Initialize();
        env.Files.OpenPath = @"C:\config\broken.json";
        env.Files.Content[env.Files.OpenPath] = "{ broken";

        env.ViewModel.ImportJsonCommand.Execute(null);

        Assert.That(env.ViewModel.ErrorMessage, Does.Contain("解析或校验失败"));
        Assert.That(env.ViewModel.ShowEmptyState, Is.True);
        Assert.That(env.Workspace.CurrentConfig, Is.Null);

        env.Files.OpenPath = @"C:\config\monitor.json";
        env.Files.Content[env.Files.OpenPath] = MONITOR_JSON;
        env.ViewModel.ImportJsonCommand.Execute(null);

        Assert.That(env.ViewModel.ErrorMessage, Is.Empty);
        Assert.That(env.ViewModel.ShowTabs, Is.True);
        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(2));
        Assert.That(env.Workspace.CurrentConfig, Is.Not.Null);
        Assert.That(env.Workspace.SourcePath, Is.EqualTo(env.Files.OpenPath));
        Assert.That(env.ViewModel.StatusMessage, Does.Contain("已导入配置"));
    }

    [Test]
    public void MonitoringViewModel_Denies_Permission_And_Blocks_Import()
    {
        var env = CreateEnvironment();
        env.Permission.Allowed = false;
        env.Workspace.SetConfig(JsonConfigLoader.Load(MONITOR_JSON).Config!, "monitor.json");

        env.ViewModel.Initialize();
        env.ViewModel.ImportJsonCommand.Execute(null);

        Assert.That(env.ViewModel.HasPermission, Is.False);
        Assert.That(env.ViewModel.ShowTabs, Is.False);
        Assert.That(env.ViewModel.ShowEmptyState, Is.False);
        Assert.That(env.ViewModel.Connections, Is.Empty);
        Assert.That(env.ViewModel.StatusMessage, Does.Contain("没有设备监控权限"));
        Assert.That(env.Files.OpenCalls, Is.Zero);
    }

    [Test]
    public async Task MonitoringViewModel_Shutdown_Clears_Tabs_And_Can_Reload_From_Workspace()
    {
        var env = CreateEnvironment();
        env.Workspace.SetConfig(JsonConfigLoader.Load(MONITOR_JSON).Config!, "monitor.json");
        env.ViewModel.Initialize();
        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(2));

        await env.ViewModel.ShutdownAsync();

        Assert.That(env.ViewModel.Connections, Is.Empty);
        Assert.That(env.ViewModel.ShowEmptyState, Is.True);

        env.ViewModel.Initialize();

        Assert.That(env.ViewModel.Connections.Count, Is.EqualTo(2));
        await env.ViewModel.ShutdownAsync();
    }

    [Test]
    public async Task Tab_Without_Session_Reports_Not_Connected_On_Single_Read()
    {
        var env = CreateEnvironment();
        env.Workspace.SetConfig(JsonConfigLoader.Load(MONITOR_JSON).Config!, "monitor.json");
        env.ViewModel.Initialize();
        var tab = env.ViewModel.Connections[0];
        var point = tab.Devices[0].Points[0];

        await tab.ReadPointAsync(point);

        Assert.That(tab.ErrorMessage, Does.Contain("请先连接"));
        Assert.That(point.QualityText, Is.EqualTo("异常"));
        Assert.That(point.ErrorMessage, Does.Contain("连接"));
        Assert.That(tab.RuntimeLogs.Count, Is.GreaterThan(0));
        Assert.That(tab.RuntimeLogs[0], Does.Contain("单读失败"));
        Assert.That(tab.SelectedPoint, Is.SameAs(point));
        Assert.That(point.IsSelected, Is.True);
        await env.ViewModel.ShutdownAsync();
    }

    [Test]
    public async Task Tab_Enforces_Write_And_Ack_Permissions()
    {
        var config = JsonConfigLoader.Load(MONITOR_JSON).Config!;
        var definition = MonitoringConfigProjector.Project(config)[0];
        var permission = new FakePermissionService();
        permission.Denied.Add(PermissionCodes.DevicesWrite);
        permission.Denied.Add(PermissionCodes.AlarmsAck);
        var dialogs = new FakeAlarmHistoryDialogService();
        var tab = new ConnectionMonitorTabViewModel(definition, TimeProvider.System, null, dialogs, permission);
        var point = tab.Devices[0].Points[0];
        var snapshot = new PointAlarmSnapshot(
            point.Key,
            PointAlarmStatus.ActiveUnacknowledged,
            AlarmLevel.High,
            AlarmThresholdKind.High,
            90,
            80,
            DateTimeOffset.UtcNow,
            null,
            null,
            true);
        var alarm = new AlarmHistoryItem(snapshot, DateTimeOffset.UtcNow, AlarmEventType.Raised, point.Name);
        point.AddAlarmHistory(alarm);

        Assert.That(tab.CanWritePoints, Is.False);
        Assert.That(tab.CanAcknowledgeAlarms, Is.False);
        Assert.That(point.CanWrite, Is.False);
        Assert.That(point.CanWriteNow, Is.False);
        Assert.That(point.WriteHint, Does.Contain("devices.write"));
        Assert.That(point.HasPendingAlarmHistory, Is.True);

        point.WriteValueText = "123";
        await tab.WritePointAsync(point);
        Assert.That(tab.ErrorMessage, Does.Contain("devices.write"));
        Assert.That(tab.RuntimeLogs[0], Does.Contain("写入被拒绝"));

        var ackResult = await tab.AcknowledgeAlarmAsync(alarm);
        Assert.That(ackResult, Is.False);
        Assert.That(tab.ErrorMessage, Does.Contain("alarms.ack"));
        Assert.That(point.PendingAlarmHistory, Has.Count.EqualTo(1));

        using var history = new AlarmHistoryViewModel(tab, point);
        Assert.That(history.CanAcknowledge, Is.False);
        Assert.That(history.CanAcknowledgeSelected, Is.False);
        Assert.That(history.CanAcknowledgeAll, Is.False);
        Assert.That(history.ShowPermissionHint, Is.True);
        Assert.That(history.PermissionHint, Does.Contain("alarms.ack"));

        await history.AcknowledgeSelectedCommand.ExecuteAsync(null);
        Assert.That(history.ErrorMessage, Does.Contain("alarms.ack"));
        await history.AcknowledgeAllCommand.ExecuteAsync(null);
        Assert.That(history.ErrorMessage, Does.Contain("alarms.ack"));
        Assert.That(point.PendingAlarmHistory, Has.Count.EqualTo(1));

        await tab.OpenAlarmHistoryAsync(point);
        Assert.That(dialogs.Shown, Has.Count.EqualTo(1));
        Assert.That(dialogs.Shown[0].PointTitle, Does.Contain(point.PointId));
    }

    [Test]
    public async Task PointHistoryViewModel_Raw_Query_Populates_Rows_Summary_And_Plot()
    {
        var definition = CreateHistoryDefinition(PointValueKind.Float32);
        var repository = new FakePointHistoryRepository();
        var now = DateTime.UtcNow;
        var first = new DateTimeOffset(now.AddMinutes(-5)).ToUnixTimeMilliseconds();
        repository.Records.Add(CreatePointHistory("tcp-1", "dev-1", "pt-value", first, 10, "10", 1));
        repository.Records.Add(CreatePointHistory("tcp-1", "dev-1", "pt-value", first + 1000, 20, "20", 1));
        var vm = new PointHistoryViewModel("tcp-1", definition, repository);

        await vm.QueryCommand.ExecuteAsync(null);

        Assert.That(repository.LastQueryKind, Is.EqualTo("raw"));
        Assert.That(vm.ErrorMessage, Is.Empty);
        Assert.That(vm.Rows.Count, Is.EqualTo(2));
        Assert.That(vm.IsAggregated, Is.False);
        Assert.That(vm.SampleCountText, Is.EqualTo("2"));
        Assert.That(vm.LatestValueText, Is.EqualTo("20"));
        Assert.That(vm.MinimumValueText, Is.EqualTo("10"));
        Assert.That(vm.MaximumValueText, Is.EqualTo("20"));
        Assert.That(vm.AverageValueText, Is.EqualTo("15"));
        Assert.That(vm.BadQualityCountText, Is.EqualTo("0"));
        Assert.That(vm.HasPlotData, Is.True);
        Assert.That(vm.ModeText, Does.Contain("原始数据 2 条"));
        vm.GetPlotData(out var timestamps, out var values);
        Assert.That(timestamps.Length, Is.EqualTo(2));
        Assert.That(values, Is.EqualTo(new[] { 10d, 20d }));
    }

    [Test]
    public async Task PointHistoryViewModel_Long_Range_Uses_Aggregation_And_NonNumeric_Uses_Raw()
    {
        var numeric = CreateHistoryDefinition(PointValueKind.Float32);
        var repository = new FakePointHistoryRepository();
        var baseMs = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        repository.AggregatedResult.Add(new PointHistoryBucket { BucketStartMs = baseMs, Average = 5, Minimum = 4, Maximum = 6, SampleCount = 2 });
        repository.AggregatedResult.Add(new PointHistoryBucket { BucketStartMs = baseMs + 3600000, Average = 15, Minimum = 15, Maximum = 15, SampleCount = 1 });
        var vm = new PointHistoryViewModel("tcp-1", numeric, repository);
        vm.SelectedRange = vm.RangeOptions[vm.RangeOptions.Count - 1];
        var end = DateTime.Now;
        vm.StartTimeText = end.AddHours(-10).ToString("yyyy-MM-dd HH:mm:ss");
        vm.EndTimeText = end.ToString("yyyy-MM-dd HH:mm:ss");

        await vm.QueryCommand.ExecuteAsync(null);

        Assert.That(repository.LastQueryKind, Is.EqualTo("aggregated"));
        Assert.That(repository.LastBucketMs, Is.GreaterThan(0));
        Assert.That(vm.IsAggregated, Is.True);
        Assert.That(vm.IsRawMode, Is.False);
        Assert.That(vm.Buckets.Count, Is.EqualTo(2));
        Assert.That(vm.SampleCountText, Is.EqualTo("3"));
        Assert.That(vm.MinimumValueText, Is.EqualTo("4"));
        Assert.That(vm.MaximumValueText, Is.EqualTo("15"));
        Assert.That(vm.AverageValueText, Is.Not.EqualTo("--"));
        Assert.That(vm.ModeText, Does.Contain("聚合数据"));
        Assert.That(vm.ModeText, Does.Contain("桶大小"));
        vm.GetPlotData(out _, out var values);
        Assert.That(values, Is.EqualTo(new[] { 5d, 15d }));

        var textDefinition = CreateHistoryDefinition(PointValueKind.String);
        var textRepository = new FakePointHistoryRepository();
        var textTimestampMs = new DateTimeOffset(end.AddHours(-5)).ToUnixTimeMilliseconds();
        textRepository.Records.Add(CreatePointHistory("tcp-1", "dev-1", "pt-value", textTimestampMs, null, "RUN", 1));
        var textVm = new PointHistoryViewModel("tcp-1", textDefinition, textRepository);
        textVm.SelectedRange = textVm.RangeOptions[textVm.RangeOptions.Count - 1];
        textVm.StartTimeText = end.AddHours(-10).ToString("yyyy-MM-dd HH:mm:ss");
        textVm.EndTimeText = end.ToString("yyyy-MM-dd HH:mm:ss");

        await textVm.QueryCommand.ExecuteAsync(null);

        Assert.That(textRepository.LastQueryKind, Is.EqualTo("raw"));
        Assert.That(textVm.IsAggregated, Is.False);
        Assert.That(textVm.Rows.Count, Is.EqualTo(1));
        Assert.That(textVm.HasPlotData, Is.False);
        Assert.That(textVm.PlotMessage, Does.Contain("非数值"));
    }

    [Test]
    public async Task PointHistoryViewModel_Validates_Custom_Range()
    {
        var definition = CreateHistoryDefinition(PointValueKind.Float32);
        var repository = new FakePointHistoryRepository();
        var vm = new PointHistoryViewModel("tcp-1", definition, repository);
        vm.SelectedRange = vm.RangeOptions[vm.RangeOptions.Count - 1];
        vm.StartTimeText = "invalid";
        vm.EndTimeText = "2026-01-01 00:00:00";

        await vm.QueryCommand.ExecuteAsync(null);

        Assert.That(vm.ErrorMessage, Does.Contain("格式无效"));

        vm.StartTimeText = "2026-01-02 00:00:00";
        vm.EndTimeText = "2026-01-01 00:00:00";
        await vm.QueryCommand.ExecuteAsync(null);
        Assert.That(vm.ErrorMessage, Does.Contain("开始时间"));
    }

    [Test]
    public void PointHistory_Button_Opens_History_Dialog()
    {
        var definition = CreateHistoryDefinition(PointValueKind.Float32);
        var connection = new MonitoringConnectionDefinition(
            new ModbusTcpConnectionJsonConfig { ConnectionId = "tcp-1" },
            "Modbus TCP",
            new[] { new MonitoringDeviceDefinition("dev-1", "设备", "Modbus 设备", new[] { definition }) });
        var repository = new FakePointHistoryRepository();
        var dialogs = new FakePointHistoryDialogService();
        var tab = new ConnectionMonitorTabViewModel(
            connection,
            TimeProvider.System,
            pointHistoryRepository: repository,
            pointHistoryDialogService: dialogs);

        tab.Devices[0].Points[0].OpenHistoryQueryCommand.Execute(null);

        Assert.That(dialogs.Shown, Has.Count.EqualTo(1));
        Assert.That(dialogs.Shown[0].PointTitle, Does.Contain("pt-value"));
        Assert.That(dialogs.Shown[0].PointTitle, Does.Contain("数值"));
    }

    private static MonitoringPointDefinition CreateHistoryDefinition(PointValueKind dataType)
    {
        return new MonitoringPointDefinition(
            new PointKey("tcp-1", "dev-1", "pt-value"),
            "数值",
            "kPa",
            string.Empty,
            dataType,
            PointAccess.ReadOnly,
            PointByteOrder.BigEndian,
            0,
            1000,
            null,
            null,
            null,
            true,
            1000);
    }

    private static PointHistoryRecord CreatePointHistory(
        string connectionId,
        string deviceId,
        string pointId,
        long timestampMs,
        double? valueNumber,
        string valueText,
        int quality)
    {
        var timestamp = DateTimeOffset.FromUnixTimeMilliseconds(timestampMs).UtcDateTime;
        return new PointHistoryRecord
        {
            ConnectionId = connectionId,
            DeviceId = deviceId,
            PointId = pointId,
            PointName = "数值",
            Unit = "kPa",
            ValueNumber = valueNumber,
            ValueText = valueText,
            Quality = quality,
            TimestampUtc = timestamp,
            TimestampMs = timestampMs,
            Sequence = 1
        };
    }

    [Test]
    public void ConfigEditor_Load_And_Save_Update_Workspace_For_Monitoring()
    {
        var permission = new FakePermissionService();
        var files = new FakeFileService { OpenPath = @"C:\config\in.json", SavePath = @"C:\config\out.json" };
        files.Content[files.OpenPath] = MONITOR_JSON;
        var prompts = new FakePromptService();
        var workspace = new ConfigurationWorkspace();
        var editor = new ConfigurationViewModel(permission, files, prompts, workspace);
        editor.Initialize();

        editor.LoadCommand.Execute(null);
        Assert.That(workspace.CurrentConfig, Is.Not.Null);
        Assert.That(workspace.SourcePath, Is.EqualTo(files.OpenPath));
        Assert.That(workspace.Version, Is.EqualTo(1));

        var monitor = new MonitoringViewModel(
            permission,
            files,
            prompts,
            workspace,
            new FakeAlarmHistoryDialogService(),
            new FakeAlarmHistoryRepository(),
            new FakeAlarmHistoryPersistenceService(),
            new FakeOperationLogService(),
            new FakePointHistoryRepository(),
            new FakePointHistoryPersistenceService(),
            new FakePointHistoryDialogService());
        monitor.Initialize();
        Assert.That(monitor.Connections.Count, Is.EqualTo(2));

        editor.SaveCommand.Execute(null);
        Assert.That(workspace.SourcePath, Is.EqualTo(files.SavePath));
        Assert.That(workspace.Version, Is.EqualTo(2));
        Assert.That(files.Content.ContainsKey(files.SavePath), Is.True);

        editor.Initialize();
        Assert.That(editor.Connections.Count, Is.EqualTo(2));
        Assert.That(editor.IsDirty, Is.False);
    }

    private static TestEnvironment CreateEnvironment()
    {
        var permission = new FakePermissionService();
        var files = new FakeFileService();
        var prompts = new FakePromptService();
        var workspace = new ConfigurationWorkspace();
        var viewModel = new MonitoringViewModel(
            permission,
            files,
            prompts,
            workspace,
            new FakeAlarmHistoryDialogService(),
            new FakeAlarmHistoryRepository(),
            new FakeAlarmHistoryPersistenceService(),
            new FakeOperationLogService(),
            new FakePointHistoryRepository(),
            new FakePointHistoryPersistenceService(),
            new FakePointHistoryDialogService());
        return new TestEnvironment(permission, files, prompts, workspace, viewModel);
    }

    private sealed class TestEnvironment
    {
        public TestEnvironment(
            FakePermissionService permission,
            FakeFileService files,
            FakePromptService prompts,
            ConfigurationWorkspace workspace,
            MonitoringViewModel viewModel)
        {
            Permission = permission;
            Files = files;
            Prompts = prompts;
            Workspace = workspace;
            ViewModel = viewModel;
        }

        public FakePermissionService Permission { get; }

        public FakeFileService Files { get; }

        public FakePromptService Prompts { get; }

        public ConfigurationWorkspace Workspace { get; }

        public MonitoringViewModel ViewModel { get; }
    }

    private sealed class FakePermissionService : IPermissionService
    {
        public bool Allowed { get; set; } = true;

        public HashSet<string> Denied { get; } = new HashSet<string>(StringComparer.Ordinal);

        public bool HasPermission(string permissionCode)
        {
            return Allowed && !Denied.Contains(permissionCode);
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
            Content[path] = content;
        }
    }

    private sealed class FakeAlarmHistoryDialogService : IAlarmHistoryDialogService
    {
        public List<AlarmHistoryViewModel> Shown { get; } = new List<AlarmHistoryViewModel>();

        public void Show(AlarmHistoryViewModel viewModel)
        {
            Shown.Add(viewModel);
        }
    }

    private sealed class FakeAlarmHistoryRepository : IAlarmHistoryRepository
    {
        public List<AlarmHistoryRecord> Records { get; } = new List<AlarmHistoryRecord>();

        public Task UpsertAsync(AlarmHistoryRecord record, CancellationToken cancellationToken = default)
        {
            Records.RemoveAll(item => item.IncidentId == record.IncidentId);
            Records.Add(record);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AlarmHistoryRecord>> GetByPointAsync(
            string connectionId,
            string deviceId,
            string pointId,
            int limit = 200,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<AlarmHistoryRecord> result = Records
                .Where(item => item.ConnectionId == connectionId && item.DeviceId == deviceId && item.PointId == pointId)
                .ToList();
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<AlarmHistoryRecord>> GetPendingByConnectionAsync(
            string connectionId,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<AlarmHistoryRecord> result = Records
                .Where(item => item.ConnectionId == connectionId && !item.IsClosed && (item.Status == 0 || item.Status == 2))
                .ToList();
            return Task.FromResult(result);
        }

        public Task<int> DeleteClosedBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Records.RemoveAll(item => item.IsClosed && item.LastChangedAtUtc < cutoffUtc));
        }
    }

    private sealed class FakeAlarmHistoryPersistenceService : IAlarmHistoryPersistenceService
    {
        public List<AlarmHistoryRecord> Enqueued { get; } = new List<AlarmHistoryRecord>();

        public void Enqueue(AlarmHistoryRecord record)
        {
            Enqueued.Add(record);
        }

        public Task FlushAsync(CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class FakeOperationLogService : IOperationLogService
    {
        public List<OperationLogRecord> Records { get; } = new List<OperationLogRecord>();

        public void Log(
            long? userId,
            string username,
            string category,
            string action,
            string target,
            bool success,
            string? detail = null)
        {
            Records.Add(new OperationLogRecord
            {
                UserId = userId,
                Username = username,
                Category = category,
                Action = action,
                Target = target,
                IsSuccess = success,
                Detail = detail ?? string.Empty
            });
        }

        public Task FlushAsync(CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class FakePointHistoryRepository : IPointHistoryRepository
    {
        public List<PointHistoryRecord> Records { get; } = new List<PointHistoryRecord>();

        public List<PointHistoryBucket> AggregatedResult { get; } = new List<PointHistoryBucket>();

        public string? LastQueryKind { get; private set; }

        public long LastBucketMs { get; private set; }

        public Task InsertBatchAsync(IReadOnlyList<PointHistoryRecord> records, CancellationToken cancellationToken = default)
        {
            Records.AddRange(records);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<PointHistoryRecord>> QueryRawAsync(
            string connectionId,
            string deviceId,
            string pointId,
            long startMs,
            long endMs,
            int limit,
            CancellationToken cancellationToken = default)
        {
            LastQueryKind = "raw";
            var result = Records
                .Where(r => r.ConnectionId == connectionId && r.DeviceId == deviceId && r.PointId == pointId &&
                            r.TimestampMs >= startMs && r.TimestampMs <= endMs)
                .OrderBy(r => r.TimestampMs)
                .ToList();
            IReadOnlyList<PointHistoryRecord> list = result.Count > limit ? result.Skip(result.Count - limit).ToList() : result;
            return Task.FromResult(list);
        }

        public Task<IReadOnlyList<PointHistoryBucket>> QueryAggregatedAsync(
            string connectionId,
            string deviceId,
            string pointId,
            long startMs,
            long endMs,
            long bucketMs,
            int limit,
            CancellationToken cancellationToken = default)
        {
            LastQueryKind = "aggregated";
            LastBucketMs = bucketMs;
            return Task.FromResult<IReadOnlyList<PointHistoryBucket>>(AggregatedResult.ToList());
        }

        public Task<int> DeleteBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(0);
        }
    }

    private sealed class FakePointHistoryPersistenceService : IPointHistoryPersistenceService
    {
        public List<PointHistoryRecord> Records { get; } = new List<PointHistoryRecord>();

        public void Enqueue(PointSample sample, MonitoringPointDefinition definition)
        {
            Records.Add(new PointHistoryRecord
            {
                ConnectionId = definition.Key.ConnectionId,
                DeviceId = definition.Key.DeviceId,
                PointId = definition.Key.PointId,
                PointName = definition.Name,
                Unit = definition.Unit,
                TimestampUtc = sample.TimestampUtc,
                TimestampMs = new DateTimeOffset(DateTime.SpecifyKind(sample.TimestampUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
                ValueText = PointValueFormatter.FormatValue(sample.Value),
                Quality = (int)sample.Quality
            });
        }

        public Task FlushAsync(CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class FakePointHistoryDialogService : IPointHistoryDialogService
    {
        public List<PointHistoryViewModel> Shown { get; } = new List<PointHistoryViewModel>();

        public void Show(PointHistoryViewModel viewModel)
        {
            Shown.Add(viewModel);
        }
    }

    private sealed class FakePromptService : IConfigPromptService
    {
        public List<(string Title, string Message)> Errors { get; } = new List<(string Title, string Message)>();

        public bool Confirm(string title, string message)
        {
            return true;
        }

        public void ShowError(string title, string message)
        {
            Errors.Add((title, message));
        }
    }
}
