using System;
using Microsoft.Extensions.Logging;

namespace Him.Application.Monitoring
{
    public sealed class MonitoringLogger<T> : ILogger<T>
    {
        private readonly MonitoringLogSink _sink;
        private readonly string _category;

        public MonitoringLogger(MonitoringLogSink sink, string category)
        {
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _category = category ?? string.Empty;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel != LogLevel.None;
        }

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel) || formatter == null)
            {
                return;
            }

            var message = formatter(state, exception);
            _sink.Write(logLevel, _category, message ?? string.Empty, exception);
        }
    }
}
