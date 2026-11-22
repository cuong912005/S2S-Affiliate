using System.Text.Json;

namespace S2S.Infrastructure.Logging;

// Cho phép chưa có thời điểm kết thúc để theo dõi cả tác vụ vẫn đang chạy.
public sealed record QueueMonitorLog(
    string? Type,
    string? Id,
    string? Action,
    DateTimeOffset StartTime,
    DateTimeOffset? EndTime,
    bool Success,
    object? ErrorData = null,
    object? MessageData = null,
    string? Message = null)
{
    public string LogType { get; init; } = "queue_monitor";

    public long Duration => (long)((EndTime ?? DateTimeOffset.UtcNow) - StartTime).TotalMilliseconds;
}
