using System;
using System.IO;
using System.Text.Json;
using Him.Persistence.Sqlite;

namespace Him.Desktop.Services
{
    public static class DatabaseSettingsLoader
    {
        public static DatabaseOptions Load()
        {
            var solutionRoot = FindSolutionRoot();
            var databaseDirectory = Path.Combine(solutionRoot, "DBSQL");
            var databasePath = Path.Combine(databaseDirectory, "him.db");
            var retentionDays = 180;
            var cleanupIntervalHours = 24;
            var pointHistoryRetentionDays = 30;
            var settingsPath = Path.Combine(databaseDirectory, "database.json");
            if (File.Exists(settingsPath))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(settingsPath));
                var root = document.RootElement;
                if (TryReadInt(root, "retentionDays", out var configuredRetention))
                {
                    retentionDays = configuredRetention;
                }

                if (TryReadInt(root, "cleanupIntervalHours", out var configuredInterval))
                {
                    cleanupIntervalHours = configuredInterval;
                }

                if (TryReadInt(root, "pointHistoryRetentionDays", out var configuredPointHistoryRetention))
                {
                    pointHistoryRetentionDays = configuredPointHistoryRetention;
                }
            }

            var options = new DatabaseOptions(databasePath, retentionDays, cleanupIntervalHours, pointHistoryRetentionDays);
            var errors = options.Validate();
            if (errors.Count > 0)
            {
                throw new InvalidOperationException("数据库配置无效：" + string.Join(" ", errors));
            }

            return options;
        }

        private static bool TryReadInt(JsonElement root, string propertyName, out int value)
        {
            value = 0;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var property in root.EnumerateObject())
            {
                if (!string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out value))
                {
                    return true;
                }
            }

            return false;
        }

        private static string FindSolutionRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "Him.sln")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            return AppContext.BaseDirectory;
        }
    }
}
