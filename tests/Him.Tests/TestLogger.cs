using Microsoft.Extensions.Logging;
using NLog.Extensions.Logging;

namespace Him.Tests;

internal static class TestLogger
{
    private static readonly Lazy<ILoggerFactory> Factory = new(() =>
        LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Warning);
            builder.AddNLog();
        }));

    public static ILogger<T> Create<T>()
    {
        return Factory.Value.CreateLogger<T>();
    }
}
