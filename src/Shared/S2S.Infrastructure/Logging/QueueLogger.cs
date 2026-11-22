using System.Text.Json;

namespace S2S.Infrastructure.Logging;

/// <summary>Dedicated logger for queue processing telemetry sent to the internal ELK monitor.</summary>
public sealed class QueueLogger(ILogService logService) : IQueueLogger
{
    private const string LoggerName = "internalMonitor";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Đưa thời gian về UTC để so sánh độ trễ của worker chạy ở các môi trường khác nhau.
    public void Log(QueueMonitorLog entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        logService.Information(LoggerName, entry.Message ?? "Queue monitor event.", new Dictionary<string, object?>
        {
            ["logType"] = entry.LogType,
            ["type"] = entry.Type,
            ["id"] = entry.Id,
            ["action"] = entry.Action,
            ["start_time"] = entry.StartTime.ToUniversalTime().ToString("O"),
            ["end_time"] = entry.EndTime?.ToUniversalTime().ToString("O"),
            ["success"] = entry.Success,
            ["error_data"] = Serialize(entry.ErrorData),
            ["message_data"] = Serialize(entry.MessageData),
            ["duration"] = entry.Duration
        });
    }

    private static string? Serialize(object? value) => value is null ? null : JsonSerializer.Serialize(value, JsonOptions);
}
