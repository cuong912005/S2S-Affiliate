namespace S2S.Contracts.Events;

// Yêu cầu v1 chỉ có TaskId được gắn với lần chạy đầu tiên của tác vụ. Thử lại thủ công tạo
// RunId mới, còn Sequence chặn thông điệp từ các lần thử tự động trước đó.
public sealed record ReportExportDeliveryEvent(Guid TaskId, Guid? RunId = null, int Sequence = 0,
    DateTime? NotBefore = null) : IntegrationEvent;

// Giữ danh tính lượt chạy trong dead letter để điều tra lỗi đúng lần xuất thay vì chỉ theo task.
public sealed record ReportExportDeadLetterEvent(Guid TaskId, Guid RunId, int Sequence,
    int Attempts, string ErrorCode) : IntegrationEvent;

public sealed record ReportExportInvalidDeliveryEvent(string Source, string PayloadSha256,
    string ErrorCode) : IntegrationEvent;
