using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;

namespace Him.Persistence.Sqlite
{
    public sealed class SqliteAlarmHistoryRepository : IAlarmHistoryRepository
    {
        private readonly SqliteConnectionFactory _connectionFactory;

        public SqliteAlarmHistoryRepository(SqliteConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        }

        public async Task UpsertAsync(AlarmHistoryRecord record, CancellationToken cancellationToken = default)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            using var connection = _connectionFactory.CreateConnection();
            await connection.ExecuteAsync(
                """
                INSERT INTO alarm_history(
                    incident_id, connection_id, device_id, point_id, point_name,
                    level, threshold_kind, trigger_value, threshold_value, status,
                    latch_until_acknowledged, is_closed, close_reason,
                    started_at_utc, last_changed_at_utc, acknowledged_at_utc, returned_at_utc, cleared_at_utc,
                    acknowledged_by_user_id, acknowledged_by_username)
                VALUES(
                    @IncidentId, @ConnectionId, @DeviceId, @PointId, @PointName,
                    @Level, @ThresholdKind, @TriggerValue, @ThresholdValue, @Status,
                    @LatchUntilAcknowledged, @IsClosed, @CloseReason,
                    @StartedAtUtc, @LastChangedAtUtc, @AcknowledgedAtUtc, @ReturnedAtUtc, @ClearedAtUtc,
                    @AcknowledgedByUserId, @AcknowledgedByUsername)
                ON CONFLICT(incident_id) DO UPDATE SET
                    connection_id = excluded.connection_id,
                    device_id = excluded.device_id,
                    point_id = excluded.point_id,
                    point_name = excluded.point_name,
                    level = excluded.level,
                    threshold_kind = excluded.threshold_kind,
                    trigger_value = excluded.trigger_value,
                    threshold_value = excluded.threshold_value,
                    status = excluded.status,
                    latch_until_acknowledged = excluded.latch_until_acknowledged,
                    is_closed = excluded.is_closed,
                    close_reason = excluded.close_reason,
                    started_at_utc = excluded.started_at_utc,
                    last_changed_at_utc = excluded.last_changed_at_utc,
                    acknowledged_at_utc = excluded.acknowledged_at_utc,
                    returned_at_utc = excluded.returned_at_utc,
                    cleared_at_utc = excluded.cleared_at_utc,
                    acknowledged_by_user_id = excluded.acknowledged_by_user_id,
                    acknowledged_by_username = excluded.acknowledged_by_username;
                """,
                new
                {
                    record.IncidentId,
                    record.ConnectionId,
                    record.DeviceId,
                    record.PointId,
                    record.PointName,
                    record.Level,
                    record.ThresholdKind,
                    record.TriggerValue,
                    record.ThresholdValue,
                    record.Status,
                    record.LatchUntilAcknowledged,
                    record.IsClosed,
                    CloseReason = record.CloseReason ?? string.Empty,
                    StartedAtUtc = SqliteDateText.Format(record.StartedAtUtc),
                    LastChangedAtUtc = SqliteDateText.Format(record.LastChangedAtUtc),
                    AcknowledgedAtUtc = SqliteDateText.FormatNullable(record.AcknowledgedAtUtc),
                    ReturnedAtUtc = SqliteDateText.FormatNullable(record.ReturnedAtUtc),
                    ClearedAtUtc = SqliteDateText.FormatNullable(record.ClearedAtUtc),
                    record.AcknowledgedByUserId,
                    AcknowledgedByUsername = record.AcknowledgedByUsername ?? string.Empty
                }).ConfigureAwait(false);
        }

        public async Task<IReadOnlyList<AlarmHistoryRecord>> GetByPointAsync(
            string connectionId,
            string deviceId,
            string pointId,
            int limit = 200,
            CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            var rows = await connection.QueryAsync<AlarmHistoryRecord>(
                """
                SELECT incident_id, connection_id, device_id, point_id, point_name,
                       level, threshold_kind, trigger_value, threshold_value, status,
                       latch_until_acknowledged, is_closed, close_reason,
                       started_at_utc, last_changed_at_utc, acknowledged_at_utc, returned_at_utc, cleared_at_utc,
                       acknowledged_by_user_id, acknowledged_by_username
                FROM alarm_history
                WHERE connection_id = @ConnectionId AND device_id = @DeviceId AND point_id = @PointId
                ORDER BY started_at_utc DESC, last_changed_at_utc DESC
                LIMIT @Limit;
                """,
                new
                {
                    ConnectionId = connectionId,
                    DeviceId = deviceId,
                    PointId = pointId,
                    Limit = limit > 0 ? Math.Min(limit, 1000) : 200
                }).ConfigureAwait(false);
            return new List<AlarmHistoryRecord>(rows);
        }

        public async Task<IReadOnlyList<AlarmHistoryRecord>> GetPendingByConnectionAsync(
            string connectionId,
            CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            var rows = await connection.QueryAsync<AlarmHistoryRecord>(
                """
                SELECT incident_id, connection_id, device_id, point_id, point_name,
                       level, threshold_kind, trigger_value, threshold_value, status,
                       latch_until_acknowledged, is_closed, close_reason,
                       started_at_utc, last_changed_at_utc, acknowledged_at_utc, returned_at_utc, cleared_at_utc,
                       acknowledged_by_user_id, acknowledged_by_username
                FROM alarm_history
                WHERE connection_id = @ConnectionId
                  AND is_closed = 0
                  AND status IN (0, 2)
                ORDER BY started_at_utc DESC, last_changed_at_utc DESC;
                """,
                new { ConnectionId = connectionId }).ConfigureAwait(false);
            return new List<AlarmHistoryRecord>(rows);
        }

        public async Task<int> DeleteClosedBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            return await connection.ExecuteAsync(
                "DELETE FROM alarm_history WHERE is_closed = 1 AND last_changed_at_utc < @CutoffUtc;",
                new { CutoffUtc = SqliteDateText.Format(cutoffUtc) }).ConfigureAwait(false);
        }
    }
}
