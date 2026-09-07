using S2S.Infrastructure.Logging;

namespace Core.UnitTests;

public sealed class QueueLoggerTests
{
    [Fact]
    public void Log_WritesStructuredQueueMonitorEvent()
    {
        var sink = new CapturingLogService();
        var logger = new QueueLogger(sink);
        var startedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        logger.Log(new QueueMonitorLog(
            "conversion",
            "conversion-42",
            "process",
            startedAt,
            startedAt.AddMilliseconds(125),
            true,
            MessageData: new { attempt = 1 },
            Message: "Processed conversion."));

        Assert.Equal("internalMonitor", sink.LoggerName);
        Assert.Equal("Processed conversion.", sink.Message);
        Assert.Equal("queue_monitor", sink.Properties!["logType"]);
        Assert.Equal("conversion-42", sink.Properties["id"]);
        Assert.Equal(true, sink.Properties["success"]);
        Assert.Equal(125L, sink.Properties["duration"]);
        Assert.Contains("\"attempt\":1", Assert.IsType<string>(sink.Properties["message_data"]));
    }

    private sealed class CapturingLogService : ILogService
    {
        public string? LoggerName { get; private set; }
        public string? Message { get; private set; }
        public IReadOnlyDictionary<string, object?>? Properties { get; private set; }

        public void Debug(string loggerName, string message, IReadOnlyDictionary<string, object?>? properties = null) =>
            Capture(loggerName, message, properties);

        public void Information(string loggerName, string message, IReadOnlyDictionary<string, object?>? properties = null) =>
            Capture(loggerName, message, properties);

        public void Error(string loggerName, Exception? exception, string message, IReadOnlyDictionary<string, object?>? properties = null) =>
            Capture(loggerName, message, properties);

        private void Capture(string loggerName, string message, IReadOnlyDictionary<string, object?>? properties)
        {
            LoggerName = loggerName;
            Message = message;
            Properties = properties;
        }
    }
}
