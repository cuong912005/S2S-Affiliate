using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;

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

    [RequiredField]
    [MaxLengthField(50)]
    public string MatchStatus { get; set; } = string.Empty;

    [MaxLengthField(500)]
    public string? Reason { get; set; }

    public decimal? SystemAmount { get; set; }

    public decimal? UploadedAmount { get; set; }
}
