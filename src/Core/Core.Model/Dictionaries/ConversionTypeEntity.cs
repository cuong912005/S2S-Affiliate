using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;

namespace S2S.Core.Model.Dictionaries;

// Cửa sổ ghi nhận và giá trị mặc định thuộc từng Advertiser vì chính sách đối tác có thể khác nhau.
[TableName("conversion_types")]
[ReadViewName("vw_dictionary_conversion_types")]
public sealed class ConversionTypeEntity : BaseEntity<Guid>
{
    [RequiredField]
    [ForeignKeyField("users", "id")]
    [IndexField(Name = "idx_conversion_types_advertiser")]
    public Guid AdvertiserId { get; set; }

    [RequiredField]
    [MaxLengthField(80)]
    public string Code { get; set; } = string.Empty;

    [RequiredField]
    [MaxLengthField(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLengthField(1000)]
    public string? Description { get; set; }

    [RequiredField]
    [MaxLengthField(80)]
    public string Category { get; set; } = string.Empty;

    [RequiredField]
    public int AttributionWindowDays { get; set; } = 30;

    public decimal? DefaultValue { get; set; }

    [MaxLengthField(10)]
    public string? Currency { get; set; }

    [RequiredField]
    public bool IsActive { get; set; } = true;
}
