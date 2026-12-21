using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;

namespace Him.Persistence.Sqlite
{
    public sealed class SqlitePointHistoryRepository : IPointHistoryRepository
    {
        private readonly SqliteConnectionFactory _connectionFactory;

        public SqlitePointHistoryRepository(SqliteConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        }

        public async Task InsertBatchAsync(
            IReadOnlyList<PointHistoryRecord> records,
            CancellationToken cancellationToken = default)
        {
            if (records == null)
            {
                throw new ArgumentNullException(nameof(records));
            }

            if (records.Count == 0)
            {
                return;
            }

            using var connection = _connectionFactory.CreateConnection();
            using var transaction = connection.BeginTransaction();
            try
            {
                const string sql = """
                    INSERT INTO point_history(
                        connection_id, device_id, point_id, point_name, unit,
                        data_type, value_kind, value_number, value_text, quality,
                        timestamp_utc, timestamp_ms, sequence, error_message)
                    VALUES(
                        @ConnectionId, @DeviceId, @PointId, @PointName, @Unit,
                        @DataType, @ValueKind, @ValueNumber, @ValueText, @Quality,
                        @TimestampUtc, @TimestampMs, @Sequence, @ErrorMessage);
                    """;
                var parameters = new List<object>(records.Count);
                foreach (var record in records)
                {
                    parameters.Add(new
                    {
                        ConnectionId = record.ConnectionId ?? string.Empty,
                        DeviceId = record.DeviceId ?? string.Empty,
                        PointId = record.PointId ?? string.Empty,
                        PointName = record.PointName ?? string.Empty,
                        Unit = record.Unit ?? string.Empty,
                        record.DataType,
                        record.ValueKind,
                        record.ValueNumber,
                        ValueText = record.ValueText ?? string.Empty,
                        record.Quality,
                        TimestampUtc = SqliteDateText.Format(record.TimestampUtc),
                        record.TimestampMs,
                        record.Sequence,
                        ErrorMessage = record.ErrorMessage ?? string.Empty
                    });
                }

                await connection.ExecuteAsync(sql, parameters, transaction).ConfigureAwait(false);
                transaction.Commit();
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }

        public async Task<IReadOnlyList<PointHistoryRecord>> QueryRawAsync(
            string connectionId,
            string deviceId,
            string pointId,
            long startMs,
            long endMs,
            int limit,
            CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            var rows = await connection.QueryAsync<PointHistoryRecord>(
                """
                SELECT id, connection_id, device_id, point_id, point_name, unit,
                       data_type, value_kind, value_number, value_text, quality,
                       timestamp_utc, timestamp_ms, sequence, error_message
                FROM (
                    SELECT id, connection_id, device_id, point_id, point_name, unit,
                           data_type, value_kind, value_number, value_text, quality,
                           timestamp_utc, timestamp_ms, sequence, error_message
                    FROM point_history
                    WHERE connection_id = @ConnectionId
                      AND device_id = @DeviceId
                      AND point_id = @PointId
                      AND timestamp_ms >= @StartMs
                      AND timestamp_ms <= @EndMs
                    ORDER BY timestamp_ms DESC, id DESC
                    LIMIT @Limit
                )
                ORDER BY timestamp_ms ASC, id ASC;
                """,
                new
                {
                    ConnectionId = connectionId,
                    DeviceId = deviceId,
                    PointId = pointId,
                    StartMs = startMs,
                    EndMs = endMs,
                    Limit = limit > 0 ? Math.Min(limit, 20000) : 5000
                }).ConfigureAwait(false);
            return new List<PointHistoryRecord>(rows);
        }

        public async Task<IReadOnlyList<PointHistoryBucket>> QueryAggregatedAsync(
            string connectionId,
            string deviceId,
            string pointId,
            long startMs,
            long endMs,
            long bucketMs,
            int limit,
            CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            var safeBucketMs = bucketMs > 0 ? bucketMs : 1000;
            var rows = await connection.QueryAsync<PointHistoryBucket>(
                """
                SELECT CAST(timestamp_ms / @BucketMs AS INTEGER) * @BucketMs AS BucketStartMs,
                       AVG(value_number) AS Average,
                       MIN(value_number) AS Minimum,
                       MAX(value_number) AS Maximum,
                       COUNT(1) AS SampleCount
                FROM point_history
                WHERE connection_id = @ConnectionId
                  AND device_id = @DeviceId
                  AND point_id = @PointId
                  AND timestamp_ms >= @StartMs
                  AND timestamp_ms <= @EndMs
                  AND value_number IS NOT NULL
                GROUP BY CAST(timestamp_ms / @BucketMs AS INTEGER)
                ORDER BY BucketStartMs ASC
                LIMIT @Limit;
                """,
                new
                {
                    ConnectionId = connectionId,
                    DeviceId = deviceId,
                    PointId = pointId,
                    StartMs = startMs,
                    EndMs = endMs,
                    BucketMs = safeBucketMs,
                    Limit = limit > 0 ? Math.Min(limit, 5000) : 2000
                }).ConfigureAwait(false);
            return new List<PointHistoryBucket>(rows);
        }

        public async Task<int> DeleteBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            return await connection.ExecuteAsync(
                "DELETE FROM point_history WHERE timestamp_ms < @CutoffMs;",
                new { CutoffMs = SqliteDateText.ToUnixMilliseconds(cutoffUtc) }).ConfigureAwait(false);
        }
    }
}
