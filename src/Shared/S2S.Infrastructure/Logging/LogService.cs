using NLog;

namespace S2S.Infrastructure.Logging;

public sealed class LogService : ILogService
{
    /// <summary>Shared NLog factory, available to legacy callers that need a named logger.</summary>
    public static LogFactory CurrentLogger => LogManager.LogFactory;

    public void Debug(string loggerName, string message, IReadOnlyDictionary<string, object?>? properties = null) =>
        Write(loggerName, LogLevel.Debug, null, message, properties);

    public void Information(string loggerName, string message, IReadOnlyDictionary<string, object?>? properties = null) =>
        Write(loggerName, LogLevel.Info, null, message, properties);

    public void Error(string loggerName, Exception? exception, string message, IReadOnlyDictionary<string, object?>? properties = null) =>
        Write(loggerName, LogLevel.Error, exception, message, properties);

    // Giữ thuộc tính ngoài chuỗi message để hệ log lọc được từng trường mà không phải phân tích văn bản.
    private static void Write(
        string loggerName,
        LogLevel level,
        Exception? exception,
        string message,
        IReadOnlyDictionary<string, object?>? properties)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loggerName);
        ArgumentNullException.ThrowIfNull(message);

        var logEvent = new LogEventInfo(level, loggerName, message)
        {
            Exception = exception
        };

        if (properties is not null)
        {
            foreach (var (key, value) in properties)
            {
                logEvent.Properties[key] = value;
            }
        }

        CurrentLogger.GetLogger(loggerName).Log(logEvent);
    }
}
