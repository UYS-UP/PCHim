using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;

namespace Him.Persistence.Sqlite
{
    public sealed class SqlitePermissionRepository : IPermissionRepository
    {
        private readonly SqliteConnectionFactory _connectionFactory;

        public SqlitePermissionRepository(SqliteConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        }

        public async Task<IReadOnlyList<PermissionEntity>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            var rows = await connection.QueryAsync<PermissionEntity>(
                "SELECT id, code, name, module, description, sort_order FROM permissions ORDER BY sort_order, id;")
                .ConfigureAwait(false);
            return new List<PermissionEntity>(rows);
        }
    }
}
