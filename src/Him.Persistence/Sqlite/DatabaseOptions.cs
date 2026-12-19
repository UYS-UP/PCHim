using System;
using System.Collections.Generic;

namespace Him.Persistence.Sqlite
{
    public sealed class DatabaseOptions
    {
        public DatabaseOptions(string databasePath, int retentionDays = 180, int cleanupIntervalHours = 24)
        {
            DatabasePath = databasePath ?? throw new ArgumentNullException(nameof(databasePath));
            RetentionDays = retentionDays;
            CleanupIntervalHours = cleanupIntervalHours;
        }

        public string DatabasePath { get; }

        public int RetentionDays { get; }

        public int CleanupIntervalHours { get; }

        public IReadOnlyList<string> Validate()
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(DatabasePath))
            {
                errors.Add("DatabasePath 不能为空。");
            }

            if (RetentionDays < 0)
            {
                errors.Add("RetentionDays 不能小于 0（0 表示不清理）。");
            }

            if (CleanupIntervalHours < 1)
            {
                errors.Add("CleanupIntervalHours 必须大于等于 1。");
            }

            return errors;
        }
    }
}
