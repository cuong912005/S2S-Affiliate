using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Reconciliations;

[TableName("reconciliations")]
public sealed class ReconciliationEntity : BaseEntity<Guid>
{
    [ForeignKeyField("users", "id")]
    [IndexField(Name = "idx_reconciliations_advertiser")]
    public Guid? AdvertiserId { get; set; }

    [ForeignKeyField("reconciliation_profiles", "id")]
    public Guid? ProfileId { get; set; }

    // Chụp profile theo phiên để retry không diễn giải lại tệp bằng cấu hình mới.
    public string? ProfileSnapshotJson { get; set; }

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

    [MaxLengthField(500)]
    public string? InputObjectKey { get; set; }

    [MaxLengthField(128)]
    public string? InputFileHash { get; set; }
    public long? InputFileSize { get; set; }
    [MaxLengthField(500)]
    public string? ResultObjectKey { get; set; }

    [RequiredField]
    public AsyncTaskStatus Status { get; set; } = AsyncTaskStatus.Pending;

    public ReconciliationStage Stage { get; set; } = ReconciliationStage.UploadPending;
    public int ProgressPercent { get; set; }
    public int ValidRows { get; set; }
    public int InvalidRows { get; set; }
    public int OnlyInSystemRows { get; set; }
    public int OnlyInAdvertiserRows { get; set; }
    public Guid? CurrentTaskId { get; set; }
    public DateTime? SystemSnapshotAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    [MaxLengthField(100)]
    public string? ErrorCode { get; set; }

    public int TotalRows { get; set; }

    public int MatchedRows { get; set; }

    public int MismatchedRows { get; set; }

    [MaxLengthField(1000)]
    public string? ErrorMessage { get; set; }
}
