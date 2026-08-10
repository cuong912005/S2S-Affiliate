using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Tasks;

[TableName("async_tasks")]
public sealed class AsyncTaskEntity : BaseEntity<Guid>
{
    [RequiredField]
    [MaxLengthField(100)]
    public string TaskType { get; set; } = string.Empty;

    [RequiredField]
    public AsyncTaskStatus Status { get; set; } = AsyncTaskStatus.Pending;

    public string? PayloadJson { get; set; }

    [MaxLengthField(500)]
    public string? ResultUrl { get; set; }

    [MaxLengthField(1000)]
    public string? ErrorMessage { get; set; }
}
