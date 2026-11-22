using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;

namespace S2S.Core.Model.Messaging;

// Event được lưu như dữ liệu giao dịch để relay phát tin sau commit và thử lại khi broker lỗi.
[TableName("outbox_messages")]
public sealed class OutboxMessageEntity : BaseEntity<Guid>
{
    [RequiredField]
    [MaxLengthField(200)]
    public string Topic { get; set; } = string.Empty;

    [RequiredField]
    [MaxLengthField(200)]
    public string MessageKey { get; set; } = string.Empty;

    [RequiredField]
    public string PayloadJson { get; set; } = string.Empty;

    [RequiredField]
    public DateTime OccurredAt { get; set; }
}
