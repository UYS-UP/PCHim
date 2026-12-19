using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Him.Persistence.Entities;
using Him.Persistence.Repositories;
using Microsoft.Data.Sqlite;

namespace Him.Persistence.Sqlite
{
    public sealed class SqliteUserRepository : IUserRepository
    {
        private readonly SqliteConnectionFactory _connectionFactory;

        public SqliteUserRepository(SqliteConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        }

        public async Task<IReadOnlyList<UserEntity>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            var rows = await connection.QueryAsync<UserEntity>(
                "SELECT id, username, password_hash, status, last_login_at_utc, created_at_utc, updated_at_utc FROM users ORDER BY id;")
                .ConfigureAwait(false);
            return new List<UserEntity>(rows);
        }

        public async Task<UserEntity?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            return await connection.QuerySingleOrDefaultAsync<UserEntity>(
                "SELECT id, username, password_hash, status, last_login_at_utc, created_at_utc, updated_at_utc FROM users WHERE id = @Id;",
                new { Id = id }).ConfigureAwait(false);
        }

        public async Task<UserEntity?> GetByUsernameAsync(string username, CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            return await connection.QuerySingleOrDefaultAsync<UserEntity>(
                "SELECT id, username, password_hash, status, last_login_at_utc, created_at_utc, updated_at_utc FROM users WHERE username = @Username COLLATE NOCASE;",
                new { Username = username }).ConfigureAwait(false);
        }

        public async Task<long> AddAsync(UserEntity user, CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            using var transaction = connection.BeginTransaction();
            try
            {
                var id = await InsertUserAsync(connection, transaction, user).ConfigureAwait(false);
                transaction.Commit();
                return id;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                transaction.Rollback();
                throw new InvalidOperationException($"用户名 {user.Username} 已存在。", ex);
            }
        }

        public async Task<long> AddWithPermissionsAsync(
            UserEntity user,
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            using var transaction = connection.BeginTransaction();
            try
            {
                var id = await InsertUserAsync(connection, transaction, user).ConfigureAwait(false);
                await ReplacePermissionsAsync(connection, transaction, id, permissionIds).ConfigureAwait(false);
                transaction.Commit();
                return id;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                transaction.Rollback();
                throw new InvalidOperationException($"用户名 {user.Username} 已存在或权限关联无效。", ex);
            }
        }

        public async Task UpdateAsync(UserEntity user, CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            try
            {
                var affected = await connection.ExecuteAsync(
                    "UPDATE users SET username = @Username, password_hash = @PasswordHash, status = @Status, last_login_at_utc = @LastLoginAtUtc, updated_at_utc = @UpdatedAtUtc WHERE id = @Id;",
                    new
                    {
                        user.Id,
                        user.Username,
                        user.PasswordHash,
                        Status = (int)user.Status,
                        LastLoginAtUtc = SqliteDateText.FormatNullable(user.LastLoginAtUtc),
                        UpdatedAtUtc = SqliteDateText.Format(user.UpdatedAtUtc)
                    }).ConfigureAwait(false);
                if (affected == 0)
                {
                    throw new InvalidOperationException($"用户 Id={user.Id} 不存在。");
                }
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                throw new InvalidOperationException($"用户名 {user.Username} 已存在。", ex);
            }
        }

        public async Task UpdateWithPermissionsAsync(
            UserEntity user,
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            using var transaction = connection.BeginTransaction();
            try
            {
                var affected = await connection.ExecuteAsync(
                    "UPDATE users SET username = @Username, password_hash = @PasswordHash, status = @Status, last_login_at_utc = @LastLoginAtUtc, updated_at_utc = @UpdatedAtUtc WHERE id = @Id;",
                    new
                    {
                        user.Id,
                        user.Username,
                        user.PasswordHash,
                        Status = (int)user.Status,
                        LastLoginAtUtc = SqliteDateText.FormatNullable(user.LastLoginAtUtc),
                        UpdatedAtUtc = SqliteDateText.Format(user.UpdatedAtUtc)
                    },
                    transaction).ConfigureAwait(false);
                if (affected == 0)
                {
                    throw new InvalidOperationException($"用户 Id={user.Id} 不存在。");
                }

                await ReplacePermissionsAsync(connection, transaction, user.Id, permissionIds).ConfigureAwait(false);
                transaction.Commit();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                transaction.Rollback();
                throw new InvalidOperationException($"用户名 {user.Username} 已存在或权限关联无效。", ex);
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }

        public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            await connection.ExecuteAsync("DELETE FROM users WHERE id = @Id;", new { Id = id }).ConfigureAwait(false);
        }

        public async Task<IReadOnlyList<int>> GetPermissionIdsAsync(long userId, CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            var rows = await connection.QueryAsync<int>(
                "SELECT permission_id FROM user_permissions WHERE user_id = @UserId ORDER BY permission_id;",
                new { UserId = userId }).ConfigureAwait(false);
            return new List<int>(rows);
        }

        public async Task SetPermissionIdsAsync(
            long userId,
            IReadOnlyCollection<int> permissionIds,
            CancellationToken cancellationToken = default)
        {
            using var connection = _connectionFactory.CreateConnection();
            using var transaction = connection.BeginTransaction();
            try
            {
                var exists = await connection.ExecuteScalarAsync<long>(
                    "SELECT COUNT(1) FROM users WHERE id = @UserId;",
                    new { UserId = userId },
                    transaction).ConfigureAwait(false);
                if (exists == 0)
                {
                    throw new InvalidOperationException($"用户 Id={userId} 不存在。");
                }

                await ReplacePermissionsAsync(connection, transaction, userId, permissionIds).ConfigureAwait(false);
                transaction.Commit();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                transaction.Rollback();
                throw new InvalidOperationException("权限关联无效。", ex);
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }

        private static async Task<long> InsertUserAsync(
            SqliteConnection connection,
            SqliteTransaction transaction,
            UserEntity user)
        {
            await connection.ExecuteAsync(
                "INSERT INTO users(username, password_hash, status, last_login_at_utc, created_at_utc, updated_at_utc) VALUES (@Username, @PasswordHash, @Status, @LastLoginAtUtc, @CreatedAtUtc, @UpdatedAtUtc);",
                new
                {
                    user.Username,
                    user.PasswordHash,
                    Status = (int)user.Status,
                    LastLoginAtUtc = SqliteDateText.FormatNullable(user.LastLoginAtUtc),
                    CreatedAtUtc = SqliteDateText.Format(user.CreatedAtUtc),
                    UpdatedAtUtc = SqliteDateText.Format(user.UpdatedAtUtc)
                },
                transaction).ConfigureAwait(false);
            return await connection.ExecuteScalarAsync<long>("SELECT last_insert_rowid();", transaction: transaction)
                .ConfigureAwait(false);
        }

        private static async Task ReplacePermissionsAsync(
            SqliteConnection connection,
            SqliteTransaction transaction,
            long userId,
            IReadOnlyCollection<int> permissionIds)
        {
            await connection.ExecuteAsync(
                "DELETE FROM user_permissions WHERE user_id = @UserId;",
                new { UserId = userId },
                transaction).ConfigureAwait(false);
            if (permissionIds == null)
            {
                return;
            }

            foreach (var permissionId in permissionIds)
            {
                await connection.ExecuteAsync(
                    "INSERT OR IGNORE INTO user_permissions(user_id, permission_id) VALUES (@UserId, @PermissionId);",
                    new { UserId = userId, PermissionId = permissionId },
                    transaction).ConfigureAwait(false);
            }
        }
    }
}
