using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Him.Persistence.Sqlite
{
    public sealed class DatabaseInitializer
    {
        private const string MIGRATION_RESOURCE_PREFIX = "Him.Persistence.Sqlite.Migrations.";

        private readonly SqliteConnectionFactory _connectionFactory;

        public DatabaseInitializer(SqliteConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        }

        public async Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            var directory = Path.GetDirectoryName(_connectionFactory.DatabasePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using var connection = _connectionFactory.CreateConnection();
            using (var journalCommand = connection.CreateCommand())
            {
                journalCommand.CommandText = "PRAGMA journal_mode = WAL;";
                journalCommand.ExecuteScalar();
            }

            using (var syncCommand = connection.CreateCommand())
            {
                syncCommand.CommandText = "PRAGMA synchronous = NORMAL;";
                syncCommand.ExecuteNonQuery();
            }

            await connection.ExecuteAsync(
                "CREATE TABLE IF NOT EXISTS schema_migrations (version INTEGER PRIMARY KEY, description TEXT NOT NULL, applied_at_utc TEXT NOT NULL);")
                .ConfigureAwait(false);
            var appliedVersions = new HashSet<int>(
                await connection.QueryAsync<int>("SELECT version FROM schema_migrations").ConfigureAwait(false));

            var migrations = LoadMigrations();
            foreach (var migration in migrations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (appliedVersions.Contains(migration.Version))
                {
                    continue;
                }

                using var transaction = connection.BeginTransaction();
                try
                {
                    await connection.ExecuteAsync(migration.Script, transaction: transaction).ConfigureAwait(false);
                    await connection.ExecuteAsync(
                        "INSERT INTO schema_migrations(version, description, applied_at_utc) VALUES (@Version, @Description, @AppliedAtUtc);",
                        new
                        {
                            migration.Version,
                            migration.Description,
                            AppliedAtUtc = SqliteDateText.Format(DateTime.UtcNow)
                        },
                        transaction).ConfigureAwait(false);
                    transaction.Commit();
                }
                catch
                {
                    transaction.Rollback();
                    throw;
                }
            }

            await connection.ExecuteAsync("UPDATE users SET status = 0 WHERE status <> 0;").ConfigureAwait(false);
        }

        private static List<MigrationScript> LoadMigrations()
        {
            var assembly = typeof(DatabaseInitializer).GetTypeInfo().Assembly;
            var result = new List<MigrationScript>();
            foreach (var resourceName in assembly.GetManifestResourceNames())
            {
                if (!resourceName.StartsWith(MIGRATION_RESOURCE_PREFIX, StringComparison.Ordinal) ||
                    !resourceName.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var fileName = resourceName.Substring(MIGRATION_RESOURCE_PREFIX.Length);
                var separator = fileName.IndexOf('_');
                if (separator <= 0)
                {
                    continue;
                }

                var versionText = fileName.Substring(0, separator);
                if (!int.TryParse(versionText, out var version))
                {
                    continue;
                }

                using var stream = assembly.GetManifestResourceStream(resourceName);
                if (stream == null)
                {
                    continue;
                }

                using var reader = new StreamReader(stream);
                var script = reader.ReadToEnd();
                var description = fileName.Substring(separator + 1);
                if (description.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                {
                    description = description.Substring(0, description.Length - 4);
                }

                result.Add(new MigrationScript(version, description, script));
            }

            result.Sort((a, b) => a.Version.CompareTo(b.Version));
            return result;
        }

        private readonly struct MigrationScript
        {
            public MigrationScript(int version, string description, string script)
            {
                Version = version;
                Description = description;
                Script = script;
            }

            public int Version { get; }

            public string Description { get; }

            public string Script { get; }
        }
    }
}
