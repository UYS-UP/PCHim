using System;

namespace Him.Application.Monitoring
{
    public sealed class MonitoringLogEntry
    {
        public MonitoringLogEntry(DateTimeOffset timestampUtc, string level, string category, string message)
        {
            TimestampUtc = timestampUtc;
            Level = level ?? string.Empty;
            Category = category ?? string.Empty;
            Message = message ?? string.Empty;
        }

        public DateTimeOffset TimestampUtc { get; }

        public string Level { get; }

        public string Category { get; }

        public string Message { get; }

        public string Format()
        {
            var time = TimestampUtc.ToLocalTime().ToString("HH:mm:ss.fff");
            return Category.Length == 0
                ? $"{time} [{Level}] {Message}"
                : $"{time} [{Level}] [{Category}] {Message}";
        }
    }
}
