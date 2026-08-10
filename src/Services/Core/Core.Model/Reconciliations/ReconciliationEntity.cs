using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Reconciliations;

[TableName("reconciliations")]
public sealed class ReconciliationEntity : BaseEntity<Guid>
{
    [RequiredField]
    [ForeignKeyField("campaigns", "id")]
    [IndexField(Name = "idx_reconciliations_campaign")]
    public Guid CampaignId { get; set; }

    [RequiredField]
    public DateOnly FromDate { get; set; }

    [RequiredField]
    public DateOnly ToDate { get; set; }

    [RequiredField]
    [MaxLengthField(300)]
    public string FileName { get; set; } = string.Empty;

    [RequiredField]
    [MaxLengthField(500)]
    public string ObjectStorageKey { get; set; } = string.Empty;

    [RequiredField]
    public AsyncTaskStatus Status { get; set; } = AsyncTaskStatus.Pending;

    public int TotalRows { get; set; }

    public int MatchedRows { get; set; }

    public int MismatchedRows { get; set; }

    [MaxLengthField(1000)]
    public string? ErrorMessage { get; set; }
}
