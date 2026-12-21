using System;

namespace Him.Persistence.Sqlite
{
    public sealed class DatabaseOptions
    {
        public DatabaseOptions(
            string databasePath,
            int retentionDays = 180,
            int cleanupIntervalHours = 24,
            int pointHistoryRetentionDays = 30)
        {
            DatabasePath = databasePath ?? throw new ArgumentNullException(nameof(databasePath));
            RetentionDays = retentionDays;
            CleanupIntervalHours = cleanupIntervalHours;
            PointHistoryRetentionDays = pointHistoryRetentionDays;
        }

        public string DatabasePath { get; }

        public int RetentionDays { get; }

        public int CleanupIntervalHours { get; }

        public int PointHistoryRetentionDays { get; }

        public System.Collections.Generic.IReadOnlyList<string> Validate()
        {
            var errors = new System.Collections.Generic.List<string>();
            if (string.IsNullOrWhiteSpace(DatabasePath))
            {
                errors.Add("DatabasePath 不能为空。");
            }

            if (RetentionDays < 0)
            {
                errors.Add("RetentionDays 不能小于 0（0 表示不清理）。");
            }

            if (PointHistoryRetentionDays < 0)
            {
                errors.Add("PointHistoryRetentionDays 不能小于 0（0 表示不清理）。");
            }

            if (CleanupIntervalHours < 1)
            {
                errors.Add("CleanupIntervalHours 必须大于等于 1。");
            }

            return errors;
        }
    }
}
