using System;
using System.IO;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Him.Persistence.Sqlite
{
    public sealed class SqliteConnectionFactory
    {
        private readonly string _connectionString;

        static SqliteConnectionFactory()
        {
            DefaultTypeMap.MatchNamesWithUnderscores = true;
            SqlMapper.AddTypeHandler(new SqliteDateTimeTypeHandler());
        }

        public SqliteConnectionFactory(DatabaseOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            var errors = options.Validate();
            if (errors.Count > 0)
            {
                throw new ArgumentException(string.Join(" ", errors), nameof(options));
            }

            Options = options;
            _connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = options.DatabasePath,
                ForeignKeys = true,
                DefaultTimeout = 5
            }.ToString();
        }

        public DatabaseOptions Options { get; }

        public string DatabasePath => Options.DatabasePath;

        public SqliteConnection CreateConnection()
        {
            var directory = Path.GetDirectoryName(DatabasePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA busy_timeout = 5000;";
                command.ExecuteNonQuery();
            }

            return connection;
        }
    }
}
