using Him.Alarms;
using Him.Application.Auditing;
using Him.Application.Identity;
using Him.Application.Monitoring;
using Him.Application.Permissions;
using Him.Application.Security;
using Him.Configuration;
using Him.Core.Points;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;
using Him.Persistence.Sqlite;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace Him.Tests.Persistence;

[TestFixture]
public class SqlitePersistenceTests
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
                  "alarm": {
                    "enabled": true,
                    "thresholds": { "high": { "value": 50, "level": "High" } }
                  }
                }
              ]
            }
          ]
        }
      ]
    }
    """;

    [Test]
    public async Task Initialize_Applies_Migrations_And_Is_Idempotent()
    {
        using var db = CreateDatabase();

        await db.Initializer.InitializeAsync();

        var permissions = await db.Permissions.GetAllAsync();
        Assert.That(permissions.Count, Is.EqualTo(7));
        Assert.That(permissions.Select(p => p.Code), Does.Contain("users.manage").And.Contain("alarms.ack"));
        Assert.That(permissions.Select(p => p.Code), Does.Contain("devices.write"));
        using var connection = db.Factory.CreateConnection();
        var versions = await Dapper.SqlMapper.QueryAsync<int>(connection, "SELECT version FROM schema_migrations ORDER BY version;");
        Assert.That(versions, Is.EqualTo(new[] { 1 }));
    }

    [Test]
    public async Task Seed_Admin_Auth_And_Operation_Log_Are_Persisted_And_Startup_Resets_Online()
    {
        using var db = CreateDatabase();
        var hasher = new Pbkdf2PasswordHasher();
        var timeProvider = TimeProvider.System;
        var seed = new SqliteIdentitySeed(db.Users, db.Permissions, hasher, timeProvider);
        await seed.EnsureSeededAsync();
        await seed.EnsureSeededAsync();

        var admin = await db.Users.GetByUsernameAsync("ADMIN");
        Assert.That(admin, Is.Not.Null);
        Assert.That(await db.Users.GetPermissionIdsAsync(admin!.Id), Has.Count.EqualTo(7));

        await using var audit = new OperationLogService(db.OperationLogs, timeProvider);
        var session = new UserSession();
        var auth = new AuthService(db.Users, db.Permissions, hasher, session, timeProvider, audit);

        var bad = await auth.LoginAsync("admin", "wrong");
        Assert.That(bad.IsSuccess, Is.False);
        var login = await auth.LoginAsync("admin", "123456");
        Assert.That(login.IsSuccess, Is.True, login.ErrorMessage);
        Assert.That((await db.Users.GetByIdAsync(admin.Id))!.Status, Is.EqualTo(UserStatus.Online));
        await auth.LogoutAsync();
        Assert.That((await db.Users.GetByIdAsync(admin.Id))!.Status, Is.EqualTo(UserStatus.Offline));

        await auth.LoginAsync("admin", "123456");
        Assert.That((await db.Users.GetByIdAsync(admin.Id))!.Status, Is.EqualTo(UserStatus.Online));
        await db.Initializer.InitializeAsync();
        Assert.That((await db.Users.GetByIdAsync(admin.Id))!.Status, Is.EqualTo(UserStatus.Offline));

        await audit.FlushAsync();
        var logs = await db.OperationLogs.GetRecentAsync(20);
        Assert.That(logs.Any(l => l.Category == "Auth" && l.Action == "Login" && l.IsSuccess), Is.True);
        Assert.That(logs.Any(l => l.Category == "Auth" && l.Action == "Login" && !l.IsSuccess), Is.True);
        Assert.That(logs.Any(l => l.Category == "Auth" && l.Action == "Logout" && l.IsSuccess), Is.True);
    }

    [Test]
    public async Task UserRepository_Supports_Crud_And_Transactional_Permissions()
    {
        using var db = CreateDatabase();
        var now = DateTime.UtcNow;
        var user = new UserEntity
        {
            Username = "operator",
            PasswordHash = "hash",
            Status = UserStatus.Offline,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var id = await db.Users.AddWithPermissionsAsync(user, new[] { 3, 4 });
        var stored = await db.Users.GetByUsernameAsync("OPERATOR");
        Assert.That(stored, Is.Not.Null);
        Assert.That(stored!.Id, Is.EqualTo(id));
        Assert.That(await db.Users.GetPermissionIdsAsync(id), Is.EqualTo(new[] { 3, 4 }));

        var duplicate = async () => await db.Users.AddAsync(new UserEntity
        {
            Username = "Operator",
            PasswordHash = "hash",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });
        Assert.ThrowsAsync<InvalidOperationException>(async () => await duplicate());

        stored.Username = "operator2";
        stored.Status = UserStatus.Online;
        stored.LastLoginAtUtc = now;
        stored.UpdatedAtUtc = now.AddMinutes(1);
        await db.Users.UpdateWithPermissionsAsync(stored, new[] { 3 });
        var updated = await db.Users.GetByIdAsync(id);
        Assert.That(updated!.Username, Is.EqualTo("operator2"));
        Assert.That(updated.Status, Is.EqualTo(UserStatus.Online));
        Assert.That(updated.LastLoginAtUtc, Is.Not.Null);
        Assert.That(await db.Users.GetPermissionIdsAsync(id), Is.EqualTo(new[] { 3 }));

        await db.Users.DeleteAsync(id);
        Assert.That(await db.Users.GetByIdAsync(id), Is.Null);
        using var connection = db.Factory.CreateConnection();
        var links = await Dapper.SqlMapper.ExecuteScalarAsync<long>(
            connection,
            "SELECT COUNT(1) FROM user_permissions WHERE user_id = @Id;",
            new { Id = id });
        Assert.That(links, Is.Zero);
    }

    [Test]
    public async Task AlarmHistoryRepository_Upserts_Queries_And_Retention_Preserves_Pending()
    {
        using var db = CreateDatabase();
        var now = DateTime.UtcNow;
        var oldPending = CreateAlarm("inc-pending", "tcp-1", "dev-1", "pt-1", now.AddDays(-400), isClosed: false, status: 0);
        var oldClosed = CreateAlarm("inc-old-closed", "tcp-1", "dev-1", "pt-1", now.AddDays(-400), isClosed: true, status: 3);
        var recentClosed = CreateAlarm("inc-new-closed", "tcp-1", "dev-1", "pt-1", now.AddDays(-1), isClosed: true, status: 3);
        await db.Alarms.UpsertAsync(oldPending);
        await db.Alarms.UpsertAsync(oldClosed);
        await db.Alarms.UpsertAsync(recentClosed);

        var pending = await db.Alarms.GetPendingByConnectionAsync("tcp-1");
        Assert.That(pending.Select(a => a.IncidentId), Is.EqualTo(new[] { "inc-pending" }));

        oldPending.Status = 2;
        oldPending.LastChangedAtUtc = now;
        await db.Alarms.UpsertAsync(oldPending);
        Assert.That((await db.Alarms.GetByPointAsync("tcp-1", "dev-1", "pt-1")).Count, Is.EqualTo(3));

        var deleted = await db.Alarms.DeleteClosedBeforeAsync(now.AddDays(-180));
        Assert.That(deleted, Is.EqualTo(1));
        var pendingAfter = await db.Alarms.GetPendingByConnectionAsync("tcp-1");
        Assert.That(pendingAfter.Select(a => a.IncidentId), Is.EqualTo(new[] { "inc-pending" }));
        var remaining = await db.Alarms.GetByPointAsync("tcp-1", "dev-1", "pt-1");
        Assert.That(remaining.Select(a => a.IncidentId), Does.Not.Contain("inc-old-closed"));
        Assert.That(remaining.Select(a => a.IncidentId), Does.Contain("inc-new-closed"));
    }

    [Test]
    public async Task OperationLogRepository_Adds_Queries_And_Cleans()
    {
        using var db = CreateDatabase();
        var now = DateTime.UtcNow;
        await db.OperationLogs.AddAsync(new OperationLogRecord { TimestampUtc = now.AddDays(-400), Username = "admin", Category = "Auth", Action = "Old", Target = "a", IsSuccess = true });
        await db.OperationLogs.AddAsync(new OperationLogRecord { TimestampUtc = now, Username = "admin", Category = "Auth", Action = "New", Target = "b", IsSuccess = false, Detail = "err" });

        var recent = await db.OperationLogs.GetRecentAsync(10);
        Assert.That(recent.Count, Is.EqualTo(2));
        Assert.That(recent[0].Action, Is.EqualTo("New"));
        Assert.That(recent[0].IsSuccess, Is.False);
        Assert.That(recent[0].Detail, Is.EqualTo("err"));

        var deleted = await db.OperationLogs.DeleteBeforeAsync(now.AddDays(-180));
        Assert.That(deleted, Is.EqualTo(1));
        Assert.That((await db.OperationLogs.GetRecentAsync(10)).Count, Is.EqualTo(1));
    }

    [Test]
    public async Task PersistenceServices_Flush_And_Cleanup_Configured_Days()
    {
        using var db = CreateDatabase();
        var now = DateTime.UtcNow;
        await using var alarmPersistence = new AlarmHistoryPersistenceService(db.Alarms);
        await using var audit = new OperationLogService(db.OperationLogs);
        var oldClosed = CreateAlarm("inc-old", "tcp-1", "dev-1", "pt-1", now.AddDays(-400), isClosed: true, status: 3);
        var openOld = CreateAlarm("inc-open", "tcp-1", "dev-1", "pt-1", now.AddDays(-400), isClosed: false, status: 0);
        alarmPersistence.Enqueue(oldClosed);
        alarmPersistence.Enqueue(openOld);
        audit.Log(1, "admin", "Device", "WritePoint", "dev/pt", true);
        await alarmPersistence.FlushAsync();
        await audit.FlushAsync();

        using var connection = db.Factory.CreateConnection();
        await Dapper.SqlMapper.ExecuteAsync(
            connection,
            "UPDATE operation_logs SET timestamp_utc = @Old;",
            new { Old = SqliteDateText.Format(now.AddDays(-400)) });

        var cleanup = new PersistenceCleanupService(db.Alarms, db.OperationLogs, db.Factory.Options);
        var deleted = await cleanup.RunOnceAsync();
        Assert.That(deleted, Is.EqualTo(2));
        Assert.That((await db.OperationLogs.GetRecentAsync(10)), Is.Empty);
        var remainingAlarms = await db.Alarms.GetPendingByConnectionAsync("tcp-1");
        Assert.That(remainingAlarms.Select(a => a.IncidentId), Is.EqualTo(new[] { "inc-open" }));
        await cleanup.DisposeAsync();
    }

    [Test]
    public async Task MonitoringTab_Hydrates_Persisted_Pending_And_Acknowledges_Historical_Record()
    {
        using var db = CreateDatabase();
        var config = JsonConfigLoader.Load(MONITOR_JSON).Config!;
        var definition = MonitoringConfigProjector.Project(config)[0];
        var oldRecord = new AlarmHistoryRecord
        {
            IncidentId = "persisted-open",
            ConnectionId = "tcp-1",
            DeviceId = "dev-1",
            PointId = "pt-value",
            PointName = "数值",
            Level = (int)AlarmLevel.High,
            ThresholdKind = (int)AlarmThresholdKind.High,
            TriggerValue = 88,
            ThresholdValue = 50,
            Status = (int)PointAlarmStatus.ActiveUnacknowledged,
            LatchUntilAcknowledged = true,
            IsClosed = false,
            StartedAtUtc = DateTime.UtcNow.AddMinutes(-10),
            LastChangedAtUtc = DateTime.UtcNow.AddMinutes(-10)
        };
        await db.Alarms.UpsertAsync(oldRecord);
        await using var alarmPersistence = new AlarmHistoryPersistenceService(db.Alarms);
        await using var audit = new OperationLogService(db.OperationLogs);
        var permission = new FixedPermissionService(new UserEntity { Id = 1, Username = "admin" });
        var tab = new ConnectionMonitorTabViewModel(
            definition,
            TimeProvider.System,
            null,
            null,
            permission,
            db.Alarms,
            alarmPersistence,
            audit);
        var point = tab.Devices[0].Points[0];

        await tab.LoadPersistedAlarmsAsync();
        tab.Refresh();

        Assert.That(point.AlarmHistory.Count, Is.EqualTo(1));
        Assert.That(point.PendingAlarmHistory.Count, Is.EqualTo(1));
        Assert.That(point.HasAlarm, Is.True);
        Assert.That(point.AlarmText, Is.EqualTo("高·待确认"));
        Assert.That(tab.Devices[0].HighCount, Is.EqualTo(1));
        var item = point.PendingAlarmHistory[0];
        Assert.That(item.IsLive, Is.False);
        Assert.That(item.IncidentId, Is.EqualTo("persisted-open"));

        var acknowledged = await tab.AcknowledgeAlarmAsync(item);
        await audit.FlushAsync();

        Assert.That(acknowledged, Is.True, tab.ErrorMessage);
        Assert.That(point.PendingAlarmHistory, Is.Empty);
        Assert.That(point.HasAlarm, Is.False);
        Assert.That(item.IsClosed, Is.True);
        Assert.That(item.AcknowledgedByUsername, Is.EqualTo("admin"));
        var stored = (await db.Alarms.GetByPointAsync("tcp-1", "dev-1", "pt-value")).Single();
        Assert.That(stored.IsClosed, Is.True);
        Assert.That(stored.Status, Is.EqualTo((int)PointAlarmStatus.Normal));
        Assert.That(stored.CloseReason, Is.EqualTo("历史记录已确认"));
        Assert.That(stored.AcknowledgedByUsername, Is.EqualTo("admin"));
        Assert.That(stored.AcknowledgedAtUtc, Is.Not.Null);
        var logs = await db.OperationLogs.GetRecentAsync(10);
        Assert.That(logs.Any(l => l.Category == "Alarm" && l.Action == "AcknowledgeAlarm" && l.IsSuccess), Is.True);
        Assert.That(logs[0].Username, Is.EqualTo("admin"));
        await tab.ShutdownAsync();
    }

    private static TestDatabase CreateDatabase()
    {
        var directory = Path.Combine(Path.GetTempPath(), "HimTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "him.db");
        var options = new DatabaseOptions(databasePath, 180, 24);
        var factory = new SqliteConnectionFactory(options);
        var initializer = new DatabaseInitializer(factory);
        initializer.InitializeAsync().GetAwaiter().GetResult();
        return new TestDatabase(directory, options, factory, initializer);
    }

    private static AlarmHistoryRecord CreateAlarm(
        string incidentId,
        string connectionId,
        string deviceId,
        string pointId,
        DateTime timestampUtc,
        bool isClosed,
        int status)
    {
        return new AlarmHistoryRecord
        {
            IncidentId = incidentId,
            ConnectionId = connectionId,
            DeviceId = deviceId,
            PointId = pointId,
            PointName = "数值",
            Level = (int)AlarmLevel.High,
            ThresholdKind = (int)AlarmThresholdKind.High,
            TriggerValue = 80,
            ThresholdValue = 50,
            Status = status,
            LatchUntilAcknowledged = true,
            IsClosed = isClosed,
            CloseReason = isClosed ? "已清除" : string.Empty,
            StartedAtUtc = timestampUtc,
            LastChangedAtUtc = timestampUtc,
            ClearedAtUtc = isClosed ? timestampUtc : (DateTime?)null
        };
    }

    private sealed class FixedPermissionService : IPermissionService
    {
        private readonly UserEntity? _user;

        public FixedPermissionService(UserEntity? user)
        {
            _user = user;
        }

        public bool HasPermission(string permissionCode) => true;

        public bool IsAuthenticated => true;

        public UserEntity? CurrentUser => _user;
    }

    private sealed class TestDatabase : IDisposable
    {
        public TestDatabase(
            string directory,
            DatabaseOptions options,
            SqliteConnectionFactory factory,
            DatabaseInitializer initializer)
        {
            Directory = directory;
            Options = options;
            Factory = factory;
            Initializer = initializer;
            Users = new SqliteUserRepository(factory);
            Permissions = new SqlitePermissionRepository(factory);
            Alarms = new SqliteAlarmHistoryRepository(factory);
            OperationLogs = new SqliteOperationLogRepository(factory);
        }

        public string Directory { get; }

        public DatabaseOptions Options { get; }

        public SqliteConnectionFactory Factory { get; }

        public DatabaseInitializer Initializer { get; }

        public SqliteUserRepository Users { get; }

        public SqlitePermissionRepository Permissions { get; }

        public SqliteAlarmHistoryRepository Alarms { get; }

        public SqliteOperationLogRepository OperationLogs { get; }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try
            {
                System.IO.Directory.Delete(Directory, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
