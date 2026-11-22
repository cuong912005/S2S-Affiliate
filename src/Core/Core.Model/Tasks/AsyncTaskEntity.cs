using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Tasks;

// Theo dõi heartbeat và số lần chạy để phân biệt tác vụ còn xử lý với lượt đã mất worker.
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

    public Guid? AggregateId { get; set; }
    public Guid? OwnerId { get; set; }
    public int ProgressPercent { get; set; }
    public int Attempt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? HeartbeatAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}
