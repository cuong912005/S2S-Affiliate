namespace S2S.Contracts.Events;

// TaskId-only v1 requests map to the task's initial run. A manual retry creates
// a new RunId; Sequence fences messages from earlier automatic attempts.
public sealed record ReportExportDeliveryEvent(Guid TaskId, Guid? RunId = null, int Sequence = 0,
    DateTime? NotBefore = null) : IntegrationEvent;

// Giữ danh tính lượt chạy trong dead letter để điều tra lỗi đúng lần xuất thay vì chỉ theo task.
public sealed record ReportExportDeadLetterEvent(Guid TaskId, Guid RunId, int Sequence,
    int Attempts, string ErrorCode) : IntegrationEvent;

public sealed record ReportExportInvalidDeliveryEvent(string Source, string PayloadSha256,
    string ErrorCode) : IntegrationEvent;
