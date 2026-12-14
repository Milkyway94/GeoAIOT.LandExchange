using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Gddd.Reporting.Integration.Tests;

/// <summary>Giữ nhật ký mức Warning trở lên của ứng dụng thử để đưa vào thông báo khi kiểm thử hỏng.</summary>
internal sealed class CapturedLog : ILoggerProvider
{
    public static ConcurrentQueue<string> Errors { get; } = new();

    public static string Dump() => string.Join(Environment.NewLine, Errors);

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Errors.Enqueue(category + ": " + formatter(state, exception) + " " + exception);
            }
        }
    }
}
