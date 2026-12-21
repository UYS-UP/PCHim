using System.Collections.Concurrent;
using Him.Alarms;
using Him.Application.Auditing;
using Him.Application.Monitoring;
using Him.Application.Permissions;
using Him.Configuration;
using Him.Persistence.Entities;
using Him.Persistence.Sqlite;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace Him.Tests.Monitoring;

[TestFixture]
public class MonitoringSessionTests
{
    [Test]
    public async Task Session_Connects_Acquires_Alarms_Logs_SingleRead_And_Disconnects()
    {
        await using var server = new FakeModbusTcpServer();
        var json = $$"""
        {
          "schemaVersion": 1,
          "connections": [
            {
              "type": "modbusTcp",
              "connectionId": "tcp-1",
              "name": "TCP",
              "host": "127.0.0.1",
              "port": {{server.Port}},
              "connectTimeoutMs": 1000,
              "requestTimeoutMs": 1000,
              "devices": [
                {
                  "deviceId": "dev-1",
                  "name": "设备",
                  "unitId": 1,
                  "points": [
                    {
                      "type": "modbus",
                      "pointId": "pt-value",
                      "name": "数值",
                      "unit": "kPa",
                      "access": "ReadWrite",
                      "dataType": "UInt16",
                      "registerType": "HoldingRegister",
                      "address": 0,
                      "acquisition": { "intervalMs": 100 },
                      "history": { "enabled": true, "intervalMs": 1 },
                      "alarm": {
                        "enabled": true,
                        "thresholds": {
                          "high": { "value": 50, "level": "High" }
                        }
                      }
                    }
                  ]
                }
              ]
            }
          ]
        }
        """;
        var load = JsonConfigLoader.Load(json);
        Assert.That(load.IsSuccess, Is.True, string.Join("; ", load.Errors));
        var definition = MonitoringConfigProjector.Project(load.Config!)[0];

        var tempDirectory = Path.Combine(Path.GetTempPath(), "HimTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var factory = new SqliteConnectionFactory(new DatabaseOptions(Path.Combine(tempDirectory, "him.db")));
        await new DatabaseInitializer(factory).InitializeAsync();
        var alarmRepository = new SqliteAlarmHistoryRepository(factory);
        var logRepository = new SqliteOperationLogRepository(factory);
        var pointHistoryRepository = new SqlitePointHistoryRepository(factory);
        var alarmPersistence = new AlarmHistoryPersistenceService(alarmRepository);
        var pointHistoryPersistence = new PointHistoryPersistenceService(pointHistoryRepository);
        var audit = new OperationLogService(logRepository);

        var previousContext = SynchronizationContext.Current;
        var context = new QueueSynchronizationContext();
        ConnectionMonitorTabViewModel? tab = null;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            tab = new ConnectionMonitorTabViewModel(
                definition,
                TimeProvider.System,
                context,
                null,
                new FixedPermissionService(new UserEntity { Id = 1, Username = "admin" }),
                alarmRepository,
                alarmPersistence,
                audit,
                pointHistoryRepository,
                pointHistoryPersistence);
            SynchronizationContext.SetSynchronizationContext(previousContext);
            var point = tab.Devices[0].Points[0];

            await tab.ToggleConnectionCommand.ExecuteAsync(null);
            context.Drain();
            tab.Refresh();
            Assert.That(tab.IsConnected, Is.True, tab.ErrorMessage);
            Assert.That(tab.StateText, Is.EqualTo("已连接"));

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                context.Drain();
                tab.Refresh();
                if (point.ValueText != "--" &&
                    point.HasTrendData &&
                    tab.Devices[0].HighCount > 0 &&
                    tab.HexLogs.Count > 0 &&
                    tab.RuntimeLogs.Count > 0)
                {
                    break;
                }

                await Task.Delay(30);
            }

            context.Drain();
            tab.Refresh();
            Assert.That(point.ValueText, Is.EqualTo("100"));
            Assert.That(point.QualityText, Is.EqualTo("良好"));
            Assert.That(point.IsGood, Is.True);
            Assert.That(point.HasTrendData, Is.True);
            Assert.That(tab.Devices[0].HighCount, Is.EqualTo(1));
            Assert.That(tab.Devices[0].HasHighAlarm, Is.True);
            Assert.That(point.HasAlarm, Is.True);
            Assert.That(point.AlarmText, Is.EqualTo("高·待确认"));
            Assert.That(tab.HexLogs.Any(line => line.Contains("[TX]")), Is.True);
            Assert.That(tab.HexLogs.Any(line => line.Contains("[RX]")), Is.True);
            Assert.That(tab.RuntimeLogs.Any(line => line.Contains("连接成功")), Is.True);
            Assert.That(point.AlarmText, Is.EqualTo("高·待确认"));
            Assert.That(point.AlarmHistory.Count, Is.EqualTo(1));
            Assert.That(point.PendingAlarmHistory.Count, Is.EqualTo(1));
            Assert.That(point.PendingAlarmHistory[0].RequiresAcknowledgment, Is.True);
            Assert.That(point.PendingAlarmHistory[0].StatusText, Is.EqualTo("活动·待确认"));
            Assert.That(point.HasPendingAlarmHistory, Is.True);
            Assert.That(point.AlarmHistoryButtonText, Does.Contain("待确认 1"));

            await alarmPersistence.FlushAsync();
            var persistedPending = await alarmRepository.GetByPointAsync("tcp-1", "dev-1", "pt-value");
            Assert.That(persistedPending, Has.Count.EqualTo(1));
            Assert.That(persistedPending[0].Status, Is.EqualTo((int)PointAlarmStatus.ActiveUnacknowledged));
            Assert.That(persistedPending[0].IsClosed, Is.False);

            var pending = point.PendingAlarmHistory[0];
            var acknowledged = await tab.AcknowledgeAlarmAsync(pending);
            context.Drain();
            tab.Refresh();
            Assert.That(acknowledged, Is.True, tab.ErrorMessage);
            Assert.That(pending.Status, Is.EqualTo(PointAlarmStatus.ActiveAcknowledged));
            Assert.That(pending.StatusText, Is.EqualTo("活动·已确认"));
            Assert.That(pending.RequiresAcknowledgment, Is.False);
            Assert.That(point.PendingAlarmHistory, Is.Empty);
            Assert.That(point.HasPendingAlarmHistory, Is.False);
            Assert.That(point.AlarmText, Is.EqualTo("高·已确认"));
            Assert.That(tab.RuntimeLogs.Any(line => line.Contains("已确认报警")), Is.True);
            await alarmPersistence.FlushAsync();
            var persistedAck = await alarmRepository.GetByPointAsync("tcp-1", "dev-1", "pt-value");
            Assert.That(persistedAck, Has.Count.EqualTo(1));
            Assert.That(persistedAck[0].Status, Is.EqualTo((int)PointAlarmStatus.ActiveAcknowledged));
            Assert.That(persistedAck[0].AcknowledgedByUsername, Is.EqualTo("admin"));
            Assert.That(persistedAck[0].AcknowledgedAtUtc, Is.Not.Null);

            var trendVersion = point.GetTrendSnapshot().Version;
            await tab.ReadPointAsync(point);
            context.Drain();
            tab.Refresh();
            Assert.That(tab.ErrorMessage, Is.Empty);
            Assert.That(point.GetTrendSnapshot().Version, Is.GreaterThan(trendVersion));
            Assert.That(tab.RuntimeLogs.Any(line => line.Contains("单读")), Is.True);
            await pointHistoryPersistence.FlushAsync();
            var historyRows = await pointHistoryRepository.QueryRawAsync(
                "tcp-1",
                "dev-1",
                "pt-value",
                0,
                DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds(),
                1000);
            Assert.That(historyRows.Count, Is.GreaterThan(0));
            Assert.That(historyRows.Any(row => row.ValueText == "100"), Is.True);

            point.WriteValueText = "250";
            await tab.WritePointAsync(point);
            context.Drain();
            tab.Refresh();
            Assert.That(tab.ErrorMessage, Is.Empty);
            Assert.That(tab.StatusMessage, Does.Contain("成功"));
            Assert.That(server.GetHoldingRegister(1, 0), Is.EqualTo((ushort)250));
            Assert.That(point.ValueText, Is.EqualTo("250"));
            Assert.That(point.WriteValueText, Is.Empty);
            Assert.That(tab.RuntimeLogs.Any(line => line.Contains("写入")), Is.True);
            await pointHistoryPersistence.FlushAsync();
            var historyAfterWrite = await pointHistoryRepository.QueryRawAsync(
                "tcp-1",
                "dev-1",
                "pt-value",
                0,
                DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds(),
                1000);
            Assert.That(historyAfterWrite.Any(row => row.ValueText == "250"), Is.True);

            await audit.FlushAsync();
            var auditLogs = await logRepository.GetRecentAsync(20);
            Assert.That(auditLogs.Any(l => l.Category == "Alarm" && l.Action == "AcknowledgeAlarm" && l.IsSuccess && l.Username == "admin"), Is.True);
            Assert.That(auditLogs.Any(l => l.Category == "Device" && l.Action == "WritePoint" && l.IsSuccess && l.Detail.Contains("250")), Is.True);

            await tab.ToggleConnectionCommand.ExecuteAsync(null);
            context.Drain();
            tab.Refresh();
            Assert.That(tab.IsConnected, Is.False);
            Assert.That(tab.StateText, Is.EqualTo("未连接"));
            Assert.That(tab.Devices[0].HighCount, Is.Zero);
            Assert.That(tab.RuntimeLogs.Any(line => line.Contains("已断开连接")), Is.True);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
            if (tab != null)
            {
                await tab.ShutdownAsync();
            }

            await pointHistoryPersistence.DisposeAsync();
            await alarmPersistence.DisposeAsync();
            await audit.DisposeAsync();
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(tempDirectory, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private sealed class FixedPermissionService : IPermissionService
    {
        private readonly UserEntity? _currentUser;

        public FixedPermissionService(UserEntity? currentUser)
        {
            _currentUser = currentUser;
        }

        public bool HasPermission(string permissionCode) => true;

        public bool IsAuthenticated => true;

        public UserEntity? CurrentUser => _currentUser;
    }

    private sealed class QueueSynchronizationContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue =
            new ConcurrentQueue<(SendOrPostCallback Callback, object? State)>();

        public override void Post(SendOrPostCallback d, object? state)
        {
            _queue.Enqueue((d, state));
        }

        public void Drain()
        {
            while (_queue.TryDequeue(out var item))
            {
                item.Callback(item.State);
            }
        }
    }
}
