using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;

namespace S2S.Core.Model.Reconciliations;

// Culture và múi giờ thuộc profile để tiền và ngày trong tệp được hiểu đúng theo đối tác.
[TableName("reconciliation_profiles")]
public sealed class ReconciliationProfileEntity : BaseEntity<Guid>
{
    [RequiredField, ForeignKeyField("users", "id")]
    public Guid AdvertiserId { get; set; }
    [RequiredField, MaxLengthField(200)]
    public string Name { get; set; } = string.Empty;
    [RequiredField]
    public string MappingJson { get; set; } = "{}";
    [RequiredField]
    public string StatusMappingJson { get; set; } = "{}";
    [RequiredField, MaxLengthField(100)]
    public string Timezone { get; set; } = "UTC";
    [RequiredField, MaxLengthField(50)]
    public string Culture { get; set; } = "en-US";
    public int HeaderRow { get; set; } = 1;
    [MaxLengthField(100)]
    public string? SheetName { get; set; }
    [RequiredField]
    public decimal AmountTolerance { get; set; }
    public int Version { get; set; } = 1;
    public bool IsActive { get; set; } = true;
}
