using System.Net.Http.Json;
using NLog;
using NLog.Common;
using NLog.Layouts;
using NLog.Targets;

namespace S2S.Infrastructure.Logging;

/// <summary>Asynchronously posts one structured NLog event to an ELK-compatible HTTP endpoint.</summary>
[Target("ElkHttp")]
public sealed class ElkHttpTarget : AsyncTaskTarget
{
    private static readonly HttpClient HttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    public Layout Endpoint { get; set; } = Layout.FromString(string.Empty);
    public Layout ServiceName { get; set; } = Layout.FromString("unknown");
    public Layout EnvironmentName { get; set; } = Layout.FromString("unknown");

    // Lỗi chuyển log được ghi vào logger nội bộ để không tạo vòng lặp gửi log lỗi qua chính target.
    protected override async Task WriteAsyncTask(LogEventInfo logEvent, CancellationToken cancellationToken)
    {
        var endpoint = Endpoint.Render(logEvent);
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return;
        }

        var payload = new Dictionary<string, object?>
        {
            ["@timestamp"] = logEvent.TimeStamp.ToUniversalTime().ToString("O"),
            ["service"] = new Dictionary<string, object?>
            {
                ["name"] = ServiceName.Render(logEvent),
                ["environment"] = EnvironmentName.Render(logEvent)
            },
            ["level"] = logEvent.Level.Name,
            ["logger"] = logEvent.LoggerName,
            ["traceId"] = GetProperty(logEvent, "TraceId"),
            ["spanId"] = GetProperty(logEvent, "SpanId"),
            ["eventId"] = GetProperty(logEvent, "EventId"),
            ["logType"] = GetProperty(logEvent, "logType"),
            ["type"] = GetProperty(logEvent, "type"),
            ["id"] = GetProperty(logEvent, "id"),
            ["action"] = GetProperty(logEvent, "action"),
            ["start_time"] = GetProperty(logEvent, "start_time"),
            ["end_time"] = GetProperty(logEvent, "end_time"),
            ["success"] = GetProperty(logEvent, "success"),
            ["error_data"] = GetProperty(logEvent, "error_data"),
            ["message_data"] = GetProperty(logEvent, "message_data"),
            ["duration"] = GetProperty(logEvent, "duration"),
            ["message"] = logEvent.FormattedMessage,
            ["exception"] = logEvent.Exception?.ToString()
        };

        try
        {
            using var response = await HttpClient.PostAsJsonAsync(endpoint, payload, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                InternalLogger.Warn("ELK endpoint {0} returned HTTP {1}.", endpoint, (int)response.StatusCode);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            InternalLogger.Warn(ex, "Cannot send NLog event to ELK endpoint {0}.", endpoint);
        }
    }

    private static object? GetProperty(LogEventInfo logEvent, string key) =>
        logEvent.Properties.TryGetValue(key, out var value) ? value : null;
}
