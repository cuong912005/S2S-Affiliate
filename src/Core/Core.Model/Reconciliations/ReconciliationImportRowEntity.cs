using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;

namespace S2S.Core.Model.Reconciliations;

// Giữ số dòng gốc và lỗi chuẩn hóa để đối tác tìm đúng vị trí cần sửa trong tệp.
[TableName("reconciliation_import_rows")]
public sealed class ReconciliationImportRowEntity : BaseEntity<Guid>
{
    [RequiredField, ForeignKeyField("reconciliations", "id")]
    public Guid ReconciliationId { get; set; }
    [RequiredField]
    public int RowNumber { get; set; }
    [MaxLengthField(120)]
    public string? NormalizedOrderId { get; set; }
    [MaxLengthField(50)]
    public string? NormalizedStatus { get; set; }
    public decimal? NormalizedAmount { get; set; }
    [MaxLengthField(10)]
    public string? NormalizedCurrency { get; set; }
    public DateTime? NormalizedConvertedAt { get; set; }
    [RequiredField, MaxLengthField(30)]
    public string ValidationStatus { get; set; } = "Valid";
    public string? ErrorCodes { get; set; }
    public string? RawJson { get; set; }
}
