using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;

namespace Him.Persistence.Sqlite
{
    public sealed class SqliteOperationLogRepository : IOperationLogRepository
    {
        private readonly SqliteConnectionFactory _connectionFactory;

        public SqliteOperationLogRepository(SqliteConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        }

        public async Task AddAsync(OperationLogRecord record, CancellationToken cancellationToken = default)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            using var connection = _connectionFactory.CreateConnection();
            await connection.ExecuteAsync(
                """
                INSERT INTO operation_logs(timestamp_utc, user_id, username, category, action, target, is_success, detail)
                VALUES(@TimestampUtc, @UserId, @Username, @Category, @Action, @Target, @IsSuccess, @Detail);
                """,
                new
                {
                    TimestampUtc = SqliteDateText.Format(record.TimestampUtc),
                    record.UserId,
                    Username = record.Username ?? string.Empty,
                    Category = record.Category ?? string.Empty,
                    Action = record.Action ?? string.Empty,
                    Target = record.Target ?? string.Empty,
                    record.IsSuccess,
                    Detail = record.Detail ?? string.Empty
                }).ConfigureAwait(false);
        }

        public async Task<IReadOnlyList<OperationLogRecord>> GetRecentAsync(
            int limit = 200,
            CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            var rows = await connection.QueryAsync<OperationLogRecord>(
                """
                SELECT id, timestamp_utc, user_id, username, category, action, target, is_success, detail
                FROM operation_logs
                ORDER BY timestamp_utc DESC, id DESC
                LIMIT @Limit;
                """,
                new { Limit = limit > 0 ? Math.Min(limit, 1000) : 200 }).ConfigureAwait(false);
            return new List<OperationLogRecord>(rows);
        }

        public async Task<int> DeleteBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            return await connection.ExecuteAsync(
                "DELETE FROM operation_logs WHERE timestamp_utc < @CutoffUtc;",
                new { CutoffUtc = SqliteDateText.Format(cutoffUtc) }).ConfigureAwait(false);
        }
    }
}
