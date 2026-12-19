using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace Him.Application.Monitoring
{
    public sealed class MonitoringLogSink
    {
        public const int DEFAULT_CAPACITY = 300;

        private readonly object _sync = new object();
        private readonly TimeProvider _timeProvider;
        private readonly int _capacity;
        private readonly List<MonitoringLogEntry> _entries = new List<MonitoringLogEntry>();

        public MonitoringLogSink(TimeProvider? timeProvider = null, int capacity = DEFAULT_CAPACITY)
        {
            _timeProvider = timeProvider ?? TimeProvider.System;
            _capacity = capacity > 0 ? capacity : DEFAULT_CAPACITY;
        }

        public event Action<MonitoringLogEntry>? EntryAdded;

        public ILogger<T> For<T>()
        {
            return new MonitoringLogger<T>(this, typeof(T).Name);
        }

        public void Write(LogLevel level, string category, string message, Exception? exception = null)
        {
            var text = exception == null || string.IsNullOrEmpty(exception.Message)
                ? message
                : $"{message} ({exception.Message})";
            Write(level, category, text);
        }

        public void Write(LogLevel level, string category, string message)
        {
            var entry = new MonitoringLogEntry(_timeProvider.GetUtcNow(), FormatLevel(level), category, message);
            lock (_sync)
            {
                _entries.Add(entry);
                if (_entries.Count > _capacity)
                {
                    _entries.RemoveRange(0, _entries.Count - _capacity);
                }
            }

            EntryAdded?.Invoke(entry);
        }

        public IReadOnlyList<MonitoringLogEntry> GetEntries()
        {
            lock (_sync)
            {
                return _entries.ToArray();
            }
        }

        private static string FormatLevel(LogLevel level)
        {
            switch (level)
            {
                case LogLevel.Trace:
                case LogLevel.Debug:
                    return "DEBUG";
                case LogLevel.Information:
                    return "INFO";
                case LogLevel.Warning:
                    return "WARN";
                case LogLevel.Error:
                    return "ERROR";
                case LogLevel.Critical:
                    return "FATAL";
                default:
                    return "INFO";
            }
        }
    }
}
