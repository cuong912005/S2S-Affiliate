using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Enums;

namespace S2S.Core.Model.Reconciliations;

[TableName("reconciliation_items")]
public sealed class ReconciliationItemEntity : BaseEntity<Guid>
{
    [RequiredField]
    [ForeignKeyField("reconciliations", "id")]
    [IndexField(Name = "idx_reconciliation_items_reconciliation")]
    public Guid ReconciliationId { get; set; }

    [RequiredField]
    [MaxLengthField(120)]
    public string OrderId { get; set; } = string.Empty;

    public Guid? ConversionId { get; set; }
    // Giữ phiên bản lúc so sánh để chặn áp quyết định lên đơn đã thay đổi.
    public byte[]? SystemRowVersion { get; set; }
    public int? SourceRowNumber { get; set; }

    public ReconciliationOutcome Outcome { get; set; } = ReconciliationOutcome.InvalidRow;
    public string? ReasonCodes { get; set; }

    [RequiredField]
    [MaxLengthField(50)]
    public string MatchStatus { get; set; } = string.Empty;

    [MaxLengthField(500)]
    public string? Reason { get; set; }

    public decimal? SystemAmount { get; set; }

    public decimal? UploadedAmount { get; set; }

    public string? SystemStatus { get; set; }
    public string? UploadedStatus { get; set; }
    public string? SystemCurrency { get; set; }
    public string? UploadedCurrency { get; set; }
    public DateTime? SystemConvertedAt { get; set; }
    public DateTime? UploadedConvertedAt { get; set; }
    public decimal? AmountDifference { get; set; }
}
