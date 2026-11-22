using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;

namespace S2S.Core.Model.Audit;

// Lưu dấu vết trước và sau cùng người thực hiện để điều tra thay đổi dữ liệu.
[TableName("audit_logs")]
public sealed class AuditLogEntity : BaseEntity<Guid>
{
    [IndexField(Name = "idx_audit_logs_actor")]
    public Guid? ActorId { get; set; }

    [RequiredField]
    [MaxLengthField(50)]
    public string ActorRole { get; set; } = string.Empty;

    [RequiredField]
    [MaxLengthField(100)]
    public string Action { get; set; } = string.Empty;

    [RequiredField]
    [MaxLengthField(100)]
    [IndexField(Name = "idx_audit_logs_object")]
    public string ObjectType { get; set; } = string.Empty;

    [RequiredField]
    [MaxLengthField(100)]
    public string ObjectId { get; set; } = string.Empty;

    public string? BeforeJson { get; set; }

    public string? AfterJson { get; set; }

    [MaxLengthField(100)]
    public string? IpAddress { get; set; }

    [MaxLengthField(500)]
    public string? UserAgent { get; set; }

    [MaxLengthField(100)]
    public string? CorrelationId { get; set; }
}
